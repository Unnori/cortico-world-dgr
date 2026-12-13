import { existsSync } from 'node:fs';
import { spawn } from 'node:child_process';
import { fileURLToPath } from 'node:url';
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { WebSocket } from 'ws';
import type { EventEnvelope, ToolOutcome, TriggerMode, WorldHost } from 'cortico/core/types.ts';
import { DGR_DEFAULTS, dgrConfigGroup, type DgrConfigSection } from '../src/config.ts';
import { DgrWorld } from '../src/world.ts';

function asOutcome(raw: string | ToolOutcome): ToolOutcome {
  return typeof raw === 'string' ? { text: raw } : raw;
}

function wait(ms: number): Promise<void> {
  return new Promise((r) => setTimeout(r, ms));
}

async function waitFor(predicate: () => boolean, timeoutMs = 3000): Promise<void> {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    if (predicate()) return;
    await wait(25);
  }
  throw new Error('waitFor timeout');
}

interface RecordedEvent {
  event: Omit<EventEnvelope, 'cursor'>;
  trigger?: TriggerMode;
}

function makeFakeHost(acceptsImage = true) {
  const events: RecordedEvent[] = [];
  const logs: string[] = [];
  const host = {
    log: {
      info: (m: string) => logs.push(m),
      warn: (m: string) => logs.push(`WARN:${m}`),
      error: (m: string) => logs.push(`ERR:${m}`),
      debug: () => {},
    },
    modelFacts: {
      accepts: (mime: string) => (mime.startsWith('image/') ? acceptsImage : true),
    },
    pushEvent: async (event: Omit<EventEnvelope, 'cursor'>, opts?: { trigger?: TriggerMode }) => {
      events.push({ event, trigger: opts?.trigger });
      return { ...event, cursor: events.length };
    },
  } as unknown as WorldHost;
  return { host, events, logs };
}

describe('DgrWorld loopback bridge, anti-hallucination, and storage', () => {
  const cleanupDirs: string[] = [];
  const activeWorlds: DgrWorld[] = [];
  const activeSockets: WebSocket[] = [];

  afterEach(async () => {
    for (const s of activeSockets.splice(0)) {
      try {
        s.close();
      } catch {
        // ignore
      }
    }
    for (const w of activeWorlds.splice(0)) {
      await w.stop();
    }
    for (const d of cleanupDirs.splice(0)) {
      await rm(d, { recursive: true, force: true });
    }
  });

  async function startWorld(overrides: Partial<DgrConfigSection> = {}, acceptsImage = true) {
    const dir = await mkdtemp(join(tmpdir(), 'dgr-test-'));
    cleanupDirs.push(dir);
    const cfg: DgrConfigSection = {
      ...DGR_DEFAULTS,
      enabled: true,
      bridgeFile: join(dir, 'dgr-bridge.json'),
      ...overrides,
    };
    const world = new DgrWorld({ cfg, timezone: 'Asia/Shanghai', dataDir: dir });
    activeWorlds.push(world);
    const fake = makeFakeHost(acceptsImage);
    await world.start(fake.host);
    const tools = new Map(world.tools().map((t) => [t.name, t]));
    return { dir, cfg, world, tools, ...fake };
  }

  async function connectMockMod(bridgeFile: string, tokenOverride?: string) {
    const disc = JSON.parse(await readFile(bridgeFile, 'utf8')) as { port: number; token: string };
    const ws = new WebSocket(`ws://127.0.0.1:${disc.port}/bridge`);
    activeSockets.push(ws);
    const inbox: Array<Record<string, unknown>> = [];
    ws.on('message', (raw) => {
      inbox.push(JSON.parse(raw.toString()) as Record<string, unknown>);
    });
    await new Promise<void>((res, rej) => {
      ws.once('open', () => res());
      ws.once('error', rej);
    });
    ws.send(
      JSON.stringify({
        type: 'hello',
        v: 1,
        token: tokenOverride ?? disc.token,
        modVersion: '0.1.0-test',
        gameVersion: '1.0.0',
        capabilities: { probe: true, femmeTakeover: true, emotionTrigger: false, inGameSubtitle: true },
        mySide: 'player',
        companionSide: 'femme',
      }),
    );
    return { ws, inbox, disc };
  }

  it('reports uncertain state when disconnected, never flushes on start, and rejects bad token', async () => {
    const { cfg, world, tools, events } = await startWorld();
    expect(events.length).toBe(0);
    expect(existsSync(cfg.bridgeFile)).toBe(true);

    const offlineState = asOutcome(await tools.get('dgr_state')!.handler({}, {} as never));
    expect(JSON.parse(offlineState.text).status).toBe('uncertain');

    const emptyHist = asOutcome(await tools.get('dgr_history')!.handler({}, {} as never));
    expect(JSON.parse(emptyHist.text).status).toBe('empty');

    const { ws } = await connectMockMod(cfg.bridgeFile, 'wrong-token-value');
    const closeCode = await new Promise<number>((res) => ws.once('close', (code) => res(code)));
    expect(closeCode).toBe(4001);
    expect(world.isGameConnected).toBe(false);

    await world.stop();
    expect(existsSync(cfg.bridgeFile)).toBe(false);
  });

  it('handles full decision_request -> dgr_act 5-layer anti-hallucination and WS response', async () => {
    const { cfg, tools, events, logs } = await startWorld();
    const { ws, inbox, disc } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    // Ensure secret token never leaks to logs
    expect(logs.join('\n')).not.toContain(disc.token);

    // Send state
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-08T21:00:00+08:00',
        inMatch: true,
        phase: 'trick_and_drink',
        round: 4,
        turn: 6,
        currentActor: 'femme',
        view: 'femme', femmeReady: true,
        femmeCups: [{ slot: 0, consumed: false, multiplier: 1 }, { slot: 1, consumed: false, multiplier: 1, knownProof: 3 }],
        player: { drunk: 32, cap: 33, coins: 210, tricks: [{ name: 'private_hand' }] },
        solverTopK: [{ reasonZh: 'private_solver' }],
        femme: { drunk: 41, cap: 45, coins: -1, tricks: [] },
        activeRule: { ruleId: 'triple', name: '三倍', proofMultiplier: 3, coinMultiplier: 3 },
        remainingPool: [
          { bottleId: 'std_5', baseProof: 5, effectiveProof: 15 },
          { bottleId: 'std_1', baseProof: 1, effectiveProof: 3 },
        ],
        cups: [
          { slot: 0, consumed: false, knownEffectiveProof: null, expectedProof: 9, playerBustProb: 1, femmeBustProb: 0.5 },
          { slot: 1, consumed: false, knownEffectiveProof: null, expectedProof: 9, playerBustProb: 1, femmeBustProb: 0.5 },
        ],
      }),
    );
    await wait(50);

    const summary = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(summary.status).toBe('ok');
    expect(summary.femmeDrunk).toBe('41/45');
    expect(summary.playerDrunk).toBe('32/33');

    const full = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({ details: true }, {} as never)).text);
    expect(full.cups.length).toBe(2);
    expect(full.cups[0].knownProof).toBeNull();
    expect(full.cups[1].knownProof).toBe(3);
    expect(JSON.stringify(full)).not.toMatch(/private_|210|BustProb|solverTopK|remainingPool/);
    expect(summary.joined).toBe(false);
    expect(inbox[0]).toMatchObject({ femmeEnabled: false, allowModelAct: true, allowModelSpeak: true });
    expect(events.filter(e => e.trigger === 'flush' && e.event.text.includes('参战'))).toHaveLength(1);
    expect(asOutcome(await tools.get('dgr_autopilot')!.handler({ femmeEnabled: true }, {} as never)).failed).toBeFalsy();
    await waitFor(() => inbox.some(m => m.type === 'config_update' && m.femmeEnabled === true));

    for (const [turn, slot] of [[5, 0], [6, 2]]) {
      const turnToken = `invalid_${turn}_${slot}`;
      ws.send(JSON.stringify({
        type: 'decision_request', actor: 'femme', turnToken, round: 4, turn, deadlineMs: 5000,
        boardSummaryZh: '过期或不在桌面的杯', legalActions: [{ actionId: `drink:cup_${slot}`, labelZh: '杯' }],
        solverTopK: [], fallbackActionId: 'native',
      }));
      await waitFor(() => inbox.some(m => m.turnToken === turnToken && m.actionId === 'native'));
    }
    expect(events.some(e => e.event.type === 'dgr.turn_prompt')).toBe(false);

    // Send decision_request
    ws.send(
      JSON.stringify({
        type: 'decision_request',
        turnToken: 'r4_t6_tok',
        deadlineMs: 6000,
        actor: 'femme',
        boardSummaryZh: '第4轮第6手｜梵醺儿醉酒:41/45｜玩家醉酒:32/33',
        legalActions: [
          { actionId: 'drink:cup_0', labelZh: '喝0号杯' },
          { actionId: 'drink:cup_1', labelZh: '喝1号杯' },
        ],
        solverTopK: [
          { rank: 1, actionId: 'drink:cup_0', winProb: 0.5, immediateBustProb: 0.5, expectedSelfDrunkDelta: 9, riskTag: 'lethal_risk', reasonZh: '二选一' },
        ],
        fallbackActionId: 'drink:cup_0',
      }),
    );
    await waitFor(() => events.some((e) => e.event.type === 'dgr.turn_prompt'));
    expect(events.find(e => e.event.type === 'dgr.turn_prompt')?.event.text).not.toMatch(/二选一|求解器|评分/);

    // Layer 2: Stale token rejected
    const staleRes = asOutcome(
      await tools.get('dgr_act')!.handler(
        { turnToken: 'old_tok', actionId: 'drink:cup_0', emotionTag: 'smug' },
        {} as never,
      ),
    );
    expect(staleRes.failed).toBe(true);

    // Layer 3: Hallucinated action rejected with legal whitelist hint
    const illegalRes = asOutcome(
      await tools.get('dgr_act')!.handler(
        { turnToken: 'r4_t6_tok', actionId: 'fire_shotgun', emotionTag: 'smug' },
        {} as never,
      ),
    );
    expect(illegalRes.failed).toBe(true);
    expect(illegalRes.text).toContain('drink:cup_0');

    // Valid act with unknown emotionTag + control chars -> sanitized & dispatched
    const okRes = asOutcome(
      await tools.get('dgr_act')!.handler(
        { turnToken: 'r4_t6_tok', actionId: 'drink:cup_1', emotionTag: 'not_an_emotion', line: '喝这杯\n试试看' },
        {} as never,
      ),
    );
    expect(okRes.failed).toBeFalsy();
    await waitFor(() => inbox.some((m) => m.type === 'decision_response' && m.turnToken === 'r4_t6_tok'));
    const sent = inbox.find((m) => m.type === 'decision_response' && m.turnToken === 'r4_t6_tok')!;
    expect(sent.actionId).toBe('drink:cup_1');
    expect(sent.emotionTag).toBe('neutral');
    expect(sent.line).toBe('喝这杯 试试看');
    expect(sent.speakerName).toBe('桌宠');
    expect(sent.requestId).toBeTypeOf('string');
    expect(JSON.parse(okRes.text).status).toBe('sent');
    expect(asOutcome(await tools.get('dgr_say')!.handler({ line: '同一冷却' }, {} as never)).failed).toBe(true);

    // Double submit on consumed token rejected
    const dupRes = asOutcome(
      await tools.get('dgr_act')!.handler(
        { turnToken: 'r4_t6_tok', actionId: 'drink:cup_0', emotionTag: 'smug' },
        {} as never,
      ),
    );
    expect(dupRes.failed).toBe(true);
    const receipt = { type: 'decision_ack', actor: 'femme', turnToken: 'r4_t6_tok',
      status: 'confirmed', fallbackUsed: false, ok: true, executedActionId: 'drink:cup_0' };
    ws.send(JSON.stringify(receipt));
    ws.send(JSON.stringify({ ...receipt, executedActionId: 'drink:cup_1' }));
    await waitFor(() => events.some(e => e.event.text.includes('未确认选杯')));
    expect(JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text).lastAck)
      .toMatchObject({ status: 'uncertain', ok: false, executedActionId: '' });
    expect(events.filter(e => e.event.text.includes('已确认drink:'))).toHaveLength(0);
  });

  it('drops previous-seat frames, delayed advice, and private panel fields across hot switches', async () => {
    const { cfg, tools, events, world } = await startWorld({ bridgeMode: 'advisor_watch', updateDebounceMs: 250 });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    const getState = async () => JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({ details: true }, {} as never)).text);
    await waitFor(() => inbox.length > 0);
    const frame = { type: 'state', seq: 1, inMatch: true, currentActor: 'player', phase: 'trick_and_drink',
      player: { drunk: 5, cap: 15, coins: 71, tricks: [] }, femme: { drunk: 4, cap: 12 },
      solverTopK: [{ reasonZh: 'player_hint', actionId: 'check', rank: 1, winProb: 0.9, immediateBustProb: 0 }] };
    ws.send(JSON.stringify(frame));
    ws.send(JSON.stringify({ type: 'event', kind: 'turn_advice', summaryZh: 'private_advice' }));
    ws.send(JSON.stringify({ type: 'event', kind: 'rack_confirmed', summaryZh: 'rack_seen' }));
    await waitFor(() => events.some(e => e.event.text.includes('rack_seen')));
    expect((await getState()).playerCoins).toBe(71);
    cfg.bridgeMode = 'soul_takeover';
    expect((await getState()).status).toBe('empty');
    ws.send(JSON.stringify({ ...frame, seq: 2, view: 'femme', femmeReady: true, publicProofs: [7, 3, 5] }));
    ws.send(JSON.stringify({ ...frame, seq: 3 }));
    await waitFor(() => events.some(e => e.event.text.includes('参战')));
    const panel = await world.webUi('zh').invoke!('home', 'state', []);
    expect(JSON.stringify(panel)).not.toMatch(/player_hint|"coins":71/);
    expect(await getState()).toMatchObject({ view: 'femme', ready: true, publicProofs: [3, 5, 7] });
    await wait(275);
    expect(JSON.stringify(events)).not.toContain('private_advice');
    cfg.bridgeMode = 'advisor_watch';
    expect((await getState()).status).toBe('empty');
  });

  it.each(['1.0.0', '1.0.1.3088'])('real C# bridge and World: signed lines and two native windows (%s)', async version => {
    const { cfg, tools, events } = await startWorld({ sayCooldownSec: 0, speakerName: '测试席' });
    const project = fileURLToPath(new URL('../solver/Dgr.Solver.Tests/Dgr.Solver.Tests.csproj', import.meta.url));
    const child = spawn('dotnet', ['run', '--project', project, '-c', 'Release', '--', '--stage-loopback', cfg.bridgeFile, version],
      { windowsHide: true, stdio: ['ignore', 'pipe', 'pipe'] });
    let log = '';
    child.stdout.on('data', data => { log += data; });
    child.stderr.on('data', data => { log += data; });
    const done = new Promise<number | null>((resolve, reject) => {
      child.on('close', resolve);
      child.on('error', reject);
    });
    const call = async (tool: string, args: Record<string, unknown> = {}) =>
      asOutcome(await tools.get(tool)!.handler(args, {} as never));
    const prompts = () => events.filter(e => e.event.type === 'dgr.turn_prompt');
    try {
      await waitFor(() => child.exitCode !== null || events.some(e => e.trigger === 'flush' && e.event.text.includes('参战')), 18000);
      expect(child.exitCode, log).toBeNull();
      expect(events.some(e => e.event.text.includes(version + '-UE5.8'))).toBe(true);
      const initial = JSON.parse((await call('dgr_state', { details: true })).text);
      expect(initial).toMatchObject({ ready: true, joined: false, playerDrunk: '5/15', femmeDrunk: '4/12' });
      expect(initial.cups.map((cup: { knownProof: number | null }) => cup.knownProof)).toEqual([null, null, 5]);
      expect(prompts()).toHaveLength(0);
      expect(JSON.parse((await call('dgr_say', { line: '先说一句' })).text).status).toBe('displayed');
      cfg.speakerName = '临时名';
      expect((await call('dgr_autopilot', { femmeEnabled: true })).failed).toBeFalsy();
      await waitFor(() => prompts().length === 1, 5000);
      const first = JSON.parse((await call('dgr_state')).text);
      expect(first.legalActions.map((a: { actionId: string }) => a.actionId)).toEqual(['drink:cup_0', 'drink:cup_2']);
      expect(prompts()[0]!.event.text).not.toMatch(/17°|评分|求解器|手牌/);
      const act = JSON.parse((await call('dgr_act', { turnToken: first.pendingTurnToken, actionId: 'drink:cup_0', line: '左杯' })).text);
      expect(act).toMatchObject({ status: 'sent', subtitle: { status: 'sent' } });
      await waitFor(() => prompts().length === 2 && events.some(e => e.event.text.includes(act.subtitle.requestId) && e.event.text.includes('已显示')));
      const second = JSON.parse((await call('dgr_state')).text);
      expect(second.lastAck).toMatchObject({ status: 'confirmed', executedActionId: 'drink:cup_0' });
      expect(second.cups[0]).toMatchObject({ slot: 0, consumed: true });
      expect(second.pendingTurnToken).not.toBe(first.pendingTurnToken);
      expect(second.legalActions).toEqual([{ actionId: 'drink:cup_2', labelZh: '右杯' }]);
      expect((await call('dgr_act', { turnToken: second.pendingTurnToken, actionId: 'drink:cup_2' })).failed).toBeFalsy();
      await waitFor(() => events.some(e => e.event.text.includes('已确认drink:cup_2')));
      await call('dgr_autopilot', { femmeEnabled: false });
      const exit = await done;
      expect(exit, log).toBe(0);
    } finally {
      if (child.exitCode === null) child.kill();
      await done;
    }
  }, 30000);

  it('keeps seat permissions, cooling, revocation and reconnect scoped to the authenticated link', async () => {
    const { cfg, tools, events } = await startWorld({ allowModelAct: false, allowAutopilotInput: true });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    const call = async (name: string, args: Record<string, unknown>) => asOutcome(await tools.get(name)!.handler(args, {} as never));
    const state = { type: 'state', view: 'femme', seq: 1, inMatch: true, femmeReady: true, currentActor: 'femme' };
    const request = { type: 'decision_request', actor: 'femme', deadlineMs: 2000, turnToken: 'a', boardSummaryZh: '女主席',
      legalActions: [{ actionId: 'drink:cup_0', labelZh: '左杯' }], solverTopK: [], fallbackActionId: 'native' };
    await waitFor(() => inbox.length > 0);
    ws.send(JSON.stringify(state));
    ws.send(JSON.stringify(request));
    await waitFor(() => inbox.some(m => m.type === 'decision_response' && m.actionId === 'native'));
    expect((await call('dgr_autopilot', { femmeEnabled: true })).failed).toBe(true);
    expect((await call('dgr_autopilot', { mode: 'pet_play' })).failed).toBe(true);
    expect((await call('dgr_screen_rescue', { action: 'capture' })).failed).toBe(true);
    cfg.allowModelAct = true;
    await waitFor(() => inbox.some(m => m.type === 'config_update' && m.allowModelAct === true));
    await call('dgr_autopilot', { femmeEnabled: true });
    ws.send(JSON.stringify({ ...request, actor: 'player', turnToken: 'player' }));
    ws.send(JSON.stringify({ type: 'event', kind: 'turn_advice', summaryZh: 'private_advice', highPriority: true }));
    for (let i = 0; i < 2; i++) ws.send(JSON.stringify({ ...request, turnToken: 'b' }));
    await waitFor(() => events.some(e => e.event.type === 'dgr.turn_prompt'));
    expect((await call('dgr_act', { turnToken: 'b', actionId: 'rule:change' })).failed).toBe(true);
    expect((await call('dgr_act', { turnToken: 'b', actionId: 'rule:reroll' })).failed).toBe(true);
    cfg.allowModelSpeak = false;
    const act = await call('dgr_act', { turnToken: 'b', actionId: 'drink:cup_0', line: '未授权附言' });
    expect(JSON.parse(act.text)).toMatchObject({ status: 'sent', subtitle: '局内发言未启用' });
    await waitFor(() => inbox.some(m => m.turnToken === 'b'));
    expect(inbox.find(m => m.turnToken === 'b')).toMatchObject({ line: '' });
    expect(inbox.find(m => m.turnToken === 'b')).not.toHaveProperty('emotionTag');
    expect(events.filter(e => e.event.type === 'dgr.turn_prompt')).toHaveLength(1);
    expect(JSON.stringify(events)).not.toContain('private_advice');
    ws.send(JSON.stringify({ ...request, turnToken: 'c' }));
    await waitFor(() => events.filter(e => e.event.type === 'dgr.turn_prompt').length === 2);
    cfg.allowModelAct = false;
    await waitFor(() => inbox.some(m => m.type === 'config_update' && m.allowModelAct === false && m.femmeEnabled === false));
    expect((await call('dgr_act', { turnToken: 'c', actionId: 'drink:cup_0' })).failed).toBe(true);
    cfg.allowModelAct = cfg.allowModelSpeak = true;
    const bad = await connectMockMod(cfg.bridgeFile, 'wrong');
    await waitFor(() => bad.ws.readyState === WebSocket.CLOSED);
    expect(ws.readyState).toBe(WebSocket.OPEN);
    const pending = call('dgr_say', { line: '断线前' });
    await waitFor(() => inbox.some(m => m.type === 'say_command'));
    const replacement = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => replacement.inbox.length > 0);
    expect(JSON.parse((await pending).text).status).toBe('uncertain');
    expect(replacement.inbox[0]).toMatchObject({ femmeEnabled: false });
    replacement.ws.send(JSON.stringify(state));
    replacement.ws.send(JSON.stringify({ ...request, turnToken: 'd' }));
    await waitFor(() => replacement.inbox.some(m => m.turnToken === 'd' && m.actionId === 'native'));
    expect(events.filter(e => e.trigger === 'flush' && e.event.text.includes('参战'))).toHaveLength(1);
  });

  it('reports uncertain on accepted-only; interruption is distinct from a display receipt', async () => {
    const { cfg, tools, events } = await startWorld({ sayCooldownSec: 0 });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.length > 0);
    const say = () => tools.get('dgr_say')!.handler({ line: '测试' }, {} as never);
    const first = say();
    await waitFor(() => inbox.some(m => m.type === 'say_command'));
    const requestId = inbox.find(m => m.type === 'say_command')!.requestId;
    ws.send(JSON.stringify({ type: 'say_ack', requestId, status: 'accepted' }));
    expect(JSON.parse(asOutcome(await first).text).status).toBe('uncertain');
    const second = say();
    await waitFor(() => inbox.filter(m => m.type === 'say_command').length === 2);
    const id = inbox.filter(m => m.type === 'say_command')[1]!.requestId;
    ws.send(JSON.stringify({ type: 'say_ack', requestId: id, status: 'displayed' }));
    expect(JSON.parse(asOutcome(await second).text).status).toBe('displayed');
    ws.send(JSON.stringify({ type: 'say_ack', requestId: id, status: 'interrupted' }));
    await waitFor(() => events.some(e => e.event.text.includes('字幕已中断')));
    const third = say();
    await waitFor(() => inbox.filter(m => m.type === 'say_command').length === 3);
    const last = inbox.filter(m => m.type === 'say_command')[2]!;
    ws.send(JSON.stringify({ type: 'say_ack', requestId: last.requestId, status: 'expired' }));
    expect(asOutcome(await third).failed).toBe(true);
  });

  it('returns an unauthorized Femme choice to native even if the peer suggests a particular cup', async () => {
    const { cfg } = await startWorld({ bridgeMode: 'advisor_watch' });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    ws.send(
      JSON.stringify({
        type: 'decision_request',
        turnToken: 'r1_t1',
        deadlineMs: 5000,
        actor: 'femme',
        boardSummaryZh: '测试',
        legalActions: [{ actionId: 'drink:cup_0', labelZh: '喝0号杯' }],
        solverTopK: [],
        fallbackActionId: 'drink:cup_0',
      }),
    );
    await waitFor(() => inbox.some((m) => m.type === 'decision_response'));
    const resp = inbox.find((m) => m.type === 'decision_response')!;
    expect(resp.actionId).toBe('native');
  });

  it('respects 0-safe sayCooldownSec, hot config reads, and honest StoragePart clear()', async () => {
    const { cfg, world, tools } = await startWorld({ sayCooldownSec: 10 });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    const say = tools.get('dgr_say')!;
    const pending = say.handler({ line: '第一句', emotionTag: 'teasing' }, {} as never);
    await waitFor(() => inbox.some(m => m.type === 'say_command'));
    const id = inbox.find(m => m.type === 'say_command')!.requestId;
    ws.send(JSON.stringify({ type: 'say_ack', requestId: id, status: 'accepted' }));
    ws.send(JSON.stringify({ type: 'say_ack', requestId: 'other', status: 'displayed' }));
    ws.send(JSON.stringify({ type: 'say_ack', requestId: id, status: 'displayed' }));
    const first = asOutcome(await pending);
    expect(first.failed).toBeFalsy();
    expect(JSON.parse(first.text)).toMatchObject({ requestId: id, status: 'displayed' });
    const blocked = asOutcome(await tools.get('dgr_say')!.handler({ line: '冷却中被拒' }, {} as never));
    expect(blocked.failed).toBe(true);

    // Hot-update cooldown to 0 -> must immediately allow without swallowing 0 as default
    cfg.sayCooldownSec = 0;
    cfg.speakerName = '名字：\n' + '𐐀'.repeat(20);
    const next = say.handler({ line: '零冷却立刻发' }, {} as never);
    await waitFor(() => inbox.filter(m => m.type === 'say_command').length === 2);
    const cmd = inbox.filter(m => m.type === 'say_command')[1]!;
    expect(cmd.speakerName).toBe('名字 ' + '𐐀'.repeat(13));
    ws.send(JSON.stringify({ type: 'say_ack', requestId: cmd.requestId, status: 'displayed' }));
    const second = asOutcome(await next);
    expect(second.failed).toBeFalsy();
    expect(JSON.parse(second.text).status).toBe('displayed');

    // Persist a round_ended event and verify storageParts honest clear
    ws.send(
      JSON.stringify({
        type: 'event',
        view: 'femme',
        kind: 'round_ended',
        round: 2,
        winner: 'player',
        loser: 'femme',
        summaryZh: '梵醺儿喝吐落败',
      }),
    );
    await wait(80);

    const hist = JSON.parse(asOutcome(await tools.get('dgr_history')!.handler({}, {} as never)).text);
    expect(hist.status).toBe('ok');
    expect(hist.total).toBe(1);

    const storagePart = world.webUi('zh').storage![0];
    expect(await storagePart.stat()).toContain('共 1 条记录');
    expect(await storagePart.clear!()).toContain('已清空');
    // Second clear must honestly report nothing to clear
    expect(await storagePart.clear!()).toContain('暂无可清理');
  });

  it('surfaces Ghidra-verified handSummary, denyReason, TrickTax cost, statuses, and cupMultiplier in compact dgr_state', async () => {
    const { cfg, tools } = await startWorld({ bridgeMode: 'advisor_watch' });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-08T22:30:00+08:00',
        inMatch: true,
        phase: 'trick_and_drink',
        round: 3,
        turn: 5,
        currentActor: 'player',
        trickTaxCoinCost: 200,
        restrictions: ['诡计税:200币', '限用酒诡(同类锁定)'],
        player: {
          drunk: 14,
          cap: 22,
          coins: 150,
          statuses: ['恶魔之肝:-2', '诡计税:200币'],
          tricks: [
            {
              instanceId: 'sk_0_3',
              ruleId: 'cool_off',
              name: '冷静 Lv.2',
              level: 2,
              unlockedLevel: 2,
              minDrunkReq: 14,
              coinCost: 200,
              usable: false,
              denyReason: '硬币不足(需200币)',
              rawDesc: '自身醉酒度 -12，醉酒度上限 -3',
            },
            {
              instanceId: 'sk_1_102',
              ruleId: 'demons_liver',
              name: '恶魔之肝 Lv.2',
              level: 2,
              unlockedLevel: 2,
              minDrunkReq: 0,
              coinCost: 0,
              usable: false,
              isPassive: true,
              rawDesc: '被动(余2回合)：每杯正度数酒醉酒度 -2',
            },
            {
              instanceId: 'sk_2_hidden',
              ruleId: 'facedown_hidden',
              name: '背面酒诡卡(障眼洗牌)',
              level: 1,
              minDrunkReq: 0,
              coinCost: 200,
              usable: false,
              isFaceDown: true,
              isSealed: true,
              denyReason: '被禁制封印',
              rawDesc: '卡面已背面朝下隐藏',
            },
          ],
        },
        femme: { drunk: 12, cap: 40, coins: -1, tricks: [] },
        activeRule: {
          ruleId: 'double',
          name: '双倍+诡计税',
          proofMultiplier: 2,
          coinMultiplier: 2,
          rawDesc: '酒度数/获币/耗币/梵诡槽均×2；使用酒诡卡须额外消耗硬币(双/三倍可叠乘)',
        },
        remainingPool: [{ bottleId: 'hellquila', baseProof: 5, effectiveProof: 10 }],
        cups: [
          {
            slot: 0,
            label: '左杯',
            consumed: false,
            knownEffectiveProof: 20,
            expectedProof: 20,
            playerBustProb: 1,
            femmeBustProb: 0,
            cupMultiplier: 2,
          },
        ],
      }),
    );
    await wait(50);

    const compact = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(compact.status).toBe('ok');
    expect(compact.activeRule).toContain('使用酒诡卡须额外消耗硬币');
    expect(compact.trickTaxCoinCost).toBe(200);
    expect(compact.restrictions).toEqual(['诡计税:200币', '限用酒诡(同类锁定)']);
    expect(compact.playerStatuses).toEqual(['恶魔之肝:-2', '诡计税:200币']);
    expect(compact.cupSummary[0].cupMultiplier).toBe(2);
    expect(compact.handSummary).toHaveLength(3);
    expect(compact.handSummary[0]).toMatchObject({
      name: '冷静 Lv.2',
      effect: '自身醉酒度 -12，醉酒度上限 -3',
      usable: false,
      coinCost: 200,
      blocked: '硬币不足(需200币)',
    });
    expect(compact.handSummary[1]).toMatchObject({
      name: '恶魔之肝 Lv.2',
      passive: true,
    });
    expect(compact.handSummary[2]).toMatchObject({
      name: '背面酒诡卡(障眼洗牌)',
      faceDown: true,
      sealed: true,
      blocked: '被禁制封印',
    });
  });

  it('surfaces rackPreview and ruleSuggestion cleanly in compact dgr_state', async () => {
    const { cfg, tools } = await startWorld({ bridgeMode: 'advisor_watch' });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    // 1. Bottle rack setup phase
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-09T00:30:00+08:00',
        inMatch: true,
        phase: 'bottle_rack_setup',
        round: 2,
        turn: 3,
        currentActor: 'player',
        player: { drunk: 12, cap: 15, coins: 80, tricks: [] },
        femme: { drunk: 4, cap: 18, coins: -1, tricks: [] },
        activeRule: { ruleId: 'none', name: '常规规则', proofMultiplier: 1, coinMultiplier: 1 },
        rackPreview: {
          bottles: [
            { bottleId: 'hellquila', label: '地狱龙舌兰', baseProof: 5, effectiveProof: 5, isSpecial: false },
            { bottleId: 'satavodka', label: '撒旦伏特加', baseProof: 5, effectiveProof: 5, isSpecial: true },
            { bottleId: 'hellquila', label: '地狱龙舌兰', baseProof: 5, effectiveProof: 5, isSpecial: false },
          ],
          rerollCoinCost: 0,
          freeRerollsRemaining: 1,
          projectedCoinReward: 40,
          canReroll: true,
        },
        solverSeat: 'player',
        solverBaselineWinProb: 0.56,
        solverTopK: [
          {
            rank: 1,
            actionId: 'rack:reroll',
            labelZh: '免费更改酒组(剩1次免费)',
            winProb: 0.56,
            immediateBustProb: 0,
            expectedSelfDrunkDelta: 0,
            riskTag: 'balanced',
            reasonZh: '免费更改避开全+5°致死池',
          },
        ],
      }),
    );
    await wait(50);

    const rackState = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(rackState.phase).toBe('bottle_rack_setup');
    expect(rackState.rackPreview).toMatchObject({
      rerollCoinCost: 0,
      freeRerollsRemaining: 1,
      projectedCoinReward: 40,
      canReroll: true,
    });
    expect(rackState.rackPreview.bottles).toEqual(['地狱龙舌兰(+5°)', '撒旦伏特加(+5°,特酒)', '地狱龙舌兰(+5°)']);
    expect(rackState.solverTopK[0].actionId).toBe('rack:reroll');

    // 2. Femme rule reveal / change suggestion phase
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 2,
        ts: '2026-12-09T00:30:05+08:00',
        inMatch: true,
        phase: 'femme_rule_reveal',
        round: 3,
        turn: 4,
        currentActor: 'player',
        player: { drunk: 8, cap: 20, coins: 150, tricks: [] },
        femme: { drunk: 14, cap: 18, coins: -1, tricks: [] },
        activeRule: { ruleId: 'none', name: '常规规则', proofMultiplier: 1, coinMultiplier: 1 },
        ruleSuggestion: {
          ruleId: 'last_call',
          name: '终杯宣告',
          proofMultiplier: 1,
          coinMultiplier: 1,
          rawDesc: '梵必须被超醉(>=上限+10)才算落败；普通爆表回弹至上限-6',
          changeCoinCost: 30,
          canChange: true,
          changesUsedThisTurn: 0,
        },
        solverSeat: 'player',
        solverBaselineWinProb: 0.62,
        solverTopK: [
          {
            rank: 1,
            actionId: 'rule:reroll',
            labelZh: '花30币更改梵诡',
            winProb: 0.62,
            immediateBustProb: 0,
            expectedSelfDrunkDelta: 0,
            riskTag: 'balanced',
            reasonZh: '当前终杯宣告过伤，建议花30币更换',
          },
        ],
      }),
    );
    await wait(50);

    const ruleState = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(ruleState.phase).toBe('femme_rule_reveal');
    expect(ruleState.ruleSuggestion).toMatchObject({
      name: '终杯宣告',
      ruleId: 'last_call',
      changeCoinCost: 30,
      canChange: true,
    });
    expect(ruleState.ruleSuggestion.effect).toContain('超醉');
    expect(ruleState.solverTopK[0].actionId).toBe('rule:reroll');
    for (const price of [-1, 0]) {
      ws.send(JSON.stringify({
        type: 'state', seq: 4 + price, inMatch: true, phase: 'femme_rule_reveal', currentActor: 'player',
        ruleSuggestion: { ruleId: 'brain_fog', name: '脑雾', changeCoinCost: price, canChange: price === 0 },
      }));
      await vi.waitFor(async () => {
        const state = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
        expect(state.ruleSuggestion).toMatchObject({ changeCoinCost: price < 0 ? null : 0, canChange: price === 0 });
      });
    }
  });

  it('supports zero-spoiler bar exploration soul popup by default and hot-syncs optional search radar toggle', async () => {
    const { cfg, tools } = await startWorld({ bridgeMode: 'advisor_watch', enableSearchRadar: false });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));
    const welcome = inbox.find((m) => m.type === 'welcome')!;
    expect(welcome.enableSearchRadar).toBe(false);

    // 1. Default zero-spoiler mode: activeSoulChoice + solverTopK shown, radarTargets omitted
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-09T00:45:00+08:00',
        inMatch: false,
        phase: 'bar_exploration',
        sceneLabel: '酒吧探索·灵魂弹窗(无名之魂Ⅰ)',
        player: { drunk: 0, cap: 20, coins: 120, tricks: [] },
        exploration: {
          isWinSearch: true,
          remainingSearchCount: 2,
          maxSearchCount: 3,
          gameLevel: 2,
          ownedUniqueSoulCount: 3,
          ownedCursedSoulCount: 1,
          barDrinkUsed: false,
          famInRoom: true,
          advisories: [
            '★关键主线：梵已退回员工里屋(后屋门已解锁)！首次进屋过夜可永久解锁「色欲之魂」(真结局必经前置)',
            '⚠️即死预警：已看过里屋+厕所2幅画，点开酒吧第3幅挂画会立刻触发BAD END「潘多拉魔盒」',
          ],
          activeSoulChoice: {
            soulKey: 'unique_dareka01',
            name: '无名之魂Ⅰ',
            category: 'unique',
            coinCost: 50,
            effect: '永久强化「查验/双杯双饮/冷静」解锁 Lv.2',
            canAcquire: true,
            spot: '酒吧挂画',
          },
          radarEnabled: false,
          radarTargets: null,
        },
        solverSeat: 'player',
        solverBaselineWinProb: 0.9,
        solverTopK: [
          {
            rank: 1,
            actionId: 'soul:accept',
            labelZh: '喝下「无名之魂Ⅰ」(花50币)',
            winProb: 0.9,
            immediateBustProb: 0,
            expectedSelfDrunkDelta: 0,
            riskTag: 'safe',
            reasonZh: 'S级核心永久成长：买后余70币充足',
          },
        ],
      }),
    );
    await wait(50);

    const zeroSpoiler = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(zeroSpoiler.status).toBe('ok');
    expect(zeroSpoiler.inMatch).toBe(false);
    expect(zeroSpoiler.phase).toBe('bar_exploration');
    expect(zeroSpoiler.playerCoins).toBe(120);
    expect(zeroSpoiler.exploration.radarEnabled).toBe(false);
    expect(zeroSpoiler.exploration.radarTargets).toBeUndefined();
    expect(zeroSpoiler.exploration.famInRoom).toBe(true);
    expect(zeroSpoiler.exploration.barDrinkUsed).toBe(false);
    expect(zeroSpoiler.exploration.ownedCursedSoulCount).toBe(1);
    expect(zeroSpoiler.exploration.advisories).toHaveLength(2);
    expect(zeroSpoiler.exploration.advisories[0]).toContain('色欲之魂');
    expect(zeroSpoiler.exploration.activeSoulChoice).toMatchObject({
      name: '无名之魂Ⅰ',
      coinCost: 50,
      spot: '酒吧挂画',
    });
    expect(zeroSpoiler.solverTopK[0].actionId).toBe('soul:accept');

    // 2. Hot-toggle enableSearchRadar = true -> sends config_update to probe and surfaces radarTargets (incl. Black Rabbit)
    cfg.enableSearchRadar = true;
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 2,
        ts: '2026-12-09T00:45:05+08:00',
        inMatch: false,
        phase: 'bar_exploration',
        sceneLabel: '酒吧探索(胜局 剩2/3次)',
        player: { drunk: 0, cap: 20, coins: 120, tricks: [] },
        exploration: {
          isWinSearch: true,
          remainingSearchCount: 2,
          maxSearchCount: 3,
          gameLevel: 2,
          ownedKeyItems: ['KEY_SILVER'],
          barDrinkUsed: false,
          advisories: ['免费增益未领：回桌前可在吧台选「陪我喝一杯」(0币不耗次数，下局开局双方+1°，首回合即可解锁查验Lv.1)'],
          activeSoulChoice: null,
          radarEnabled: true,
          radarTargets: [
            {
              spotId: 12,
              spot: '厕所镜子',
              soulKey: 'special_gold01',
              soulName: '黄金之魂',
              category: 'special',
              targetKind: 'soul',
              coinCost: 0,
              effect: '永久手牌上限+1，并引出「黄金之钥」',
              priority: 96,
              isKeySoul: true,
              reason: '0币必拿(永久+1手牌上限+钥匙)',
            },
            {
              spotId: 20,
              spot: '吧台桌(黑兔点)',
              soulKey: 'rabbit_memo',
              soulName: '黑兔(+50币+笔记)',
              category: 'rabbit',
              targetKind: 'rabbit',
              hasMemo: true,
              coinCost: 0,
              effect: '零成本白捡+50硬币与线索笔记(不消耗灵魂探索次数)',
              priority: 94,
              reason: '0耗白捡+50币+笔记(不占探索次数)',
            },
          ],
        },
      }),
    );
    await waitFor(() => inbox.some((m) => m.type === 'config_update'));
    const cfgUpdate = inbox.find((m) => m.type === 'config_update')!;
    expect(cfgUpdate.enableSearchRadar).toBe(true);

    const radarState = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(radarState.exploration.radarEnabled).toBe(true);
    expect(radarState.exploration.radarTargets).toHaveLength(2);
    expect(radarState.exploration.radarTargets[0]).toMatchObject({
      spot: '厕所镜子',
      soulName: '黄金之魂',
      coinCost: 0,
      isKeySoul: true,
    });
    expect(radarState.exploration.radarTargets[1]).toMatchObject({
      spot: '吧台桌(黑兔点)',
      soulName: '黑兔(+50币+笔记)',
      targetKind: 'rabbit',
      hasMemo: true,
      coinCost: 0,
    });
    expect(radarState.exploration.advisories[0]).toContain('陪我喝一杯');
  });

  it('enforces dual-lock hardware guardrail on dgr_autopilot and hot-syncs targetEnding + endingPlan into dgr_state', async () => {
    const { cfg, world, tools } = await startWorld({
      bridgeMode: 'advisor_watch',
      allowAutopilotInput: false,
      targetEnding: 'none',
    });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));
    const welcome = inbox.find((m) => m.type === 'welcome')!;
    expect(welcome.targetEnding).toBe('none');
    expect(welcome.allowAutopilotInput).toBe(false);
    expect(welcome.petTimeoutPolicy).toBe('wait_forever');
    expect(welcome.pauseBeforeEndingChoice).toBe(false);

    // 1. Hardware lock off: attempting ONLY mode switch to pet_play must fail cleanly
    const deniedMode = asOutcome(await tools.get('dgr_autopilot')!.handler({ mode: 'pet_play' }, {} as never));
    expect(deniedMode.failed).toBe(true);
    expect(deniedMode.text).toContain('allowAutopilotInput');

    // 2. Hardware lock off: setting targetEnding succeeds for advisor route planning & sends config_update immediately
    const setTarget = asOutcome(
      await tools.get('dgr_autopilot')!.handler({ targetEnding: 'END_080', mode: 'solver_autopilot' }, {} as never),
    );
    expect(setTarget.failed).toBeFalsy();
    const targetJson = JSON.parse(setTarget.text);
    expect(targetJson).toMatchObject({
      status: 'ok',
      effectiveMode: 'advisor_watch',
      targetEnding: 'END_080',
      targetEndingNameZh: '女神重临',
      hardwareInputAuthorized: false,
      petTimeoutPolicy: 'wait_forever',
      pauseBeforeEndingChoice: false,
    });
    await waitFor(() => inbox.some((m) => m.type === 'config_update' && m.targetEnding === 'END_080'));

    // 3. Probe sends state with endingPlan -> dgr_state surfaces compact endingPlan cleanly
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-09T01:40:00+08:00',
        inMatch: true,
        phase: 'trick_and_drink',
        round: 3,
        turn: 2,
        currentActor: 'player',
        player: { drunk: 16, cap: 20, coins: 150, tricks: [] },
        femme: { drunk: 14, cap: 18, coins: -1, tricks: [] },
        activeRule: { ruleId: 'none', name: '常规规则', proofMultiplier: 1, coinMultiplier: 1 },
        remainingPool: [{ bottleId: 'asmoretto', label: '阿斯莫德杏仁酒', baseProof: 1, effectiveProof: 1, isSpecial: true }],
        cups: [{ slot: 0, label: '左杯', consumed: false, knownEffectiveProof: 1, expectedProof: 1, playerBustProb: 0, femmeBustProb: 0 }],
        endingPlan: {
          requestedTarget: 'END_080',
          resolvedEndingKey: 'END_080',
          resolvedEndingNameZh: '女神重临',
          objective: 'win_with_pukey_kiss',
          stageSummaryZh: '前置3/4：刷「阿斯莫德杏仁酒 + 呕吐之吻」吐出女神碎片',
          nextActionZh: '手牌已有「呕吐之吻」，对局中发动转嫁并赢下本局以吐出女神碎片',
          prioritySoulKey: 'common_lust05',
          guardrails: ['红线：严禁集齐第3个受诅咒之魂'],
        },
      }),
    );
    await wait(50);

    const stateWithPlan = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(stateWithPlan.targetEnding).toBe('END_080');
    expect(stateWithPlan.endingPlan).toMatchObject({
      target: 'END_080',
      nameZh: '女神重临',
      objective: 'win_with_pukey_kiss',
      prioritySoulKey: 'common_lust05',
    });

    // 4. Once user manually authorizes hardware input lock, pet_play switch succeeds and updates prompt vars
    cfg.allowAutopilotInput = true;
    const enablePet = asOutcome(
      await tools.get('dgr_autopilot')!.handler({ mode: 'pet_play', targetEnding: 'auto_next_unowned', paused: false }, {} as never),
    );
    expect(enablePet.failed).toBeFalsy();
    const petJson = JSON.parse(enablePet.text);
    expect(petJson).toMatchObject({
      status: 'ok',
      effectiveMode: 'pet_play',
      targetEnding: 'auto_next_unowned',
      hardwareInputAuthorized: true,
      paused: false,
    });
    expect(world.envPromptVars()['dgr.mode']).toContain('桌宠亲手玩');
    await waitFor(() => inbox.some((m) => m.type === 'config_update' && m.bridgeMode === 'pet_play' && m.targetEnding === 'auto_next_unowned'));
  });

  it('distinguishes revealed vs deduced cups, surfaces turnUsedTricks, and folds identical handSummary cards', async () => {
    const { cfg, tools } = await startWorld({ bridgeMode: 'advisor_watch' });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-09T09:50:00+08:00',
        inMatch: true,
        phase: 'trick_and_drink',
        round: 7,
        turn: 3,
        currentActor: 'player',
        player: {
          drunk: 7,
          cap: 27,
          coins: 999,
          tricks: [
            { instanceId: 'sk_0_1', ruleId: 'check', name: '查验 Lv.1', level: 1, minDrunkReq: 1, coinCost: 0, usable: true, rawDesc: '验1杯酒种' },
            { instanceId: 'sk_1_1', ruleId: 'check', name: '查验 Lv.1', level: 1, minDrunkReq: 1, coinCost: 0, usable: true, rawDesc: '验1杯酒种' },
            { instanceId: 'sk_2_3', ruleId: 'cool_off', name: '冷静 Lv.1', level: 1, minDrunkReq: 2, coinCost: 0, usable: true, rawDesc: '自身醉酒度-8,上限永久-3' },
          ],
        },
        femme: { drunk: 15, cap: 66, coins: -1, tricks: [] },
        activeRule: { ruleId: 'last_call', name: '终杯宣告', proofMultiplier: 1, coinMultiplier: 1, rawDesc: '须把梵灌超醉(≥梵上限+10)才能击败她,否则梵满上限回弹至上限-6' },
        remainingPool: [
          { bottleId: 'hellmouth', baseProof: 1, effectiveProof: 1 },
          { bottleId: 'hellquila', baseProof: 5, effectiveProof: 5 },
          { bottleId: 'hellquila', baseProof: 5, effectiveProof: 5 },
        ],
        turnUsedTricks: ['查验 Lv.1×1(翻出左杯=1°)'],
        cups: [
          { slot: 0, label: '左杯', consumed: false, knownEffectiveProof: 1, knowledgeSource: 'revealed', expectedProof: 1, playerBustProb: 0, femmeBustProb: 0 },
          { slot: 1, label: '中杯', consumed: false, knownEffectiveProof: 5, knowledgeSource: 'deduced', expectedProof: 5, playerBustProb: 0, femmeBustProb: 0 },
          { slot: 2, label: '右杯', consumed: false, knownEffectiveProof: 5, knowledgeSource: 'deduced', expectedProof: 5, playerBustProb: 0, femmeBustProb: 0 },
        ],
      }),
    );
    await wait(50);

    const compact = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(compact.turnUsedTricks).toEqual(['查验 Lv.1×1(翻出左杯=1°)']);
    expect(compact.cupSummary).toEqual([
      { pos: '左杯', state: '1°(已验明)', knowledgeSource: 'revealed', pBust: 0, fBust: 0 },
      { pos: '中杯', state: '5°(推明,未翻)', knowledgeSource: 'deduced', pBust: 0, fBust: 0 },
      { pos: '右杯', state: '5°(推明,未翻)', knowledgeSource: 'deduced', pBust: 0, fBust: 0 },
    ]);
    expect(compact.handSummary).toHaveLength(2);
    expect(compact.handSummary[0]).toMatchObject({ name: '查验 Lv.1', count: 2, usable: true });
    expect(compact.handSummary[1]).toMatchObject({ name: '冷静 Lv.1', usable: true });
    expect(compact.handSummary[1].count).toBeUndefined();
  });

  it('maps player reroll aliases to the concrete offer and rejects expired or accept-only requests', async () => {
    const { cfg, tools, events } = await startWorld({ bridgeMode: 'pet_play', allowAutopilotInput: true });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some(m => m.type === 'welcome'));
    const act = async (turnToken: string, actionId: string) =>
      asOutcome(await tools.get('dgr_act')!.handler({ turnToken, actionId }, {} as never));
    const offer = async (turnToken: string, actionId: string) => {
      const count = events.filter(e => e.event.type === 'dgr.turn_prompt').length;
      ws.send(JSON.stringify({
        type: 'decision_request', actor: 'player', phase: 'femme_rule_reveal', turnToken,
        deadlineMs: 5000, boardSummaryZh: '脑雾', solverTopK: [], fallbackActionId: 'rule:accept',
        legalActions: [{ actionId: 'rule:accept', labelZh: '接受' }, ...(actionId ? [{ actionId, labelZh: '更改' }] : [])],
      }));
      await waitFor(() => events.filter(e => e.event.type === 'dgr.turn_prompt').length > count);
    };
    await offer('old', 'rule:change');
    expect(JSON.parse((await act('old', 'rule:reroll')).text)).toMatchObject({ status: 'sent', actionId: 'rule:change' });
    await offer('new', 'rule:reroll');
    expect((await act('old', 'rule:change')).failed).toBe(true);
    expect(JSON.parse((await act('new', 'rule:change')).text)).toMatchObject({ status: 'sent', actionId: 'rule:reroll' });
    await offer('blocked', '');
    for (const id of ['rule:change', 'rule:reroll', 'rack:reroll']) expect((await act('blocked', id)).failed).toBe(true);
    expect((await act('blocked', 'rule:accept')).failed).toBeFalsy();
    await waitFor(() => inbox.some(m => m.turnToken === 'blocked'));
    expect(inbox.filter(m => m.type === 'decision_response').map(m => m.actionId))
      .toEqual(['rule:change', 'rule:reroll', 'rule:accept']);
  });

  it('supports pet_play decision_request -> dgr_act with wait_forever and syncs M2 visual rescue config fields', async () => {
    const { cfg, tools, events } = await startWorld({
      bridgeMode: 'pet_play',
      allowAutopilotInput: true,
      petTimeoutPolicy: 'wait_forever',
      enableVisualRescue: true,
      maxRescueSteps: 6,
      emergencyStopHotkey: 'F9',
    });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));
    const welcome = inbox.find((m) => m.type === 'welcome')!;
    expect(welcome).toMatchObject({
      bridgeMode: 'pet_play',
      allowAutopilotInput: true,
      petTimeoutPolicy: 'wait_forever',
      enableVisualRescue: true,
      maxRescueSteps: 6,
      emergencyStopHotkey: 'F9',
    });

    ws.send(
      JSON.stringify({
        type: 'decision_request',
        turnToken: 'dgr_pet_1',
        deadlineMs: 0,
        waitForever: true,
        actor: 'player',
        boardSummaryZh: '轮到拍板(trick_and_drink)｜你5/15 vs 梵4/12',
        legalActions: [
          { actionId: 'drink:cup_0', labelZh: '喝左杯' },
          { actionId: 'drink:cup_1', labelZh: '喝中杯' },
        ],
        solverTopK: [
          { rank: 1, actionId: 'drink:cup_0', winProb: 0.72, immediateBustProb: 0, expectedSelfDrunkDelta: 1, riskTag: 'safe', reasonZh: '左杯安全' },
        ],
        fallbackActionId: 'drink:cup_0',
      }),
    );
    await waitFor(() => events.some((e) => e.event.type === 'dgr.turn_prompt'));
    const promptEv = events.find((e) => e.event.type === 'dgr.turn_prompt')!;
    expect(promptEv.event.text).toContain('不限时(纯等拍板，不代打)');

    const actRes = asOutcome(
      await tools.get('dgr_act')!.handler(
        { turnToken: 'dgr_pet_1', actionId: 'drink:cup_1', emotionTag: 'excited', line: '这杯我来' },
        {} as never,
      ),
    );
    expect(actRes.failed).toBeFalsy();
    await waitFor(() => inbox.some((m) => m.type === 'decision_response'));
    expect(inbox.find((m) => m.type === 'decision_response')).toMatchObject({
      turnToken: 'dgr_pet_1',
      actionId: 'drink:cup_1',
      emotionTag: 'excited',
    });
  });

  it('returns native JPEG BlobInput on dgr_screen_rescue capture, enforces 3s cooldown, hardware lock, and Guardrail #5 modal block', async () => {
    const fakeJpegB64 = Buffer.from([0xff, 0xd8, 0xff, 0xe0, 0x00, 0x10, 0xff, 0xd9]).toString('base64');
    const { cfg, tools } = await startWorld({
      bridgeMode: 'advisor_watch',
      allowAutopilotInput: false,
    });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    // Auto-reply to rescue_command messages from mock probe
    ws.on('message', (raw) => {
      const msg = JSON.parse(raw.toString()) as Record<string, unknown>;
      if (msg.type === 'rescue_command') {
        ws.send(
          JSON.stringify({
            type: 'rescue_result',
            requestId: msg.requestId,
            ok: true,
            action: msg.action,
            status: 'idle',
            detailZh: `mock:${msg.action}`,
            stepsUsed: msg.action === 'capture' ? 0 : 1,
            maxSteps: 5,
            width: 1280,
            height: 720,
            captureMethod: 'print_window',
            screenshotBase64: msg.action === 'give_up_to_human' ? null : fakeJpegB64,
          }),
        );
      }
    });

    // 1. Read-only capture works EVEN when allowAutopilotInput === false and returns Cortico-native BlobInput
    const cap1 = asOutcome(await tools.get('dgr_screen_rescue')!.handler({ action: 'capture' }, {} as never));
    expect(cap1.failed).toBeFalsy();
    expect(cap1.blobs).toHaveLength(1);
    const blob = cap1.blobs![0] as { bytes: Uint8Array; mime: string; name?: string; fallbackText: string };
    expect(blob.mime).toBe('image/jpeg');
    expect(blob.name).toBe('dgr_rescue.jpg');
    expect(blob.bytes[0]).toBe(0xff);
    expect(blob.bytes[1]).toBe(0xd8);
    expect(cap1.text).not.toContain(fakeJpegB64);

    // 2. Immediate second manual capture outside active L2 rescue is throttled by 3s cooldown
    const cap2 = asOutcome(await tools.get('dgr_screen_rescue')!.handler({ action: 'capture' }, {} as never));
    expect(cap2.failed).toBe(true);
    expect(cap2.text).toContain('冷却中');

    // 3. Action primitive blocked when allowAutopilotInput === false
    const lockedKey = asOutcome(
      await tools.get('dgr_screen_rescue')!.handler({ action: 'press_key', key: 'enter' }, {} as never),
    );
    expect(lockedKey.failed).toBe(true);
    expect(lockedKey.text).toContain('allowAutopilotInput');

    // 4. Enable hardware lock + push SettingConfirmDialog danger modal -> blocks Enter/click, allows Tab cancel & give_up_to_human
    cfg.allowAutopilotInput = true;
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-09T11:30:00+08:00',
        inMatch: false,
        phase: 'unknown',
        sceneLabel: '设置弹窗',
        autopilotStatus: 'visual_rescue',
        autopilotDetailZh: 'L2 视觉救场',
        activeRescueToken: 'rsc_modal_1',
        uiFocus: {
          activeWidgetClass: 'BCS_SettingConfirmDialog',
          isSettingConfirmModalOpen: true,
          isDangerSaveResetModal: true,
        },
      }),
    );
    await wait(50);

    const stateDto = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(stateDto.autopilotStatus).toBe('visual_rescue');
    expect(stateDto.activeRescueToken).toBe('rsc_modal_1');
    expect(stateDto.uiFocus.isDangerSaveResetModal).toBe(true);

    const blockedEnter = asOutcome(
      await tools.get('dgr_screen_rescue')!.handler({ action: 'press_key', key: 'enter', rescueToken: 'rsc_modal_1' }, {} as never),
    );
    expect(blockedEnter.failed).toBe(true);
    expect(blockedEnter.text).toContain('SettingConfirmDialog');

    const allowedTab = asOutcome(
      await tools.get('dgr_screen_rescue')!.handler({ action: 'press_key', key: 'tab', rescueToken: 'rsc_modal_1' }, {} as never),
    );
    expect(allowedTab.failed).toBeFalsy();
    expect(allowedTab.blobs).toHaveLength(1);

    const giveUp = asOutcome(
      await tools.get('dgr_screen_rescue')!.handler({ action: 'give_up_to_human', reasonZh: '交由玩家确认' }, {} as never),
    );
    expect(giveUp.failed).toBeFalsy();
  });

  it('pushes dgr.visual_rescue with BlobInput on vision models and auto-degrades to L3 on text-only models', async () => {
    const fakeJpegB64 = Buffer.from([0xff, 0xd8, 0xff, 0xd9]).toString('base64');

    // Case 1: Vision-capable host (pet_play) -> dgr.visual_rescue includes BlobInput[]
    const visionWorld = await startWorld({ bridgeMode: 'pet_play', allowAutopilotInput: true }, true);
    const mod1 = await connectMockMod(visionWorld.cfg.bridgeFile);
    await waitFor(() => mod1.inbox.some((m) => m.type === 'welcome'));
    mod1.ws.send(
      JSON.stringify({
        type: 'rescue_request',
        rescueToken: 'rsc_vis_1',
        reasonCode: 'l1_stall_timeout',
        diagnosticZh: '焦点未推进',
        stepsUsed: 0,
        maxSteps: 5,
        phase: 'trick_and_drink',
        width: 1280,
        height: 720,
        screenshotBase64: fakeJpegB64,
      }),
    );
    await waitFor(() => visionWorld.events.some((e) => e.event.type === 'dgr.visual_rescue'));
    const visEv = visionWorld.events.find((e) => e.event.type === 'dgr.visual_rescue')!;
    expect(visEv.trigger).toBe('flush');
    expect((visEv.event as unknown as { blobs?: unknown[] }).blobs).toHaveLength(1);

    // Case 2: Text-only host (pet_play, accepts('image/jpeg') === false) -> sends rescue_degrade and emits text-only fallback event
    const textOnlyWorld = await startWorld({ bridgeMode: 'pet_play', allowAutopilotInput: true }, false);
    const mod2 = await connectMockMod(textOnlyWorld.cfg.bridgeFile);
    await waitFor(() => mod2.inbox.some((m) => m.type === 'welcome'));
    mod2.ws.send(
      JSON.stringify({
        type: 'rescue_request',
        rescueToken: 'rsc_txt_1',
        reasonCode: 'l1_stall_timeout',
        diagnosticZh: '焦点未推进',
        stepsUsed: 0,
        maxSteps: 5,
        phase: 'trick_and_drink',
        width: 1280,
        height: 720,
        screenshotBase64: fakeJpegB64,
      }),
    );
    await waitFor(() => mod2.inbox.some((m) => m.type === 'rescue_degrade'));
    await waitFor(() => textOnlyWorld.events.some((e) => e.event.type === 'dgr.visual_rescue'));
    const txtEv = textOnlyWorld.events.find((e) => e.event.type === 'dgr.visual_rescue')!;
    expect(txtEv.event.text).toContain('L3');
    expect((txtEv.event as unknown as { blobs?: unknown[] }).blobs).toBeUndefined();
  });

  it('supports Scheme A in-process native capabilities, hot timeDilation/enableFastSkip sync, and external probe suppression', async () => {
    const { cfg, tools, events } = await startWorld({
      bridgeBackend: 'inprocess_dll',
      autoLaunchProbe: true, // must NOT launch external probe when bridgeBackend === 'inprocess_dll'
      bridgeMode: 'pet_play',
      allowAutopilotInput: true,
      timeDilation: 3.5,
      enableFastSkip: true,
    });

    const disc = JSON.parse(await readFile(cfg.bridgeFile, 'utf8')) as { port: number; token: string };
    const ws = new WebSocket(`ws://127.0.0.1:${disc.port}/bridge`);
    activeSockets.push(ws);
    const inbox: Array<Record<string, unknown>> = [];
    ws.on('message', (raw) => {
      inbox.push(JSON.parse(raw.toString()) as Record<string, unknown>);
    });
    await new Promise<void>((res, rej) => {
      ws.once('open', () => res());
      ws.once('error', rej);
    });

    ws.send(
      JSON.stringify({
        type: 'hello',
        v: 1,
        token: disc.token,
        modVersion: '0.6.0-ue5-inprocess-stage3',
        gameVersion: '1.0.0-UE5.8',
        capabilities: {
          probe: true,
          femmeTakeover: false,
          emotionTrigger: false,
          inGameSubtitle: false,
          discreteActuator: true,
          visualRescue: true,
          inProcessNative: true,
          backgroundExecution: true,
          directSearchInteract: true,
          timeDilation: true,
          coinFlipSnipe: true,
        },
        mySide: 'player',
        companionSide: 'femme',
      }),
    );

    await waitFor(() => inbox.some((m) => m.type === 'welcome'));
    const welcome = inbox.find((m) => m.type === 'welcome')!;
    expect(welcome.timeDilation).toBe(3.5);
    expect(welcome.enableFastSkip).toBe(true);

    await waitFor(() => events.some((e) => e.event.type === 'dgr.bridge_status'));
    const statusEv = events.find((e) => e.event.type === 'dgr.bridge_status')!;
    expect(statusEv.event.text).toContain('通道:进程内直调');

    // Push a state frame and verify dgr_state surfaces inProcessNative: true
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-10T16:00:00+08:00',
        inMatch: false,
        phase: 'bar_exploration',
        sceneLabel: '酒吧探索',
        autopilotStatus: 'running',
        autopilotDetailZh: '进程内原生监听',
      }),
    );
    await wait(50);

    const st = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(st.inProcessNative).toBe(true);
    expect(st.autopilotStatus).toBe('running');

    // Hot config update: timeDilation clamps upper bound (99 -> 10) and toggles enableFastSkip=false
    cfg.timeDilation = 99;
    cfg.enableFastSkip = false;
    await tools.get('dgr_state')!.handler({}, {} as never);
    await waitFor(() => inbox.some((m) => m.type === 'config_update' && m.timeDilation === 10));
    const upd1 = inbox.filter((m) => m.type === 'config_update').at(-1)!;
    expect(upd1.timeDilation).toBe(10);
    expect(upd1.enableFastSkip).toBe(false);

    // Hot config update: timeDilation clamps lower bound (0.1 -> 1)
    cfg.timeDilation = 0.1;
    await tools.get('dgr_state')!.handler({}, {} as never);
    await waitFor(() => inbox.some((m) => m.type === 'config_update' && m.timeDilation === 1));
    const upd2 = inbox.filter((m) => m.type === 'config_update').at(-1)!;
    expect(upd2.timeDilation).toBe(1);

    // Verify bilingual config schema exposes bridgeBackend (x-hot:false), timeDilation & enableFastSkip (x-hot:true)
    const zhProps = dgrConfigGroup('zh').schema.properties;
    const enProps = dgrConfigGroup('en').schema.properties;
    expect(zhProps['worlds.dgr.bridgeBackend']?.['x-hot']).toBe(false);
    expect(zhProps['worlds.dgr.timeDilation']?.['x-hot']).toBe(true);
    expect(zhProps['worlds.dgr.enableFastSkip']?.['x-hot']).toBe(true);
    expect(enProps['worlds.dgr.timeDilation']?.title).toBeTruthy();
    expect(enProps['worlds.dgr.enableFastSkip']?.title).toBeTruthy();
  });

  it('silences ALL desktop pet events during solver_autopilot (zero tokens / zero blocking) while keeping local history & state', async () => {
    const { cfg, tools, events } = await startWorld({
      bridgeBackend: 'inprocess_dll',
      bridgeMode: 'solver_autopilot',
      allowAutopilotInput: true,
      updateDebounceMs: 0,
    });
    const { ws, inbox } = await connectMockMod(cfg.bridgeFile);
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    // Send every type of inbound frame during solver_autopilot
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-10T17:30:00+08:00',
        inMatch: true,
        phase: 'trick_and_drink',
        round: 1,
        turn: 1,
        player: { drunk: 2, cap: 15, coins: 100, tricks: [] },
        femme: { drunk: 4, cap: 12, coins: -1, tricks: [] },
      }),
    );
    ws.send(
      JSON.stringify({
        type: 'event',
        kind: 'cup_drunk',
        round: 1,
        turn: 1,
        summaryZh: '喝下地狱味美思(+1°)',
        highPriority: true,
      }),
    );
    ws.send(
      JSON.stringify({
        type: 'event',
        kind: 'round_ended',
        round: 1,
        winner: 'player',
        loser: 'femme',
        summaryZh: '第1轮玩家获胜',
      }),
    );
    ws.send(
      JSON.stringify({
        type: 'rescue_request',
        rescueToken: 'rsc_silent_1',
        reasonCode: 'native_action_stalled',
        diagnosticZh: '测试静默降级',
        stepsUsed: 0,
        maxSteps: 5,
      }),
    );
    ws.send(
      JSON.stringify({
        type: 'player_voice',
        transcript: '速刷测试语音',
      }),
    );

    // Rescue must immediately degrade locally without waking the pet
    await waitFor(() => inbox.some((m) => m.type === 'rescue_degrade'));
    await wait(80);

    // Zero events pushed to host (zero LLM tokens, zero pet loop wakeup!)
    expect(events).toHaveLength(0);

    // Local match history and dgr_state still stay 100% accurate
    const hist = JSON.parse(asOutcome(await tools.get('dgr_history')!.handler({}, {} as never)).text);
    expect(hist.total).toBe(1);
    expect(hist.items[0].summaryZh).toBe('第1轮玩家获胜');
    const st = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(st.status).toBe('ok');
    expect(st.round).toBe(1);
    expect(st.companionSide).toBe('player');

    // Hot-switching between player-seat modes keeps companionSide accurate instead of stale hello value
    cfg.bridgeMode = 'pet_play';
    const stPet = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(stPet.companionSide).toBe('player');

    cfg.bridgeMode = 'advisor_watch';
    const stAdv = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text);
    expect(stAdv.companionSide).toBe('player_advisor');
  });
});

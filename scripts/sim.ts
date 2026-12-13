/**
 * 无游戏也能联调的合成牌局模拟器（pnpm run sim）。
 * 启动真实 DgrWorld + 真实 127.0.0.1:0 WS 桥接 + 真实发现文件，
 * 用模拟 Mod 客户端演练官方截图同款名场面（第4轮第6手 41/45 vs 32/33 + 三倍 + 开麦 + 幻觉拦截 + 合法拍板 + 战绩复盘）。
 */
import { mkdtemp, readFile, rm } from 'node:fs/promises';
import assert from 'node:assert/strict';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { WebSocket } from 'ws';
import type { ToolOutcome, WorldHost } from 'cortico/core/types.ts';
import { DGR_DEFAULTS } from '../src/config.ts';
import type { DecisionResponseMessage, WelcomeMessage } from '../src/protocol.ts';
import { DgrWorld } from '../src/world.ts';

function asOutcome(raw: string | ToolOutcome): ToolOutcome {
  return typeof raw === 'string' ? { text: raw } : raw;
}

function sleep(ms: number): Promise<void> {
  return new Promise((r) => setTimeout(r, ms));
}

const tempRoot = await mkdtemp(join(tmpdir(), 'dgr-sim-'));
const bridgeFile = join(tempRoot, 'dgr-bridge.json');
const cfg = {
  ...DGR_DEFAULTS,
  enabled: true,
  bridgeMode: 'soul_takeover' as const,
  personaMode: 'companion' as const,
  updateDebounceMs: 200,
  sayCooldownSec: 0,
  bridgeFile,
};

const world = new DgrWorld({ cfg, timezone: 'Asia/Shanghai', dataDir: tempRoot });
const tools = new Map(world.tools().map((t) => [t.name, t]));

const host = {
  log: {
    info: (line: string) => console.log(`[host] ${line}`),
    warn: (line: string) => console.log(`[host!] ${line}`),
    error: (line: string) => console.log(`[host!!] ${line}`),
    debug: () => {},
  },
  pushEvent: async (ev: { type: string; text: string }, opts?: { trigger?: string }) => {
    console.log(`\n  [EVENT:${ev.type} | trigger=${opts?.trigger ?? 'default'}]\n    ${ev.text}`);
    return { ...ev, cursor: 0 };
  },
} as unknown as WorldHost;

let ws: WebSocket | null = null;
try {
  await world.start(host);
  console.log(`\n[sim] DgrWorld 已启动，envPromptVars = ${JSON.stringify(world.envPromptVars())}`);

  const discovery = JSON.parse(await readFile(bridgeFile, 'utf8')) as { port: number; token: string };
  ws = new WebSocket(`ws://127.0.0.1:${discovery.port}/bridge`);
  await new Promise<void>((resolve, reject) => {
    ws!.once('open', () => resolve());
    ws!.once('error', reject);
  });

  const receivedFromWorld: Array<Record<string, unknown>> = [];
  ws.on('message', (raw) => {
    const msg = JSON.parse(raw.toString()) as Record<string, unknown>;
    receivedFromWorld.push(msg);
    if (msg.type === 'ping') {
      ws!.send(JSON.stringify({ type: 'pong', t: msg.t }));
      return;
    }
    if (msg.type === 'welcome') {
      const w = msg as unknown as WelcomeMessage;
      console.log(`[mod] 收到 welcome: mode=${w.bridgeMode}, persona=${w.personaMode}, lang=${w.lang}`);
    } else if (msg.type === 'decision_response') {
      const r = msg as unknown as DecisionResponseMessage;
      console.log(`[mod] 收到 decision_response: action=${r.actionId}, emotion=${r.emotionTag}, line="${r.line}"`);
      ws!.send(
        JSON.stringify({
          type: 'decision_ack',
          actor: 'femme', status: 'confirmed', ok: true,
          turnToken: r.turnToken,
          executedActionId: r.actionId,
          fallbackUsed: false,
          fallbackReason: null,
        }),
      );
      if (r.requestId) ws!.send(JSON.stringify({ type: 'say_ack', requestId: r.requestId, status: 'displayed' }));
    }
  });

  // 1. Handshake
  ws.send(
    JSON.stringify({
      type: 'hello',
      v: 1,
      token: discovery.token,
      modVersion: '0.1.0-sim',
      gameVersion: '1.0.0-sim',
      capabilities: { probe: true, femmeTakeover: true, emotionTrigger: false, inGameSubtitle: true },
      mySide: 'player',
      companionSide: 'femme',
    }),
  );
  await sleep(120);

  // 2. Push Round 4 Turn 6 state + rule change + player voice
  ws.send(
    JSON.stringify({
      type: 'state',
      seq: 1,
      ts: new Date().toISOString(),
      inMatch: true,
      phase: 'trick_and_drink',
      round: 4,
      turn: 6,
      cupOrderEpoch: 1,
      currentActor: 'femme',
      view: 'femme', femmeReady: true,
      player: { drunk: 32, cap: 33 },
      femme: { drunk: 41, cap: 45 },
      activeRule: { ruleId: 'triple', name: '三倍', proofMultiplier: 3, coinMultiplier: 3 },
      publicProofs: [3, 3, 15],
      femmeCups: [0, 1, 2].map(slot => ({ slot, consumed: false, multiplier: 1 })),
    }),
  );
  ws.send(
    JSON.stringify({
      type: 'event',
      kind: 'rule_changed',
      view: 'femme',
      round: 4,
      turn: 6,
      highPriority: true,
      summaryZh: '当前梵诡切换为「三倍」，酒度数与硬币全部乘3',
    }),
  );
  ws.send(
    JSON.stringify({
      type: 'player_voice',
      transcript: '三倍你还敢留一瓶五度？这杯我赌你喝到大的！',
    }),
  );
  await sleep(120);

  // 3. Read dgr_state
  const stateOut = asOutcome(await tools.get('dgr_state')!.handler({ details: false }, {} as never));
  console.log(`\n[tool] dgr_state -> ${stateOut.text}`);
  assert.equal(JSON.parse(stateOut.text).joined, false);
  assert.ok(!asOutcome(await tools.get('dgr_autopilot')!.handler({ femmeEnabled: true }, {} as never)).failed);

  // 4. Decision request -> hallucinated act (rejected) -> valid act (accepted)
  const turnToken = 'r4_t6_e1_sim';
  ws.send(
    JSON.stringify({
      type: 'decision_request',
      turnToken,
      deadlineMs: 6000,
      actor: 'femme',
      boardSummaryZh: '第4轮第6手｜梵醺儿醉酒:41/45｜玩家醉酒:32/33｜当前梵诡:三倍｜剩余3杯(有效度数池:[15,3,3])',
      legalActions: [
        { actionId: 'drink:cup_0', labelZh: '喝0号杯' },
        { actionId: 'drink:cup_1', labelZh: '喝1号杯' },
        { actionId: 'drink:cup_2', labelZh: '喝2号杯' },
      ],
      solverTopK: [],
      fallbackActionId: 'native',
    }),
  );
  await sleep(120);

  const badAct = asOutcome(
    await tools.get('dgr_act')!.handler(
      { turnToken, actionId: 'shoot_with_shotgun', emotionTag: 'smug', line: '幻觉出招测试' },
      {} as never,
    ),
  );
  console.log(`[tool] dgr_act (幻觉拦截验证) -> failed=${Boolean(badAct.failed)} | ${badAct.text}`);

  const okAct = asOutcome(
    await tools.get('dgr_act')!.handler(
      { turnToken, actionId: 'drink:cup_1', emotionTag: 'teasing', line: '我就挑中间这杯，躲过去下一杯你可跑不掉。' },
      {} as never,
    ),
  );
  console.log(`[tool] dgr_act (合法拍板验证) -> failed=${Boolean(okAct.failed)} | ${okAct.text}`);
  await sleep(120);
  assert.ok(badAct.failed && !okAct.failed);
  assert.equal(receivedFromWorld.find(m => m.type === 'decision_response')?.speakerName, '桌宠');
  assert.equal(JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({}, {} as never)).text).lastAck.status, 'confirmed');

  // 5. Round end & history recap
  ws.send(
    JSON.stringify({
      type: 'event',
      view: 'femme',
      kind: 'round_ended',
      round: 4,
      winner: 'femme',
      loser: 'player',
      summaryZh: '梵醺儿喝下3度安全过关(44/45)，玩家被迫喝下3度爆表(35/33)',
    }),
  );
  await sleep(120);

  const histOut = asOutcome(await tools.get('dgr_history')!.handler({ limit: 5, offset: 0 }, {} as never));
  console.log(`[tool] dgr_history -> ${histOut.text}`);
  console.log('\n[sim] 无游戏全链路演练完成！');
} finally {
  ws?.close();
  await world.stop();
  await rm(tempRoot, { recursive: true, force: true });
}

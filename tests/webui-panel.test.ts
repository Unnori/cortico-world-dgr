import { existsSync, mkdirSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { afterEach, describe, expect, it } from 'vitest';
import WebSocket from 'ws';
import type { WorldStreamSocket } from 'cortico/core/types.ts';
import { DGR_DEFAULTS, type DgrConfigSection } from '../src/config.ts';
import {
  BUNDLED_INPROCESS_BRIDGE_VERSION,
  DGR_UE5_PROJECT_DIR,
  DGR_UE5_SHIPPING_EXE,
  INPROCESS_BACKUP_VERSION_DLL_NAME,
  INPROCESS_BRIDGE_SUBDIR,
  INPROCESS_MANAGED_PAYLOAD_FILES,
  INPROCESS_VERSION_DLL_NAME,
} from '../src/installer.ts';
import type { DgrPanelSnapshot } from '../src/protocol.ts';
import { DgrWorld } from '../src/world.ts';

const PKG_ROOT = resolve(new URL('..', import.meta.url).pathname.replace(/^\/([A-Za-z]:)/, '$1'));

function createFakeSteamGameDir(root: string): { gameDir: string; binDir: string } {
  const gameDir = join(root, 'PUKEY_GODDESS_SHOT_TRICK');
  const binDir = join(gameDir, DGR_UE5_PROJECT_DIR, 'Binaries', 'Win64');
  const paksDir = join(gameDir, DGR_UE5_PROJECT_DIR, 'Content', 'Paks');
  mkdirSync(binDir, { recursive: true });
  mkdirSync(paksDir, { recursive: true });
  writeFileSync(join(binDir, DGR_UE5_SHIPPING_EXE), 'fake-ue5-shipping', 'utf8');
  writeFileSync(join(paksDir, 'pakchunk0-Windows.pak'), 'fake-pak', 'utf8');
  return { gameDir, binDir };
}

function createFakeBridgePackage(root: string): string {
  const pkgDir = join(root, 'fake-ext-pkg');
  const outDir = join(pkgDir, 'bridge', 'Dgr.NativeBridge', 'package');
  const bridgeSub = join(outDir, INPROCESS_BRIDGE_SUBDIR);
  mkdirSync(bridgeSub, { recursive: true });
  writeFileSync(join(outDir, INPROCESS_VERSION_DLL_NAME), 'FAKE_STAGE3_VERSION_DLL_BINARY', 'utf8');
  for (const name of INPROCESS_MANAGED_PAYLOAD_FILES) {
    writeFileSync(join(bridgeSub, name), `FAKE_PAYLOAD_${name}`, 'utf8');
  }
  return pkgDir;
}

async function waitFor(predicate: () => boolean, timeoutMs = 3000): Promise<void> {
  const start = Date.now();
  while (!predicate()) {
    if (Date.now() - start > timeoutMs) throw new Error('Timed out waiting for condition');
    await new Promise((r) => setTimeout(r, 20));
  }
}

describe('DGR WebUI Home panel, one-click injection RPC, stream & build artifacts', () => {
  const tempDirs: string[] = [];
  const activeWorlds: DgrWorld[] = [];
  const activeSockets: WebSocket[] = [];

  afterEach(async () => {
    for (const ws of activeSockets.splice(0)) {
      try {
        ws.close();
      } catch {
        // ignore
      }
    }
    for (const w of activeWorlds.splice(0)) {
      await w.stop();
    }
    for (const dir of tempDirs.splice(0)) {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it('exposes home panel, executes reversible one-click install/uninstall, hot-syncs key params, and streams live game state', async () => {
    const tmp = mkdtempSync(join(tmpdir(), 'dgr-webui-panel-'));
    tempDirs.push(tmp);
    const dataDir = join(tmp, 'data');
    mkdirSync(dataDir, { recursive: true });

    const { gameDir, binDir } = createFakeSteamGameDir(tmp);
    const fakePkgDir = createFakeBridgePackage(tmp);
    // Simulate a pre-existing third-party version.dll to verify backup & restore
    writeFileSync(join(binDir, INPROCESS_VERSION_DLL_NAME), 'ORIGINAL_THIRD_PARTY_DLL', 'utf8');

    const persistedPatches: Array<Partial<DgrConfigSection>> = [];
    const cfg: DgrConfigSection = {
      ...DGR_DEFAULTS,
      enabled: true,
      bridgeFile: join(tmp, 'dgr-bridge.json'),
      bridgeMode: 'advisor_watch',
      allowAutopilotInput: false,
    };

    const world = new DgrWorld({
      cfg,
      timezone: 'Asia/Shanghai',
      dataDir,
      extensionDir: fakePkgDir,
      persist: (patch) => persistedPatches.push(patch),
      steamDeps: {
        readRegSteamPath: async () => null,
        isProcessRunning: async () => false,
        platform: 'linux',
      },
    });
    activeWorlds.push(world);

    await world.start({
      log: { info: () => {}, warn: () => {}, error: () => {} },
      pushEvent: async () => {},
    } as never);

    const uiDecl = world.webUi('zh');
    expect(uiDecl.panels).toHaveLength(1);
    expect(uiDecl.panels?.[0]?.id).toBe('home');
    expect(uiDecl.panels?.[0]?.getMethods).toContain('state');
    expect(uiDecl.invoke).toBeTypeOf('function');
    expect(uiDecl.stream).toBeTypeOf('function');

    // Attach fake stream socket
    const streamFrames: Array<{ type: string; snapshot: DgrPanelSnapshot }> = [];
    let closeCb: (() => void) | null = null;
    const fakeStreamSocket: WorldStreamSocket = {
      open: true,
      send: (raw) => streamFrames.push(JSON.parse(raw)),
      close: () => {
        closeCb?.();
      },
      onMessage: () => {},
      onClose: (cb) => {
        closeCb = cb;
      },
    };
    uiDecl.stream!('home', fakeStreamSocket);
    await waitFor(() => streamFrames.length >= 1);
    expect(streamFrames[0]!.snapshot.install.status).toBe('no_game_dir');

    // 1. Set game directory -> detects foreign version.dll & persists config
    const setDirRes = (await uiDecl.invoke!('home', 'setGameDir', [gameDir])) as {
      ok: boolean;
      state: DgrPanelSnapshot;
    };
    expect(setDirRes.ok).toBe(true);
    expect(setDirRes.state.install.status).toBe('foreign_version_dll');
    expect(persistedPatches.some((p) => p.gameDir === gameDir)).toBe(true);

    // 2. One-click install -> backs up original version.dll and installs managed Stage 3 bundle
    const installRes = (await uiDecl.invoke!('home', 'install', [])) as {
      ok: boolean;
      message: string;
      state: DgrPanelSnapshot;
    };
    expect(installRes.ok).toBe(true);
    expect(installRes.state.install.status).toBe('installed');
    expect(installRes.state.install.installedVersion).toBe(BUNDLED_INPROCESS_BRIDGE_VERSION);
    expect(installRes.state.install.hasForeignBackup).toBe(true);
    expect(existsSync(join(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME))).toBe(true);
    expect(readFileSync(join(binDir, INPROCESS_VERSION_DLL_NAME), 'utf8')).toBe('FAKE_STAGE3_VERSION_DLL_BINARY');

    // 3. Connect mock in-process game bridge & verify live game state + quick param hot-sync
    const disc = JSON.parse(readFileSync(cfg.bridgeFile, 'utf8')) as { port: number; token: string };
    const ws = new WebSocket(`ws://127.0.0.1:${disc.port}/bridge`);
    activeSockets.push(ws);
    const modInbox: Array<Record<string, unknown>> = [];
    ws.on('message', (buf) => modInbox.push(JSON.parse(buf.toString('utf8'))));
    await new Promise<void>((res, rej) => {
      ws.once('open', () => res());
      ws.once('error', rej);
    });
    ws.send(
      JSON.stringify({
        type: 'hello',
        v: 1,
        token: disc.token,
        modVersion: `${BUNDLED_INPROCESS_BRIDGE_VERSION}-ue5-inprocess-stage3`,
        gameVersion: '1.0.1.3088-UE5.8',
        capabilities: {
          probe: true,
          inProcessNative: true,
          backgroundExecution: true,
          timeDilation: true,
          coinFlipSnipe: true,
        },
      }),
    );
    await waitFor(() => modInbox.some((m) => m.type === 'welcome'));

    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-10T17:00:00+08:00',
        inMatch: true,
        phase: 'trick_and_drink',
        round: 2,
        turn: 3,
        currentActor: 'player',
        player: { drunk: 6, cap: 15, coins: 90, tricks: [] },
        femme: { drunk: 9, cap: 12, coins: -1, tricks: [] },
        activeRule: { ruleId: 'triple', name: '三倍度数', proofMultiplier: 3, coinMultiplier: 2 },
        trickTaxCoinCost: 10,
        cups: [
          {
            slot: 0,
            label: '左杯',
            consumed: false,
            knownEffectiveProof: 3,
            knowledgeSource: 'revealed',
            expectedProof: 3,
            playerBustProb: 0,
            femmeBustProb: 1,
          },
        ],
        solverBaselineWinProb: 0.88,
        autopilotStatus: 'running',
      }),
    );
    await waitFor(() => streamFrames.some((f) => f.snapshot.state?.inMatch === true));

    const quickRes = (await uiDecl.invoke!('home', 'setQuickParams', [
      {
        bridgeMode: 'solver_autopilot',
        allowAutopilotInput: true,
        targetEnding: 'END_080',
        timeDilation: 4,
        enableFastSkip: true,
        enableSearchRadar: true,
      },
    ])) as { ok: boolean; state: DgrPanelSnapshot };
    expect(quickRes.ok).toBe(true);
    expect(quickRes.state.modVersion).toBe(`${installRes.state.install.installedVersion}-ue5-inprocess-stage3`);
    expect(quickRes.state.gameVersion).toBe('1.0.1.3088-UE5.8');
    expect(quickRes.state.config.effectiveBridgeMode).toBe('solver_autopilot');
    expect(quickRes.state.config.effectiveTargetEnding).toBe('END_080');
    expect(quickRes.state.config.timeDilation).toBe(4);
    expect(quickRes.state.config.enableFastSkip).toBe(true);
    expect(quickRes.state.config.enableSearchRadar).toBe(true);
    expect(quickRes.state.capabilities.coinFlipSnipe).toBe(true);

    await waitFor(() =>
      modInbox.some(
        (m) => m.type === 'config_update' && m.timeDilation === 4 && m.targetEnding === 'END_080' && m.enableFastSkip === true,
      ),
    );

    // 4. Pause toggle syncs immediately
    const pauseRes = (await uiDecl.invoke!('home', 'togglePause', [true])) as { ok: boolean; state: DgrPanelSnapshot };
    expect(pauseRes.ok).toBe(true);
    expect(pauseRes.state.config.autopilotPaused).toBe(true);
    await waitFor(() => modInbox.some((m) => m.type === 'config_update' && m.autopilotPaused === true));

    // 4b. Dedicated 1-click Auto-Grind toggle switch ON/OFF (clears pause, sets solver_autopilot + allowAutopilotInput, and cleanly returns to advisor_watch)
    const agOnRes = (await uiDecl.invoke!('home', 'setAutoGrind', [true, 3])) as {
      ok: boolean;
      message: string;
      state: DgrPanelSnapshot;
    };
    expect(agOnRes.ok).toBe(true);
    expect(agOnRes.state.config.effectiveBridgeMode).toBe('solver_autopilot');
    expect(agOnRes.state.config.allowAutopilotInput).toBe(true);
    expect(agOnRes.state.config.autopilotPaused).toBe(false);
    expect(agOnRes.state.config.timeDilation).toBe(3);
    await waitFor(() =>
      modInbox.some(
        (m) => m.type === 'config_update' && m.bridgeMode === 'solver_autopilot' && m.autopilotPaused === false && m.timeDilation === 3,
      ),
    );

    const agOffRes = (await uiDecl.invoke!('home', 'setAutoGrind', [false])) as {
      ok: boolean;
      message: string;
      state: DgrPanelSnapshot;
    };
    expect(agOffRes.ok).toBe(true);
    expect(agOffRes.state.config.effectiveBridgeMode).toBe('advisor_watch');
    expect(agOffRes.state.config.autopilotPaused).toBe(false);
    await waitFor(() => modInbox.some((m) => m.type === 'config_update' && m.bridgeMode === 'advisor_watch'));

    // 5. Reversible one-click uninstall -> restores original third-party version.dll
    const uninstallRes = (await uiDecl.invoke!('home', 'uninstall', [])) as {
      ok: boolean;
      state: DgrPanelSnapshot;
    };
    expect(uninstallRes.ok).toBe(true);
    expect(uninstallRes.state.install.status).toBe('foreign_version_dll');
    expect(readFileSync(join(binDir, INPROCESS_VERSION_DLL_NAME), 'utf8')).toBe('ORIGINAL_THIRD_PARTY_DLL');
    expect(existsSync(join(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME))).toBe(false);
  });

  it('refuses enabling Auto-Grind over external_probe so it never hijacks mouse or keyboard via Win32 SendInput', async () => {
    const tmp = mkdtempSync(join(tmpdir(), 'dgr-webui-extblock-'));
    tempDirs.push(tmp);
    const dataDir = join(tmp, 'data');
    mkdirSync(dataDir, { recursive: true });
    const fakePkgDir = createFakeBridgePackage(tmp);
    const cfg: DgrConfigSection = {
      ...DGR_DEFAULTS,
      enabled: true,
      bridgeFile: join(tmp, 'dgr-bridge.json'),
      bridgeMode: 'advisor_watch',
      bridgeBackend: 'external_probe',
      allowAutopilotInput: false,
    };
    const world = new DgrWorld({
      cfg,
      timezone: 'Asia/Shanghai',
      dataDir,
      extensionDir: fakePkgDir,
      steamDeps: { readRegSteamPath: async () => null, isProcessRunning: async () => false, platform: 'linux' },
    });
    activeWorlds.push(world);
    await world.start({
      log: { info: () => {}, warn: () => {}, error: () => {} },
      pushEvent: async () => {},
    } as never);

    const disc = JSON.parse(readFileSync(cfg.bridgeFile, 'utf8')) as { port: number; token: string };
    const ws = new WebSocket(`ws://127.0.0.1:${disc.port}/bridge`);
    activeSockets.push(ws);
    const inbox: Array<Record<string, unknown>> = [];
    ws.on('message', (buf) => inbox.push(JSON.parse(buf.toString('utf8'))));
    await new Promise<void>((res, rej) => {
      ws.once('open', () => res());
      ws.once('error', rej);
    });
    ws.send(
      JSON.stringify({
        type: 'hello',
        v: 1,
        token: disc.token,
        modVersion: '0.5.0-external-probe',
        capabilities: { probe: true, inProcessNative: false },
      }),
    );
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    const uiDecl = world.webUi('zh');
    const blockedRes = (await uiDecl.invoke!('home', 'setAutoGrind', [true])) as {
      ok: boolean;
      message: string;
      state: DgrPanelSnapshot;
    };
    expect(blockedRes.ok).toBe(false);
    expect(blockedRes.state.config.effectiveBridgeMode).toBe('advisor_watch');
    expect(cfg.bridgeBackend).toBe('inprocess_dll');
  });

  it('ships content-hashed WebUI bundle with zero runtime cortico/* imports, standardized icon, and bundled icon MIT licenses', () => {
    const pkg = JSON.parse(readFileSync(join(PKG_ROOT, 'package.json'), 'utf8')) as {
      cortico?: { icon?: string; webUiClient?: string; webUiStyle?: string };
      files?: string[];
    };
    expect(pkg.cortico?.icon).toBe('assets/icon.png');
    expect(pkg.cortico?.webUiClient).toMatch(/^dist\/webui-[a-f0-9]{12}\.js$/);
    expect(pkg.cortico?.webUiStyle).toMatch(/^dist\/webui-[a-f0-9]{12}\.css$/);

    const iconPath = join(PKG_ROOT, pkg.cortico!.icon!);
    expect(existsSync(iconPath)).toBe(true);
    expect(readFileSync(iconPath).byteLength).toBeLessThanOrEqual(512 * 1024);

    const jsPath = join(PKG_ROOT, pkg.cortico!.webUiClient!);
    const cssPath = join(PKG_ROOT, pkg.cortico!.webUiStyle!);
    expect(existsSync(jsPath)).toBe(true);
    expect(existsSync(cssPath)).toBe(true);

    const js = readFileSync(jsPath, 'utf8');
    expect(js).not.toMatch(/\bfrom\s*['"]cortico\//);
    expect(js).not.toMatch(/\binnerHTML\b/);
    expect(js).not.toMatch(/document\.body/);

    const css = readFileSync(cssPath, 'utf8');
    expect(css).toContain('.un-dgr-root');
    expect(css).not.toContain('0.01ms !important');

    expect(existsSync(join(PKG_ROOT, 'assets', 'icons', 'nori', 'LICENSE.txt'))).toBe(true);
    expect(existsSync(join(PKG_ROOT, 'ASSETS_LICENSE.md'))).toBe(true);
    expect(existsSync(join(PKG_ROOT, 'README.md'))).toBe(true);
    expect(existsSync(join(PKG_ROOT, 'README_en.md'))).toBe(true);
    expect(existsSync(join(PKG_ROOT, 'CHANGELOG.md'))).toBe(true);
    expect(pkg.files).toContain('assets/icon.png');
    expect(pkg.files).toContain('assets/icons/nori');
    expect(pkg.files).not.toContain('assets/icons/phosphor');
    expect(pkg.files).toContain('ASSETS_LICENSE.md');
    expect(pkg.files).toContain('README.md');
    expect(pkg.files).toContain('README_en.md');
    expect(pkg.files).toContain('CHANGELOG.md');
    expect(pkg.files).toContain('bridge/Dgr.NativeBridge/package');

    const gitignore = readFileSync(join(PKG_ROOT, '.gitignore'), 'utf8');
    expect(gitignore).toMatch(/^decompiled\/$/m);
  });

  it('enforces L0-L3 solver assist tiers (stripping solver hints in L3, forwarding round recaps in L1) and supports Femme seat diagnostics & re-invite', async () => {
    const tmp = mkdtempSync(join(tmpdir(), 'dgr-tiers-diag-'));
    tempDirs.push(tmp);
    const dataDir = join(tmp, 'data');
    mkdirSync(dataDir, { recursive: true });
    const fakePkgDir = createFakeBridgePackage(tmp);

    const pushedEvents: Array<{ event: { type: string; text: string }; trigger: string }> = [];
    const cfg: DgrConfigSection = {
      ...DGR_DEFAULTS,
      enabled: true,
      bridgeFile: join(tmp, 'dgr-bridge.json'),
      bridgeMode: 'pet_play',
      solverAssistLevel: 'pure_model_l3',
      allowAutopilotInput: true,
      allowModelAct: true,
      allowModelSpeak: false,
    };

    const world = new DgrWorld({
      cfg,
      timezone: 'Asia/Shanghai',
      dataDir,
      extensionDir: fakePkgDir,
      steamDeps: { readRegSteamPath: async () => null, isProcessRunning: async () => false, platform: 'linux' },
    });
    activeWorlds.push(world);
    await world.start({
      log: { info: () => {}, warn: () => {}, error: () => {} },
      pushEvent: async (event: { type: string; text: string }, opts: { trigger: string }) => {
        pushedEvents.push({ event, trigger: opts.trigger });
      },
    } as never);

    const disc = JSON.parse(readFileSync(cfg.bridgeFile, 'utf8')) as { port: number; token: string };
    const ws = new WebSocket(`ws://127.0.0.1:${disc.port}/bridge`);
    activeSockets.push(ws);
    const inbox: Array<Record<string, unknown>> = [];
    ws.on('message', (buf) => inbox.push(JSON.parse(buf.toString('utf8'))));
    await new Promise<void>((res, rej) => {
      ws.once('open', () => res());
      ws.once('error', rej);
    });
    ws.send(
      JSON.stringify({
        type: 'hello',
        v: 1,
        token: disc.token,
        modVersion: `${BUNDLED_INPROCESS_BRIDGE_VERSION}-ue5-inprocess-stage3`,
        gameVersion: '1.0.1.3088-UE5.8',
        capabilities: { probe: true, inProcessNative: true, femmeTakeover: true, inGameSubtitle: true },
      }),
    );
    await waitFor(() => inbox.some((m) => m.type === 'welcome'));

    // 1. L3 Pure Model strips solverTopK, baselineWinProb, bust probs, and deduced cups from dgr_state & dgr.turn_prompt
    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 1,
        ts: '2026-12-13T12:00:00+08:00',
        inMatch: true,
        phase: 'trick_and_drink',
        round: 1,
        turn: 2,
        currentActor: 'player',
        player: { drunk: 3, cap: 15, coins: 40, tricks: [] },
        femme: { drunk: 2, cap: 12, coins: -1, tricks: [] },
        cups: [
          {
            slot: 0,
            label: '左杯',
            consumed: false,
            knownEffectiveProof: 3,
            knowledgeSource: 'revealed',
            expectedProof: 3,
            playerBustProb: 0,
            femmeBustProb: 0,
          },
          {
            slot: 1,
            label: '中杯',
            consumed: false,
            knownEffectiveProof: 9,
            knowledgeSource: 'deduced',
            expectedProof: 9,
            playerBustProb: 0.9,
            femmeBustProb: 0.7,
            proofDistribution: { '9': 1 },
          },
        ],
        solverBaselineWinProb: 0.77,
        solverTopK: [
          {
            rank: 1,
            actionId: 'drink:cup_0',
            winProb: 0.91,
            immediateBustProb: 0,
            expectedSelfDrunkDelta: 3,
            riskTag: 'safe',
            reasonZh: 'SECRET_SOLVER_HINT',
          },
        ],
      }),
    );
    await waitFor(() => world.isGameConnected);
    await new Promise((r) => setTimeout(r, 40));

    const tools = new Map(world.tools().map((t) => [t.name, t]));
    const l3Summary = JSON.parse(((await tools.get('dgr_state')!.handler({}, {} as never)) as { text: string }).text);
    expect(l3Summary.assistTier).toBe('pure_model_l3');
    expect(l3Summary.solverHidden).toBe(true);
    expect(l3Summary.solverTopK).toBeUndefined();
    expect(l3Summary.solverBaselineWinProb).toBeUndefined();
    expect(l3Summary.cupSummary[0].state).toBe('3°(已验明)');
    expect(l3Summary.cupSummary[1].state).toBe('未明');
    expect(JSON.stringify(l3Summary)).not.toMatch(/SECRET_SOLVER_HINT|pBust|fBust|0\.77|推明/);

    const l3Full = JSON.parse(((await tools.get('dgr_state')!.handler({ details: true }, {} as never)) as { text: string }).text);
    expect(l3Full.solverTopK).toBeUndefined();
    expect(l3Full.cups[0].knownEffectiveProof).toBe(3);
    expect(l3Full.cups[1].knownEffectiveProof).toBeNull();
    expect(JSON.stringify(l3Full)).not.toMatch(/playerBustProb|proofDistribution|SECRET_SOLVER_HINT/);

    ws.send(
      JSON.stringify({
        type: 'decision_request',
        turnToken: 'l3_turn_1',
        deadlineMs: 6000,
        actor: 'player',
        round: 1,
        turn: 2,
        phase: 'trick_and_drink',
        boardSummaryZh: '第1轮第2手',
        legalActions: [
          { actionId: 'drink:cup_2', labelZh: '喝右杯' },
          { actionId: 'drink:cup_0', labelZh: '喝左杯' },
        ],
        solverTopK: [
          {
            rank: 1,
            actionId: 'drink:cup_2',
            winProb: 0.99,
            immediateBustProb: 0,
            expectedSelfDrunkDelta: 1,
            riskTag: 'safe',
            reasonZh: 'SECRET_SOLVER_HINT',
          },
        ],
        fallbackActionId: 'drink:cup_2',
      }),
    );
    await waitFor(() => pushedEvents.some((e) => e.event.type === 'dgr.turn_prompt'));
    const promptEv = pushedEvents.find((e) => e.event.type === 'dgr.turn_prompt')!;
    expect(promptEv.event.text).toContain('纯模型自主');
    expect(promptEv.event.text).not.toMatch(/SECRET_SOLVER_HINT|求解器参考|评分/);
    expect(promptEv.event.text.indexOf('drink:cup_0')).toBeLessThan(promptEv.event.text.indexOf('drink:cup_2'));

    // 2. L1 Strategy Command still delivers round_ended recaps while L0 stays silent
    const uiDecl = world.webUi('zh');
    await uiDecl.invoke!('home', 'setQuickParams', [{ bridgeMode: 'solver_autopilot', solverAssistLevel: 'strategy_l1' }]);
    ws.send(JSON.stringify({ type: 'event', kind: 'round_ended', round: 1, winner: 'player', summaryZh: 'L1结算回报' }));
    await waitFor(() => pushedEvents.some((e) => e.event.text.includes('L1结算回报')));

    // 3. Switch to soul_takeover -> verify femmeDiagnostic & inviteFemmeSeat + extended quick params
    const quickRes = (await uiDecl.invoke!('home', 'setQuickParams', [
      {
        bridgeMode: 'soul_takeover',
        personaMode: 'canonical_rp',
        speakerName: '云纪测试',
        allowModelAct: true,
        allowModelSpeak: true,
      },
    ])) as { ok: boolean; state: DgrPanelSnapshot };
    expect(quickRes.ok).toBe(true);
    expect(quickRes.state.config.personaMode).toBe('canonical_rp');
    expect(quickRes.state.config.speakerName).toBe('云纪测试');
    expect(quickRes.state.config.allowModelSpeak).toBe(true);

    ws.send(
      JSON.stringify({
        type: 'state',
        seq: 2,
        ts: '2026-12-13T12:00:05+08:00',
        view: 'femme',
        femmeReady: true,
        inMatch: true,
        phase: 'trick_and_drink',
        round: 1,
        turn: 3,
        currentActor: 'femme',
        player: { drunk: 3, cap: 15 },
        femme: { drunk: 2, cap: 12 },
        femmeCups: [{ slot: 0, consumed: false, multiplier: 1 }],
      }),
    );
    await waitFor(() => pushedEvents.some((e) => e.event.text.includes('参战')));

    const snapBefore = (await uiDecl.invoke!('home', 'state', [])) as DgrPanelSnapshot;
    expect(snapBefore.femmeDiagnostic.code).toBe('waiting_pet_opt_in');
    expect(snapBefore.femmeDiagnostic.offeredSeat).toBe(true);

    const inviteRes = (await uiDecl.invoke!('home', 'inviteFemmeSeat', [])) as { ok: boolean; state: DgrPanelSnapshot };
    expect(inviteRes.ok).toBe(true);
    await waitFor(() => pushedEvents.some((e) => e.event.text.includes('女主席邀请')));

    await tools.get('dgr_autopilot')!.handler({ femmeEnabled: true }, {} as never);
    const snapJoined = (await uiDecl.invoke!('home', 'state', [])) as DgrPanelSnapshot;
    expect(snapJoined.femmeDiagnostic.code).toBe('joined_waiting_window');
  });
});

/**
 * 《酒鬼女神的酒诡》Cortico World 核心实现：
 * - 回环 WS 服务端（127.0.0.1:0）对接游戏侧 Mod 与本地求解器；
 * - 固定工具表，按当前席位隔离视野、动作与回执；
 * - 五重防幻觉白名单与 turnToken 新鲜度锁，超时/断连绝不锁死牌局；
 * - 宿主优先 UI（ConfigGroup + lamps + promptDocs + 100% storageParts）。
 */
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import type { Language } from 'cortico/core/language.ts';
import type {
  BlobInput,
  ToolDef,
  ToolOutcome,
  World,
  WorldHost,
  WorldStreamSocket,
  WorldWebUiDecl,
} from 'cortico/core/types.ts';
import { nowIso } from 'cortico/core/util.ts';
import { DgrBridgeServer } from './bridge.ts';
import {
  DGR_DEFAULTS,
  dgrConfigGroup,
  resolveBridgeBackend,
  resolveBridgeMode,
  resolveClampedNumber,
  resolveEmergencyStopHotkey,
  resolvePersonaMode,
  resolvePetTimeoutPolicy,
  resolveSolverAssistLevel,
  resolveTargetEnding,
  resolveTimeDilation,
  type DgrConfigSection,
} from './config.ts';
import {
  buildBridgeStatusEvent,
  buildPlayerVoiceEvent,
  buildRoundResultEvent,
  buildTableUpdateEvent,
  buildTurnPromptEvent,
  buildVisualRescueEvent,
  DGR_EVENTS,
} from './events.ts';
import { DgrHistoryStore } from './history-store.ts';
import {
  inspectInProcessBridge,
  installInProcessBridge,
  uninstallInProcessBridge,
  type DgrInProcessInstallStatus,
  type SteamDetectDeps,
} from './installer.ts';
import {
  ENDING_LABEL_ZH,
  femmeState,
  isRescueActionId,
  isRescueKeyId,
  MAX_SPEAKER_LENGTH,
  parseEmotionTag,
  redactSensitive,
  RESCUE_ACTION_IDS,
  RESCUE_KEY_IDS,
  sanitizeLine,
  TARGET_ENDING_IDS,
  type BridgeBackend,
  type BridgeMode,
  type DecisionAckMessage,
  type DecisionRequestMessage,
  type DecisionResponseMessage,
  type DgrFemmeDiagnosticSnapshot,
  type DgrPanelSnapshot,
  type EndingPlanDto,
  type GameEventMessage,
  type HelloMessage,
  type PlayerVoiceMessage,
  type RescueActionId,
  type RescueCommandMessage,
  type RescueKeyId,
  type RescueRequestMessage,
  type RescueResultMessage,
  type SayCommandMessage,
  type SolverAssistLevel,
  type StateMessage,
  type TargetEndingId,
  type UiFocusDto,
} from './protocol.ts';
import { createDgrI18n, formatMessage } from './strings.ts';
import { DgrSubtitles } from './subtitles.ts';
import { DGR_TOOL_DECLS } from './tools.ts';
import { DgrUe5ProbeRunner } from './ue5-probe.ts';

const ENV_PROMPT_FILE = fileURLToPath(new URL('./ENV_PROMPT.md', import.meta.url));
const PACKAGE_ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const MAX_RECEIPT_CHARS = 4_500;
const MANUAL_CAPTURE_COOLDOWN_MS = 3_000;
const RESCUE_COMMAND_TIMEOUT_MS = 5_500;
const PANEL_BROADCAST_MIN_INTERVAL_MS = 200;

interface PendingDecision {
  req: DecisionRequestMessage;
  legalIdSet: Set<string>;
  receivedAtMs: number;
  expiresAtMs: number;
  submitted: boolean;
  timer: NodeJS.Timeout | null;
}

interface PendingRescueCall {
  resolve: (res: RescueResultMessage) => void;
  timer: NodeJS.Timeout;
}

export interface DgrWorldOptions {
  /** worlds.dgr 活引用；热改项必须每次现读。 */
  cfg: DgrConfigSection;
  timezone: string;
  dataDir: string;
  persist?: (patch: Partial<DgrConfigSection>) => void;
  extensionDir?: string;
  steamDeps?: SteamDetectDeps;
}

export class DgrWorld implements World {
  readonly id = 'dgr';
  private readonly bridge: DgrBridgeServer;
  private readonly history: DgrHistoryStore;
  private readonly i18n: ReturnType<typeof createDgrI18n>;
  private readonly probeRunner: DgrUe5ProbeRunner;
  private readonly extensionDir: string;
  private readonly lockedBridgeFile: string;
  private readonly lockedBridgeBackend: BridgeBackend;
  private readonly lockedAutoLaunchProbe: boolean;
  private host: WorldHost | null = null;
  private lastLanguage: 'zh' | 'en' = process.env.CORTICO_LANGUAGE === 'en' ? 'en' : 'zh';

  private latestState: StateMessage | null = null;
  private latestHello: HelloMessage | null = null;
  private lastInstall: DgrInProcessInstallStatus | null = null;
  private readonly panelSockets = new Set<WorldStreamSocket>();
  private panelBroadcastTimer: NodeJS.Timeout | null = null;
  private lastPanelBroadcastAtMs = 0;
  private lastSeq = 0;
  private pendingDecision: PendingDecision | null = null;
  private lastDecisionAck: DecisionAckMessage | null = null;
  private readonly subtitles: DgrSubtitles;
  private femmeEnabled = false;
  private offeredSeat = false;
  private configTimer: NodeJS.Timeout | null = null;
  private readonly seenTurns = new Map<string, {
    actor: DecisionRequestMessage['actor']; submitted?: string; closed?: boolean;
  }>();
  private lastSyncedConfigSig = '';
  private lastObservedCfgTargetEnding: TargetEndingId;
  private lastObservedCfgBridgeMode: BridgeMode;
  private runtimeTargetEndingOverride: TargetEndingId | null = null;
  private runtimeModeOverride: BridgeMode | null = null;
  private autopilotPaused = false;
  private activeRescueToken: string | null = null;
  private lastManualCaptureAtMs = 0;
  private rescueRequestSeq = 0;
  private readonly pendingRescueCalls = new Map<string, PendingRescueCall>();

  private pendingUpdateEvent: GameEventMessage | null = null;
  private updateDebounceTimer: NodeJS.Timeout | null = null;

  constructor(private readonly opts: DgrWorldOptions) {
    this.extensionDir = opts.extensionDir ? resolve(opts.extensionDir) : PACKAGE_ROOT;
    this.lockedBridgeFile = typeof opts.cfg.bridgeFile === 'string' ? opts.cfg.bridgeFile.trim() : '';
    this.lockedBridgeBackend = resolveBridgeBackend(opts.cfg.bridgeBackend);
    this.lockedAutoLaunchProbe = opts.cfg.autoLaunchProbe === true;
    this.lastObservedCfgTargetEnding = resolveTargetEnding(opts.cfg.targetEnding);
    this.lastObservedCfgBridgeMode = resolveBridgeMode(opts.cfg.bridgeMode);
    this.history = new DgrHistoryStore(opts.dataDir);
    this.i18n = createDgrI18n(opts.dataDir);
    this.probeRunner = new DgrUe5ProbeRunner();
    this.subtitles = new DgrSubtitles(opts.cfg, (text) => this.report(text));
    this.bridge = new DgrBridgeServer({
      discoveryFile: this.lockedBridgeFile || undefined,
      getWelcomePayload: () => ({
        lang: this.lastLanguage,
        bridgeMode: this.getEffectiveBridgeMode(),
        ...this.seatConfig(),
        femmeEnabled: false,
        enableSearchRadar: this.opts.cfg.enableSearchRadar === true,
        targetEnding: this.getEffectiveTargetEnding(),
        allowAutopilotInput: this.opts.cfg.allowAutopilotInput === true,
        petTimeoutPolicy: resolvePetTimeoutPolicy(this.opts.cfg.petTimeoutPolicy),
        pauseBeforeEndingChoice: this.opts.cfg.pauseBeforeEndingChoice === true,
        enableVisualRescue: this.opts.cfg.enableVisualRescue !== false,
        maxRescueSteps: Math.trunc(resolveClampedNumber(this.opts.cfg.maxRescueSteps, DGR_DEFAULTS.maxRescueSteps, 1, 10)),
        emergencyStopHotkey: resolveEmergencyStopHotkey(this.opts.cfg.emergencyStopHotkey),
        autopilotPaused: this.autopilotPaused,
        timeDilation: resolveTimeDilation(this.opts.cfg.timeDilation),
        enableFastSkip: this.opts.cfg.enableFastSkip === true,
      }),
      log: (line) => this.host?.log.info(`[dgr] ${line}`),
      onHello: (hello) => this.handleModHello(hello),
      onState: (state) => this.handleModState(state),
      onGameEvent: (ev) => this.handleModGameEvent(ev),
      onDecisionRequest: (req) => this.handleModDecisionRequest(req),
      onDecisionAck: (ack) => this.handleModDecisionAck(ack),
      onSayAck: (ack) => this.subtitles.ack(ack),
      onPlayerVoice: (voice) => this.handleModPlayerVoice(voice),
      onRescueRequest: (req) => this.handleModRescueRequest(req),
      onRescueResult: (res) => this.handleModRescueResult(res),
      onDisconnect: () => this.handleModDisconnect(),
    });
  }

  /** 测试与联调桩读取实际监听端口。 */
  get bridgePort(): number {
    return this.bridge.currentPort;
  }

  get discoveryFilePath(): string {
    return this.bridge.discoveryFile;
  }

  get isGameConnected(): boolean {
    return this.bridge.connected;
  }

  /** KV Cache 保护：仅输出低频配置级稳定占位符，严禁放实时回合/醉酒度/时间戳。 */
  envPromptVars(): Record<string, string> {
    const mode = this.getEffectiveBridgeMode();
    const tier = this.getEffectiveSolverAssistLevel();
    const canAct = this.opts.cfg.allowModelAct === true;
    const canSpeak = this.opts.cfg.allowModelSpeak === true;
    const hwAuth = this.opts.cfg.allowAutopilotInput === true;
    const modeLabel =
      mode === 'soul_takeover'
        ? canAct ? '魂穿女主席（实验，可自行参战）' : '女主席旁观（选杯未授权）'
        : mode === 'pet_play' && hwAuth
          ? tier === 'pure_model_l3'
            ? '桌宠亲手玩·L3纯模型自主（已隐求解器）'
            : '桌宠亲手玩·L2军师辅助'
          : mode === 'solver_autopilot' && hwAuth
            ? tier === 'strategy_l1'
              ? 'L1策略指挥（桌宠定路线，求解器执行）'
              : 'L0全自动速刷（本地求解）'
            : tier === 'pure_model_l3'
              ? canSpeak ? '只读观察·L3纯模型（已隐求解器，可发言）' : '只读观察·L3纯模型'
              : canSpeak
                ? '只读陪玩参谋·L2（可局内发言，不出招）'
                : '纯只读观察·L2';

    // I6 Override (User-Opt-In Game RP): 仅用户显式切换 personaMode=canonical_rp 时附加角色锚点。
    const persona = resolvePersonaMode(this.opts.cfg.personaMode);
    const personaLabel =
      persona === 'canonical_rp'
        ? '用户已显式开启原作角色扮演模式（万魔殿酒魔「梵·醺儿」）'
        : '自身人格借壳对饮（不附加原作台词约束）';

    return {
      'dgr.mode': modeLabel,
      'dgr.persona': personaLabel,
    };
  }

  /** 固定工具表注册保护会话工具缓存；权限开关在 handler 内实时校验。 */
  tools(): ToolDef[] {
    return [
      { ...DGR_TOOL_DECLS[0], handler: (args) => this.handleStateTool(args) },
      { ...DGR_TOOL_DECLS[1], handler: (args) => this.handleActTool(args) },
      { ...DGR_TOOL_DECLS[2], handler: (args) => this.handleSayTool(args) },
      { ...DGR_TOOL_DECLS[3], handler: (args) => this.handleHistoryTool(args) },
      { ...DGR_TOOL_DECLS[4], handler: (args) => this.handleAutopilotTool(args) },
      { ...DGR_TOOL_DECLS[5], handler: (args) => this.handleScreenRescueTool(args) },
    ];
  }

  webUi(language: Language = 'zh'): WorldWebUiDecl {
    this.lastLanguage = language === 'zh' || language === 'zh-Hant' ? 'zh' : 'en';
    const isEn = this.lastLanguage === 'en';
    const t = this.i18n.resolve(language);
    const connected = this.bridge.connected;
    const running = this.bridge.isRunning;
    const install = this.lastInstall;
    const effMode = this.getEffectiveBridgeMode();
    const effTier = this.getEffectiveSolverAssistLevel();
    const isNative = this.latestHello?.capabilities?.inProcessNative === true;

    const installLampState: 'online' | 'loading' | 'offline' | 'error' = !install
      ? 'loading'
      : install.status === 'installed'
        ? 'online'
        : install.status === 'outdated' || install.status === 'foreign_version_dll'
          ? 'error'
          : 'offline';

    const modeBadgeText =
      effMode === 'pet_play'
        ? effTier === 'pure_model_l3'
          ? isEn
            ? 'Pet Play · L3 Pure'
            : '桌宠玩 · L3纯模型'
          : isEn
            ? 'Pet Play · L2'
            : '桌宠玩 · L2军师'
        : effMode === 'solver_autopilot'
          ? effTier === 'strategy_l1'
            ? isEn
              ? 'L1 Strategy'
              : 'L1 策略指挥'
            : isEn
              ? 'L0 Autopilot'
              : 'L0 全自动'
          : effMode === 'soul_takeover'
            ? isEn
              ? 'Femme Seat (Exp)'
              : '魂穿女主 (实验)'
            : effTier === 'pure_model_l3'
              ? isEn
                ? 'Watch · L3 Pure'
                : '观战 · L3纯模型'
              : isEn
                ? 'Advisor · L2'
                : '参谋 · L2';

    const bridgeBadgeVal = connected
      ? isNative
        ? t['badge.bridge.onlineNative']
        : t['badge.bridge.onlineProbe']
      : install?.status === 'installed'
        ? t['badge.bridge.installed']
        : t['badge.bridge.notInstalled'];

    return {
      label: t['world.label'],
      lamps: [
        {
          label: t['lamp.install.label'],
          state: installLampState,
          hint: install?.note,
        },
        {
          label: t['lamp.bridge.label'],
          state: connected ? 'online' : 'offline',
          hint: connected
            ? `${this.latestHello?.modVersion ?? (isEn ? 'Unknown version' : '版本未知')}${isNative ? (isEn ? ' · In-Process' : ' · 进程内直调') : ''}`
            : running
              ? t['lamp.waiting']
              : t['lamp.stopped'],
        },
      ],
      badges: [
        {
          label: t['badge.bridge.label'],
          value: bridgeBadgeVal,
          tone: connected || install?.status === 'installed' ? 'on' : 'off',
        },
        {
          label: t['badge.mode.label'],
          value: modeBadgeText,
          tone: effMode === 'pet_play' || effMode === 'solver_autopilot' ? 'on' : 'plain',
        },
        ...(this.latestState?.inMatch
          ? [
              {
                label: isEn ? `R${this.latestState.round ?? 1}·T${this.latestState.turn ?? 1}` : `第${this.latestState.round ?? 1}轮·第${this.latestState.turn ?? 1}手`,
                value: `${this.latestState.player?.drunk ?? 0}/${this.latestState.player?.cap ?? 0}° · ${this.latestState.femme?.drunk ?? 0}/${this.latestState.femme?.cap ?? 0}°`,
                tone: 'on' as const,
              },
            ]
          : []),
      ],
      panels: [
        {
          id: 'home',
          title: t['panel.home.title'],
          description: t['panel.home.desc'],
          getMethods: ['state'],
        },
      ],
      config: [dgrConfigGroup(language, this.opts.dataDir)],
      promptDocs: [
        {
          key: 'worlds.dgr.envPrompt',
          title: t['prompt.title'],
          description: t['prompt.desc'],
          path: ENV_PROMPT_FILE,
          role: 'envPrompt',
          vars: [
            { name: 'dgr.mode', description: t['prompt.var.mode'] },
            { name: 'dgr.persona', description: t['prompt.var.persona'] },
          ],
        },
      ],
      storage: [
        {
          key: 'dgr-history',
          label: t['storage.history.label'],
          kind: 'disk',
          location: this.history.filePath,
          danger: true,
          note: t['storage.history.note'],
          stat: () => {
            const st = this.history.stat();
            return st.exists
              ? formatMessage(t['storage.history.stat'], { count: st.count, kib: (st.bytes / 1024).toFixed(1) })
              : t['storage.history.empty'];
          },
          clear: () => {
            const cleared = this.history.clear();
            this.broadcastPanelSnapshot();
            return cleared ? t['storage.history.cleared'] : t['storage.history.nothingToClear'];
          },
        },
      ],
      invoke: (panel, method, args) => this.handlePanelInvoke(panel, method, args),
      stream: (panel, socket) => this.handlePanelStream(panel, socket),
    };
  }

  /** 启动回环监听但不主动 flush 唤醒模型；仅显式开启 autoLaunchProbe 时自动拉起 UE 5.8 只读探针。 */
  async start(host: WorldHost): Promise<void> {
    this.host = host;
    await this.bridge.start();
    void this.refreshInstall()
      .then((install) => this.broadcastPanelSnapshot(install))
      .catch(() => undefined);
    if (this.lockedAutoLaunchProbe && this.lockedBridgeBackend === 'external_probe') {
      this.probeRunner.start({
        discoveryFile: this.bridge.discoveryFile,
        searchRadar: this.opts.cfg.enableSearchRadar === true,
        targetEnding: this.getEffectiveTargetEnding(),
        onLog: (line) => this.host?.log.info(line),
      });
    }
  }

  async stop(): Promise<void> {
    this.resetSession();
    this.offeredSeat = false;
    this.clearPanelBroadcastTimer();
    for (const sock of this.panelSockets) {
      try {
        sock.close('world stopping');
      } catch {
        // ignore socket teardown error
      }
    }
    this.panelSockets.clear();
    this.failAllPendingRescueCalls('扩展正在停止，救场请求已取消');
    this.activeRescueToken = null;
    await this.probeRunner.stop();
    await this.bridge.stop();
    this.latestState = null;
    this.latestHello = null;
    this.lastSeq = 0;
    this.host = null;
  }

  // ── 游戏侧入站处理 ──────────────────────────────────────────────

  private report(text: string, wake = false): void {
    void this.safePushEvent(buildBridgeStatusEvent(this.opts.timezone, text, this.bridge.secretToken),
      wake ? 'flush' : DGR_EVENTS.bridgeStatus.trigger);
  }

  private resetSession(): void {
    if (this.configTimer) clearInterval(this.configTimer);
    this.configTimer = null;
    this.subtitles.clear();
    this.clearPendingDecision();
    this.clearDebounceTimer();
    this.seenTurns.clear();
    this.lastDecisionAck = null;
    this.latestState = null;
    this.femmeEnabled = false;
    this.activeRescueToken = null;
  }

  private handleModHello(hello: HelloMessage): void {
    this.resetSession();
    this.latestHello = hello;
    this.lastSeq = 0;
    this.lastSyncedConfigSig = this.buildRuntimeConfigSignature();
    // Revoke even when the game is paused and sends no snapshots.
    this.configTimer = setInterval(() => this.syncRuntimeConfig(), 250).unref();
    if (hello.capabilities?.inProcessNative === true && this.probeRunner.isRunning) {
      void this.probeRunner.stop();
    }
    const effMode = this.getEffectiveBridgeMode();
    const modeStr = effMode === 'soul_takeover'
      ? this.canJoin() ? '女主席，尚未参战' : '女主席旁观'
      : effMode === 'pet_play'
        ? '桌宠亲手玩'
        : effMode === 'solver_autopilot'
          ? '全自动速刷'
          : '只读陪玩';
    const target = this.getEffectiveTargetEnding();
    const targetSuffix = target !== 'none' ? `,目标:${target}` : '';
    const nativeSuffix = hello.capabilities?.inProcessNative === true ? ',通道:进程内直调' : '';
    const text = `游戏已连入(模式:${modeStr}${targetSuffix}${nativeSuffix},客户端:${hello.modVersion ?? '未知'},游戏:${hello.gameVersion ?? '未知'})`;
    this.broadcastPanelSnapshot();
    void this.safePushEvent(buildBridgeStatusEvent(this.opts.timezone, text, this.bridge.secretToken), DGR_EVENTS.bridgeStatus.trigger);
  }

  private handleModDisconnect(): void {
    this.resetSession();
    this.failAllPendingRescueCalls('游戏探针连接已断开，救场请求已取消');
    this.activeRescueToken = null;
    this.latestHello = null;
    this.lastSyncedConfigSig = '';
    this.broadcastPanelSnapshot();
    void this.safePushEvent(
      buildBridgeStatusEvent(this.opts.timezone, '游戏连接已断开，待决策令牌失效', this.bridge.secretToken),
      DGR_EVENTS.bridgeStatus.trigger,
    );
  }

  private handleModState(state: StateMessage): void {
    const femme = this.getEffectiveBridgeMode() === 'soul_takeover';
    if (femme) {
      if (state.view !== 'femme' && this.latestHello?.capabilities?.femmeTakeover) return;
      state = femmeState(state);
    } else if (state.view === 'femme') return;
    const req = this.pendingDecision?.req;
    // seq 回退代表新开一局，清空残留决策令牌
    if (state.seq < this.lastSeq || (req?.actor === 'femme' && !this.matchesFemmeWindow(req, state))) {
      this.clearPendingDecision();
    }
    this.lastSeq = state.seq;
    this.latestState = state;
    if (state.activeRescueToken) {
      this.activeRescueToken = state.activeRescueToken;
    } else if (state.autopilotStatus && state.autopilotStatus !== 'visual_rescue') {
      this.activeRescueToken = null;
    }
    this.syncRuntimeConfig();
    this.broadcastPanelSnapshot(undefined, false);
  }

  private getEffectiveTargetEnding(): TargetEndingId {
    const cfgTarget = resolveTargetEnding(this.opts.cfg.targetEnding);
    if (cfgTarget !== this.lastObservedCfgTargetEnding) {
      this.lastObservedCfgTargetEnding = cfgTarget;
      this.runtimeTargetEndingOverride = null;
    }
    return this.runtimeTargetEndingOverride ?? cfgTarget;
  }

  private getEffectiveBridgeMode(): BridgeMode {
    const cfgMode = resolveBridgeMode(this.opts.cfg.bridgeMode);
    if (cfgMode !== this.lastObservedCfgBridgeMode) {
      this.lastObservedCfgBridgeMode = cfgMode;
      this.runtimeModeOverride = null;
    }
    const desired = this.runtimeModeOverride ?? cfgMode;
    if ((desired === 'pet_play' || desired === 'solver_autopilot') && this.opts.cfg.allowAutopilotInput !== true) {
      return 'advisor_watch';
    }
    return desired;
  }

  private getEffectiveSolverAssistLevel(): SolverAssistLevel {
    const mode = this.getEffectiveBridgeMode();
    const cfgLevel = resolveSolverAssistLevel(this.opts.cfg.solverAssistLevel);
    if (mode === 'solver_autopilot') {
      return cfgLevel === 'strategy_l1' ? 'strategy_l1' : 'auto_l0';
    }
    if (mode === 'soul_takeover') {
      return 'pure_model_l3';
    }
    return cfgLevel === 'pure_model_l3' ? 'pure_model_l3' : 'advisor_l2';
  }

  private isPureModelAssist(): boolean {
    const mode = this.getEffectiveBridgeMode();
    return (mode === 'pet_play' || mode === 'advisor_watch') && this.getEffectiveSolverAssistLevel() === 'pure_model_l3';
  }

  private isStrategyCommandAutopilot(): boolean {
    return this.getEffectiveBridgeMode() === 'solver_autopilot' && this.getEffectiveSolverAssistLevel() === 'strategy_l1';
  }

  private canJoin(): boolean {
    return this.getEffectiveBridgeMode() === 'soul_takeover' && this.opts.cfg.allowModelAct === true &&
      this.latestHello?.capabilities?.femmeTakeover === true && !this.autopilotPaused;
  }

  private seatConfig() {
    return {
      personaMode: resolvePersonaMode(this.opts.cfg.personaMode),
      allowModelSpeak: this.opts.cfg.allowModelSpeak === true,
      allowModelAct: this.opts.cfg.allowModelAct === true,
      femmeEnabled: this.femmeEnabled && this.canJoin(),
      sayCooldownSec: resolveClampedNumber(this.opts.cfg.sayCooldownSec, DGR_DEFAULTS.sayCooldownSec, 0, 120),
      decisionSoftDeadlineMs: Math.trunc(
        resolveClampedNumber(this.opts.cfg.decisionSoftDeadlineMs, DGR_DEFAULTS.decisionSoftDeadlineMs, 1000, 20000)),
      decisionHardDeadlineMs: Math.trunc(
        resolveClampedNumber(this.opts.cfg.decisionHardDeadlineMs, DGR_DEFAULTS.decisionHardDeadlineMs, 1500, 30000)),
    };
  }

  private buildRuntimeConfigSignature(): string {
    return [
      JSON.stringify(this.seatConfig()),
      this.opts.cfg.enableSearchRadar === true ? '1' : '0',
      this.getEffectiveTargetEnding(),
      this.getEffectiveBridgeMode(),
      this.getEffectiveSolverAssistLevel(),
      this.opts.cfg.allowAutopilotInput === true ? '1' : '0',
      resolvePetTimeoutPolicy(this.opts.cfg.petTimeoutPolicy),
      this.opts.cfg.pauseBeforeEndingChoice === true ? '1' : '0',
      this.opts.cfg.enableVisualRescue !== false ? '1' : '0',
      String(Math.trunc(resolveClampedNumber(this.opts.cfg.maxRescueSteps, DGR_DEFAULTS.maxRescueSteps, 1, 10))),
      resolveEmergencyStopHotkey(this.opts.cfg.emergencyStopHotkey),
      this.autopilotPaused ? '1' : '0',
      String(resolveTimeDilation(this.opts.cfg.timeDilation)),
      this.opts.cfg.enableFastSkip === true ? '1' : '0',
    ].join('|');
  }

  private syncRuntimeConfig(force = false): void {
    if (!this.bridge.connected) return;
    const femme = this.getEffectiveBridgeMode() === 'soul_takeover';
    if (this.latestState && (this.latestState.view === 'femme') !== femme) this.latestState = null;
    if (this.lastDecisionAck && (this.lastDecisionAck.actor === 'femme') !== femme) this.lastDecisionAck = null;
    if (!this.canJoin()) this.femmeEnabled = false;
    else if (this.latestState?.view === 'femme' && this.latestState.inMatch && this.latestState.femmeReady &&
             !this.offeredSeat && !this.femmeEnabled) {
      this.offeredSeat = true;
      this.report('女主席可参与选杯。可用 dgr_autopilot(femmeEnabled=true) 参战，未加入时由原版选择', true);
    }
    if (this.pendingDecision && !this.canDecide(this.pendingDecision.req.actor)) this.clearPendingDecision();
    const sig = this.buildRuntimeConfigSignature();
    if (!force && this.lastSyncedConfigSig === sig) return;
    if (this.pendingUpdateEvent && (this.pendingUpdateEvent.view === 'femme') !== femme) this.clearDebounceTimer();
    if (femme) {
      this.activeRescueToken = null;
      this.failAllPendingRescueCalls('女主席不可读取玩家画面');
    }
    const sent = this.bridge.send({
      type: 'config_update',
      ...this.seatConfig(),
      enableSearchRadar: this.opts.cfg.enableSearchRadar === true,
      targetEnding: this.getEffectiveTargetEnding(),
      bridgeMode: this.getEffectiveBridgeMode(),
      allowAutopilotInput: this.opts.cfg.allowAutopilotInput === true,
      petTimeoutPolicy: resolvePetTimeoutPolicy(this.opts.cfg.petTimeoutPolicy),
      pauseBeforeEndingChoice: this.opts.cfg.pauseBeforeEndingChoice === true,
      enableVisualRescue: this.opts.cfg.enableVisualRescue !== false,
      maxRescueSteps: Math.trunc(resolveClampedNumber(this.opts.cfg.maxRescueSteps, DGR_DEFAULTS.maxRescueSteps, 1, 10)),
      emergencyStopHotkey: resolveEmergencyStopHotkey(this.opts.cfg.emergencyStopHotkey),
      autopilotPaused: this.autopilotPaused,
      timeDilation: resolveTimeDilation(this.opts.cfg.timeDilation),
      enableFastSkip: this.opts.cfg.enableFastSkip === true,
    });
    if (sent) {
      this.lastSyncedConfigSig = sig;
      this.broadcastPanelSnapshot();
    }
  }

  private handleModGameEvent(ev: GameEventMessage): void {
    const femme = this.getEffectiveBridgeMode() === 'soul_takeover';
    if (femme !== (ev.view === 'femme')) return;
    if (femme && !['cup_drunk', 'rule_changed', 'round_ended', 'match_ended'].includes(ev.kind)) return;
    if (ev.kind === 'round_ended' || ev.kind === 'match_ended') {
      this.clearPendingDecision();
      this.clearDebounceTimer();
      const maxItems = Math.trunc(
        resolveClampedNumber(this.opts.cfg.maxHistoryItems, DGR_DEFAULTS.maxHistoryItems, 10, 500),
      );
      this.history.append(
        {
          ts: nowIso(this.opts.timezone),
          kind: ev.kind,
          round: typeof ev.round === 'number' ? ev.round : (this.latestState?.round ?? 0),
          winner: ev.winner ?? null,
          loser: ev.loser ?? null,
          summaryZh: redactSensitive(ev.summaryZh, this.bridge.secretToken),
          endingId: ev.endingId,
        },
        maxItems,
      );
      this.broadcastPanelSnapshot();
      void this.safePushEvent(buildRoundResultEvent(this.opts.timezone, ev, this.bridge.secretToken), DGR_EVENTS.roundResult.trigger);
      return;
    }

    if (this.isSilentSolverAutopilot()) {
      this.clearDebounceTimer();
      return;
    }

    if (this.isStrategyCommandAutopilot() && !ev.highPriority && ev.kind !== 'match_started') {
      this.clearDebounceTimer();
      return;
    }

    if (this.isPureModelAssist() && ev.kind === 'turn_advice') {
      this.clearDebounceTimer();
      return;
    }

    if (ev.kind === 'match_started' || ev.kind === 'rack_confirmed') {
      void this.safePushEvent(buildTableUpdateEvent(this.opts.timezone, ev, this.bridge.secretToken), 'piggyback');
      return;
    }

    const debounceMs = Math.trunc(
      resolveClampedNumber(this.opts.cfg.updateDebounceMs, DGR_DEFAULTS.updateDebounceMs, 0, 15000),
    );
    if (ev.highPriority || debounceMs === 0) {
      this.clearDebounceTimer();
      void this.safePushEvent(buildTableUpdateEvent(this.opts.timezone, ev, this.bridge.secretToken), DGR_EVENTS.tableUpdate.trigger);
      return;
    }

    this.pendingUpdateEvent = ev;
    if (!this.updateDebounceTimer) {
      this.updateDebounceTimer = setTimeout(() => {
        const queued = this.pendingUpdateEvent;
        this.pendingUpdateEvent = null;
        this.updateDebounceTimer = null;
        if (queued && (this.getEffectiveBridgeMode() === 'soul_takeover') === (queued.view === 'femme')) {
          void this.safePushEvent(
            buildTableUpdateEvent(this.opts.timezone, queued, this.bridge.secretToken),
            DGR_EVENTS.tableUpdate.trigger,
          );
        }
      }, debounceMs);
      this.updateDebounceTimer.unref();
    }
  }

  private canDecide(actor: DecisionRequestMessage['actor']): boolean {
    const mode = this.getEffectiveBridgeMode();
    return actor === 'femme' ? this.canJoin() && this.femmeEnabled :
      mode === 'pet_play' && this.opts.cfg.allowAutopilotInput === true && !this.autopilotPaused;
  }

  private matchesFemmeWindow(req: DecisionRequestMessage, board: StateMessage | null): boolean {
    if (!board?.femmeReady || board.currentActor !== 'femme' ||
        (req.round !== undefined && req.round !== board.round) || (req.turn !== undefined && req.turn !== board.turn)) return false;
    const cups = board.femmeCups;
    return !cups || req.legalActions.every(a => cups.some(c => !c.consumed && a.actionId === `drink:cup_${c.slot}`));
  }

  private handleModDecisionRequest(req: DecisionRequestMessage): void {
    if (this.seenTurns.has(req.turnToken)) return;
    this.seenTurns.set(req.turnToken, { actor: req.actor });
    if (this.seenTurns.size > 128) this.seenTurns.delete(this.seenTurns.keys().next().value!);
    if (!this.canDecide(req.actor)) {
      if (this.getEffectiveBridgeMode() === 'soul_takeover' && req.actor === 'player') return;
      const fallbackResp: DecisionResponseMessage = {
        type: 'decision_response',
        turnToken: req.turnToken,
        actionId: req.actor === 'femme' ? 'native' : req.fallbackActionId,
        line: '',
      };
      this.bridge.send(fallbackResp);
      return;
    }

    if (req.actor === 'femme') {
      const actions = req.legalActions.filter((a) => /^drink:cup_[012]$/.test(a.actionId));
      if (!this.matchesFemmeWindow(req, this.latestState) ||
          req.deadlineMs <= 0 || !actions.length || actions.length !== req.legalActions.length ||
          new Set(actions.map(a => a.actionId)).size !== actions.length) {
        this.bridge.send({ type: 'decision_response', turnToken: req.turnToken, actionId: 'native', line: '' });
        return;
      }
      req = { ...req, legalActions: actions.map(({ actionId }) => ({
        actionId, labelZh: ['左杯', '中杯', '右杯'][Number(actionId.slice(-1))]!,
      })).sort((a, b) => a.actionId.localeCompare(b.actionId)),
        solverTopK: [], recentEventsZh: undefined, fallbackActionId: 'native' };
    }
    const hideSolverHints = req.actor === 'player' && this.isPureModelAssist();
    if (hideSolverHints) {
      req = {
        ...req,
        legalActions: req.legalActions.slice().sort((a, b) => a.actionId.localeCompare(b.actionId)),
        solverTopK: [],
      };
    }
    this.clearPendingDecision();
    const now = Date.now();
    const legalIdSet = new Set(req.legalActions.map((a) => a.actionId));
    const isWaitForever =
      req.actor === 'player' && (req.waitForever === true || resolvePetTimeoutPolicy(this.opts.cfg.petTimeoutPolicy) === 'wait_forever');

    let effectiveDeadline = 0;
    let expiresAtMs = Number.POSITIVE_INFINITY;
    let timer: NodeJS.Timeout | null = null;

    if (!isWaitForever) {
      const hardMs = Math.trunc(
        resolveClampedNumber(this.opts.cfg.decisionHardDeadlineMs, DGR_DEFAULTS.decisionHardDeadlineMs, 1500, 30000),
      );
      effectiveDeadline = Math.max(1, Math.min(hardMs, req.deadlineMs || hardMs));
      expiresAtMs = now + effectiveDeadline;
      timer = setTimeout(() => {
        if (this.pendingDecision && this.pendingDecision.req.turnToken === req.turnToken) {
          this.pendingDecision = null;
          this.broadcastPanelSnapshot();
        }
      }, effectiveDeadline);
      timer.unref();
    }

    this.pendingDecision = {
      req,
      legalIdSet,
      receivedAtMs: now,
      expiresAtMs,
      submitted: false,
      timer,
    };

    this.broadcastPanelSnapshot();
    void this.safePushEvent(
      buildTurnPromptEvent(
        this.opts.timezone,
        { ...req, deadlineMs: effectiveDeadline, waitForever: isWaitForever },
        this.bridge.secretToken,
        { hideSolverHints },
      ),
      DGR_EVENTS.turnPrompt.trigger,
    );
  }

  private handleModDecisionAck(ack: DecisionAckMessage): void {
    const turn = this.seenTurns.get(ack.turnToken);
    if (!turn || turn.closed || (ack.actor && ack.actor !== turn.actor)) return;
    turn.closed = true;
    if ((this.getEffectiveBridgeMode() === 'soul_takeover') !== (turn.actor === 'femme')) return;
    if (turn.actor === 'femme') {
      const confirmed = ack.status === 'confirmed' && ack.ok === true && ack.fallbackUsed === false &&
        turn.submitted === ack.executedActionId;
      const status = ack.status === 'cancelled' || ack.status === 'rejected' ||
        (ack.status === 'fallback' && ack.fallbackUsed === true) ? ack.status : 'uncertain';
      ack = { type: 'decision_ack', actor: 'femme', turnToken: ack.turnToken, ok: confirmed,
        status: confirmed ? 'confirmed' : status, fallbackUsed: status === 'fallback',
        executedActionId: confirmed ? ack.executedActionId : '' };
    }
    this.lastDecisionAck = ack;
    if (ack.actor === 'femme') {
      const result = ack.status === 'confirmed' ? `已确认${ack.executedActionId}` :
        ack.fallbackUsed ? '已交回原版' : `未确认选杯（${ack.status ?? 'uncertain'}）`;
      this.report(`女主席 ${ack.turnToken}：${result}`);
    }
    if (this.pendingDecision && this.pendingDecision.req.turnToken === ack.turnToken) {
      this.clearPendingDecision();
    }
    this.broadcastPanelSnapshot();
  }

  private handleModPlayerVoice(voice: PlayerVoiceMessage): void {
    void this.safePushEvent(
      buildPlayerVoiceEvent(this.opts.timezone, voice, this.bridge.secretToken),
      DGR_EVENTS.playerVoice.trigger,
    );
  }

  private handleModRescueRequest(req: RescueRequestMessage): void {
    if (this.getEffectiveBridgeMode() === 'soul_takeover') return;
    if (this.isSilentSolverAutopilot()) {
      this.activeRescueToken = null;
      this.bridge.send({
        type: 'rescue_degrade',
        reasonZh: '全自动速刷静默模式：不向桌宠发送视觉救场请求（零 Token / 不阻塞桌宠），请查看画面或人工接管',
      });
      this.broadcastPanelSnapshot();
      return;
    }

    this.activeRescueToken = req.rescueToken;
    const supportsVision = this.supportsImageInput();

    if (!supportsVision) {
      // L3 Graceful Degrade: text-only model cannot inspect screenshots -> notify bridge to degrade cleanly
      this.activeRescueToken = null;
      this.bridge.send({
        type: 'rescue_degrade',
        reasonZh: '当前会话模型不支持图像输入，L2 视觉救场自动降级为 L3 参谋观战模式',
      });
      void this.safePushEvent(
        buildVisualRescueEvent(
          this.opts.timezone,
          req,
          undefined,
          '当前模型不支持图像输入，已自动降级为 L3 参谋观战，请真人查看游戏画面',
          this.bridge.secretToken,
        ),
        DGR_EVENTS.visualRescue.trigger,
      );
      return;
    }

    const blobs = decodeJpegToBlobs(
      req.screenshotBase64,
      `[游戏窗口截图 ${req.width ?? '?'}x${req.height ?? '?'} | ${req.phase ?? 'unknown'} | ${req.diagnosticZh}]`,
    );
    void this.safePushEvent(
      buildVisualRescueEvent(this.opts.timezone, req, blobs, undefined, this.bridge.secretToken),
      DGR_EVENTS.visualRescue.trigger,
    );
  }

  private handleModRescueResult(res: RescueResultMessage): void {
    const pending = this.pendingRescueCalls.get(res.requestId);
    if (pending) {
      clearTimeout(pending.timer);
      this.pendingRescueCalls.delete(res.requestId);
      pending.resolve(res);
    }
  }

  // ── 工具实现（单行紧凑回执 + 四态诚实 + 统一 failed: true）──────

  private async handleStateTool(args: Record<string, unknown>): Promise<ToolOutcome> {
    const details = args.details === true;
    if (!this.bridge.connected) {
      return {
        text: JSON.stringify({
          status: 'uncertain',
          connected: false,
          reason: '游戏探针或 Mod 尚未连接本地桥接端口。',
          lastAck: this.lastDecisionAck,
        }),
      };
    }

    this.syncRuntimeConfig();
    if (!this.latestState) {
      return {
        text: JSON.stringify({
          status: 'empty',
          connected: true,
          reason: '已连入游戏，暂未收到首帧盘面状态。',
        }),
      };
    }

    const s = this.latestState;
    if (this.getEffectiveBridgeMode() === 'soul_takeover') {
      const pending = this.pendingDecision?.req;
      const ready = s.femmeReady === true && this.canJoin();
      return { text: JSON.stringify({
        status: 'ok', connected: true, inMatch: s.inMatch, view: 'femme', ready, joined: this.femmeEnabled,
        round: s.round, turn: s.turn, phase: s.phase, currentActor: s.currentActor,
        playerDrunk: s.player ? `${s.player.drunk}/${s.player.cap}` : null,
        femmeDrunk: s.femme ? `${s.femme.drunk}/${s.femme.cap}` : null,
        famRuleGauge: s.famRuleGauge, rule: s.activeRule?.name, publicProofs: s.publicProofs, cups: s.femmeCups ?? [],
        pendingTurnToken: pending?.turnToken, legalActions: pending?.legalActions,
        lastAck: this.lastDecisionAck?.actor === 'femme' ? this.lastDecisionAck : undefined,
      }) };
    }
    const targetEnding = this.getEffectiveTargetEnding();
    const compactEndingPlan = formatCompactEndingPlan(s.endingPlan);
    const compactFocus = formatCompactUiFocus(s.uiFocus);
    const autopilotFields = {
      ...(this.latestHello?.capabilities?.inProcessNative === true ? { inProcessNative: true } : {}),
      ...(s.autopilotStatus && s.autopilotStatus !== 'idle' ? { autopilotStatus: s.autopilotStatus } : {}),
      ...(s.autopilotStatus && s.autopilotStatus !== 'idle' && s.autopilotDetailZh
        ? { autopilotDetail: s.autopilotDetailZh }
        : {}),
      ...(this.activeRescueToken ? { activeRescueToken: this.activeRescueToken } : {}),
      ...(compactFocus ? { uiFocus: compactFocus } : {}),
    };
    if (!s.inMatch) {
      if (s.exploration) {
        const exp = s.exploration;
        const pureModel = this.isPureModelAssist();
        const expTopK = pureModel
          ? []
          : (s.solverTopK ?? []).slice(0, 3).map((c) => ({
              rank: c.rank,
              actionId: c.actionId,
              labelZh: c.labelZh ?? c.actionId,
              winProb: c.winProb,
              riskTag: c.riskTag,
              reasonZh: c.reasonZh,
            }));
        const expPayload = {
          status: 'ok',
          connected: true,
          inMatch: false,
          phase: s.phase ?? 'bar_exploration',
          scene: s.sceneLabel ?? '酒吧探索',
          assistTier: this.getEffectiveSolverAssistLevel(),
          ...(pureModel ? { solverHidden: true } : {}),
          playerCoins: s.player?.coins ?? null,
          ...(targetEnding !== 'none' ? { targetEnding } : {}),
          ...(compactEndingPlan ? { endingPlan: compactEndingPlan } : {}),
          ...autopilotFields,
          exploration: {
            isWinSearch: exp.isWinSearch,
            remainingSearchCount: exp.remainingSearchCount,
            maxSearchCount: exp.maxSearchCount,
            gameLevel: exp.gameLevel,
            ...(exp.ownedKeyItems && exp.ownedKeyItems.length > 0 ? { ownedKeyItems: exp.ownedKeyItems } : {}),
            ...(typeof exp.ownedUniqueSoulCount === 'number' ? { ownedUniqueSoulCount: exp.ownedUniqueSoulCount } : {}),
            ...(typeof exp.ownedCursedSoulCount === 'number' && exp.ownedCursedSoulCount > 0
              ? { ownedCursedSoulCount: exp.ownedCursedSoulCount }
              : {}),
            ...(typeof exp.barDrinkUsed === 'boolean' ? { barDrinkUsed: exp.barDrinkUsed } : {}),
            ...(exp.famInRoom ? { famInRoom: true } : {}),
            ...(typeof exp.oneNightCount === 'number' && exp.oneNightCount > 0 ? { oneNightCount: exp.oneNightCount } : {}),
            ...(exp.lustSoulUnlocked ? { lustSoulUnlocked: true } : {}),
            ...(typeof exp.seenPaintingCount === 'number' && exp.seenPaintingCount > 0 ? { seenPaintingCount: exp.seenPaintingCount } : {}),
            ...(exp.tripDeathArmed ? { tripDeathArmed: true } : {}),
            ...(exp.isChallengeMode ? { isChallengeMode: true } : {}),
            ...(exp.advisories && exp.advisories.length > 0 ? { advisories: exp.advisories.slice(0, details ? 5 : 3) } : {}),
            ...(exp.activeSoulChoice
              ? {
                  activeSoulChoice: {
                    name: exp.activeSoulChoice.name,
                    soulKey: exp.activeSoulChoice.soulKey,
                    category: exp.activeSoulChoice.category,
                    coinCost: exp.activeSoulChoice.coinCost,
                    effect: exp.activeSoulChoice.effect,
                    canAcquire: exp.activeSoulChoice.canAcquire,
                    ...(exp.activeSoulChoice.isCursed ? { isCursed: true } : {}),
                    ...(exp.activeSoulChoice.isKeySoul ? { isKeySoul: true } : {}),
                    ...(exp.activeSoulChoice.spot ? { spot: exp.activeSoulChoice.spot } : {}),
                  },
                }
              : {}),
            radarEnabled: exp.radarEnabled,
            ...(exp.radarEnabled && exp.radarTargets && exp.radarTargets.length > 0
              ? {
                  radarTargets: exp.radarTargets.slice(0, details ? 8 : 4).map((t) => ({
                    spot: t.spot,
                    soulName: t.soulName,
                    ...(t.targetKind && t.targetKind !== 'soul' ? { targetKind: t.targetKind } : {}),
                    ...(t.hasMemo ? { hasMemo: true } : {}),
                    coinCost: t.coinCost,
                    priority: t.priority,
                    ...(t.isCursed ? { isCursed: true } : {}),
                    ...(t.isKeySoul ? { isKeySoul: true } : {}),
                    ...(t.reason ? { reason: t.reason } : {}),
                    ...(details ? { effect: t.effect } : {}),
                  })),
                }
              : {}),
          },
          ...(expTopK.length > 0 ? { solverTopK: expTopK } : {}),
        };
        return { text: truncateReceipt(JSON.stringify(expPayload)) };
      }

      return {
        text: JSON.stringify({
          status: 'ok',
          connected: true,
          inMatch: false,
          scene: s.sceneLabel ?? '局外界面',
          ...(targetEnding !== 'none' ? { targetEnding } : {}),
          ...(compactEndingPlan ? { endingPlan: compactEndingPlan } : {}),
          ...autopilotFields,
        }),
      };
    }

    const pureModel = this.isPureModelAssist();
    const effTier = this.getEffectiveSolverAssistLevel();
    const activeSolverTopK = pureModel ? [] : (this.pendingDecision?.req.solverTopK ?? s.solverTopK ?? []);
    const activeSolverSeat = pureModel ? null : (this.pendingDecision?.req.actor ?? s.solverSeat ?? null);
    const cupSummary = (s.cups ?? [])
      .filter((c) => !c.consumed)
      .map((c) => {
        const pos = c.label ?? (c.slot === 0 ? '左杯' : c.slot === 1 ? '中杯' : c.slot === 2 ? '右杯' : `第${c.slot + 1}杯`);
        if (pureModel) {
          const revealed = c.knowledgeSource === 'revealed' && typeof c.knownEffectiveProof === 'number';
          return {
            pos,
            state: revealed ? `${c.knownEffectiveProof}°(已验明)` : '未明',
            ...(revealed ? { knowledgeSource: 'revealed' as const } : {}),
            ...(typeof c.cupMultiplier === 'number' && c.cupMultiplier > 1 ? { cupMultiplier: c.cupMultiplier } : {}),
          };
        }
        const state =
          typeof c.knownEffectiveProof === 'number'
            ? c.knowledgeSource === 'revealed'
              ? `${c.knownEffectiveProof}°(已验明)`
              : c.knowledgeSource === 'deduced'
                ? `${c.knownEffectiveProof}°(推明,未翻)`
                : `${c.knownEffectiveProof}°(已明)`
            : c.proofDistribution && Object.keys(c.proofDistribution).length > 0
              ? Object.entries(c.proofDistribution)
                  .sort(([a], [b]) => Number(a) - Number(b))
                  .map(([deg, p]) => `${deg}°:${Math.round(p * 100)}%`)
                  .join('/')
              : '未明';
        return {
          pos,
          state,
          ...(c.knowledgeSource ? { knowledgeSource: c.knowledgeSource } : {}),
          ...(typeof c.cupMultiplier === 'number' && c.cupMultiplier > 1 ? { cupMultiplier: c.cupMultiplier } : {}),
          pBust: Number(c.playerBustProb.toFixed(2)),
          fBust: Number(c.femmeBustProb.toFixed(2)),
        };
      });

    const handGroups = new Map<
      string,
      {
        name: string;
        count: number;
        effect?: string;
        usable: boolean;
        coinCost?: number;
        blocked?: string;
        passive?: boolean;
        sealed?: boolean;
        faceDown?: boolean;
      }
    >();
    for (const t of s.player?.tricks ?? []) {
      const entry = {
        name: t.name,
        ...(t.rawDesc ? { effect: t.rawDesc } : {}),
        usable: t.usable,
        ...(t.coinCost > 0 ? { coinCost: t.coinCost } : {}),
        ...(t.denyReason ? { blocked: t.denyReason } : {}),
        ...(t.isPassive ? { passive: true } : {}),
        ...(t.isSealed ? { sealed: true } : {}),
        ...(t.isFaceDown ? { faceDown: true } : {}),
      };
      const key = JSON.stringify(entry);
      const existing = handGroups.get(key);
      if (existing) {
        existing.count += 1;
      } else {
        handGroups.set(key, { ...entry, count: 1 });
      }
    }
    const handSummary = [...handGroups.values()].map(({ count, ...rest }) =>
      count > 1 ? { ...rest, count } : rest,
    );

    const effMode = this.getEffectiveBridgeMode();
    const isAdvisorWatch = effMode === 'advisor_watch';
    const basePayload = {
      status: 'ok',
      connected: true,
      inMatch: true,
      assistTier: effTier,
      ...(pureModel ? { solverHidden: true } : {}),
      role: isAdvisorWatch
        ? pureModel
          ? '只读观战·L3纯模型（已隐藏求解器评分与概率）'
          : '只读陪玩参谋（站在玩家这边给建议，不扮演梵·醺儿）'
        : effMode === 'pet_play'
          ? pureModel
            ? '桌宠亲手玩·L3纯模型自主（已隐藏求解器评分与概率）'
            : '桌宠亲手玩（自主决策玩家侧动作）'
          : effMode === 'solver_autopilot'
            ? effTier === 'strategy_l1'
              ? 'L1 策略指挥（桌宠定路线，本地求解器执行具体步）'
              : '全自动速刷（本地求解器直推，桌宠负责解说与路线控制）'
            : '女主席选杯',
      ...(targetEnding !== 'none' ? { targetEnding } : {}),
      ...(compactEndingPlan ? { endingPlan: compactEndingPlan } : {}),
      ...autopilotFields,
      round: s.round ?? null,
      turn: s.turn ?? null,
      phase: s.phase ?? 'unknown',
      currentActor: s.currentActor ?? null,
      mySide: this.latestHello?.mySide ?? 'player',
      companionSide:
        effMode === 'advisor_watch'
          ? 'player_advisor'
          : effMode === 'pet_play' || effMode === 'solver_autopilot'
            ? 'player'
            : 'femme',
      playerDrunk: s.player ? `${s.player.drunk}/${s.player.cap}` : null,
      playerCoins: s.player ? s.player.coins : null,
      ...(s.player && typeof s.player.handLimit === 'number'
        ? {
            playerHandCapacity: `${(s.player.tricks ?? []).length}/${s.player.handLimit}${typeof s.player.soulHandLimitBonus === 'number' && s.player.soulHandLimitBonus !== 0 ? `(基础${s.player.baseHandLimit ?? s.player.handLimit - s.player.soulHandLimitBonus}${s.player.soulHandLimitBonus > 0 ? '+' : ''}${s.player.soulHandLimitBonus})` : ''}`,
          }
        : {}),
      ...(s.isDiscardMode
        ? {
            discardMode: {
              required: s.discardRequiredCount ?? 0,
              selected: s.discardSelectedCount ?? 0,
              ...(typeof s.player?.discardRewardCoinsPerCard === 'number' && s.player.discardRewardCoinsPerCard > 0
                ? { coinRewardPerCard: s.player.discardRewardCoinsPerCard }
                : {}),
            },
          }
        : {}),
      ...(s.player?.statuses && s.player.statuses.length > 0 ? { playerStatuses: s.player.statuses } : {}),
      femmeDrunk: s.femme ? `${s.femme.drunk}/${s.femme.cap}` : null,
      activeRule: s.activeRule
        ? `${s.activeRule.name}(度数×${s.activeRule.proofMultiplier}${s.activeRule.rawDesc ? `,${s.activeRule.rawDesc}` : ''})`
        : '常规规则',
      trickTaxCoinCost: s.trickTaxCoinCost ?? 0,
      ...(s.restrictions && s.restrictions.length > 0 ? { restrictions: s.restrictions } : {}),
      remainingEffectiveProofs: (s.remainingPool ?? []).map((b) => b.effectiveProof),
      ...(s.turnUsedTricks && s.turnUsedTricks.length > 0 ? { turnUsedTricks: s.turnUsedTricks } : {}),
      cupSummary,
      ...(s.rackPreview && s.rackPreview.bottles.length > 0
        ? {
            rackPreview: {
              bottles: s.rackPreview.bottles.map((b) => `${b.label ?? b.bottleId}(${b.effectiveProof >= 0 ? '+' : ''}${b.effectiveProof}°${b.isSpecial ? ',特酒' : ''})`),
              rerollCoinCost: s.rackPreview.rerollCoinCost,
              ...(typeof s.rackPreview.freeRerollsRemaining === 'number' && s.rackPreview.freeRerollsRemaining > 0
                ? { freeRerollsRemaining: s.rackPreview.freeRerollsRemaining }
                : {}),
              ...(typeof s.rackPreview.projectedCoinReward === 'number' && s.rackPreview.projectedCoinReward > 0
                ? { projectedCoinReward: s.rackPreview.projectedCoinReward }
                : {}),
              canReroll: s.rackPreview.canReroll,
            },
          }
        : {}),
      ...(s.ruleSuggestion
        ? {
            ruleSuggestion: {
              name: s.ruleSuggestion.name,
              ruleId: s.ruleSuggestion.ruleId,
              ...(s.ruleSuggestion.rawDesc ? { effect: s.ruleSuggestion.rawDesc } : {}),
              changeCoinCost: s.ruleSuggestion.changeCoinCost >= 0 ? s.ruleSuggestion.changeCoinCost : null,
              canChange: s.ruleSuggestion.canChange,
            },
          }
        : {}),
      ...(handSummary.length > 0 ? { handSummary } : {}),
      ...(pureModel
        ? {}
        : {
            solverSeat: activeSolverSeat,
            solverBaselineWinProb: s.solverBaselineWinProb ?? null,
            solverTopK: activeSolverTopK.slice(0, 3).map((c) => ({
              rank: c.rank,
              actionId: c.actionId,
              labelZh: c.labelZh ?? c.actionId,
              winProb: c.winProb,
              bustProb: c.immediateBustProb,
              riskTag: c.riskTag,
              reasonZh: c.reasonZh,
            })),
          }),
      pendingTurnToken: this.pendingDecision && !this.pendingDecision.submitted ? this.pendingDecision.req.turnToken : null,
    };

    if (!details) {
      return { text: truncateReceipt(JSON.stringify(basePayload)) };
    }

    const fullPayload = {
      ...basePayload,
      playerTricks: s.player?.tricks ?? [],
      femmeTricks: s.femme?.tricks ?? [],
      cups: pureModel
        ? (s.cups ?? []).map((c) => ({
            slot: c.slot,
            ...(c.label ? { label: c.label } : {}),
            consumed: c.consumed,
            knownEffectiveProof: c.knowledgeSource === 'revealed' ? c.knownEffectiveProof : null,
            ...(c.knowledgeSource === 'revealed' ? { knowledgeSource: 'revealed' as const } : {}),
            ...(typeof c.cupMultiplier === 'number' && c.cupMultiplier > 1 ? { cupMultiplier: c.cupMultiplier } : {}),
          }))
        : (s.cups ?? []),
      ...(pureModel ? {} : { solverTopK: activeSolverTopK }),
      legalActions: this.pendingDecision?.req.legalActions ?? [],
    };
    return { text: truncateReceipt(JSON.stringify(fullPayload)) };
  }

  private async handleActTool(args: Record<string, unknown>): Promise<ToolOutcome> {
    const effMode = this.getEffectiveBridgeMode();
    if (effMode === 'soul_takeover') {
      if (this.opts.cfg.allowModelAct !== true) {
        return { text: '动作提交未启用：worlds.dgr.allowModelAct 当前为 false。', failed: true };
      }
    } else if (effMode === 'pet_play') {
      if (this.opts.cfg.allowAutopilotInput !== true) {
        return { text: '动作提交未启用：worlds.dgr.allowAutopilotInput 当前为 false。', failed: true };
      }
    } else {
      return { text: `动作提交未启用：当前协作模式为 ${effMode}。`, failed: true };
    }
    if (!this.bridge.connected) {
      return { text: '游戏 Mod 未连接，无法提交酒桌动作。', failed: true };
    }

    const turnToken = typeof args.turnToken === 'string' ? args.turnToken.trim() : '';
    let actionId = typeof args.actionId === 'string' ? args.actionId.trim() : '';
    const pending = this.pendingDecision;

    const expired = pending !== null && Date.now() >= pending.expiresAtMs;
    if (!pending || pending.submitted || expired || pending.req.turnToken !== turnToken || !this.canDecide(pending.req.actor)) {
      return {
        text: '席位或令牌无效，未提交动作。',
        failed: true,
      };
    }

    // Older player bridges name the same left button rule:change. Send only the advertised spelling.
    if (pending.req.actor === 'player' && (!pending.req.phase || pending.req.phase === 'femme_rule_reveal') &&
        !pending.legalIdSet.has(actionId)) {
      const alias = actionId === 'rule:reroll' ? 'rule:change' : actionId === 'rule:change' ? 'rule:reroll' : null;
      if (alias && pending.legalIdSet.has(alias)) actionId = alias;
    }
    if (!pending.legalIdSet.has(actionId)) {
      const allowed = pending.req.legalActions.map((a) => a.actionId).join(', ');
      return {
        text: `非法动作ID「${sanitizeLine(actionId)}」不在本回合白名单内。合法动作:[${allowed}]。`,
        failed: true,
      };
    }

    this.syncRuntimeConfig();
    const subtitle = args.line ? this.subtitles.prepare(args.line,
      this.latestHello?.capabilities?.inGameSubtitle === true, this.bridge.secretToken) : undefined;
    const resp: DecisionResponseMessage = {
      type: 'decision_response',
      turnToken,
      actionId,
      ...(args.emotionTag !== undefined ? { emotionTag: parseEmotionTag(args.emotionTag) } : {}),
      ...(typeof subtitle === 'object' ? subtitle : { line: '' }),
    };

    const sent = this.bridge.send(resp);
    if (!sent) {
      return { text: '向游戏 Mod 发送动作帧失败，连接已中断。', failed: true };
    }

    pending.submitted = true;
    const turn = this.seenTurns.get(turnToken);
    if (turn) turn.submitted = actionId;
    this.clearPendingDecision();
    this.broadcastPanelSnapshot();
    if (resp.requestId) this.subtitles.sent(resp.requestId);
    return {
      text: JSON.stringify({
        status: 'sent',
        turnToken,
        actionId,
        subtitle: resp.requestId ? { requestId: resp.requestId, status: 'sent' } : subtitle,
      }),
    };
  }

  private async handleSayTool(args: Record<string, unknown>): Promise<ToolOutcome> {
    if (this.opts.cfg.allowModelSpeak !== true) {
      return { text: '局内发言未启用：worlds.dgr.allowModelSpeak 当前为 false。', failed: true };
    }
    if (!this.bridge.connected) {
      return { text: '游戏 Mod 未连接，无法发送局内短句。', failed: true };
    }

    this.syncRuntimeConfig();
    const subtitle = this.subtitles.prepare(args.line, this.latestHello?.capabilities?.inGameSubtitle === true,
      this.bridge.secretToken);
    if (typeof subtitle === 'string') return { text: subtitle, failed: true };
    const cmd: SayCommandMessage = { type: 'say_command', ...subtitle,
      ...(args.emotionTag !== undefined ? { emotionTag: parseEmotionTag(args.emotionTag) } : {}) };
    if (!this.bridge.send(cmd)) {
      return { text: '发送局内短句失败，连接已中断。', failed: true };
    }

    return new Promise<ToolOutcome>((resolve) => this.subtitles.sent(cmd.requestId, resolve));
  }

  private async handleHistoryTool(args: Record<string, unknown>): Promise<ToolOutcome> {
    const limit = Math.trunc(resolveClampedNumber(args.limit, 10, 1, 50));
    const offset = Math.trunc(resolveClampedNumber(args.offset, 0, 0, 10000));
    const { total, items } = this.history.list({ limit, offset });

    if (total === 0) {
      return {
        text: JSON.stringify({ status: 'empty', total: 0, shown: 0, offset, hasMore: false, nextOffset: null, items: [] }),
      };
    }

    const packed: typeof items = [];
    for (const item of items) {
      packed.push(item);
      const probe = JSON.stringify({
        status: 'ok',
        total,
        shown: packed.length,
        offset,
        hasMore: offset + packed.length < total,
        nextOffset: offset + packed.length < total ? offset + packed.length : null,
        items: packed,
      });
      if (probe.length > MAX_RECEIPT_CHARS && packed.length > 1) {
        packed.pop();
        break;
      }
    }

    const hasMore = offset + packed.length < total;
    return {
      text: JSON.stringify({
        status: 'ok',
        total,
        shown: packed.length,
        offset,
        hasMore,
        nextOffset: hasMore ? offset + packed.length : null,
        items: packed,
      }),
    };
  }

  private async handleAutopilotTool(args: Record<string, unknown>): Promise<ToolOutcome> {
    if (args.femmeEnabled !== undefined) {
      if (typeof args.femmeEnabled !== 'boolean' || Object.keys(args).length !== 1) {
        return { text: '请单独提供布尔值 femmeEnabled。', failed: true };
      }
      if (this.getEffectiveBridgeMode() !== 'soul_takeover') {
        return { text: '当前未启用女主席位。', failed: true };
      }
      if (args.femmeEnabled && (!this.bridge.connected || !this.canJoin() ||
          this.latestState?.view !== 'femme' || !this.latestState.inMatch || !this.latestState.femmeReady)) {
        return { text: '女主席尚不可用、已暂停或未授权。', failed: true };
      }
      this.femmeEnabled = args.femmeEnabled;
      this.offeredSeat = true;
      this.syncRuntimeConfig(true);
      return { text: this.femmeEnabled ? '已申请参与女主选杯，等待原版选杯窗口。' : '已退出女主选杯。' };
    }
    if (this.getEffectiveBridgeMode() === 'soul_takeover') {
      return { text: '玩家席由用户控制。接受或退出女主选杯用 femmeEnabled=true/false。', failed: true };
    }
    const hwAuthorized = this.opts.cfg.allowAutopilotInput === true;
    let updatedTarget = false;
    let blockedHardwareSwitch = false;
    let requestedMode: BridgeMode | null = null;

    if (args.targetEnding !== undefined) {
      if (typeof args.targetEnding !== 'string') {
        return { text: '参数错误：targetEnding 必须为字符串。', failed: true };
      }
      const raw = args.targetEnding.trim();
      const matched = TARGET_ENDING_IDS.find((id) => id.toLowerCase() === raw.toLowerCase());
      if (!matched) {
        return {
          text: `无效的 targetEnding「${sanitizeLine(raw)}」。合法值：${TARGET_ENDING_IDS.join(', ')}。`,
          failed: true,
        };
      }
      this.lastObservedCfgTargetEnding = resolveTargetEnding(this.opts.cfg.targetEnding);
      this.runtimeTargetEndingOverride = matched;
      updatedTarget = true;
    }

    if (args.mode !== undefined) {
      if (args.mode !== 'advisor_watch' && args.mode !== 'pet_play' && args.mode !== 'solver_autopilot') {
        return { text: '参数错误：mode 仅支持 advisor_watch / pet_play / solver_autopilot。', failed: true };
      }
      requestedMode = args.mode;
      if ((args.mode === 'pet_play' || args.mode === 'solver_autopilot') && !hwAuthorized) {
        blockedHardwareSwitch = true;
      } else {
        this.lastObservedCfgBridgeMode = resolveBridgeMode(this.opts.cfg.bridgeMode);
        this.runtimeModeOverride = args.mode;
      }
    }

    if (args.paused !== undefined) {
      if (typeof args.paused !== 'boolean') {
        return { text: '参数错误：paused 必须为布尔值。', failed: true };
      }
      this.autopilotPaused = args.paused;
    }

    this.syncRuntimeConfig(true);
    this.broadcastPanelSnapshot();

    if (blockedHardwareSwitch && !updatedTarget && args.paused === undefined) {
      return {
        text: `硬件自动操作总锁（worlds.dgr.allowAutopilotInput）当前为 false，仅限用户手动开启；无法切换到 ${requestedMode}，当前保持只读参谋模式。`,
        failed: true,
      };
    }

    const effectiveTarget = this.getEffectiveTargetEnding();
    const effectiveMode = this.getEffectiveBridgeMode();
    return {
      text: JSON.stringify({
        status: 'ok',
        connected: this.bridge.connected,
        effectiveMode,
        targetEnding: effectiveTarget,
        targetEndingNameZh: ENDING_LABEL_ZH[effectiveTarget],
        hardwareInputAuthorized: hwAuthorized,
        petTimeoutPolicy: resolvePetTimeoutPolicy(this.opts.cfg.petTimeoutPolicy),
        pauseBeforeEndingChoice: this.opts.cfg.pauseBeforeEndingChoice === true,
        paused: this.autopilotPaused,
        ...(blockedHardwareSwitch
          ? {
              note: `目标结局已切换为 ${effectiveTarget}(${ENDING_LABEL_ZH[effectiveTarget]})；因硬件自动操作总锁未开启，当前以参谋指路模式生效（未启用 ${requestedMode} 自动键鼠输入）。`,
            }
          : !hwAuthorized && effectiveTarget !== 'none'
            ? {
                note: `目标结局路线已生效(${effectiveTarget} ${ENDING_LABEL_ZH[effectiveTarget]})；硬件自动输入锁未开启，当前在参谋模式下按此结局实时指路。`,
              }
            : {}),
      }),
    };
  }

  private async handleScreenRescueTool(args: Record<string, unknown>): Promise<ToolOutcome> {
    if (this.getEffectiveBridgeMode() === 'soul_takeover') {
      return { text: '女主席不可读取或操作玩家画面。', failed: true };
    }
    if (!isRescueActionId(args.action)) {
      return {
        text: `参数错误：action 必须为 ${RESCUE_ACTION_IDS.join(' / ')} 之一。`,
        failed: true,
      };
    }
    const action = args.action.trim().toLowerCase() as RescueActionId;

    if (!this.bridge.connected) {
      return { text: '游戏探针未连接，无法截取游戏画面或执行视觉救场动作。', failed: true };
    }

    const showGrid = args.showGrid !== false;
    const reasonZh = sanitizeLine(args.reasonZh);
    const providedToken = typeof args.rescueToken === 'string' ? args.rescueToken.trim() : '';
    const inActiveRescue =
      this.activeRescueToken !== null || this.latestState?.autopilotStatus === 'visual_rescue';

    if (action === 'capture') {
      const now = Date.now();
      if (!inActiveRescue && now - this.lastManualCaptureAtMs < MANUAL_CAPTURE_COOLDOWN_MS) {
        const waitSec = ((MANUAL_CAPTURE_COOLDOWN_MS - (now - this.lastManualCaptureAtMs)) / 1000).toFixed(1);
        return { text: `只读截屏冷却中（限频 3 秒/次），请在 ${waitSec} 秒后再试。`, failed: true };
      }
    }

    let key: RescueKeyId | undefined;
    let durationMs: number | undefined;
    let deltaYaw: number | undefined;
    let deltaPitch: number | undefined;
    let nx: number | undefined;
    let ny: number | undefined;

    if (action !== 'capture' && action !== 'give_up_to_human') {
      // Guardrail #1: Dual-Lock hardware input authorization required for all physical action primitives
      if (this.opts.cfg.allowAutopilotInput !== true) {
        return {
          text: '硬件自动操作总锁（worlds.dgr.allowAutopilotInput）当前为 false，严禁执行救场键鼠操作；仅允许只读 capture 截屏或 give_up_to_human。',
          failed: true,
        };
      }

      if (action === 'press_key' || action === 'hold_move') {
        if (!isRescueKeyId(args.key)) {
          return { text: `参数错误：key 必须为 ${RESCUE_KEY_IDS.join(' / ')} 之一。`, failed: true };
        }
        key = args.key.trim().toLowerCase() as RescueKeyId;
        if (action === 'hold_move' && key !== 'w' && key !== 'a' && key !== 's' && key !== 'd') {
          return { text: '参数错误：hold_move 仅允许 w / a / s / d 方向键。', failed: true };
        }
        if (action === 'hold_move') {
          durationMs = Math.trunc(resolveClampedNumber(args.durationMs, 350, 100, 1200));
        }
      } else if (action === 'turn_view') {
        deltaYaw = resolveClampedNumber(args.deltaYaw, 0, -90, 90);
        deltaPitch = resolveClampedNumber(args.deltaPitch, 0, -45, 45);
      } else if (action === 'click_norm') {
        if (typeof args.nx !== 'number' || typeof args.ny !== 'number' || !Number.isFinite(args.nx) || !Number.isFinite(args.ny)) {
          return { text: '参数错误：click_norm 必须提供数值坐标 nx、ny（范围 0.02~0.98）。', failed: true };
        }
        nx = resolveClampedNumber(args.nx, 0.5, 0.02, 0.98);
        ny = resolveClampedNumber(args.ny, 0.5, 0.02, 0.98);
      }

      // Guardrail #5: Hard block SettingConfirmDialog (Save Reset) even during L2 Visual Rescue!
      const uf = this.latestState?.uiFocus;
      if (uf?.isDangerSaveResetModal === true || uf?.isSettingConfirmModalOpen === true) {
        const isSafeTabCancel = action === 'press_key' && key === 'tab';
        if (!isSafeTabCancel) {
          return {
            text: '检测到系统设置/重置确认弹窗(SettingConfirmDialog)，触发第5道安全护栏硬阻断！仅允许 press_key(tab) 取消或 give_up_to_human 交回真人。',
            failed: true,
          };
        }
      }

      if (this.activeRescueToken && providedToken && providedToken !== this.activeRescueToken) {
        return {
          text: '视觉救场令牌已过期或不匹配，请先 capture 确认最新画面。',
          failed: true,
        };
      }
    }

    const requestId = `rsc_cmd_${++this.rescueRequestSeq}_${Date.now()}`;
    const cmd: RescueCommandMessage = {
      type: 'rescue_command',
      requestId,
      action,
      ...(providedToken || this.activeRescueToken ? { rescueToken: providedToken || this.activeRescueToken || undefined } : {}),
      ...(key ? { key } : {}),
      ...(durationMs !== undefined ? { durationMs } : {}),
      ...(deltaYaw !== undefined ? { deltaYaw } : {}),
      ...(deltaPitch !== undefined ? { deltaPitch } : {}),
      ...(nx !== undefined ? { nx } : {}),
      ...(ny !== undefined ? { ny } : {}),
      showGrid,
      ...(reasonZh ? { reasonZh } : {}),
    };

    const resPromise = new Promise<RescueResultMessage>((resolve) => {
      const timer = setTimeout(() => {
        this.pendingRescueCalls.delete(requestId);
        resolve({
          type: 'rescue_result',
          requestId,
          ok: false,
          action,
          detailZh: '等待探针回传截屏/救场结果超时（5.5 秒），请确认游戏窗口未卡死。',
          errorCode: 'timeout',
        });
      }, RESCUE_COMMAND_TIMEOUT_MS);
      timer.unref();
      this.pendingRescueCalls.set(requestId, { resolve, timer });
    });

    if (!this.bridge.send(cmd)) {
      const pending = this.pendingRescueCalls.get(requestId);
      if (pending) {
        clearTimeout(pending.timer);
        this.pendingRescueCalls.delete(requestId);
      }
      return { text: '向游戏探针发送救场指令失败，连接已中断。', failed: true };
    }

    const res = await resPromise;
    if (this.getEffectiveBridgeMode() === 'soul_takeover') {
      return { text: '女主席不可读取玩家画面。', failed: true };
    }

    if (action === 'capture' && res.ok) {
      this.lastManualCaptureAtMs = Date.now();
    }
    if (action === 'give_up_to_human') {
      this.activeRescueToken = null;
    } else if (res.rescueToken) {
      this.activeRescueToken = res.rescueToken;
    } else if (res.status && res.status !== 'visual_rescue') {
      this.activeRescueToken = null;
    }

    const supportsVision = this.supportsImageInput();
    const blobs =
      supportsVision && res.screenshotBase64
        ? decodeJpegToBlobs(
            res.screenshotBase64,
            `[游戏窗口截图 ${res.width ?? '?'}x${res.height ?? '?'} | ${res.action} | ${res.detailZh}]`,
          )
        : undefined;

    const receiptPayload = {
      status: res.ok ? 'ok' : 'error',
      action: res.action,
      ...(res.rescueToken ? { rescueToken: res.rescueToken } : {}),
      ...(res.status ? { autopilotStatus: res.status } : {}),
      detail: redactSensitive(res.detailZh, this.bridge.secretToken),
      ...(typeof res.stepsUsed === 'number' && typeof res.maxSteps === 'number'
        ? { steps: `${res.stepsUsed}/${res.maxSteps}` }
        : {}),
      ...(res.width && res.height ? { imageSize: `${res.width}x${res.height}` } : {}),
      ...(res.captureMethod ? { captureMethod: res.captureMethod } : {}),
      ...(res.phase ? { phase: res.phase } : {}),
      ...(formatCompactUiFocus(res.uiFocus) ? { uiFocus: formatCompactUiFocus(res.uiFocus) } : {}),
      ...(res.screenshotBase64 && !supportsVision
        ? { visionNote: '当前会话模型不支持图像输入，已省略图片附件并仅返回结构化状态。' }
        : {}),
      ...(res.errorCode ? { errorCode: res.errorCode } : {}),
    };

    return {
      text: truncateReceipt(JSON.stringify(receiptPayload)),
      ...(blobs && blobs.length > 0 ? { blobs } : {}),
      ...(res.ok ? {} : { failed: true }),
    };
  }

  // ── 内部清理与安全推送 ──────────────────────────────────────────

  private supportsImageInput(): boolean {
    const facts = this.host?.modelFacts;
    if (!facts || typeof facts.accepts !== 'function') return true;
    try {
      return facts.accepts('image/jpeg');
    } catch {
      return true;
    }
  }

  private clearPendingDecision(): void {
    if (this.pendingDecision) {
      if (this.pendingDecision.timer) {
        clearTimeout(this.pendingDecision.timer);
      }
      this.pendingDecision = null;
    }
  }

  private failAllPendingRescueCalls(reasonZh: string): void {
    for (const [reqId, pending] of this.pendingRescueCalls.entries()) {
      clearTimeout(pending.timer);
      pending.resolve({
        type: 'rescue_result',
        requestId: reqId,
        ok: false,
        action: 'unknown',
        detailZh: reasonZh,
        errorCode: 'disconnected',
      });
    }
    this.pendingRescueCalls.clear();
  }

  private clearDebounceTimer(): void {
    if (this.updateDebounceTimer) {
      clearTimeout(this.updateDebounceTimer);
      this.updateDebounceTimer = null;
    }
    this.pendingUpdateEvent = null;
  }

  private clearPanelBroadcastTimer(): void {
    if (this.panelBroadcastTimer) {
      clearTimeout(this.panelBroadcastTimer);
      this.panelBroadcastTimer = null;
    }
  }

  private persistConfigPatch(patch: Partial<DgrConfigSection>): void {
    Object.assign(this.opts.cfg, patch);
    try {
      this.opts.persist?.(patch);
    } catch (err) {
      this.host?.log.warn(`[dgr] persist config patch failed: ${err instanceof Error ? err.message : String(err)}`);
    }
  }

  private async refreshInstall(lang: 'zh' | 'en' = this.lastLanguage): Promise<DgrInProcessInstallStatus> {
    const status = await inspectInProcessBridge({
      packageDir: this.extensionDir,
      configuredDir: typeof this.opts.cfg.gameDir === 'string' ? this.opts.cfg.gameDir : '',
      deps: this.opts.steamDeps,
      lang,
    });
    this.lastInstall = status;
    return status;
  }

  private buildFemmeDiagnostic(): DgrFemmeDiagnosticSnapshot {
    const speakEnabled = this.opts.cfg.allowModelSpeak === true;
    const lastAckStatus = this.lastDecisionAck?.actor === 'femme' ? (this.lastDecisionAck.status ?? null) : null;
    if (this.getEffectiveBridgeMode() !== 'soul_takeover') {
      return { code: 'inactive_mode', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
    }
    if (!this.bridge.connected) {
      return { code: 'disconnected', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
    }
    if (this.latestHello?.capabilities?.femmeTakeover !== true) {
      return { code: 'no_capability', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
    }
    if (this.autopilotPaused) {
      return { code: 'paused', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
    }
    if (this.opts.cfg.allowModelAct !== true) {
      return { code: 'act_disabled', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
    }
    if (!this.latestState || this.latestState.view !== 'femme' || !this.latestState.inMatch || !this.latestState.femmeReady) {
      return { code: 'not_in_match', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
    }
    if (this.pendingDecision && !this.pendingDecision.submitted && this.pendingDecision.req.actor === 'femme') {
      return { code: 'deciding', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
    }
    if (this.femmeEnabled) {
      return { code: 'joined_waiting_window', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
    }
    return { code: 'waiting_pet_opt_in', offeredSeat: this.offeredSeat, speakEnabled, lastAckStatus };
  }

  private buildPanelSnapshot(install: DgrInProcessInstallStatus): DgrPanelSnapshot {
    const recent = this.history.list({ limit: 10, offset: 0 });
    const femme = this.getEffectiveBridgeMode() === 'soul_takeover';
    const pending = this.pendingDecision && !this.pendingDecision.submitted && this.canDecide(this.pendingDecision.req.actor)
      ? this.pendingDecision : null;
    const isWaitForever = pending ? !Number.isFinite(pending.expiresAtMs) : false;
    const rawSpeaker = typeof this.opts.cfg.speakerName === 'string' ? sanitizeLine(this.opts.cfg.speakerName, MAX_SPEAKER_LENGTH) : '';
    return {
      connected: this.bridge.connected,
      bridgeRunning: this.bridge.isRunning,
      bridgePort: this.bridge.currentPort,
      modVersion: this.latestHello?.modVersion ?? null,
      gameVersion: this.latestHello?.gameVersion ?? null,
      capabilities: this.latestHello?.capabilities ? { ...this.latestHello.capabilities } : {},
      install: {
        status: install.status,
        gameDir: install.gameDir,
        binDir: install.binDir,
        detectedSource: install.detectedSource,
        primaryExeName: install.primaryExeName,
        gameRunning: install.gameRunning,
        bridgeBuilt: install.bridgeBuilt,
        hasForeignVersionDll: install.hasForeignVersionDll,
        hasForeignBackup: install.hasForeignBackup,
        installedVersion: install.installedVersion,
        bundledVersion: install.bundledVersion,
        managedFiles: [...install.managedFiles],
        note: install.note,
      },
      config: {
        gameDir: typeof this.opts.cfg.gameDir === 'string' ? this.opts.cfg.gameDir : '',
        bridgeBackend: this.lockedBridgeBackend,
        bridgeMode: resolveBridgeMode(this.opts.cfg.bridgeMode),
        effectiveBridgeMode: this.getEffectiveBridgeMode(),
        solverAssistLevel: resolveSolverAssistLevel(this.opts.cfg.solverAssistLevel),
        effectiveSolverAssistLevel: this.getEffectiveSolverAssistLevel(),
        personaMode: resolvePersonaMode(this.opts.cfg.personaMode),
        speakerName: rawSpeaker || DGR_DEFAULTS.speakerName,
        targetEnding: resolveTargetEnding(this.opts.cfg.targetEnding),
        effectiveTargetEnding: this.getEffectiveTargetEnding(),
        allowModelAct: this.opts.cfg.allowModelAct === true,
        allowModelSpeak: this.opts.cfg.allowModelSpeak === true,
        femmeEnabled: this.femmeEnabled && this.canJoin(),
        allowAutopilotInput: this.opts.cfg.allowAutopilotInput === true,
        autopilotPaused: this.autopilotPaused,
        petTimeoutPolicy: resolvePetTimeoutPolicy(this.opts.cfg.petTimeoutPolicy),
        decisionSoftDeadlineMs: Math.trunc(
          resolveClampedNumber(this.opts.cfg.decisionSoftDeadlineMs, DGR_DEFAULTS.decisionSoftDeadlineMs, 1000, 20000),
        ),
        decisionHardDeadlineMs: Math.trunc(
          resolveClampedNumber(this.opts.cfg.decisionHardDeadlineMs, DGR_DEFAULTS.decisionHardDeadlineMs, 1500, 30000),
        ),
        sayCooldownSec: resolveClampedNumber(this.opts.cfg.sayCooldownSec, DGR_DEFAULTS.sayCooldownSec, 0, 120),
        updateDebounceMs: Math.trunc(
          resolveClampedNumber(this.opts.cfg.updateDebounceMs, DGR_DEFAULTS.updateDebounceMs, 0, 15000),
        ),
        enableSearchRadar: this.opts.cfg.enableSearchRadar === true,
        pauseBeforeEndingChoice: this.opts.cfg.pauseBeforeEndingChoice === true,
        enableVisualRescue: this.opts.cfg.enableVisualRescue !== false,
        maxRescueSteps: Math.trunc(resolveClampedNumber(this.opts.cfg.maxRescueSteps, DGR_DEFAULTS.maxRescueSteps, 1, 10)),
        emergencyStopHotkey: resolveEmergencyStopHotkey(this.opts.cfg.emergencyStopHotkey),
        timeDilation: resolveTimeDilation(this.opts.cfg.timeDilation),
        enableFastSkip: this.opts.cfg.enableFastSkip === true,
        autoLaunchProbe: this.lockedAutoLaunchProbe,
        maxHistoryItems: Math.trunc(resolveClampedNumber(this.opts.cfg.maxHistoryItems, DGR_DEFAULTS.maxHistoryItems, 10, 500)),
      },
      femmeDiagnostic: this.buildFemmeDiagnostic(),
      state: (this.latestState?.view === 'femme') === femme ? this.latestState : null,
      pendingDecision: pending
        ? {
            turnToken: pending.req.turnToken,
            actor: pending.req.actor,
            phase: pending.req.phase,
            waitForever: isWaitForever,
            deadlineMs: isWaitForever ? 0 : Math.max(0, pending.expiresAtMs - Date.now()),
            legalCount: pending.req.legalActions.length,
            fallbackActionId: pending.req.fallbackActionId,
          }
        : null,
      lastDecisionAck: (this.lastDecisionAck?.actor === 'femme') === femme ? this.lastDecisionAck : null,
      activeRescueToken: femme ? null : this.activeRescueToken,
      historyTotal: recent.total,
      recentHistory: recent.items,
    };
  }

  private broadcastPanelSnapshot(install?: DgrInProcessInstallStatus, immediate = true): void {
    if (this.panelSockets.size === 0) return;
    if (!install && !this.lastInstall) {
      void this.refreshInstall()
        .then((st) => this.broadcastPanelSnapshot(st, true))
        .catch(() => undefined);
      return;
    }

    const sendNow = (inst: DgrInProcessInstallStatus): void => {
      this.clearPanelBroadcastTimer();
      this.lastPanelBroadcastAtMs = Date.now();
      const frame = JSON.stringify({ type: 'snapshot', snapshot: this.buildPanelSnapshot(inst) });
      for (const sock of this.panelSockets) {
        if (!sock.open) continue;
        try {
          sock.send(frame);
        } catch {
          // ignore closed socket
        }
      }
    };

    const resolvedInstall = install ?? this.lastInstall!;
    if (immediate) {
      sendNow(resolvedInstall);
      return;
    }

    const elapsed = Date.now() - this.lastPanelBroadcastAtMs;
    if (elapsed >= PANEL_BROADCAST_MIN_INTERVAL_MS) {
      sendNow(resolvedInstall);
      return;
    }
    if (!this.panelBroadcastTimer) {
      this.panelBroadcastTimer = setTimeout(() => {
        this.panelBroadcastTimer = null;
        if (this.panelSockets.size > 0 && this.lastInstall) {
          sendNow(this.lastInstall);
        }
      }, PANEL_BROADCAST_MIN_INTERVAL_MS - elapsed);
      this.panelBroadcastTimer.unref();
    }
  }

  private async handlePanelInvoke(panel: string, method: string, args: unknown[]): Promise<unknown> {
    if (panel !== 'home') {
      throw new Error(`Unknown panel: ${panel}`);
    }
    const lang = this.lastLanguage;
    const isEn = lang === 'en';

    switch (method) {
      case 'state': {
        const install = await this.refreshInstall(lang);
        return this.buildPanelSnapshot(install);
      }

      case 'detectSteam': {
        const clearConfigured = Boolean(args[0]);
        if (clearConfigured && this.opts.cfg.gameDir) {
          this.persistConfigPatch({ gameDir: '' });
        }
        const install = await this.refreshInstall(lang);
        this.broadcastPanelSnapshot(install, true);
        return {
          ok: Boolean(install.gameDir),
          message: install.note,
          state: this.buildPanelSnapshot(install),
        };
      }

      case 'setGameDir': {
        const dir = typeof args[0] === 'string' ? args[0].trim() : '';
        this.persistConfigPatch({ gameDir: dir });
        const install = await this.refreshInstall(lang);
        this.broadcastPanelSnapshot(install, true);
        return {
          ok: install.status !== 'invalid_game_dir',
          message: install.note,
          state: this.buildPanelSnapshot(install),
        };
      }

      case 'install': {
        const res = await installInProcessBridge({
          packageDir: this.extensionDir,
          configuredDir: typeof this.opts.cfg.gameDir === 'string' ? this.opts.cfg.gameDir : '',
          deps: this.opts.steamDeps,
          lang,
        });
        this.lastInstall = res.install;
        this.broadcastPanelSnapshot(res.install, true);
        return {
          ok: res.ok,
          message: res.message,
          state: this.buildPanelSnapshot(res.install),
        };
      }

      case 'uninstall': {
        const res = await uninstallInProcessBridge({
          packageDir: this.extensionDir,
          configuredDir: typeof this.opts.cfg.gameDir === 'string' ? this.opts.cfg.gameDir : '',
          deps: this.opts.steamDeps,
          lang,
        });
        this.lastInstall = res.install;
        this.broadcastPanelSnapshot(res.install, true);
        return {
          ok: res.ok,
          message: res.message,
          state: this.buildPanelSnapshot(res.install),
        };
      }

      case 'setQuickParams': {
        const raw = args[0];
        if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
          throw new Error(isEn ? 'Invalid parameter payload.' : '参数格式无效。');
        }
        const input = raw as Record<string, unknown>;
        const patch: Partial<DgrConfigSection> = {};

        if (input.bridgeMode !== undefined) {
          const mode = resolveBridgeMode(input.bridgeMode);
          patch.bridgeMode = mode;
          this.lastObservedCfgBridgeMode = mode;
          this.runtimeModeOverride = null;
        }
        if (input.solverAssistLevel !== undefined) {
          patch.solverAssistLevel = resolveSolverAssistLevel(input.solverAssistLevel);
        }
        if (input.personaMode !== undefined) {
          patch.personaMode = resolvePersonaMode(input.personaMode);
        }
        if (input.petTimeoutPolicy !== undefined) {
          patch.petTimeoutPolicy = resolvePetTimeoutPolicy(input.petTimeoutPolicy);
        }
        if (typeof input.allowModelAct === 'boolean') {
          patch.allowModelAct = input.allowModelAct;
        }
        if (typeof input.allowModelSpeak === 'boolean') {
          patch.allowModelSpeak = input.allowModelSpeak;
        }
        if (typeof input.speakerName === 'string') {
          const clean = sanitizeLine(input.speakerName, MAX_SPEAKER_LENGTH);
          patch.speakerName = clean || DGR_DEFAULTS.speakerName;
        }
        if (input.targetEnding !== undefined) {
          const target = resolveTargetEnding(input.targetEnding);
          patch.targetEnding = target;
          this.lastObservedCfgTargetEnding = target;
          this.runtimeTargetEndingOverride = null;
        }
        if (input.timeDilation !== undefined) {
          patch.timeDilation = resolveTimeDilation(input.timeDilation);
        }
        if (typeof input.allowAutopilotInput === 'boolean') {
          patch.allowAutopilotInput = input.allowAutopilotInput;
        }
        if (typeof input.enableSearchRadar === 'boolean') {
          patch.enableSearchRadar = input.enableSearchRadar;
        }
        if (typeof input.enableFastSkip === 'boolean') {
          patch.enableFastSkip = input.enableFastSkip;
        }

        if (Object.keys(patch).length > 0) {
          this.persistConfigPatch(patch);
          this.syncRuntimeConfig(true);
        }
        const install = this.lastInstall ?? (await this.refreshInstall(lang));
        this.broadcastPanelSnapshot(install, true);
        return {
          ok: true,
          message: isEn ? 'Runtime parameters updated and synced.' : '运行参数已保存并实时同步。',
          state: this.buildPanelSnapshot(install),
        };
      }

      case 'inviteFemmeSeat': {
        const install = this.lastInstall ?? (await this.refreshInstall(lang));
        if (this.getEffectiveBridgeMode() !== 'soul_takeover') {
          return {
            ok: false,
            message: isEn
              ? 'Switch to Femme Seat (soul_takeover) first before sending a seat invite.'
              : '请先切换到「魂穿女主席」模式后再发送入座邀请。',
            state: this.buildPanelSnapshot(install),
          };
        }
        if (!this.bridge.connected) {
          return {
            ok: false,
            message: isEn
              ? 'Game bridge is offline. Launch the game with the in-process bridge installed first.'
              : '游戏桥接尚未连入，请先启动已注入桥接的游戏。',
            state: this.buildPanelSnapshot(install),
          };
        }
        if (!this.canJoin()) {
          return {
            ok: false,
            message: isEn
              ? 'Cannot invite: enable Allow Femme Glass Selection, unpause autopilot, and ensure v0.8.0+ bridge is connected.'
              : '暂不可邀请：请确认已开启「允许女主选杯」、未处于急停暂停态，且游戏已连入支持女主席的 v0.8.0+ 桥接。',
            state: this.buildPanelSnapshot(install),
          };
        }
        if (this.femmeEnabled) {
          return {
            ok: true,
            message: isEn
              ? 'Pet has already opted in (femmeEnabled=true) and is waiting for the next native Femme glass-selection window.'
              : '桌宠已加入女主席（femmeEnabled=true），正等待下一轮女主选杯窗口触发。',
            state: this.buildPanelSnapshot(install),
          };
        }
        this.offeredSeat = false;
        if (!this.latestState || this.latestState.view !== 'femme' || !this.latestState.inMatch || !this.latestState.femmeReady) {
          this.broadcastPanelSnapshot(install, true);
          return {
            ok: true,
            message: isEn
              ? 'Invite flag reset. A fresh opt-in notice will fire automatically once you enter a match.'
              : '已重置邀请标记；当前尚未进入牌局或选杯窗口未就绪，入局后将自动重新提醒桌宠。',
            state: this.buildPanelSnapshot(install),
          };
        }
        this.offeredSeat = true;
        this.report(
          '女主席邀请：当前已在牌局中，如需亲自替女主选杯请调用 dgr_autopilot(femmeEnabled=true)；不想参战保持沉默即可，原版会自动选杯',
          true,
        );
        this.broadcastPanelSnapshot(install, true);
        return {
          ok: true,
          message: isEn
            ? 'Fresh Femme-seat invite sent. Wait for your pet to call dgr_autopilot(femmeEnabled=true) (experimental / unverified live).'
            : '已向桌宠重新发出女主席邀请；需桌宠主动调用 dgr_autopilot(femmeEnabled=true) 后才会接席（注：实机注入闭环尚未通过真机验证）。',
          state: this.buildPanelSnapshot(install),
        };
      }

      case 'setAutoGrind': {
        const enabled = Boolean(args[0]);
        const rawSpeed = args[1];
        const hasSpeed = typeof rawSpeed === 'number' && Number.isFinite(rawSpeed);

        // Enforce pure in-process native mode when enabling auto-grind (never hijack mouse/keyboard via external Win32 SendInput)
        if (enabled && this.bridge.connected && this.latestHello?.capabilities?.inProcessNative !== true) {
          if (this.opts.cfg.bridgeBackend !== 'inprocess_dll') {
            this.persistConfigPatch({ bridgeBackend: 'inprocess_dll' });
          }
          const install = this.lastInstall ?? (await this.refreshInstall(lang));
          this.broadcastPanelSnapshot(install, true);
          return {
            ok: false,
            message: isEn
              ? 'Blocked: currently connected via external probe (Win32 input). Install the in-process bridge and restart the game for zero mouse/keyboard takeover.'
              : '已拦截：当前连入的是外置探针（会占用键鼠模拟）。请先在下方完成「一键注入桥接」并重启游戏，再开启不抢键鼠的进程内全自动速刷。',
            state: this.buildPanelSnapshot(install),
          };
        }

        if (enabled) {
          const patch: Partial<DgrConfigSection> = {
            bridgeMode: 'solver_autopilot',
            solverAssistLevel: 'auto_l0',
            allowAutopilotInput: true,
            ...(hasSpeed ? { timeDilation: resolveTimeDilation(rawSpeed) } : {}),
            ...(this.opts.cfg.bridgeBackend !== 'inprocess_dll' ? { bridgeBackend: 'inprocess_dll' } : {}),
          };
          this.lastObservedCfgBridgeMode = 'solver_autopilot';
          this.runtimeModeOverride = null;
          this.autopilotPaused = false;
          this.persistConfigPatch(patch);
          this.syncRuntimeConfig(true);
        } else {
          const curTier = resolveSolverAssistLevel(this.opts.cfg.solverAssistLevel);
          const nextTier: SolverAssistLevel = curTier === 'pure_model_l3' ? 'pure_model_l3' : 'advisor_l2';
          this.lastObservedCfgBridgeMode = 'advisor_watch';
          this.runtimeModeOverride = null;
          this.autopilotPaused = false;
          this.persistConfigPatch({ bridgeMode: 'advisor_watch', solverAssistLevel: nextTier });
          this.syncRuntimeConfig(true);
        }

        const install = this.lastInstall ?? (await this.refreshInstall(lang));
        this.broadcastPanelSnapshot(install, true);
        const speedStr = `${resolveTimeDilation(this.opts.cfg.timeDilation)}x`;
        return {
          ok: true,
          message: enabled
            ? isEn
              ? `Auto-Grind enabled (${speedStr}, in-process native, zero mouse/keyboard takeover, silent 0-token).`
              : `全自动速刷已开启（${speedStr} · 纯进程内直调 · 不抢鼠标键盘 · 全程静默零 Token）。`
            : isEn
              ? 'Auto-Grind stopped (returned to read-only Advisor Watch, 1.0x restored).'
              : '全自动速刷已关闭（已切回只读参谋观战，恢复 1.0x 原速）。',
          state: this.buildPanelSnapshot(install),
        };
      }

      case 'togglePause': {
        const nextPaused = typeof args[0] === 'boolean' ? args[0] : !this.autopilotPaused;
        this.autopilotPaused = nextPaused;
        this.syncRuntimeConfig(true);
        const install = this.lastInstall ?? (await this.refreshInstall(lang));
        this.broadcastPanelSnapshot(install, true);
        return {
          ok: true,
          message: nextPaused
            ? isEn
              ? 'Autopilot paused (1.0x restored).'
              : '已急停挂起托管（自动恢复 1.0x 原速）。'
            : isEn
              ? 'Autopilot resumed.'
              : '已恢复自动托管。',
          state: this.buildPanelSnapshot(install),
        };
      }

      default:
        throw new Error(`Unknown method: ${method}`);
    }
  }

  private handlePanelStream(panel: string, socket: WorldStreamSocket): void {
    if (panel !== 'home') {
      socket.close(`unknown panel ${panel}`);
      return;
    }
    this.panelSockets.add(socket);
    void this.refreshInstall(this.lastLanguage)
      .then((install) => {
        if (!this.panelSockets.has(socket) || !socket.open) return;
        socket.send(
          JSON.stringify({
            type: 'snapshot',
            snapshot: this.buildPanelSnapshot(install),
          }),
        );
      })
      .catch(() => undefined);

    socket.onClose(() => {
      this.panelSockets.delete(socket);
    });
  }

  private isSilentSolverAutopilot(): boolean {
    return this.getEffectiveBridgeMode() === 'solver_autopilot' && this.getEffectiveSolverAssistLevel() !== 'strategy_l1';
  }

  private async safePushEvent(
    event: Parameters<WorldHost['pushEvent']>[0],
    trigger: import('cortico/core/types.ts').TriggerMode,
  ): Promise<void> {
    if (!this.host || this.isSilentSolverAutopilot()) return;
    try {
      await this.host.pushEvent(event, { trigger });
    } catch (err) {
      this.host.log.warn(`[dgr] pushEvent failed: ${err instanceof Error ? err.message : String(err)}`);
    }
  }
}

function formatCompactEndingPlan(plan?: EndingPlanDto | null): Record<string, unknown> | null {
  if (!plan || plan.resolvedEndingKey === 'none') return null;
  return {
    target: plan.resolvedEndingKey,
    nameZh: plan.resolvedEndingNameZh,
    objective: plan.objective,
    stage: plan.stageSummaryZh,
    nextAction: plan.nextActionZh,
    ...(plan.alreadyAchieved ? { alreadyAchieved: true } : {}),
    ...(plan.routeBlocked ? { routeBlocked: true } : {}),
    ...(plan.preferredDialogueChoiceZh ? { dialogueChoice: plan.preferredDialogueChoiceZh } : {}),
    ...(typeof plan.prioritySpotId === 'number' ? { prioritySpotId: plan.prioritySpotId } : {}),
    ...(plan.prioritySoulKey ? { prioritySoulKey: plan.prioritySoulKey } : {}),
    ...(plan.guardrails && plan.guardrails.length > 0 ? { guardrails: plan.guardrails.slice(0, 3) } : {}),
  };
}

function formatCompactUiFocus(uf?: UiFocusDto | null): Record<string, unknown> | null {
  if (!uf) return null;
  const out: Record<string, unknown> = {};
  if (typeof uf.selectedCupSlot === 'number') out.selectedCupSlot = uf.selectedCupSlot;
  if (uf.activeSubWidgetClass) out.activeWidget = uf.activeSubWidgetClass;
  else if (uf.activeWidgetClass) out.activeWidget = uf.activeWidgetClass;
  if (uf.handChoiceSide) out.handChoiceSide = uf.handChoiceSide;
  if (typeof uf.focusedChoiceIndex === 'number') out.focusedChoiceIndex = uf.focusedChoiceIndex;
  if (uf.choiceTexts && uf.choiceTexts.length > 0) out.choiceTexts = uf.choiceTexts.slice(0, 6);
  if (uf.dialogueVisible) {
    out.dialogueVisible = true;
    if (uf.dialogueWaitingForNext) out.dialogueWaitingForNext = true;
    if (uf.dialogueText) out.dialogueText = uf.dialogueText;
  }
  if (uf.isDangerSaveResetModal) out.isDangerSaveResetModal = true;
  if (uf.isSettingConfirmModalOpen) out.isSettingConfirmModalOpen = true;
  if (uf.isGameMenuOpen) out.isGameMenuOpen = true;
  return Object.keys(out).length > 0 ? out : null;
}

function decodeJpegToBlobs(base64: string | null | undefined, fallbackText: string): BlobInput[] | undefined {
  if (!base64 || typeof base64 !== 'string') return undefined;
  try {
    const buf = Buffer.from(base64, 'base64');
    if (buf.byteLength === 0) return undefined;
    return [
      {
        bytes: new Uint8Array(buf.buffer, buf.byteOffset, buf.byteLength),
        mime: 'image/jpeg',
        name: 'dgr_rescue.jpg',
        fallbackText,
      },
    ];
  } catch {
    return undefined;
  }
}

function truncateReceipt(raw: string): string {
  if (raw.length <= MAX_RECEIPT_CHARS) return raw;
  return `${raw.slice(0, MAX_RECEIPT_CHARS - 24)}...(truncated)`;
}

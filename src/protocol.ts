/**
 * 《酒鬼女神的酒诡》双端回环协议 DTO 与防幻觉清洗工具（对齐 PROTOCOL.md v1）。
 * 所有协议标识符严格使用英文 ASCII。
 */

export const BRIDGE_PROTOCOL_VERSION = 1;
export const MAX_LINE_LENGTH = 80;
export const MAX_SPEAKER_LENGTH = 16;

export const EMOTION_TAGS = [
  'neutral',
  'thinking',
  'smug',
  'teasing',
  'excited',
  'drunk_tipsy',
  'drunk_wasted',
  'shocked',
  'flustered',
  'annoyed',
  'nauseous',
  'defeated',
] as const;

export type EmotionTag = (typeof EMOTION_TAGS)[number];
const EMOTION_SET = new Set<string>(EMOTION_TAGS);

export type SeatId = 'player' | 'femme';
export type BridgeBackend = 'inprocess_dll' | 'external_probe';
export type BridgeMode = 'advisor_watch' | 'pet_play' | 'solver_autopilot' | 'soul_takeover';
export const SOLVER_ASSIST_LEVELS = ['auto_l0', 'strategy_l1', 'advisor_l2', 'pure_model_l3'] as const;
export type SolverAssistLevel = (typeof SOLVER_ASSIST_LEVELS)[number];
export type PersonaMode = 'companion' | 'canonical_rp';
export type PetTimeoutPolicy = 'wait_forever' | 'solver_fallback';
export type AutopilotStatusId =
  | 'idle'
  | 'running'
  | 'paused_human'
  | 'paused_focus'
  | 'visual_rescue'
  | 'degraded'
  | 'stopped';

export const RESCUE_ACTION_IDS = [
  'capture',
  'press_key',
  'hold_move',
  'turn_view',
  'click_norm',
  'give_up_to_human',
] as const;

export type RescueActionId = (typeof RESCUE_ACTION_IDS)[number];
const RESCUE_ACTION_SET = new Set<string>(RESCUE_ACTION_IDS);

export const RESCUE_KEY_IDS = [
  'w',
  'a',
  's',
  'd',
  'enter',
  'space',
  'tab',
  'e',
  'q',
  'escape',
] as const;

export type RescueKeyId = (typeof RESCUE_KEY_IDS)[number];
const RESCUE_KEY_SET = new Set<string>(RESCUE_KEY_IDS);

export function isRescueActionId(raw: unknown): raw is RescueActionId {
  return typeof raw === 'string' && RESCUE_ACTION_SET.has(raw.trim().toLowerCase());
}

export function isRescueKeyId(raw: unknown): raw is RescueKeyId {
  return typeof raw === 'string' && RESCUE_KEY_SET.has(raw.trim().toLowerCase());
}

export const TARGET_ENDING_IDS = [
  'none',
  'auto_next_unowned',
  'END_000',
  'END_010',
  'END_020',
  'END_030',
  'END_040',
  'END_050',
  'END_060',
  'END_070',
  'END_080',
  'END_090',
  'END_100',
] as const;

export type TargetEndingId = (typeof TARGET_ENDING_IDS)[number];
const TARGET_ENDING_SET = new Set<string>(TARGET_ENDING_IDS);

export const ENDING_LABEL_ZH: Readonly<Record<TargetEndingId, string>> = {
  none: '未指定',
  auto_next_unowned: '全成就自动巡航',
  END_000: '永劫沉沦',
  END_010: '为你沉醉',
  END_020: '重见繁星',
  END_030: '极寒冰狱',
  END_040: '甜心已死',
  END_050: '自我亵渎',
  END_060: '潘多拉魔盒',
  END_070: '心生地狱',
  END_080: '女神重临',
  END_090: '失乐园',
  END_100: '为地狱干杯',
};

export function parseTargetEnding(raw: unknown): TargetEndingId {
  if (typeof raw !== 'string') return 'none';
  const trimmed = raw.trim();
  if (!trimmed) return 'none';
  if (TARGET_ENDING_SET.has(trimmed)) return trimmed as TargetEndingId;
  const upper = trimmed.toUpperCase();
  if (TARGET_ENDING_SET.has(upper)) return upper as TargetEndingId;
  const lower = trimmed.toLowerCase();
  if (lower === 'auto' || lower === 'next' || lower === 'auto_next_unowned') return 'auto_next_unowned';
  if (lower === 'off' || lower === 'clear' || lower === 'none') return 'none';
  return 'none';
}
export type TurnPhaseId =
  | 'unknown'
  | 'bottle_rack_setup'
  | 'trick_and_drink'
  | 'femme_rule_reveal'
  | 'round_settling'
  | 'bar_exploration';

export interface ModCapabilities {
  probe: boolean;
  femmeTakeover: boolean;
  emotionTrigger: boolean;
  inGameSubtitle: boolean;
  discreteActuator?: boolean;
  visualRescue?: boolean;
  inProcessNative?: boolean;
  backgroundExecution?: boolean;
  directSearchInteract?: boolean;
  timeDilation?: boolean;
  coinFlipSnipe?: boolean;
}

export interface HelloMessage {
  type: 'hello';
  v: number;
  token: string;
  modVersion?: string;
  gameVersion?: string;
  capabilities?: Partial<ModCapabilities>;
  mySide?: SeatId;
  companionSide?: SeatId;
}

export interface WelcomeMessage {
  type: 'welcome';
  v: number;
  lang: 'zh' | 'en';
  bridgeMode: BridgeMode;
  personaMode: PersonaMode;
  decisionSoftDeadlineMs: number;
  decisionHardDeadlineMs: number;
  allowModelSpeak?: boolean;
  allowModelAct?: boolean;
  femmeEnabled?: boolean;
  sayCooldownSec?: number;
  enableSearchRadar?: boolean;
  targetEnding?: TargetEndingId;
  allowAutopilotInput?: boolean;
  petTimeoutPolicy?: PetTimeoutPolicy;
  pauseBeforeEndingChoice?: boolean;
  enableVisualRescue?: boolean;
  maxRescueSteps?: number;
  emergencyStopHotkey?: string;
  autopilotPaused?: boolean;
  timeDilation?: number;
  enableFastSkip?: boolean;
}

export interface UiFocusDto {
  actorSelectionEnabled?: boolean;
  selectedCupSlot?: number | null;
  selectedActorClass?: string | null;
  activeWidgetClass?: string | null;
  activeSubWidgetClass?: string | null;
  activeInputContext?: string | null;
  waitingInputCooldown?: boolean;
  focusedButtonText?: string | null;
  focusedChoiceIndex?: number | null;
  choiceCount?: number | null;
  choiceTexts?: string[] | null;
  handChoiceSide?: 'left' | 'right' | string | null;
  dialogueVisible?: boolean;
  dialogueWaitingForNext?: boolean;
  dialogueRequestId?: number | null;
  dialogueText?: string | null;
  isSettingConfirmModalOpen?: boolean;
  isGameMenuOpen?: boolean;
  isDangerSaveResetModal?: boolean;
  isDifficultySelectOpen?: boolean;
}

export interface EndingPlanDto {
  requestedTarget: string;
  resolvedEndingKey: string;
  resolvedEndingNameZh: string;
  alreadyAchieved?: boolean;
  routeBlocked?: boolean;
  objective: string;
  stageSummaryZh: string;
  nextActionZh: string;
  preferredDialogueChoiceZh?: string | null;
  prioritySpotId?: number | null;
  prioritySoulKey?: string | null;
  guardrails?: string[];
}

export interface TrickDto {
  instanceId: string;
  ruleId: string;
  name: string;
  level: number;
  unlockedLevel?: number;
  minDrunkReq: number;
  coinCost: number;
  usable: boolean;
  denyReason?: string;
  isSealed?: boolean;
  isFaceDown?: boolean;
  isPassive?: boolean;
  rawDesc?: string;
}

export interface SeatStateDto {
  drunk: number;
  cap: number;
  coins?: number;
  handLimit?: number;
  baseHandLimit?: number;
  soulHandLimitBonus?: number;
  handOverflowCount?: number;
  discardRewardCoinsPerCard?: number;
  tricks?: TrickDto[];
  statuses?: string[];
}

export interface ActiveRuleDto {
  ruleId?: string;
  name: string;
  proofMultiplier?: number;
  coinMultiplier?: number;
  rawDesc?: string;
}

export interface PoolBottleDto {
  bottleId: string;
  label?: string;
  baseProof: number;
  effectiveProof: number;
  isSpecial?: boolean;
}

export interface RackPreviewDto {
  bottles: PoolBottleDto[];
  rerollCoinCost: number;
  freeRerollsRemaining?: number;
  rerollsUsedThisTurn?: number;
  projectedCoinReward?: number;
  canReroll: boolean;
}

export interface RuleSuggestionDto {
  ruleId: string;
  name: string;
  proofMultiplier: number;
  coinMultiplier: number;
  rawDesc?: string;
  /** -1 means the price could not be verified; 0 is a confirmed free change. */
  changeCoinCost: number;
  canChange: boolean;
  changesUsedThisTurn?: number;
}

export interface SoulChoiceDto {
  soulKey: string;
  name: string;
  category: string;
  coinCost: number;
  effect: string;
  canAcquire: boolean;
  isCursed?: boolean;
  isKeySoul?: boolean;
  isSingleRound?: boolean;
  alreadyOwned?: boolean;
  spot?: string;
}

export interface SearchRadarTargetDto {
  spotId: number;
  spot: string;
  soulKey: string;
  soulName: string;
  category: string;
  targetKind?: 'soul' | 'rabbit' | string;
  hasMemo?: boolean;
  coinCost: number;
  effect: string;
  priority: number;
  isCursed?: boolean;
  isKeySoul?: boolean;
  reason?: string;
}

export interface BarExplorationDto {
  isWinSearch: boolean;
  remainingSearchCount: number;
  maxSearchCount: number;
  gameLevel: number;
  ownedKeyItems?: string[];
  ownedUniqueSoulCount?: number;
  ownedCursedSoulCount?: number;
  pendingNextRoundSoulCount?: number;
  barDrinkUsed?: boolean;
  famInRoom?: boolean;
  oneNightCount?: number;
  lustSoulUnlocked?: boolean;
  seenPaintingCount?: number;
  tripDeathArmed?: boolean;
  isChallengeMode?: boolean;
  activeUnfoundRabbitCount?: number;
  advisories?: string[];
  activeSoulChoice?: SoulChoiceDto | null;
  radarEnabled: boolean;
  radarTargets?: SearchRadarTargetDto[] | null;
}

export type CupKnowledgeSourceId = 'unknown' | 'revealed' | 'deduced';

export interface CupPosteriorDto {
  slot: number;
  label?: string;
  consumed: boolean;
  knownEffectiveProof: number | null;
  knowledgeSource?: CupKnowledgeSourceId;
  expectedProof: number;
  playerBustProb: number;
  femmeBustProb: number;
  cupMultiplier?: number;
  proofDistribution?: Record<string, number>;
}

export interface StateMessage {
  type: 'state';
  view?: SeatId;
  femmeReady?: boolean;
  famRuleGauge?: number;
  publicProofs?: number[];
  femmeCups?: { slot: number; consumed: boolean; multiplier: number; knownProof?: number | null }[];
  seq: number;
  ts: string;
  inMatch: boolean;
  phase?: TurnPhaseId;
  round?: number;
  turn?: number;
  cupOrderEpoch?: number;
  currentActor?: SeatId;
  player?: SeatStateDto | null;
  femme?: SeatStateDto | null;
  activeRule?: ActiveRuleDto | null;
  trickTaxCoinCost?: number;
  restrictions?: string[];
  isDiscardMode?: boolean;
  discardRequiredCount?: number;
  discardSelectedCount?: number;
  remainingPool?: PoolBottleDto[];
  cups?: CupPosteriorDto[];
  turnUsedTricks?: string[];
  rackPreview?: RackPreviewDto | null;
  ruleSuggestion?: RuleSuggestionDto | null;
  exploration?: BarExplorationDto | null;
  sceneLabel?: string;
  solverSeat?: SeatId;
  solverBaselineWinProb?: number;
  solverTopK?: SolverCandidateDto[];
  endingPlan?: EndingPlanDto | null;
  autopilotStatus?: AutopilotStatusId;
  autopilotDetailZh?: string;
  activeRescueToken?: string | null;
  uiFocus?: UiFocusDto | null;
}

export type GameEventKind =
  | 'match_started'
  | 'rack_confirmed'
  | 'turn_advice'
  | 'rule_changed'
  | 'cup_drunk'
  | 'trick_used'
  | 'round_ended'
  | 'match_ended'
  | 'autopilot_status';

export interface GameEventMessage {
  type: 'event';
  view?: SeatId;
  kind: GameEventKind;
  ts?: string;
  round?: number;
  turn?: number;
  actor?: SeatId;
  winner?: SeatId;
  loser?: SeatId;
  summaryZh: string;
  highPriority?: boolean;
  endingId?: string;
}

export interface LegalActionDto {
  actionId: string;
  labelZh: string;
}

export interface SolverCandidateDto {
  rank: number;
  actionId: string;
  labelZh?: string;
  winProb: number;
  immediateBustProb: number;
  expectedSelfDrunkDelta: number;
  riskTag: string;
  reasonZh: string;
}

export interface DecisionRequestMessage {
  type: 'decision_request';
  turnToken: string;
  deadlineMs: number;
  waitForever?: boolean;
  actor: SeatId;
  round?: number;
  turn?: number;
  phase?: TurnPhaseId;
  boardSummaryZh: string;
  legalActions: LegalActionDto[];
  solverTopK: SolverCandidateDto[];
  fallbackActionId: string;
  recentEventsZh?: string[];
}

export interface DecisionResponseMessage {
  type: 'decision_response';
  turnToken: string;
  actionId: string;
  emotionTag?: EmotionTag;
  requestId?: string;
  speakerName?: string;
  line: string;
}

export interface DecisionAckMessage {
  type: 'decision_ack';
  turnToken: string;
  executedActionId: string;
  fallbackUsed: boolean;
  fallbackReason?: string | null;
  ok?: boolean;
  actor?: SeatId;
  status?: 'submitted' | 'confirmed' | 'fallback' | 'cancelled' | 'rejected' | 'uncertain';
}

export interface SayCommandMessage {
  type: 'say_command';
  requestId: string;
  speakerName: string;
  emotionTag?: EmotionTag;
  line: string;
}

export const SAY_STATUSES = ['accepted', 'displayed', 'expired', 'interrupted', 'unavailable', 'failed'] as const;
export interface SayAckMessage {
  type: 'say_ack';
  requestId: string;
  status: (typeof SAY_STATUSES)[number];
}

export interface PlayerVoiceMessage {
  type: 'player_voice';
  ts?: string;
  speaker?: string;
  transcript: string;
}

export interface RescueRequestMessage {
  type: 'rescue_request';
  rescueToken: string;
  reasonCode: string;
  diagnosticZh: string;
  stepsUsed: number;
  maxSteps: number;
  phase?: TurnPhaseId;
  round?: number;
  turn?: number;
  width?: number;
  height?: number;
  captureMethod?: string;
  screenshotBase64?: string | null;
  captureErrorZh?: string | null;
}

export interface RescueCommandMessage {
  type: 'rescue_command';
  requestId: string;
  action: RescueActionId;
  rescueToken?: string;
  key?: RescueKeyId;
  durationMs?: number;
  deltaYaw?: number;
  deltaPitch?: number;
  nx?: number;
  ny?: number;
  showGrid?: boolean;
  reasonZh?: string;
}

export interface RescueResultMessage {
  type: 'rescue_result';
  requestId: string;
  ok: boolean;
  action: string;
  rescueToken?: string | null;
  status?: AutopilotStatusId | string;
  detailZh: string;
  stepsUsed?: number;
  maxSteps?: number;
  width?: number;
  height?: number;
  captureMethod?: string | null;
  screenshotBase64?: string | null;
  errorCode?: string | null;
  phase?: TurnPhaseId;
  round?: number;
  turn?: number;
  uiFocus?: UiFocusDto | null;
}

export interface DgrPanelInstallSnapshot {
  status:
    | 'no_game_dir'
    | 'invalid_game_dir'
    | 'bridge_not_built'
    | 'not_installed'
    | 'foreign_version_dll'
    | 'outdated'
    | 'installed';
  gameDir: string | null;
  binDir: string | null;
  detectedSource: 'configured' | 'steam_registry' | 'steam_library' | 'none';
  primaryExeName: string | null;
  gameRunning: boolean;
  bridgeBuilt: boolean;
  hasForeignVersionDll: boolean;
  hasForeignBackup: boolean;
  installedVersion: string | null;
  bundledVersion: string;
  managedFiles: string[];
  note: string;
}

export interface DgrPanelConfigSnapshot {
  gameDir: string;
  bridgeBackend: BridgeBackend;
  bridgeMode: BridgeMode;
  effectiveBridgeMode: BridgeMode;
  solverAssistLevel: SolverAssistLevel;
  effectiveSolverAssistLevel: SolverAssistLevel;
  personaMode: PersonaMode;
  speakerName: string;
  targetEnding: TargetEndingId;
  effectiveTargetEnding: TargetEndingId;
  allowModelAct: boolean;
  allowModelSpeak: boolean;
  femmeEnabled: boolean;
  allowAutopilotInput: boolean;
  autopilotPaused: boolean;
  petTimeoutPolicy: PetTimeoutPolicy;
  decisionSoftDeadlineMs: number;
  decisionHardDeadlineMs: number;
  sayCooldownSec: number;
  updateDebounceMs: number;
  enableSearchRadar: boolean;
  pauseBeforeEndingChoice: boolean;
  enableVisualRescue: boolean;
  maxRescueSteps: number;
  emergencyStopHotkey: string;
  timeDilation: number;
  enableFastSkip: boolean;
  autoLaunchProbe: boolean;
  maxHistoryItems: number;
}

export type DgrFemmeDiagnosticCode =
  | 'inactive_mode'
  | 'disconnected'
  | 'no_capability'
  | 'paused'
  | 'act_disabled'
  | 'not_in_match'
  | 'waiting_pet_opt_in'
  | 'joined_waiting_window'
  | 'deciding';

export interface DgrFemmeDiagnosticSnapshot {
  code: DgrFemmeDiagnosticCode;
  offeredSeat: boolean;
  speakEnabled: boolean;
  lastAckStatus: string | null;
}

export interface DgrPanelHistoryEntry {
  ts: string;
  kind: 'round_ended' | 'match_ended';
  round: number;
  winner: SeatId | null;
  loser: SeatId | null;
  summaryZh: string;
  endingId?: string;
}

export interface DgrPanelSnapshot {
  connected: boolean;
  bridgeRunning: boolean;
  bridgePort: number;
  modVersion: string | null;
  gameVersion: string | null;
  capabilities: Partial<ModCapabilities>;
  install: DgrPanelInstallSnapshot;
  config: DgrPanelConfigSnapshot;
  femmeDiagnostic: DgrFemmeDiagnosticSnapshot;
  state: StateMessage | null;
  pendingDecision: {
    turnToken: string;
    actor: SeatId;
    phase?: TurnPhaseId;
    waitForever: boolean;
    deadlineMs: number;
    legalCount: number;
    fallbackActionId: string;
  } | null;
  lastDecisionAck: DecisionAckMessage | null;
  activeRescueToken: string | null;
  historyTotal: number;
  recentHistory: DgrPanelHistoryEntry[];
  localeOverlay?: Record<string, string>;
}

export function parseEmotionTag(raw: unknown): EmotionTag {
  if (typeof raw !== 'string') return 'neutral';
  const norm = raw.trim().toLowerCase();
  return EMOTION_SET.has(norm) ? (norm as EmotionTag) : 'neutral';
}

export function sanitizeLine(raw: unknown, maxLength = MAX_LINE_LENGTH): string {
  if (typeof raw !== 'string') return '';
  const text = raw.replace(/\s+/gu, ' ').replace(/[\p{Cc}\p{Cs}\u202a-\u202e\u2066-\u2069]/gu, '').trim();
  return Array.from(redactSensitive(text)).slice(0, maxLength).join('').trimEnd();
}

/** 全局脱敏：输出日志、回执或事件前剔除潜在 Bearer/token/个人路径。 */
export function redactSensitive(input: string, secretToken?: string): string {
  let text = input;
  if (secretToken && secretToken.length >= 8) {
    text = text.split(secretToken).join('[REDACTED_TOKEN]');
  }
  text = text
    .replace(/Bearer\s+[A-Za-z0-9._-]+/gi, 'Bearer [REDACTED]')
    .replace(/[A-Za-z]:\\Users\\[^\\\s"'`]+/gi, '<USER_HOME>')
    .replace(/\/home\/[^/\s"'`]+/g, '<USER_HOME>');
  return text;
}

export function isValidStateMessage(raw: Record<string, unknown>): raw is Record<string, unknown> & StateMessage {
  if (raw.view !== undefined && raw.view !== 'player' && raw.view !== 'femme') return false;
  if (raw.view === 'femme') {
    const cups = raw.femmeCups ?? [];
    const proofs = raw.publicProofs ?? [];
    if (!Array.isArray(cups) || cups.length > 3 ||
        !cups.every(c => c && Number.isInteger(c.slot) && c.slot >= 0 && c.slot <= 2 &&
          typeof c.consumed === 'boolean' && Number.isFinite(c.multiplier) &&
          (c.knownProof == null || Number.isFinite(c.knownProof))) ||
        new Set(cups.map(c => c.slot)).size !== cups.length ||
        !Array.isArray(proofs) || proofs.length > 3 || !proofs.every(Number.isFinite)) return false;
  }
  return (
    raw.type === 'state' &&
    typeof raw.seq === 'number' &&
    Number.isFinite(raw.seq) &&
    typeof raw.inMatch === 'boolean'
  );
}

/** Shared allowlist for the tool and the panel. Older clients expose only public gauges here. */
export function femmeState(s: StateMessage): StateMessage {
  const gauges = (seat?: SeatStateDto | null) => seat && Number.isFinite(seat.drunk) && Number.isFinite(seat.cap)
    ? { drunk: seat.drunk, cap: seat.cap } : undefined;
  return {
    type: 'state', view: 'femme', seq: s.seq, ts: s.ts, inMatch: s.inMatch,
    phase: s.phase, round: s.round, turn: s.turn, currentActor: s.currentActor,
    player: gauges(s.player), femme: gauges(s.femme), famRuleGauge: s.famRuleGauge,
    activeRule: typeof s.activeRule?.name === 'string' ? { name: s.activeRule.name } : undefined,
    femmeReady: s.view === 'femme' && s.inMatch && s.femmeReady === true,
    publicProofs: s.view === 'femme' ? s.publicProofs?.slice().sort((a, b) => a - b) : undefined,
    femmeCups: s.view === 'femme' ? s.femmeCups?.map(({ slot, consumed, multiplier, knownProof }) =>
      ({ slot, consumed, multiplier, knownProof: knownProof ?? null })).sort((a, b) => a.slot - b.slot) : undefined,
  };
}

export function isValidDecisionRequest(
  raw: Record<string, unknown>,
): raw is Record<string, unknown> & DecisionRequestMessage {
  return (
    raw.type === 'decision_request' &&
    (raw.actor === 'femme' || raw.actor === 'player') &&
    typeof raw.deadlineMs === 'number' && Number.isFinite(raw.deadlineMs) &&
    typeof raw.boardSummaryZh === 'string' &&
    Array.isArray(raw.solverTopK) &&
    typeof raw.turnToken === 'string' &&
    raw.turnToken.trim().length > 0 &&
    typeof raw.fallbackActionId === 'string' &&
    raw.fallbackActionId.trim().length > 0 &&
    Array.isArray(raw.legalActions) &&
    raw.legalActions.length > 0 &&
    raw.legalActions.every((a) => a && typeof a.actionId === 'string' && typeof a.labelZh === 'string')
  );
}

export function isValidRescueRequest(
  raw: Record<string, unknown>,
): raw is Record<string, unknown> & RescueRequestMessage {
  return (
    raw.type === 'rescue_request' &&
    typeof raw.rescueToken === 'string' &&
    raw.rescueToken.trim().length > 0 &&
    typeof raw.diagnosticZh === 'string'
  );
}

export function isValidRescueResult(
  raw: Record<string, unknown>,
): raw is Record<string, unknown> & RescueResultMessage {
  return (
    raw.type === 'rescue_result' &&
    typeof raw.requestId === 'string' &&
    raw.requestId.trim().length > 0 &&
    typeof raw.ok === 'boolean' &&
    typeof raw.detailZh === 'string'
  );
}

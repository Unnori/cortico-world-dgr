/** 包入口：默认导出 WorldDefinition，加载器按 cortico.kind === 'world' 识别。 */
import { DGR } from './definition.ts';

export default DGR;
export { DGR };
export type { DgrConfigSection } from './config.ts';
export { DGR_DEFAULTS, dgrConfigGroup } from './config.ts';
export { DGR_EVENTS, DGR_EVENT_LIST } from './events.ts';
export { DGR_TOOL_DECLS, DGR_TOOL_SUMMARIES } from './tools.ts';
export {
  BUNDLED_INPROCESS_BRIDGE_VERSION,
  bundledInProcessArtifacts,
  bundledProbeArtifacts,
  detectSteamDgrDir,
  DGR_STEAM_APP_ID,
  DGR_UE5_PROCESS_NAME,
  DGR_UE5_SHIPPING_EXE,
  INPROCESS_BACKUP_VERSION_DLL_NAME,
  INPROCESS_BRIDGE_SUBDIR,
  INPROCESS_MANAGED_PAYLOAD_FILES,
  INPROCESS_MANIFEST_NAME,
  INPROCESS_VERSION_DLL_NAME,
  inspectDgrProbeStatus,
  inspectGameDirectoryLayout,
  inspectInProcessBridge,
  installInProcessBridge,
  resolveContainedPath,
  uninstallInProcessBridge,
  type DgrBridgeTrack,
  type DgrEngineKind,
  type DgrGameLayout,
  type DgrInProcessActionResult,
  type DgrInProcessInstallState,
  type DgrInProcessInstallStatus,
  type DgrProbeStatus,
} from './installer.ts';
export {
  DgrSolverCliClient,
  resolveSolverCliBinary,
  type SolverCliCatalogResponse,
  type SolverCliReport,
} from './solver-cli.ts';
export {
  DgrUe5ProbeRunner,
  resolveUe5ProbeBinary,
  type Ue5ProbeOnceResult,
  type Ue5ProbeStartOptions,
} from './ue5-probe.ts';
export type {
  BridgeBackend,
  BridgeMode,
  DecisionAckMessage,
  DecisionRequestMessage,
  DecisionResponseMessage,
  DgrPanelConfigSnapshot,
  DgrPanelHistoryEntry,
  DgrPanelInstallSnapshot,
  DgrPanelSnapshot,
  EmotionTag,
  GameEventMessage,
  HelloMessage,
  PersonaMode,
  PlayerVoiceMessage,
  SayAckMessage,
  SayCommandMessage,
  StateMessage,
  WelcomeMessage,
} from './protocol.ts';

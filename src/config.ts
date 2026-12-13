import type { Language } from 'cortico/core/language.ts';
import type { ConfigGroup } from 'cortico/core/types.ts';
import {
  parseTargetEnding,
  SOLVER_ASSIST_LEVELS,
  TARGET_ENDING_IDS,
  type BridgeBackend,
  type BridgeMode,
  type PersonaMode,
  type PetTimeoutPolicy,
  type SolverAssistLevel,
  type TargetEndingId,
} from './protocol.ts';
import { dgrStrings } from './strings.ts';

/** config.json 的 worlds.dgr 段；defaults() 必须每次返回新对象且 enabled 恒为 false。 */
export interface DgrConfigSection {
  enabled: boolean;
  /** 可选手动指定的 Steam 游戏安装目录（热生效；留空自动探测 Steam 库）。 */
  gameDir: string;
  /** 协作模式决定可见席位与动作范围。 */
  bridgeMode: BridgeMode;
  /** 求解器辅助四档热切换（L0 全自动 / L1 策略指挥 / L2 军师辅助 / L3 纯模型自主）。 */
  solverAssistLevel?: SolverAssistLevel;
  /** 默认保持桌宠自身人格，用户可显式选择原作角色扮演。 */
  personaMode: PersonaMode;
  /** 是否允许模型提交酒桌动作（热生效；高权限接管开关，标 x-warning）。 */
  allowModelAct: boolean;
  /** 独立发言与随动作附言共用授权。 */
  allowModelSpeak: boolean;
  speakerName: string;
  /** 下发给游戏侧的决策软限时（毫秒，热生效）。 */
  decisionSoftDeadlineMs: number;
  /** 女主选杯等待上限，超时交回原版。 */
  decisionHardDeadlineMs: number;
  /** 两次主动局内短句冷却秒数（热生效；0 表示关闭冷却）。 */
  sayCooldownSec: number;
  /** 常规战报合并窗口毫秒数（热生效；0 表示不额外合并）。 */
  updateDebounceMs: number;
  /** 可选自定义发现文件路径（构造期锁存，x-hot: false）。 */
  bridgeFile: string;
  /** 本地最多保留的战绩记录条数（热生效；10-500）。 */
  maxHistoryItems: number;
  /** 桥接后端（需重启生效）：优先游戏进程内 version.dll 原生直调，或回退外置只读探针。 */
  bridgeBackend: BridgeBackend;
  /** 是否在扩展启动时自动拉起本地 UE 5.8 零注入只读探针（需重启扩展生效，仅 external_probe 后端生效，默认关闭）。 */
  autoLaunchProbe: boolean;
  /** 酒吧探索雷达开关（热生效，默认关闭零剧透；开启后读取本轮全图灵魂分布并按优先级排序）。 */
  enableSearchRadar: boolean;
  /** 硬件级零注入自动键鼠输入总锁（热生效，默认关闭，标 x-warning；仅用户手动开启，模型无权越权）。 */
  allowAutopilotInput: boolean;
  /** 11 结局路线规划目标（热生效；none 自由局，auto_next_unowned 全成就巡航，或指定 END_000..END_100）。 */
  targetEnding: TargetEndingId;
  /** pet_play 下桌宠决策超时策略（热生效；默认 wait_forever 纯等桌宠不代打，可切 solver_fallback）。 */
  petTimeoutPolicy: PetTimeoutPolicy;
  /** 触发结局最终分支对话前是否暂停等待人工确认（热生效；默认 false 全自动直接播完）。 */
  pauseBeforeEndingChoice: boolean;
  /** 异常停滞时是否允许自动截游戏窗口交由视觉模型救场（热生效；默认 true）。 */
  enableVisualRescue: boolean;
  /** 单次异常窗口内视觉救场最大连续操作步数（热生效；1-10，默认 5）。 */
  maxRescueSteps: number;
  /** 全局一键急停/恢复热键（热生效；默认 F8）。 */
  emergencyStopHotkey: string;
  /** 进程内全局时间倍速（热生效；1.0-10.0，默认 1.0，仅 inprocess_dll 生效）。 */
  timeDilation: number;
  /** 是否在进程内托管时自动跳过可跳过的漫画/过场演出（热生效；默认 false）。 */
  enableFastSkip: boolean;
}

export const DGR_DEFAULTS: DgrConfigSection = {
  enabled: false,
  gameDir: '',
  bridgeMode: 'soul_takeover',
  solverAssistLevel: 'advisor_l2',
  personaMode: 'companion',
  allowModelAct: true,
  allowModelSpeak: true,
  speakerName: '桌宠',
  decisionSoftDeadlineMs: 4500,
  decisionHardDeadlineMs: 7000,
  sayCooldownSec: 4,
  updateDebounceMs: 1500,
  bridgeFile: '',
  maxHistoryItems: 100,
  bridgeBackend: 'inprocess_dll',
  autoLaunchProbe: false,
  enableSearchRadar: false,
  allowAutopilotInput: false,
  targetEnding: 'none',
  petTimeoutPolicy: 'wait_forever',
  pauseBeforeEndingChoice: false,
  enableVisualRescue: true,
  maxRescueSteps: 5,
  emergencyStopHotkey: 'F8',
  timeDilation: 1,
  enableFastSkip: false,
};

export function dgrConfigGroup(language: Language, dataDir?: string): ConfigGroup {
  const t = dgrStrings(language, dataDir);
  return {
    id: 'world:dgr',
    owner: 'world:dgr',
    schema: {
      type: 'object',
      title: t['config.title'],
      description: t['config.desc'],
      properties: {
        'worlds.dgr.gameDir': {
          type: 'string',
          title: t['config.gameDir.title'],
          description: t['config.gameDir.desc'],
          'x-hot': true,
        },
        'worlds.dgr.bridgeMode': {
          type: 'string',
          enum: ['advisor_watch', 'pet_play', 'solver_autopilot', 'soul_takeover'],
          title: t['config.bridgeMode.title'],
          description: t['config.bridgeMode.desc'],
          'x-hot': true,
        },
        'worlds.dgr.solverAssistLevel': {
          type: 'string',
          enum: [...SOLVER_ASSIST_LEVELS],
          title: t['config.solverAssistLevel.title'],
          description: t['config.solverAssistLevel.desc'],
          'x-hot': true,
        },
        'worlds.dgr.personaMode': {
          type: 'string',
          enum: ['companion', 'canonical_rp'],
          title: t['config.personaMode.title'],
          description: t['config.personaMode.desc'],
          'x-hot': true,
          'x-warning': true,
        },
        'worlds.dgr.allowModelAct': {
          type: 'boolean',
          title: t['config.allowModelAct.title'],
          description: t['config.allowModelAct.desc'],
          'x-hot': true,
          'x-warning': true,
        },
        'worlds.dgr.allowModelSpeak': {
          type: 'boolean',
          title: t['config.allowModelSpeak.title'],
          description: t['config.allowModelSpeak.desc'],
          'x-hot': true,
        },
        'worlds.dgr.speakerName': {
          type: 'string',
          title: t['config.speakerName.title'],
          description: t['config.speakerName.desc'],
          'x-hot': true,
        },
        'worlds.dgr.decisionSoftDeadlineMs': {
          type: 'integer',
          title: t['config.decisionSoftDeadlineMs.title'],
          description: t['config.decisionSoftDeadlineMs.desc'],
          minimum: 1000,
          maximum: 20000,
          'x-hot': true,
        },
        'worlds.dgr.decisionHardDeadlineMs': {
          type: 'integer',
          title: t['config.decisionHardDeadlineMs.title'],
          description: t['config.decisionHardDeadlineMs.desc'],
          minimum: 1500,
          maximum: 30000,
          'x-hot': true,
        },
        'worlds.dgr.sayCooldownSec': {
          type: 'number',
          title: t['config.sayCooldownSec.title'],
          description: t['config.sayCooldownSec.desc'],
          minimum: 0,
          maximum: 120,
          'x-hot': true,
        },
        'worlds.dgr.updateDebounceMs': {
          type: 'integer',
          title: t['config.updateDebounceMs.title'],
          description: t['config.updateDebounceMs.desc'],
          minimum: 0,
          maximum: 15000,
          'x-hot': true,
        },
        'worlds.dgr.maxHistoryItems': {
          type: 'integer',
          title: t['config.maxHistoryItems.title'],
          description: t['config.maxHistoryItems.desc'],
          minimum: 10,
          maximum: 500,
          'x-hot': true,
        },
        'worlds.dgr.bridgeFile': {
          type: 'string',
          title: t['config.bridgeFile.title'],
          description: t['config.bridgeFile.desc'],
          'x-hot': false,
        },
        'worlds.dgr.bridgeBackend': {
          type: 'string',
          enum: ['inprocess_dll', 'external_probe'],
          title: t['config.bridgeBackend.title'],
          description: t['config.bridgeBackend.desc'],
          'x-hot': false,
        },
        'worlds.dgr.autoLaunchProbe': {
          type: 'boolean',
          title: t['config.autoLaunchProbe.title'],
          description: t['config.autoLaunchProbe.desc'],
          'x-hot': false,
        },
        'worlds.dgr.enableSearchRadar': {
          type: 'boolean',
          title: t['config.enableSearchRadar.title'],
          description: t['config.enableSearchRadar.desc'],
          'x-hot': true,
        },
        'worlds.dgr.allowAutopilotInput': {
          type: 'boolean',
          title: t['config.allowAutopilotInput.title'],
          description: t['config.allowAutopilotInput.desc'],
          'x-hot': true,
          'x-warning': true,
        },
        'worlds.dgr.targetEnding': {
          type: 'string',
          enum: [...TARGET_ENDING_IDS],
          title: t['config.targetEnding.title'],
          description: t['config.targetEnding.desc'],
          'x-hot': true,
        },
        'worlds.dgr.petTimeoutPolicy': {
          type: 'string',
          enum: ['wait_forever', 'solver_fallback'],
          title: t['config.petTimeoutPolicy.title'],
          description: t['config.petTimeoutPolicy.desc'],
          'x-hot': true,
        },
        'worlds.dgr.pauseBeforeEndingChoice': {
          type: 'boolean',
          title: t['config.pauseBeforeEndingChoice.title'],
          description: t['config.pauseBeforeEndingChoice.desc'],
          'x-hot': true,
        },
        'worlds.dgr.enableVisualRescue': {
          type: 'boolean',
          title: t['config.enableVisualRescue.title'],
          description: t['config.enableVisualRescue.desc'],
          'x-hot': true,
        },
        'worlds.dgr.maxRescueSteps': {
          type: 'integer',
          title: t['config.maxRescueSteps.title'],
          description: t['config.maxRescueSteps.desc'],
          minimum: 1,
          maximum: 10,
          'x-hot': true,
        },
        'worlds.dgr.emergencyStopHotkey': {
          type: 'string',
          title: t['config.emergencyStopHotkey.title'],
          description: t['config.emergencyStopHotkey.desc'],
          'x-hot': true,
        },
        'worlds.dgr.timeDilation': {
          type: 'number',
          title: t['config.timeDilation.title'],
          description: t['config.timeDilation.desc'],
          minimum: 1,
          maximum: 10,
          'x-hot': true,
        },
        'worlds.dgr.enableFastSkip': {
          type: 'boolean',
          title: t['config.enableFastSkip.title'],
          description: t['config.enableFastSkip.desc'],
          'x-hot': true,
        },
      },
    },
  };
}

/** 0 值安全数值钳位：绝不用 || 吞掉 0。 */
export function resolveClampedNumber(raw: unknown, fallback: number, min: number, max: number): number {
  const n = Number(raw);
  if (!Number.isFinite(n)) return fallback;
  return Math.max(min, Math.min(max, n));
}

export function resolveBridgeMode(raw: unknown): BridgeMode {
  if (raw === 'advisor_watch' || raw === 'pet_play' || raw === 'solver_autopilot' || raw === 'soul_takeover') {
    return raw;
  }
  return 'soul_takeover';
}

export function resolveSolverAssistLevel(raw: unknown): SolverAssistLevel {
  if (raw === 'auto_l0' || raw === 'strategy_l1' || raw === 'advisor_l2' || raw === 'pure_model_l3') {
    return raw;
  }
  return 'advisor_l2';
}

export function resolveTargetEnding(raw: unknown): TargetEndingId {
  return parseTargetEnding(raw);
}

export function resolvePetTimeoutPolicy(raw: unknown): PetTimeoutPolicy {
  return raw === 'solver_fallback' ? 'solver_fallback' : 'wait_forever';
}

export function resolvePersonaMode(raw: unknown): PersonaMode {
  return raw === 'canonical_rp' ? 'canonical_rp' : 'companion';
}

export function resolveBridgeBackend(raw: unknown): BridgeBackend {
  return raw === 'external_probe' ? 'external_probe' : 'inprocess_dll';
}

export function resolveTimeDilation(raw: unknown): number {
  const clamped = resolveClampedNumber(raw, DGR_DEFAULTS.timeDilation, 1, 10);
  return Math.round(clamped * 100) / 100;
}

export function resolveEmergencyStopHotkey(raw: unknown): string {
  if (typeof raw !== 'string') return DGR_DEFAULTS.emergencyStopHotkey;
  const norm = raw.trim().toUpperCase();
  if (/^(F([1-9]|1[0-2])|PAUSE|SCROLL|SCROLLLOCK|END|HOME|INSERT)$/.test(norm)) {
    return norm;
  }
  return DGR_DEFAULTS.emergencyStopHotkey;
}

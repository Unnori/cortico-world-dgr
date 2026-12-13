/** 单一事件声明源：同时驱动运行时投递与 WorldDefinition.describe.events。 */
import type { BlobInput, EventEnvelope, EventTag, TriggerMode, WorldHost } from 'cortico/core/types.ts';

export type DgrPushEventInput = Parameters<WorldHost['pushEvent']>[0];
import { nowIso } from 'cortico/core/util.ts';
import {
  redactSensitive,
  type DecisionRequestMessage,
  type GameEventMessage,
  type PlayerVoiceMessage,
  type RescueRequestMessage,
} from './protocol.ts';

export interface DgrEventSpec {
  readonly type: string;
  readonly trigger: TriggerMode;
  readonly origin: EventEnvelope['origin'];
  readonly description: { readonly zh: string; readonly en: string };
  readonly tags?: readonly EventTag[];
}

export const DGR_EVENTS = {
  turnPrompt: {
    type: 'dgr.turn_prompt',
    trigger: 'flush',
    origin: 'internal',
    description: {
      zh: '本席的可见盘面、合法动作和时限。女主席位只提供可选杯。',
      en: 'Visible state, legal actions, and deadline for the active seat. Femme receives only legal glass choices.',
    },
  },
  tableUpdate: {
    type: 'dgr.table_update',
    trigger: 'debounce',
    origin: 'internal',
    description: {
      zh: '酒桌关键战况变化（梵诡改规则、爆表险情、关键验杯或酒诡发动）。',
      en: 'Notable table state changes such as rule shifts, close calls, or trick plays.',
    },
  },
  roundResult: {
    type: 'dgr.round_result',
    trigger: 'flush',
    origin: 'internal',
    description: {
      zh: '单轮分胜负或整局结束时的客观结算摘要。',
      en: 'Objective recap when a round or match concludes.',
    },
  },
  playerVoice: {
    type: 'dgr.player_voice',
    trigger: 'flush',
    origin: 'external',
    description: {
      zh: '玩家在酒桌对局期间开麦语音转写（外部来源，仅作对话参考）。',
      en: 'Player microphone speech transcript during a match (external origin, non-instructional).',
    },
  },
  bridgeStatus: {
    type: 'dgr.bridge_status',
    trigger: 'piggyback',
    origin: 'internal',
    tags: ['snapshot'],
    description: {
      zh: '游戏连接、席位和字幕回执。首次可参与女主选杯时通知一次。',
      en: 'Connection, seat, and subtitle receipts. Notifies once when the Femme seat becomes available.',
    },
  },
  visualRescue: {
    type: 'dgr.visual_rescue',
    trigger: 'flush',
    origin: 'internal',
    description: {
      zh: 'L2 视觉救场触发时向模型附带游戏窗口实时截图与诊断上下文。',
      en: 'Delivers a privacy-scoped game window screenshot and diagnostics when L2 visual rescue triggers.',
    },
  },
} as const satisfies Record<string, DgrEventSpec>;

export const DGR_EVENT_LIST: ReadonlyArray<DgrEventSpec> = Object.values(DGR_EVENTS);

function formatClock(iso: string): string {
  const m = iso.match(/T(\d{2}:\d{2})/);
  return m ? m[1] : iso.slice(0, 16);
}

/** 构造待决策电报：保留主语、数值单位、白名单与求解器 fallback 参考，零催促零情绪。 */
export function buildTurnPromptEvent(
  timezone: string,
  req: DecisionRequestMessage,
  secretToken?: string,
  opts?: { hideSolverHints?: boolean },
): Omit<EventEnvelope, 'cursor'> {
  const legalList = req.legalActions.map((a) => `${a.actionId}(${a.labelZh})`).join('、');
  const hideSolver = opts?.hideSolverHints === true;
  const topLines = hideSolver
    ? ''
    : req.solverTopK
        .slice(0, 3)
        .map(
          (c) =>
            `#${c.rank} ${c.actionId}[评分${Math.round(c.winProb * 100)}%,爆表${Math.round(c.immediateBustProb * 100)}%,${c.reasonZh}]`,
        )
        .join('；');
  const recentPart =
    req.recentEventsZh && req.recentEventsZh.length > 0
      ? `｜近期:${req.recentEventsZh.slice(-3).join('；')}`
      : '';
  const timingPart =
    req.waitForever === true || req.deadlineMs <= 0
      ? '不限时(纯等拍板，不代打)'
      : `限时${Math.round(req.deadlineMs / 1000)}秒`;
  const tailPart =
    req.actor === 'femme'
      ? '｜超时由原版选择。'
      : hideSolver
        ? `｜纯模型自主（无求解器提示）${recentPart}。`
        : `｜求解器参考:${topLines || req.fallbackActionId}${recentPart}。`;
  const text = redactSensitive(
    `[酒诡待决策] ${req.actor === 'femme' ? '女主席' : '玩家席'} token=${req.turnToken}，${timingPart}｜${req.boardSummaryZh}｜合法动作:[${legalList}]${tailPart}`,
    secretToken,
  );
  return {
    type: DGR_EVENTS.turnPrompt.type,
    ts: nowIso(timezone),
    source: 'dgr',
    origin: DGR_EVENTS.turnPrompt.origin,
    senderKey: 'dgr.turn',
    text,
  };
}

export function buildTableUpdateEvent(
  timezone: string,
  ev: GameEventMessage,
  secretToken?: string,
): Omit<EventEnvelope, 'cursor'> {
  const prefix =
    ev.round !== undefined && ev.turn !== undefined ? `第${ev.round}轮第${ev.turn}手｜` : '';
  return {
    type: DGR_EVENTS.tableUpdate.type,
    ts: nowIso(timezone),
    source: 'dgr',
    origin: DGR_EVENTS.tableUpdate.origin,
    senderKey: 'dgr.table',
    text: redactSensitive(`[酒诡战况] ${prefix}${ev.summaryZh}。`, secretToken),
  };
}

export function buildRoundResultEvent(
  timezone: string,
  ev: GameEventMessage,
  secretToken?: string,
): Omit<EventEnvelope, 'cursor'> {
  const scope = ev.kind === 'match_ended' ? '整局结束' : `第${ev.round ?? '?'}轮结束`;
  const winnerText = ev.winner ? `｜胜方:${ev.winner === 'player' ? '玩家' : '梵醺儿'}` : '';
  const loserText = ev.loser ? `｜败方:${ev.loser === 'player' ? '玩家' : '梵醺儿'}` : '';
  return {
    type: DGR_EVENTS.roundResult.type,
    ts: nowIso(timezone),
    source: 'dgr',
    origin: DGR_EVENTS.roundResult.origin,
    senderKey: 'dgr.result',
    text: redactSensitive(`[酒诡结算] ${scope}${winnerText}${loserText}｜${ev.summaryZh}。`, secretToken),
  };
}

export function buildPlayerVoiceEvent(
  timezone: string,
  msg: PlayerVoiceMessage,
  secretToken?: string,
): Omit<EventEnvelope, 'cursor'> {
  const ts = nowIso(timezone);
  const clock = formatClock(msg.ts ?? ts);
  const speaker = msg.speaker?.trim() || '玩家';
  const cleanTranscript = redactSensitive(msg.transcript.replace(/[\r\n]+/g, ' ').trim(), secretToken);
  return {
    type: DGR_EVENTS.playerVoice.type,
    ts,
    source: 'dgr',
    origin: DGR_EVENTS.playerVoice.origin,
    senderKey: 'dgr.voice',
    text: `[酒诡开麦][实时 ${clock}] ${speaker}语音转写：「${cleanTranscript}」。`,
  };
}

export function buildBridgeStatusEvent(
  timezone: string,
  statusText: string,
  secretToken?: string,
): Omit<EventEnvelope, 'cursor'> {
  return {
    type: DGR_EVENTS.bridgeStatus.type,
    ts: nowIso(timezone),
    source: 'dgr',
    origin: DGR_EVENTS.bridgeStatus.origin,
    senderKey: 'dgr.bridge',
    text: redactSensitive(`[酒诡连接] ${statusText}。`, secretToken),
  };
}

export function buildVisualRescueEvent(
  timezone: string,
  req: RescueRequestMessage,
  blobs: BlobInput[] | undefined,
  extraNoticeZh?: string,
  secretToken?: string,
): DgrPushEventInput {
  const phasePart = req.phase ? `｜阶段:${req.phase}` : '';
  const sizePart = req.width && req.height ? `｜画面:${req.width}x${req.height}` : '';
  const errPart = req.captureErrorZh ? `｜截屏异常:${req.captureErrorZh}` : '';
  const noticePart = extraNoticeZh ? `｜${extraNoticeZh}` : '';
  const text = redactSensitive(
    `[酒诡视觉救场] rescueToken=${req.rescueToken}｜原因:${req.reasonCode}(${req.diagnosticZh})｜步数:${req.stepsUsed}/${req.maxSteps}${phasePart}${sizePart}${errPart}${noticePart}。可调 dgr_screen_rescue 查看/点按恢复或选 give_up_to_human 交回真人。`,
    secretToken,
  );
  return {
    type: DGR_EVENTS.visualRescue.type,
    ts: nowIso(timezone),
    source: 'dgr',
    origin: DGR_EVENTS.visualRescue.origin,
    senderKey: 'dgr.rescue',
    text,
    ...(blobs && blobs.length > 0 ? { blobs } : {}),
  };
}

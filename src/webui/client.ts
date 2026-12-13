/**
 * Unnori Studio · 《酒鬼女神的酒诡》宿主页签主页（home）
 *
 * 约束：
 * - 对 cortico/* 仅使用 import type；全部渲染限定在 ctx.root 内；
 * - 严禁 document.body、innerHTML / insertAdjacentHTML 与彩色系统 Emoji；
 * - 所有矢量图标来自本地裁剪的 tools/unnori-icon-kit「云纪手绘 · 樱夜来信」（Unnori Studio MIT，双尺寸 std + <=18px mini）经 createElementNS + currentColor 渲染；
 * - 所有监听绑定 ctx.signal，await 后必判 ctx.signal.aborted，异步按钮加锁并校验响应序号。
 */
import type { WebUiClientBundle, WebUiPanelContext, WebUiKvRow } from 'cortico/web/shared/client-panel.ts';
import type {
  BridgeMode,
  CupPosteriorDto,
  DgrFemmeDiagnosticSnapshot,
  DgrPanelInstallSnapshot,
  DgrPanelSnapshot,
  PersonaMode,
  PetTimeoutPolicy,
  SolverAssistLevel,
  TargetEndingId,
  TurnPhaseId,
} from '../protocol.ts';
import { svgIcon, type IconId } from './icons.ts';

type UnTone = 'lavender' | 'sakura' | 'mint' | 'sky' | 'amber' | 'slate' | 'danger';

interface ActionResponse {
  ok: boolean;
  message: string;
  state: DgrPanelSnapshot;
}

const SVG_NS = 'http://www.w3.org/2000/svg';

const ENDING_OPTIONS: ReadonlyArray<{ value: TargetEndingId; zh: string; en: string }> = [
  { value: 'none', zh: '自由局（不指定结局）', en: 'Free Play (None)' },
  { value: 'auto_next_unowned', zh: '全成就自动巡航', en: 'Auto Next Unowned' },
  { value: 'END_000', zh: 'END_000 · 永劫沉沦', en: 'END_000 · Eternal Fall' },
  { value: 'END_010', zh: 'END_010 · 为你沉醉', en: 'END_010 · Intoxicated' },
  { value: 'END_020', zh: 'END_020 · 重见繁星', en: 'END_020 · See the Stars' },
  { value: 'END_030', zh: 'END_030 · 极寒冰狱', en: 'END_030 · Cocytus' },
  { value: 'END_040', zh: 'END_040 · 甜心已死', en: 'END_040 · Sweetheart Dead' },
  { value: 'END_050', zh: 'END_050 · 自我亵渎', en: 'END_050 · Self Blasphemy' },
  { value: 'END_060', zh: 'END_060 · 潘多拉魔盒', en: 'END_060 · Pandora Box' },
  { value: 'END_070', zh: 'END_070 · 心生地狱', en: 'END_070 · Inner Hell' },
  { value: 'END_080', zh: 'END_080 · 女神重临', en: 'END_080 · Goddess Reborn' },
  { value: 'END_090', zh: 'END_090 · 失乐园', en: 'END_090 · Paradise Lost' },
  { value: 'END_100', zh: 'END_100 · 为地狱干杯', en: 'END_100 · Cheers to Hell' },
];

const SPEED_OPTIONS: ReadonlyArray<{ value: string; zh: string; en: string }> = [
  { value: '1', zh: '1.0x 原速', en: '1.0x Normal' },
  { value: '2', zh: '2.0x 轻加速', en: '2.0x Fast' },
  { value: '3', zh: '3.0x 加速', en: '3.0x Faster' },
  { value: '4', zh: '4.0x 提速', en: '4.0x Brisk' },
  { value: '5', zh: '5.0x 速推', en: '5.0x Turbo' },
  { value: '8', zh: '8.0x 极速', en: '8.0x Ultra' },
  { value: '10', zh: '10.0x 上限', en: '10.0x Max' },
];

const PERSONA_OPTIONS: ReadonlyArray<{ value: PersonaMode; zh: string; en: string }> = [
  { value: 'companion', zh: '桌宠本人借壳（默认）', en: 'Companion Own Persona' },
  { value: 'canonical_rp', zh: '原作角色扮演（显式开启）', en: 'Canonical RP (Opt-In)' },
];

const TIMEOUT_OPTIONS: ReadonlyArray<{ value: PetTimeoutPolicy; zh: string; en: string }> = [
  { value: 'wait_forever', zh: '纯等桌宠拍板，不代打', en: 'Wait Forever (No Fallback)' },
  { value: 'solver_fallback', zh: '超时交回求解器兜底', en: 'Solver Fallback on Timeout' },
];

interface TierMeta {
  id: SolverAssistLevel;
  code: string;
  icon: IconId;
  nameZh: string;
  nameEn: string;
  badgeZh: string;
  badgeEn: string;
  badgeTone: UnTone;
  badgeIcon: IconId;
  hintZh: string;
  hintEn: string;
}

const SOLVER_TIERS: ReadonlyArray<TierMeta> = [
  {
    id: 'auto_l0',
    code: 'L0',
    icon: 'nori-robot',
    nameZh: '全自动速刷',
    nameEn: 'Full Autopilot',
    badgeZh: '已实测',
    badgeEn: 'Verified',
    badgeTone: 'mint',
    badgeIcon: 'nori-bloom-check',
    hintZh: '本地求解器独立直推，不抢键鼠，全程静默零 Token。',
    hintEn: 'Local solver runs natively in-process; zero input hijack, silent 0-token.',
  },
  {
    id: 'strategy_l1',
    code: 'L1',
    icon: 'nori-compass',
    nameZh: '策略指挥',
    nameEn: 'Strategy Command',
    badgeZh: '半实测 · 风格画大饼',
    badgeEn: 'Partial · Style WIP',
    badgeTone: 'amber',
    badgeIcon: 'nori-wrench',
    hintZh: '桌宠定结局路线与启停，求解器执行具体步；激进/放水风格仍在规划。',
    hintEn: 'Pet steers target ending and pause/resume while solver plays; playstyle knobs planned.',
  },
  {
    id: 'advisor_l2',
    code: 'L2',
    icon: 'nori-eye',
    nameZh: '军师辅助',
    nameEn: 'Advisor Assist',
    badgeZh: '已实测',
    badgeEn: 'Verified',
    badgeTone: 'mint',
    badgeIcon: 'nori-bloom-check',
    hintZh: '提供 Top-3 建议、酒杯后验与爆杯率，由真人或桌宠拍板。',
    hintEn: 'Shows Top-3 advice, cup posteriors, and bust odds for human or pet decisions.',
  },
  {
    id: 'pure_model_l3',
    code: 'L3',
    icon: 'nori-memory-jar',
    nameZh: '纯模型自主',
    nameEn: 'Pure Model',
    badgeZh: '实验 · 屏蔽已装',
    badgeEn: 'Exp · Filter Live',
    badgeTone: 'lavender',
    badgeIcon: 'nori-wrench',
    hintZh: '对桌宠彻底隐藏求解器评分、推明与隐藏杯概率，靠规则事实自主思考。',
    hintEn: 'Strips solver scores, deductions, and hidden cup probabilities from the model.',
  },
];

interface RoadmapRow {
  areaZh: string;
  areaEn: string;
  status: 'verified' | 'unverified' | 'planned';
  detailZh: string;
  detailEn: string;
}

const ROADMAP_ITEMS: ReadonlyArray<RoadmapRow> = [
  {
    areaZh: 'Steam 1.0.1.3088 进程内桥接注入与还原',
    areaEn: 'Steam 1.0.1.3088 In-Process Bridge Deploy & Restore',
    status: 'verified',
    detailZh: 'version.dll + dgr_bridge SHA-256 校验、自动备份与卸载还原已实机通过。',
    detailEn: 'Verified live with SHA-256 deploy, automatic backup, and clean restore.',
  },
  {
    areaZh: '玩家席读数、记牌后验与 L2 军师参谋',
    areaEn: 'Player Telemetry, Cup Posteriors & L2 Advisor',
    status: 'verified',
    detailZh: '手牌、酒池、规则倍率、验杯/推明与 Top-3 Expectiminimax 读数已实机验证。',
    detailEn: 'Verified live for hand cards, pool, rule multipliers, and Expectiminimax advice.',
  },
  {
    areaZh: 'L0 本地求解器全自动速刷',
    areaEn: 'L0 Local Solver Silent Autopilot',
    status: 'verified',
    detailZh: '进程内免焦点原生直调、时间倍速、60fps 抛硬币狙帧与第 5 道防删档护栏已实测。',
    detailEn: 'Verified live for background native calls, time dilation, coin-flip snipe, and reset guardrail.',
  },
  {
    areaZh: '11 结局路线规划与酒吧探索直调 / 雷达开关',
    areaEn: '11-Ending Route Planner & Bar Direct Interact / Radar',
    status: 'verified',
    detailZh: '自由局、全成就巡航、零剧透默认与全图灵魂雷达热切换已实测。',
    detailEn: 'Verified live for target endings, zero-spoiler default, and hot-toggle exploration radar.',
  },
  {
    areaZh: '魂穿女主席选杯（soul_takeover）',
    areaEn: 'Femme Seat Takeover (soul_takeover)',
    status: 'unverified',
    detailZh: '画大饼警告：仅通过离线模拟测试，尚未在 Steam 1.0.1.3088 实机跑通闭环；且需桌宠主动调用 dgr_autopilot(femmeEnabled=true) 才会上桌。',
    detailEn: 'Unverified live: passed mock loopback only. Requires the pet to call dgr_autopilot(femmeEnabled=true) and is unproven on live Steam 1.0.1.3088.',
  },
  {
    areaZh: '游戏内原生署名字幕（WB_ApproachMessage / dgr_say）',
    areaEn: 'Native Signed Subtitles (WB_ApproachMessage / dgr_say)',
    status: 'unverified',
    detailZh: '画大饼警告：仅通过离线模拟测试，真机弹出样式、显示回执与原版对白抢占行为尚未实测。',
    detailEn: 'Unverified live: tested in mock loopback only; real in-game display and dialogue preemption unconfirmed.',
  },
  {
    areaZh: 'L1 策略指挥 & L3 纯模型自主（pet_play 拍板）',
    areaEn: 'L1 Strategy Command & L3 Pure Model (pet_play)',
    status: 'unverified',
    detailZh: 'L3 求解器屏蔽层与 L1 路线指挥已落盘，待长局实机磨合；L1 风格偏好（激进/放水）与底层合法动作完全解耦仍未完成。',
    detailEn: 'Node L3 filter and L1 route routing are live, pending long-match live testing; playstyle knobs and full native action enumeration decoupling remain WIP.',
  },
  {
    areaZh: 'L2 游戏窗口视觉截屏救场（dgr_screen_rescue）',
    areaEn: 'L2 Window-Scoped Visual Rescue',
    status: 'unverified',
    detailZh: '窗口裁剪、步数熔断与降级护栏已实现，但真机异常卡死脱困样本有限。',
    detailEn: 'Window capture, step breaker, and text-only degrade are implemented with limited live recovery runs.',
  },
  {
    areaZh: 'P2 女主原生 16 种待机神态触发',
    areaEn: 'P2 Native 16 Femme Idle Expressions',
    status: 'planned',
    detailZh: '画大饼（规划中）：emotionTag 当前仅作协议透传，游戏侧尚未触发原版表情与待机动画。',
    detailEn: 'Planned: emotionTag is accepted in protocol only and does not trigger in-game animations yet.',
  },
  {
    areaZh: 'P3 女主自主选择梵诡与技能博弈',
    areaEn: 'P3 Autonomous Femme Rule Selection',
    status: 'planned',
    detailZh: '画大饼（规划中）：当前女主席即便跑通也只覆盖三选一杯，梵诡仍完全由原版 AI 决定。',
    detailEn: 'Planned: Femme rules remain controlled by native game AI.',
  },
  {
    areaZh: 'P4 双独立 AI 同桌公平对弈',
    areaEn: 'P4 Dual Independent AI Table Match',
    status: 'planned',
    detailZh: '画大饼（规划中）：当前桥接仅支持单活跃席位，玩家席与女主席各自独立模型博弈尚未实现。',
    detailEn: 'Planned: single active bridge seat only; dual-LLM match architecture is not built yet.',
  },
  {
    areaZh: '真人式 3D 酒吧自主寻路（找黑兔 / 逛厕所）',
    areaEn: 'Human-Like 3D Bar Pathfinding',
    status: 'planned',
    detailZh: '画大饼（规划中）：当前进程内探索采用效率直调，尚未开发第一人称自主走路与避障寻路。',
    detailEn: 'Planned: bar exploration currently uses direct native interaction rather than 3D walking navigation.',
  },
  {
    areaZh: '纯模型决策「赛后失误揭晓」直播复盘演出',
    areaEn: 'Post-Move Mistake Reveal Show Mode',
    status: 'planned',
    detailZh: '画大饼（规划中）：落子后自动对比求解器爆杯风险的节目效果尚未开发。',
    detailEn: 'Planned: automatic post-move solver hindsight comparison is not implemented yet.',
  },
];

function svgEl<K extends keyof SVGElementTagNameMap>(
  doc: Document,
  tag: K,
  attrs: Record<string, string | number>,
): SVGElementTagNameMap[K] {
  const el = doc.createElementNS(SVG_NS, tag);
  for (const [k, v] of Object.entries(attrs)) {
    el.setAttribute(k, String(v));
  }
  return el;
}

function phaseLabel(phase: TurnPhaseId | undefined, isEn: boolean): string {
  switch (phase) {
    case 'bottle_rack_setup':
      return isEn ? 'Bottle Rack' : '选酒架阶段';
    case 'trick_and_drink':
      return isEn ? 'Trick & Drink' : '出诡拼酒';
    case 'femme_rule_reveal':
      return isEn ? 'Rule Proposal' : '规则提案';
    case 'round_settling':
      return isEn ? 'Settling' : '回合结算';
    case 'bar_exploration':
      return isEn ? 'Bar Exploration' : '酒吧探索';
    default:
      return isEn ? 'Standby' : '局外待机';
  }
}

function endingLabel(id: TargetEndingId, isEn: boolean): string {
  const hit = ENDING_OPTIONS.find((e) => e.value === id);
  return hit ? (isEn ? hit.en : hit.zh) : id;
}

function modeTierLabel(mode: BridgeMode, tier: SolverAssistLevel, isEn: boolean): string {
  if (mode === 'soul_takeover') {
    return isEn ? 'Femme Seat · Exp' : '魂穿女主席 · 画大饼';
  }
  if (mode === 'solver_autopilot') {
    return tier === 'strategy_l1'
      ? isEn
        ? 'L1 Strategy Command'
        : 'L1 策略指挥'
      : isEn
        ? 'L0 Full Autopilot'
        : 'L0 全自动速刷';
  }
  const seatPrefix = mode === 'pet_play' ? (isEn ? 'Pet Seat' : '桌宠玩家席') : isEn ? 'Human Seat' : '真人玩家席';
  const tierSuffix =
    tier === 'pure_model_l3' ? (isEn ? 'L3 Pure Model' : 'L3 纯模型') : isEn ? 'L2 Advisor' : 'L2 军师';
  return `${seatPrefix} · ${tierSuffix}`;
}

function autopilotStatusMeta(
  status: string | undefined,
  paused: boolean,
  isEn: boolean,
): { text: string; tone: UnTone; icon?: IconId } {
  if (paused || status === 'paused_human') {
    return { text: isEn ? 'Paused' : '已急停挂起', tone: 'amber', icon: 'nori-pause' };
  }
  switch (status) {
    case 'running':
      return { text: isEn ? 'Running' : '托管运行中', tone: 'mint', icon: 'nori-bolt' };
    case 'paused_focus':
      return { text: isEn ? 'Waiting Focus' : '等待窗口焦点', tone: 'amber', icon: 'nori-pause' };
    case 'visual_rescue':
      return { text: isEn ? 'Visual Rescue' : '视觉救场中', tone: 'sakura', icon: 'nori-eye' };
    case 'degraded':
      return { text: isEn ? 'Degraded' : '降级参谋态', tone: 'amber', icon: 'nori-star-warning' };
    case 'stopped':
      return { text: isEn ? 'Breaker Tripped' : '安全熔断停机', tone: 'danger', icon: 'nori-shield-alert' };
    default:
      return { text: isEn ? 'Standby' : '待机', tone: 'slate' };
  }
}

function formatCupProof(cup: CupPosteriorDto, isEn: boolean): string {
  if (cup.consumed) return isEn ? 'Consumed' : '已饮用';
  const mult = typeof cup.cupMultiplier === 'number' && cup.cupMultiplier > 1 ? ` ×${cup.cupMultiplier}` : '';
  if (typeof cup.knownEffectiveProof === 'number') {
    const sign = cup.knownEffectiveProof > 0 ? '+' : '';
    return `${sign}${cup.knownEffectiveProof}°${mult}`;
  }
  if (cup.proofDistribution && Object.keys(cup.proofDistribution).length > 0) {
    return (
      Object.entries(cup.proofDistribution)
        .sort(([a], [b]) => Number(a) - Number(b))
        .map(([deg, p]) => `${deg}°:${Math.round(p * 100)}%`)
        .join(' / ') + mult
    );
  }
  return `E=${cup.expectedProof.toFixed(1)}°${mult}`;
}

function renderGaugeSvg(doc: Document, snap: DgrPanelSnapshot, isEn: boolean): SVGSVGElement {
  const s = snap.state;
  const inMatch = Boolean(s?.inMatch && s.player && s.femme);
  const svg = svgEl(doc, 'svg', {
    viewBox: inMatch ? '0 0 440 46' : '0 0 440 22',
    role: 'img',
    'aria-label': isEn ? 'Live game progress gauge' : '局内实时状态仪表条',
  });

  if (inMatch && s?.player && s?.femme) {
    const drawRow = (y: number, label: string, drunk: number, cap: number, baseFill: string, isPlayer: boolean) => {
      const safeCap = Math.max(1, cap);
      const ratio = Math.max(0, Math.min(1, drunk / safeCap));
      const fillColor = isPlayer
        ? ratio >= 0.85
          ? 'var(--danger, #c43d4b)'
          : ratio >= 0.65
            ? 'var(--warn, #d9822b)'
            : baseFill
        : ratio >= 0.85
          ? 'var(--un-dgr-lavender-dot)'
          : baseFill;

      const txt = svgEl(doc, 'text', {
        x: 0,
        y: y + 11,
        fill: 'var(--ink-soft, #5c5c60)',
        'font-size': 11,
        'font-weight': 600,
      });
      txt.textContent = label;
      svg.append(txt);

      const barX = 64;
      const barW = 304;
      svg.append(
        svgEl(doc, 'rect', {
          x: barX,
          y: y + 2,
          width: barW,
          height: 11,
          rx: 5.5,
          fill: 'var(--line, #e3e4e3)',
        }),
      );
      if (ratio > 0) {
        svg.append(
          svgEl(doc, 'rect', {
            x: barX,
            y: y + 2,
            width: Math.max(6, ratio * barW).toFixed(1),
            height: 11,
            rx: 5.5,
            fill: fillColor,
          }),
        );
      }

      const valTxt = svgEl(doc, 'text', {
        x: 440,
        y: y + 11,
        'text-anchor': 'end',
        fill: 'var(--ink, #1b1a1e)',
        'font-size': 11,
        'font-weight': 600,
      });
      valTxt.textContent = `${drunk}/${cap}°`;
      svg.append(valTxt);
    };

    drawRow(2, isEn ? 'Player' : '玩家', s.player.drunk, s.player.cap, 'var(--un-dgr-sky-dot)', true);
    drawRow(24, isEn ? 'Femme' : '梵·醺儿', s.femme.drunk, s.femme.cap, 'var(--un-dgr-sakura-dot)', false);
    return svg;
  }

  const exp = s?.exploration;
  svg.append(
    svgEl(doc, 'rect', {
      x: 0,
      y: 6,
      width: 440,
      height: 10,
      rx: 5,
      fill: 'var(--line, #e3e4e3)',
    }),
  );
  if (exp && exp.maxSearchCount > 0) {
    const ratio = Math.max(0, Math.min(1, exp.remainingSearchCount / exp.maxSearchCount));
    if (ratio > 0) {
      svg.append(
        svgEl(doc, 'rect', {
          x: 0,
          y: 6,
          width: Math.max(8, ratio * 440).toFixed(1),
          height: 10,
          rx: 5,
          fill: 'var(--un-dgr-mint-dot)',
        }),
      );
    }
  } else if (snap.connected) {
    svg.append(
      svgEl(doc, 'rect', {
        x: 0,
        y: 6,
        width: 440,
        height: 10,
        rx: 5,
        fill: 'var(--un-dgr-sky-dot)',
        opacity: 0.45,
      }),
    );
  }
  return svg;
}

function mountHome(ctx: WebUiPanelContext): void {
  const ui = ctx.ui;
  const doc = ctx.root.ownerDocument;
  const isEn = ctx.language !== 'zh' && ctx.language !== 'zh-Hant';
  const t = (zh: string, en: string): string => (isEn ? en : zh);

  const root = ui.h('div', 'un-dgr-root');
  ctx.root.replaceChildren(root);

  const setIconContent = (el: HTMLElement, iconId: IconId, text: string, size = 14): void => {
    el.classList.add('un-dgr-icon-inline');
    el.replaceChildren(svgIcon(doc, iconId, size, 'un-dgr-ico'), doc.createTextNode(text));
  };

  const setUnPill = (el: HTMLSpanElement, text: string, tone: UnTone, iconId?: IconId): void => {
    el.className = iconId ? 'un-dgr-pill has-icon' : 'un-dgr-pill';
    el.dataset.tone = tone;
    if (iconId) {
      el.replaceChildren(svgIcon(doc, iconId, 13, 'un-dgr-ico'), doc.createTextNode(text));
    } else {
      el.textContent = text;
    }
  };

  const makeUnPill = (text: string, tone: UnTone, iconId?: IconId): HTMLSpanElement => {
    const el = ui.h('span', 'un-dgr-pill');
    setUnPill(el, text, tone, iconId);
    return el;
  };

  const setMsg = (el: HTMLDivElement, text: string, bad = false): void => {
    el.textContent = text;
    el.classList.toggle('bad', bad);
  };

  let currentState: DgrPanelSnapshot | null = null;
  let busy = false;
  let stateSeq = 0;
  let installAutoFoldInitialized = false;

  // =========================================================================
  // Zone 1. 顶部实时状态与酒桌仪表票据卡
  // =========================================================================
  const topTicket = ui.h('div', 'un-dgr-ticket');
  const topHead = ui.h('div', 'un-dgr-ticket-head');
  const topTitle = ui.h('div', 'un-dgr-title un-dgr-icon-inline');
  topTitle.append(
    svgIcon(doc, 'nori-wine', 20, 'un-dgr-ico'),
    doc.createTextNode(t('酒桌实况', 'Live Table')),
    svgIcon(doc, 'nori-sakura', 14, 'un-dgr-ico un-dgr-star'),
  );

  const headRight = ui.h('div', 'un-dgr-head-right');
  const installPill = makeUnPill(t('检测中...', 'Checking...'), 'slate');
  const connPill = makeUnPill(t('未连线', 'Offline'), 'slate', 'nori-disconnect');
  const modePill = makeUnPill(t('L2 军师', 'L2 Advisor'), 'sky', 'nori-eye');
  const statusPill = makeUnPill(t('待机', 'Standby'), 'slate');

  const pauseBtn = ui.button('', {
    size: 'sm',
    onClick: () => {
      void runAction('togglePause', []);
    },
  });
  setIconContent(pauseBtn, 'nori-pause', t('急停', 'Pause'), 14);
  pauseBtn.hidden = true;

  const refreshBtn = ui.button('', {
    size: 'sm',
    onClick: () => {
      void refreshSnapshot();
    },
  });
  setIconContent(refreshBtn, 'nori-petal-refresh', t('刷新', 'Refresh'), 14);

  headRight.append(installPill, connPill, modePill, statusPill, pauseBtn, refreshBtn);
  topHead.append(topTitle, headRight);

  const ticketDivider = ui.h('hr', 'un-dgr-ticket-divider');
  const gaugeWrap = ui.h('div', 'un-dgr-gauge-wrap');
  const gaugeSvgHost = ui.h('div', 'un-dgr-svg-wrap');
  const gaugeMeta = ui.h('div', 'un-dgr-gauge-meta un-dgr-tabular');
  gaugeWrap.append(gaugeSvgHost, gaugeMeta);

  const statsHost = ui.h('div', '');
  topTicket.append(topHead, ticketDivider, gaugeWrap, statsHost);

  // =========================================================================
  // Zone 2. 分档控制台：席位解耦 + 求解器 L0-L3 四档热切换 + 场景化操控
  // =========================================================================
  const deck = ui.h('div', 'un-dgr-deck');
  const deckHead = ui.h('div', 'un-dgr-deck-head');
  const deckTitle = ui.h('div', 'un-dgr-title');
  setIconContent(deckTitle, 'nori-swap', t('席位与智能辅助分档', 'Seat & Assist Tier Deck'), 18);
  const deckLegend = ui.h('div', 'un-dgr-head-right');
  deckLegend.append(
    makeUnPill(t('已实测', 'Verified'), 'mint', 'nori-bloom-check'),
    makeUnPill(t('未实机 / 画大饼', 'Unverified / WIP'), 'amber', 'nori-wrench'),
  );
  deckHead.append(deckTitle, deckLegend);

  // 2A. 席位模式（3 张分段卡）
  const seatGrid = ui.h('div', 'un-dgr-seat-grid');

  const makeSeatButton = (
    seatKey: 'human' | 'pet' | 'femme',
    icon: IconId,
    titleZh: string,
    titleEn: string,
    descZh: string,
    descEn: string,
    badgeZh: string,
    badgeEn: string,
    badgeTone: UnTone,
    badgeIcon: IconId,
    onClick: () => void,
  ): HTMLButtonElement => {
    const btn = doc.createElement('button');
    btn.type = 'button';
    btn.className = 'un-dgr-seat-btn';
    btn.dataset.seat = seatKey;
    btn.setAttribute('aria-pressed', 'false');

    const top = ui.h('div', 'un-dgr-seat-top');
    const nameEl = ui.h('span', 'un-dgr-seat-name');
    setIconContent(nameEl, icon, t(titleZh, titleEn), 15);
    const badgeEl = makeUnPill(t(badgeZh, badgeEn), badgeTone, badgeIcon);
    top.append(nameEl, badgeEl);

    const descEl = ui.h('span', 'un-dgr-tier-hint', t(descZh, descEn));
    btn.append(top, descEl);
    btn.addEventListener('click', onClick, { signal: ctx.signal });
    return btn;
  };

  const seatHumanBtn = makeSeatButton(
    'human',
    'nori-eye',
    '真人坐玩家席',
    'Human Player Seat',
    '你亲自玩，桌宠观战参谋或纯聊。',
    'You play; pet watches as advisor or chat companion.',
    '已实测',
    'Verified',
    'mint',
    'nori-bloom-check',
    () => {
      const curTier = currentState?.config.solverAssistLevel;
      const nextTier: SolverAssistLevel = curTier === 'pure_model_l3' ? 'pure_model_l3' : 'advisor_l2';
      void onQuickParamChange({ bridgeMode: 'advisor_watch', solverAssistLevel: nextTier });
    },
  );

  const seatPetBtn = makeSeatButton(
    'pet',
    'nori-gamepad',
    '桌宠 / 求解器坐玩家席',
    'Pet / Solver Player Seat',
    '支持 L0 全自动速刷到 L3 纯模型亲手玩。',
    'Switch live between L0 autopilot and L3 pure-model play.',
    'L0 已实测',
    'L0 Verified',
    'sky',
    'nori-bloom-check',
    () => {
      const curMode = currentState?.config.bridgeMode;
      const curTier = currentState?.config.solverAssistLevel ?? 'advisor_l2';
      if (curMode === 'solver_autopilot' || curMode === 'pet_play') return;
      const nextMode: BridgeMode = curTier === 'auto_l0' || curTier === 'strategy_l1' ? 'solver_autopilot' : 'pet_play';
      void onModeOrTierSwitch(nextMode, curTier);
    },
  );

  const seatFemmeBtn = makeSeatButton(
    'femme',
    'nori-crown',
    '魂穿女主席',
    'Femme Seat Takeover',
    '桌宠自主决定是否替女主选杯与发署名字幕。',
    'Pet optionally chooses Femme glasses and signed subtitles.',
    '画大饼 · 未实机',
    'WIP · Unverified',
    'sakura',
    'nori-wrench',
    () => {
      void onQuickParamChange({ bridgeMode: 'soul_takeover' });
    },
  );

  seatGrid.append(seatHumanBtn, seatPetBtn, seatFemmeBtn);

  // 2B. 求解器辅助四档热切换（L0 - L3，玩家席模式下显示）
  const tierSection = ui.h('div', 'un-dgr-stack');
  const tierHead = ui.h('div', 'un-dgr-subhead');
  setIconContent(tierHead, 'nori-sliders', t('求解器辅助四档热切换', 'Solver Assist Tiers (Hot-Switch)'), 14);

  const tierGrid = ui.h('div', 'un-dgr-tier-grid');
  tierGrid.setAttribute('role', 'radiogroup');
  tierGrid.setAttribute('aria-label', t('求解器辅助档位', 'Solver Assist Tier'));

  const tierButtons = new Map<SolverAssistLevel, HTMLButtonElement>();
  for (const meta of SOLVER_TIERS) {
    const btn = doc.createElement('button');
    btn.type = 'button';
    btn.className = 'un-dgr-tier-card';
    btn.dataset.tier = meta.id;
    btn.setAttribute('role', 'radio');
    btn.setAttribute('aria-checked', 'false');

    const top = ui.h('div', 'un-dgr-tier-top');
    const codeSpan = ui.h('span', 'un-dgr-tier-code', meta.code);
    const badge = makeUnPill(t(meta.badgeZh, meta.badgeEn), meta.badgeTone, meta.badgeIcon);
    top.append(codeSpan, badge);

    const nameEl = ui.h('span', 'un-dgr-tier-name');
    setIconContent(nameEl, meta.icon, t(meta.nameZh, meta.nameEn), 14);
    const hintEl = ui.h('span', 'un-dgr-tier-hint', t(meta.hintZh, meta.hintEn));

    btn.append(top, nameEl, hintEl);
    btn.addEventListener(
      'click',
      () => {
        void onTierCardClick(meta.id);
      },
      { signal: ctx.signal },
    );
    tierButtons.set(meta.id, btn);
    tierGrid.append(btn);
  }
  tierSection.append(tierHead, tierGrid);

  // 2C. 硬件安全锁告警条
  const lockNotice = ui.h('div', 'un-dgr-banner');
  lockNotice.dataset.tone = 'amber';
  lockNotice.hidden = true;

  // 2D-1. 场景化面板：L0 / L1 全自动托管与策略指挥条
  const autopilotPanel = ui.h('div', 'un-dgr-context-box');
  const autoGrindRow = ui.h('div', 'un-dgr-autogrind-row');
  const autoGrindInfo = ui.h('div', 'un-dgr-autogrind-info');
  const autoGrindHead = ui.h('div', 'un-dgr-autogrind-head');
  const autoGrindTitle = ui.h('div', 'un-dgr-title');
  setIconContent(autoGrindTitle, 'nori-robot', t('进程内托管控制台', 'In-Process Autopilot Controls'), 15);
  const autoGrindPill = makeUnPill(t('已关闭', 'Off'), 'slate');
  autoGrindHead.append(autoGrindTitle, autoGrindPill);

  const autoGrindDesc = ui.h('p', 'un-dgr-desc', '');
  const autoGrindLive = ui.h('div', 'un-dgr-autogrind-live');
  autoGrindLive.hidden = true;
  autoGrindInfo.append(autoGrindHead, autoGrindDesc, autoGrindLive);

  const autoGrindCtrl = ui.h('div', 'un-dgr-autogrind-ctrl');
  const autoSpeedSelect = ui.select({
    options: SPEED_OPTIONS.map((s) => ({ value: s.value, label: isEn ? s.en : s.zh })),
    onChange: (value) => {
      const rate = Number(value);
      if (Number.isFinite(rate)) {
        void onQuickParamChange({ timeDilation: rate });
      }
    },
  });
  autoSpeedSelect.setAttribute('aria-label', t('进程内倍速', 'Time Dilation'));
  autoSpeedSelect.classList.add('un-dgr-autogrind-speed');

  const autoSwitchBtn = doc.createElement('button');
  autoSwitchBtn.type = 'button';
  autoSwitchBtn.setAttribute('role', 'switch');
  autoSwitchBtn.setAttribute('aria-checked', 'false');
  autoSwitchBtn.className = 'un-dgr-switch';
  const autoSwitchTrack = ui.h('span', 'un-dgr-switch-track');
  const autoSwitchThumb = ui.h('span', 'un-dgr-switch-thumb');
  autoSwitchTrack.append(autoSwitchThumb);
  const autoSwitchLabel = ui.h('span', 'un-dgr-switch-label', t('开启速刷', 'Start'));
  autoSwitchBtn.append(autoSwitchTrack, autoSwitchLabel);
  autoSwitchBtn.addEventListener(
    'click',
    () => {
      const currentlyOn = isAutoGrindActive(currentState);
      const speedVal = Number(autoSpeedSelect.value);
      const args = !currentlyOn && Number.isFinite(speedVal) ? [true, speedVal] : [!currentlyOn];
      void runAction('setAutoGrind', args, paramMsg);
    },
    { signal: ctx.signal },
  );

  autoGrindCtrl.append(autoSpeedSelect, autoSwitchBtn);
  autoGrindRow.append(autoGrindInfo, autoGrindCtrl);

  const autoSubGrid = ui.h('div', 'un-dgr-auto-subgrid');
  const autoEndingSelect = ui.select({
    options: ENDING_OPTIONS.map((e) => ({ value: e.value, label: isEn ? e.en : e.zh })),
    onChange: (value) => {
      void onQuickParamChange({ targetEnding: value });
    },
  });
  const autoEndingField = ui.field(t('目标结局路线', 'Target Ending'), autoEndingSelect);
  autoEndingField.classList.add('un-dgr-param-field');

  const autoToggleCol = ui.h('div', 'un-dgr-toggle-row un-dgr-auto-toggles');
  const fastSkipToggle = ui.checkbox(t('自动跳过可跳过过场', 'Auto-Skip Cutscenes'), {
    title: t('进程内托管时原生调用 RequestSkip 跳过过场', 'Invokes native RequestSkip on skippable cutscenes'),
    onChange: (checked) => {
      void onQuickParamChange({ enableFastSkip: checked });
    },
  });
  const autoRadarToggle = ui.checkbox(t('全图灵魂雷达', 'Exploration Radar'), {
    title: t('开启后在酒吧探索阶段读取全图灵魂分布并按价值排序', 'Shows map-wide soul spots ranked by route value'),
    onChange: (checked) => {
      void onQuickParamChange({ enableSearchRadar: checked });
    },
  });
  autoToggleCol.append(fastSkipToggle.el, autoRadarToggle.el);
  autoSubGrid.append(autoEndingField, autoToggleCol);
  autopilotPanel.append(autoGrindRow, autoSubGrid);

  // 2D-2. 场景化面板：L2 / L3 参谋与桌宠亲手玩控制条
  const playerPanel = ui.h('div', 'un-dgr-context-box');
  const playerParamGrid = ui.h('div', 'un-dgr-param-grid');

  const playerSeatSelect = ui.select({
    options: [
      { value: 'advisor_watch', label: t('真人亲自操作（只读参谋）', 'Human Controls Player') },
      { value: 'pet_play', label: t('桌宠亲手操作玩家席', 'Pet Controls Player Seat') },
    ],
    onChange: (value) => {
      const nextMode = value === 'pet_play' ? 'pet_play' : 'advisor_watch';
      const curTier = currentState?.config.solverAssistLevel ?? 'advisor_l2';
      const nextTier: SolverAssistLevel = curTier === 'pure_model_l3' ? 'pure_model_l3' : 'advisor_l2';
      void onModeOrTierSwitch(nextMode, nextTier);
    },
  });
  const playerSeatField = ui.field(t('玩家席操控权', 'Player Seat Control'), playerSeatSelect);
  playerSeatField.classList.add('un-dgr-param-field');

  const playerEndingSelect = ui.select({
    options: ENDING_OPTIONS.map((e) => ({ value: e.value, label: isEn ? e.en : e.zh })),
    onChange: (value) => {
      void onQuickParamChange({ targetEnding: value });
    },
  });
  const playerEndingField = ui.field(t('目标结局路线', 'Target Ending'), playerEndingSelect);
  playerEndingField.classList.add('un-dgr-param-field');

  const timeoutSelect = ui.select({
    options: TIMEOUT_OPTIONS.map((opt) => ({ value: opt.value, label: isEn ? opt.en : opt.zh })),
    onChange: (value) => {
      void onQuickParamChange({ petTimeoutPolicy: value });
    },
  });
  const timeoutField = ui.field(t('桌宠思考超时策略', 'Pet Timeout Policy'), timeoutSelect);
  timeoutField.classList.add('un-dgr-param-field');

  playerParamGrid.append(playerSeatField, playerEndingField, timeoutField);

  const playerToggleRow = ui.h('div', 'un-dgr-toggle-row');
  const hwToggle = ui.checkbox(t('允许自动操作游戏', 'Allow Autonomous Input'), {
    title: t('高权限总锁：开启后才允许桌宠亲手玩或全自动速刷执行动作', 'Master safety gate for Pet Play and Solver Autopilot'),
    onChange: (checked) => {
      void onToggleHardwareAuth(checked);
    },
  });
  const radarToggle = ui.checkbox(t('酒吧探索雷达', 'Bar Exploration Radar'), {
    title: t('关闭时保持拟真人零剧透；开启后展示全图灵魂分布', 'Off = human-like zero-spoiler; On = map-wide soul radar'),
    onChange: (checked) => {
      void onQuickParamChange({ enableSearchRadar: checked });
    },
  });
  const playerSpeakToggle = ui.checkbox(t('允许局内字幕', 'Allow Subtitles'), {
    title: t('控制桌宠是否可发送局内署名字幕（实机未验证）', 'Allows signed in-game subtitles (unverified live)'),
    onChange: (checked) => {
      void onQuickParamChange({ allowModelSpeak: checked });
    },
  });
  playerToggleRow.append(hwToggle.el, radarToggle.el, playerSpeakToggle.el);

  const pureModelNotice = ui.h('div', 'un-dgr-banner');
  pureModelNotice.dataset.tone = 'lavender';
  pureModelNotice.hidden = true;
  const pureBody = ui.h('div', 'un-dgr-banner-body');
  pureBody.append(
    svgIcon(doc, 'nori-memory-jar', 16, 'un-dgr-ico'),
    doc.createTextNode(
      t(
        'L3 纯模型自主生效中：已向桌宠隐藏求解器评分、推明与隐藏杯概率，并将合法动作按 ID 排序避免暗示。下方实况区仍可作你的观战参考。',
        'L3 Pure Model active: solver scores, deductions, and hidden cup probabilities are stripped from the pet, with neutral action ordering.',
      ),
    ),
  );
  pureModelNotice.append(pureBody);

  playerPanel.append(playerParamGrid, playerToggleRow, pureModelNotice);

  // 2D-3. 场景化面板：魂穿女主席（实验画大饼警告 + 实时诊断 + 邀请重推 + 表达/身份解耦）
  const femmePanel = ui.h('div', 'un-dgr-context-box');

  const femmeCaveatBanner = ui.h('div', 'un-dgr-banner');
  femmeCaveatBanner.dataset.tone = 'sakura';
  const femmeCaveatBody = ui.h('div', 'un-dgr-banner-body');
  femmeCaveatBody.append(
    svgIcon(doc, 'nori-wrench', 16, 'un-dgr-ico'),
    doc.createTextNode(
      t(
        '未实机验证（实验画大饼）：魂穿女主选杯与原生署名字幕目前仅通过离线模拟测试，尚未在 Steam 1.0.1.3088 真机跑通闭环。此外，为遵循桌宠自主原则，切入此模式不会强制接管——必须由桌宠主动调用 dgr_autopilot(femmeEnabled=true) 才会上桌。',
        'Unverified live (experimental): Femme glass selection and native subtitles have only passed mock loopback tests, not live Steam 1.0.1.3088 yet. Your pet must also opt in via dgr_autopilot(femmeEnabled=true).',
      ),
    ),
  );
  femmeCaveatBanner.append(femmeCaveatBody);

  const femmeDiagBanner = ui.h('div', 'un-dgr-banner');
  femmeDiagBanner.dataset.tone = 'amber';
  const femmeDiagBody = ui.h('div', 'un-dgr-banner-body');
  const inviteBtn = ui.button('', {
    variant: 'primary',
    size: 'sm',
    onClick: () => {
      void runAction('inviteFemmeSeat', [], paramMsg);
    },
  });
  setIconContent(inviteBtn, 'nori-paper-plane', t('重新邀请桌宠上桌', 'Re-Invite Pet'), 14);
  femmeDiagBanner.append(femmeDiagBody, inviteBtn);

  const femmeFormGrid = ui.h('div', 'un-dgr-param-grid cols-2');
  const personaSelect = ui.select({
    options: PERSONA_OPTIONS.map((p) => ({ value: p.value, label: isEn ? p.en : p.zh })),
    onChange: (value) => {
      void onQuickParamChange({ personaMode: value });
    },
  });
  const personaField = ui.field(t('身份与表达口径', 'Persona & Framing'), personaSelect);
  personaField.classList.add('un-dgr-param-field');

  const speakerInput = ui.input({
    placeholder: t('默认：桌宠（最多16字）', 'Default: 桌宠 (max 16 chars)'),
  });
  speakerInput.maxLength = 16;
  const speakerApplyBtn = ui.button(t('应用署名', 'Save'), {
    size: 'sm',
    onClick: () => {
      void onQuickParamChange({ speakerName: speakerInput.value.trim() });
    },
  });
  const speakerRow = ui.h('div', 'un-dgr-inline-input');
  speakerRow.append(speakerInput, speakerApplyBtn);
  const speakerField = ui.field(t('局内字幕署名', 'Subtitle Speaker Name'), speakerRow);
  speakerField.classList.add('un-dgr-param-field');

  femmeFormGrid.append(personaField, speakerField);

  const femmeToggleRow = ui.h('div', 'un-dgr-toggle-row');
  const modelActToggle = ui.checkbox(t('允许女主选杯（未实机验证）', 'Allow Femme Choices (Unverified)'), {
    title: t('允许桌宠接受邀请替女主选杯；关闭后立即交回原版 AI', 'Lets the pet opt in to Femme glass selection'),
    onChange: (checked) => {
      void onQuickParamChange({ allowModelAct: checked });
    },
  });
  const modelSpeakToggle = ui.checkbox(t('允许局内字幕（未实机验证）', 'Allow Subtitles (Unverified)'), {
    title: t('关闭时所有 dgr_say 与动作附言均会被拒绝', 'Required for dgr_say and move-attached subtitles'),
    onChange: (checked) => {
      void onQuickParamChange({ allowModelSpeak: checked });
    },
  });
  femmeToggleRow.append(modelActToggle.el, modelSpeakToggle.el);

  femmePanel.append(femmeCaveatBanner, femmeDiagBanner, femmeFormGrid, femmeToggleRow);

  const paramMsg = ui.msgline('');

  deck.append(deckHead, seatGrid, tierSection, lockNotice, autopilotPanel, playerPanel, femmePanel, paramMsg);

  // =========================================================================
  // Zone 3. 局内实况明细卡片
  // =========================================================================
  const liveSheet = ui.sheet({
    title: t('局内实况明细', 'Live Game Telemetry'),
    desc: t(
      '随牌桌对局、酒吧探索与女主席隔离视野自适应展示实时数据。',
      'Adapts automatically to active table matches, bar exploration, or isolated Femme view.',
    ),
  });
  const liveHost = ui.h('div', 'un-dgr-stack');
  liveSheet.body.append(liveHost);

  // =========================================================================
  // Zone 4. 能力实测状态与画大饼清单（透明诚实分级）
  // =========================================================================
  const roadmapDetails = ui.h('details', 'un-dgr-fold');
  const roadmapSummary = ui.h('summary', 'un-dgr-fold-summary');
  const roadmapTitle = ui.h('span', '');
  setIconContent(roadmapTitle, 'nori-wrench', t('能力实测状态与画大饼清单', 'Verification Status & Planned Roadmap'), 15);
  const verifiedCount = ROADMAP_ITEMS.filter((r) => r.status === 'verified').length;
  const unverifiedCount = ROADMAP_ITEMS.filter((r) => r.status === 'unverified').length;
  const plannedCount = ROADMAP_ITEMS.filter((r) => r.status === 'planned').length;
  const roadmapCounts = ui.h('div', 'un-dgr-head-right');
  roadmapCounts.append(
    makeUnPill(t(`已实测 ${verifiedCount}`, `Verified ${verifiedCount}`), 'mint', 'nori-bloom-check'),
    makeUnPill(t(`未实机 ${unverifiedCount}`, `Unverified ${unverifiedCount}`), 'amber', 'nori-wrench'),
    makeUnPill(t(`画大饼 ${plannedCount}`, `Planned ${plannedCount}`), 'sakura', 'nori-hourglass'),
  );
  roadmapSummary.append(roadmapTitle, roadmapCounts);

  const roadmapBody = ui.h('div', 'un-dgr-fold-body');
  const roadmapTable = ui.table({
    head: [t('能力项', 'Capability'), t('诚实状态', 'Honest Status'), t('现状说明', 'Reality Check')],
  });
  for (const row of ROADMAP_ITEMS) {
    const pill =
      row.status === 'verified'
        ? makeUnPill(t('已实机验证', 'Verified Live'), 'mint', 'nori-bloom-check')
        : row.status === 'unverified'
          ? makeUnPill(t('未实机验证 · 画大饼', 'Unverified · WIP'), 'amber', 'nori-wrench')
          : makeUnPill(t('规划中 · 画大饼', 'Planned · Roadmap'), 'sakura', 'nori-hourglass');
    roadmapTable.addRow([t(row.areaZh, row.areaEn), pill, t(row.detailZh, row.detailEn)]);
  }
  roadmapBody.append(roadmapTable.el);
  roadmapDetails.append(roadmapSummary, roadmapBody);

  // =========================================================================
  // Zone 5. Steam 目录与进程内注入（就绪后自动折叠省空间，异常/未装自动展开）
  // =========================================================================
  const installDetails = ui.h('details', 'un-dgr-fold');
  installDetails.open = true;
  const installSummary = ui.h('summary', 'un-dgr-fold-summary');
  const installSummaryTitle = ui.h('span', '');
  setIconContent(installSummaryTitle, 'nori-syringe', t('Steam 目录与进程内桥接部署', 'Steam Folder & Bridge Deployment'), 15);
  const installSummaryPill = makeUnPill(t('检测中...', 'Checking...'), 'slate');
  installSummary.append(installSummaryTitle, installSummaryPill);

  const installBody = ui.h('div', 'un-dgr-fold-body');
  const onboardBanner = ui.h(
    'div',
    'un-dgr-onboard',
    t(
      '3 步上手：① 关闭游戏并确认下方 Steam 目录；② 点击「一键注入桥接」写入并校验 SHA-256；③ 从 Steam 启动游戏自动回环连线。',
      'Quick Start: 1. Close the game and confirm the Steam folder. 2. Click One-Click Inject with SHA-256 verification. 3. Launch from Steam to connect.',
    ),
  );

  const pathInput = ui.input({
    cls: 'mono un-dgr-path-input',
    placeholder: t('留空自动识别 Steam 路径', 'Leave empty for Steam auto-detection'),
  });
  const pickBtn = ui.button('', {
    size: 'sm',
    onClick: () => {
      void onPickDir();
    },
  });
  setIconContent(pickBtn, 'nori-open-folder', t('选择目录', 'Browse...'), 14);

  const redetectBtn = ui.button(t('重测 Steam', 'Auto-Detect'), {
    size: 'sm',
    onClick: () => {
      void runAction('detectSteam', [true]);
    },
  });
  const pathRow = ui.h('div', 'un-dgr-path-row');
  pathRow.append(pathInput, pickBtn, redetectBtn);

  const installActions = ui.actions();
  const injectBtn = ui.button('', {
    variant: 'primary',
    onClick: () => {
      void runAction('install', []);
    },
  });
  setIconContent(injectBtn, 'nori-syringe', t('一键注入桥接', 'One-Click Inject'), 15);

  const saveDirBtn = ui.button(t('应用路径', 'Apply Path'), {
    size: 'sm',
    onClick: () => {
      void runAction('setGameDir', [pathInput.value.trim()]);
    },
  });

  const uninstallBtn = ui.button('', {
    variant: 'danger',
    size: 'sm',
    onClick: () => {
      void onConfirmUninstall();
    },
  });
  setIconContent(uninstallBtn, 'nori-paper-bin', t('清空注入并还原', 'Uninstall & Restore'), 14);

  installActions.append(injectBtn, saveDirBtn, uninstallBtn);
  const installMsg = ui.msgline('');

  const capRow = ui.h('div', 'un-dgr-cap-row');
  const maintKvHost = ui.h('div', '');
  installBody.append(onboardBanner, pathRow, installActions, installMsg, capRow, maintKvHost);
  installDetails.append(installSummary, installBody);

  // =========================================================================
  // Zone 6. 次级折叠：近期战绩复盘
  // =========================================================================
  const historyDetails = ui.h('details', 'un-dgr-fold');
  const historySummary = ui.h('summary', 'un-dgr-fold-summary');
  const historySummaryInner = ui.h('span', '');
  setIconContent(historySummaryInner, 'nori-star-clock', t('近期战绩复盘', 'Recent Match Recaps'), 15);
  const historyCountPill = makeUnPill('0', 'slate');
  historySummary.append(historySummaryInner, historyCountPill);

  const historyBody = ui.h('div', 'un-dgr-fold-body');
  const historyTable = ui.table({
    head: [t('时间', 'Time'), t('轮次', 'Round'), t('结果', 'Outcome'), t('摘要', 'Summary')],
    maxHeight: '240px',
  });
  historyBody.append(historyTable.el);
  historyDetails.append(historySummary, historyBody);

  root.append(topTicket, deck, liveSheet.el, roadmapDetails, installDetails, historyDetails);

  // =========================================================================
  // 状态判断与渲染函数
  // =========================================================================
  function isAutoGrindActive(snap: DgrPanelSnapshot | null): boolean {
    if (!snap) return false;
    return snap.config.effectiveBridgeMode === 'solver_autopilot' && !snap.config.autopilotPaused;
  }

  function renderFemmeDiagnostic(diag: DgrFemmeDiagnosticSnapshot, snap: DgrPanelSnapshot): void {
    let tone: UnTone = 'amber';
    let icon: IconId = 'nori-star-warning';
    let message = '';
    let showInvite = false;

    switch (diag.code) {
      case 'disconnected':
        tone = 'amber';
        icon = 'nori-disconnect';
        message = t(
          '游戏尚未连入桥接。请确认已注入 v0.8.0+ 桥接并从 Steam 启动游戏。',
          'Game bridge is offline. Ensure v0.8.0+ bridge is installed and launch from Steam.',
        );
        break;
      case 'no_capability':
        tone = 'amber';
        icon = 'nori-star-warning';
        message = t(
          '当前连入的桥接客户端不支持女主席能力（需 v0.8.0+ 进程内桥接）。',
          'Connected bridge build does not advertise Femme takeover capability (requires v0.8.0+).',
        );
        break;
      case 'paused':
        tone = 'amber';
        icon = 'nori-pause';
        message = t(
          '当前处于急停暂停态，女主席已自动交回原版 AI；点击顶部「恢复」即可重新开放席位。',
          'Autopilot is paused; Femme seat is handed back to native AI until resumed.',
        );
        break;
      case 'act_disabled':
        tone = 'amber';
        icon = 'nori-star-warning';
        message = t(
          '「允许女主选杯」当前关闭，桌宠仅可旁观。勾选下方开关即可允许桌宠申请接席。',
          'Allow Femme Choices is off; enable it below so your pet can opt in.',
        );
        break;
      case 'not_in_match':
        tone = 'sky' as UnTone;
        icon = 'nori-eye';
        message = t(
          '已连入游戏，等待进入牌局并开放女主选杯窗口（进入牌局后会自动向桌宠发一次邀请）。',
          'Connected; waiting for an active match with Femme glass selection ready.',
        );
        showInvite = true;
        break;
      case 'deciding':
        tone = 'mint';
        icon = 'nori-sparkle';
        message = t(
          `桌宠正在抉择本手女主选杯（待决策令牌 ${snap.pendingDecision?.turnToken ?? ''}）……`,
          `Pet is deciding the Femme glass choice now (token ${snap.pendingDecision?.turnToken ?? ''})...`,
        );
        break;
      case 'joined_waiting_window':
        tone = 'mint';
        icon = 'nori-sparkle';
        message = t(
          '桌宠已接席（femmeEnabled=true），正等待游戏下一次触发女主选杯窗口。若真机仍未拦截，说明原版 1.0.1.3088 钩子尚未命中。',
          'Pet opted in (femmeEnabled=true) and is waiting for the next native Femme selection window.',
        );
        break;
      case 'waiting_pet_opt_in':
      default:
        tone = 'amber';
        icon = 'nori-heart-chat';
        message = diag.offeredSeat
          ? t(
              '这就是刚刚没起效的直接原因：牌局与权限已就绪，但桌宠收到通知后未调用 dgr_autopilot(femmeEnabled=true) 入座（目前仍由原版 AI 选杯）。可点右侧重新提醒桌宠，或在聊天里直接叫她上桌。',
              'Ready in-match, but your pet has not called dgr_autopilot(femmeEnabled=true) yet (native AI is still picking). Click Re-Invite or ask your pet in chat.',
            )
          : t(
              '已就绪，等待向桌宠发送女主席入座邀请。',
              'Ready in-match; waiting to invite your pet to the Femme seat.',
            );
        showInvite = true;
        break;
    }

    if (!diag.speakEnabled) {
      message += t(
        ' 另注意：「允许局内字幕」当前为关闭状态，桌宠无法在局内发言。',
        ' Also note: Allow Subtitles is currently OFF.',
      );
    }

    femmeDiagBanner.dataset.tone = tone === 'sky' ? 'lavender' : tone;
    femmeDiagBody.replaceChildren(svgIcon(doc, icon, 16, 'un-dgr-ico'), doc.createTextNode(message));
    inviteBtn.hidden = !showInvite;
    inviteBtn.disabled = busy || !snap.connected;
  }

  function renderInstall(inst: DgrPanelInstallSnapshot, connected: boolean, caps: DgrPanelSnapshot['capabilities']): void {
    const statusMap: Record<DgrPanelInstallSnapshot['status'], { text: string; tone: UnTone; icon: IconId }> = {
      installed: {
        text: t(`已注入 v${inst.installedVersion ?? inst.bundledVersion}`, `Installed v${inst.installedVersion ?? inst.bundledVersion}`),
        tone: 'mint',
        icon: 'nori-bloom-check',
      },
      outdated: { text: t('需更新注入', 'Update Ready'), tone: 'amber', icon: 'nori-star-warning' },
      foreign_version_dll: { text: t('发现第三方 DLL', 'Foreign DLL'), tone: 'amber', icon: 'nori-star-warning' },
      not_installed: { text: t('未注入', 'Not Installed'), tone: 'slate', icon: 'nori-syringe' },
      bridge_not_built: { text: t('桥接未编译', 'Not Built'), tone: 'danger', icon: 'nori-star-warning' },
      invalid_game_dir: { text: t('目录无效', 'Invalid Folder'), tone: 'danger', icon: 'nori-star-warning' },
      no_game_dir: { text: t('未找到游戏', 'Game Not Found'), tone: 'slate', icon: 'nori-star-warning' },
    };
    const meta = statusMap[inst.status] ?? statusMap.not_installed;
    setUnPill(installPill, meta.text, meta.tone, meta.icon);
    setUnPill(installSummaryPill, meta.text, meta.tone, meta.icon);

    const healthy = inst.status === 'installed' && connected;
    if (!installAutoFoldInitialized) {
      installAutoFoldInitialized = true;
      installDetails.open = !healthy;
    }
    onboardBanner.hidden = healthy;

    if (doc.activeElement !== pathInput) {
      pathInput.value = currentState?.config.gameDir || inst.gameDir || '';
    }

    const btnText =
      inst.status === 'installed'
        ? t('重新校验注入', 'Verify / Reinstall')
        : inst.status === 'outdated'
          ? t('更新修复注入', 'Update Bridge')
          : t('一键注入桥接', 'One-Click Inject');
    setIconContent(injectBtn, 'nori-syringe', btnText, 15);
    injectBtn.disabled = busy || !inst.bridgeBuilt || !inst.binDir || inst.gameRunning;
    injectBtn.title = inst.gameRunning
      ? t('检测到游戏正在运行，请先退出游戏再注入或更新', 'Close the running game before installing or updating')
      : !inst.bridgeBuilt
        ? t('缺少 bridge/Dgr.NativeBridge/package 产物，请先编译', 'Run bridge/Dgr.NativeBridge/build.bat first')
        : '';

    const canUninstall =
      !busy &&
      !inst.gameRunning &&
      Boolean(inst.binDir) &&
      (inst.status === 'installed' || inst.status === 'outdated' || inst.hasForeignBackup);
    uninstallBtn.disabled = !canUninstall;

    const capItems: Array<{ label: string; active: boolean; tone: UnTone; icon?: IconId }> = [
      { label: t('进程内直调', 'In-Process Native'), active: caps.inProcessNative === true, tone: 'mint' },
      { label: t('后台免焦点', 'Background Safe'), active: caps.backgroundExecution === true, tone: 'sky' },
      { label: t('60fps 硬币狙帧', '60fps CoinFlip'), active: caps.coinFlipSnipe === true, tone: 'lavender' },
      { label: t('原生倍速', 'Time Dilation'), active: caps.timeDilation === true, tone: 'sky' },
      { label: t('3D 探索直调', 'Direct Bar'), active: caps.directSearchInteract === true, tone: 'mint' },
      { label: t('女主席接口(未实测)', 'Femme Hook (Exp)'), active: caps.femmeTakeover === true, tone: 'amber', icon: 'nori-crown' },
      { label: t('原生字幕接口(未实测)', 'Subtitle Hook (Exp)'), active: caps.inGameSubtitle === true, tone: 'amber', icon: 'nori-captions' },
    ];
    capRow.replaceChildren(...capItems.map((c) => makeUnPill(c.label, c.active ? c.tone : 'slate', c.active ? c.icon : undefined)));

    const maintRows: WebUiKvRow[] = [
      {
        k: t('内置桥接版本', 'Bundled Bridge'),
        v: `v${inst.bundledVersion}${inst.bridgeBuilt ? t(' · 产物就绪', ' · Built') : t(' · 未编译', ' · Missing')}`,
      },
      { k: t('已安装版本', 'Installed Version'), v: inst.installedVersion ? `v${inst.installedVersion}` : '—' },
      { k: t('Win64 目录', 'Win64 Directory'), v: inst.binDir ?? '—' },
      {
        k: t('游戏进程', 'Game Process'),
        v: inst.gameRunning
          ? t(`运行中 (${inst.primaryExeName ?? 'Shipping'})`, `Running (${inst.primaryExeName ?? 'Shipping'})`)
          : t('未运行', 'Not Running'),
      },
      { k: t('原文件备份', 'Backup Status'), v: inst.hasForeignBackup ? 'version.dll.pre_cortico.bak' : t('无', 'None') },
      { k: t('受管文件数', 'Managed Files'), v: String(inst.managedFiles.length) },
    ];
    maintKvHost.replaceChildren(ui.kv(maintRows));
  }

  function renderTopCard(snap: DgrPanelSnapshot): void {
    const isNative = snap.capabilities.inProcessNative === true;
    setUnPill(
      connPill,
      snap.connected
        ? isNative
          ? t(`在线 · 进程内 ${snap.modVersion ?? ''}`.trim(), `Online · Native ${snap.modVersion ?? ''}`.trim())
          : t(`在线 · 探针 ${snap.modVersion ?? ''}`.trim(), `Online · Probe ${snap.modVersion ?? ''}`.trim())
        : snap.bridgeRunning
          ? t(`等待连入 :${snap.bridgePort}`, `Listening :${snap.bridgePort}`)
          : t('桥接未启动', 'Bridge Stopped'),
      snap.connected ? 'mint' : snap.bridgeRunning ? 'sky' : 'slate',
      snap.connected ? 'nori-connect' : 'nori-disconnect',
    );

    const effMode = snap.config.effectiveBridgeMode;
    const effTier = snap.config.effectiveSolverAssistLevel;
    const modeTone: UnTone =
      effMode === 'soul_takeover'
        ? 'sakura'
        : effMode === 'solver_autopilot'
          ? effTier === 'strategy_l1'
            ? 'amber'
            : 'mint'
          : effTier === 'pure_model_l3'
            ? 'lavender'
            : 'sky';
    const modeIcon: IconId =
      effMode === 'soul_takeover'
        ? 'nori-crown'
        : effMode === 'solver_autopilot'
          ? effTier === 'strategy_l1'
            ? 'nori-compass'
            : 'nori-robot'
          : effTier === 'pure_model_l3'
            ? 'nori-memory-jar'
            : 'nori-eye';
    setUnPill(modePill, modeTierLabel(effMode, effTier, isEn), modeTone, modeIcon);

    if (effMode === 'soul_takeover' && !snap.config.autopilotPaused) {
      const diag = snap.femmeDiagnostic;
      const label = !snap.connected
        ? t('未连线', 'Offline')
        : diag.code === 'deciding'
          ? t('女主席抉择中', 'Deciding')
          : diag.code === 'joined_waiting_window'
            ? t('已上桌待窗口', 'Joined')
            : diag.code === 'waiting_pet_opt_in'
              ? t('待桌宠接席', 'Awaiting Opt-In')
              : t('旁观中', 'Watching');
      setUnPill(
        statusPill,
        label,
        diag.code === 'deciding' || diag.code === 'joined_waiting_window' ? 'mint' : diag.code === 'waiting_pet_opt_in' ? 'amber' : 'slate',
        diag.code === 'deciding' || diag.code === 'joined_waiting_window' ? 'nori-sparkle' : 'nori-eye',
      );
    } else {
      const apMeta = autopilotStatusMeta(snap.state?.autopilotStatus, snap.config.autopilotPaused, isEn);
      setUnPill(statusPill, apMeta.text, apMeta.tone, apMeta.icon);
    }

    const showPause = snap.config.allowAutopilotInput || snap.config.femmeEnabled || snap.config.autopilotPaused;
    pauseBtn.hidden = !showPause;
    if (showPause) {
      setIconContent(
        pauseBtn,
        snap.config.autopilotPaused ? 'nori-sail-play' : 'nori-pause',
        snap.config.autopilotPaused ? t('恢复', 'Resume') : t('急停', 'Pause'),
        14,
      );
      pauseBtn.disabled = busy;
    }

    gaugeSvgHost.replaceChildren(renderGaugeSvg(doc, snap, isEn));
    const s = snap.state;
    const rule = s?.activeRule;
    const ruleLabel = rule ? rule.name + (rule.proofMultiplier != null ? ` ×${rule.proofMultiplier}` : '') : t('常规规则', 'Standard Rule');
    const leftMeta = ui.h(
      'span',
      '',
      s?.inMatch
        ? `${phaseLabel(s.phase, isEn)} · ${ruleLabel}`
        : s?.exploration
          ? t(
              `酒吧探索 Lv.${s.exploration.gameLevel} · 剩余搜索 ${s.exploration.remainingSearchCount}/${s.exploration.maxSearchCount}`,
              `Bar Exploration Lv.${s.exploration.gameLevel} · Search ${s.exploration.remainingSearchCount}/${s.exploration.maxSearchCount}`,
            )
          : s?.sceneLabel ||
            (snap.connected
              ? t('等待进入酒局', 'Waiting for a match')
              : t('等待游戏启动后自动回环连线', 'Waiting for game launch on loopback')),
    );
    const rightMeta = ui.h(
      'span',
      '',
      s?.inMatch && s.currentActor
        ? t(`当前回合：${s.currentActor === 'player' ? '玩家' : '梵·醺儿'}`, `Turn: ${s.currentActor === 'player' ? 'Player' : 'Femme'}`)
        : snap.config.effectiveTargetEnding !== 'none'
          ? t(`目标：${endingLabel(snap.config.effectiveTargetEnding, false)}`, `Target: ${snap.config.effectiveTargetEnding}`)
          : `127.0.0.1:${snap.bridgePort || '—'}`,
    );
    gaugeMeta.replaceChildren(leftMeta, rightMeta);

    if (s?.inMatch && s.player && s.femme) {
      const winPct = typeof s.solverBaselineWinProb === 'number' ? `${Math.round(s.solverBaselineWinProb * 100)}%` : '—';
      const taxStr = s.trickTaxCoinCost && s.trickTaxCoinCost > 0 ? t(`税 ${s.trickTaxCoinCost}`, `Tax ${s.trickTaxCoinCost}`) : t('免税', 'No Tax');
      statsHost.replaceChildren(
        ui.statgrid([
          { k: t('轮次与阶段', 'Round & Turn'), v: `R${s.round ?? 1} · T${s.turn ?? 1}`, unit: phaseLabel(s.phase, isEn) },
          {
            k: s.player.coins == null ? t('玩家醉酒度', 'Player') : t('玩家醉酒 / 金币', 'Player / Coins'),
            v: `${s.player.drunk}/${s.player.cap}°`,
            unit: s.player.coins == null ? undefined : `${s.player.coins}${t('币', 'c')}`,
          },
          {
            k: s.view === 'femme' ? t('女主醉酒度', 'Femme') : t('梵·醺儿 / 胜率', 'Femme / Win%'),
            v: `${s.femme.drunk}/${s.femme.cap}°`,
            unit: s.view === 'femme' ? undefined : winPct,
            accent: true,
          },
          {
            k: t('生效规则', 'Active Rule'),
            v: rule?.name ?? t('常规', 'Normal'),
            unit:
              s.view === 'femme'
                ? s.famRuleGauge == null
                  ? undefined
                  : t(`量表 ${s.famRuleGauge}`, `Gauge ${s.famRuleGauge}`)
                : taxStr,
          },
        ]),
      );
    } else if (s?.exploration) {
      const exp = s.exploration;
      statsHost.replaceChildren(
        ui.statgrid([
          { k: t('当前阶段', 'Phase'), v: t(`酒吧 Lv.${exp.gameLevel}`, `Bar Lv.${exp.gameLevel}`), unit: exp.isWinSearch ? t('胜场探索', 'Win') : t('常规探索', 'Explore') },
          { k: t('剩余搜索次数', 'Searches Left'), v: `${exp.remainingSearchCount}/${exp.maxSearchCount}`, accent: true },
          { k: t('玩家金币', 'Player Coins'), v: s.player?.coins ?? 0, unit: t('币', 'coins') },
          { k: t('灵魂 / 诅咒', 'Souls / Cursed'), v: `${exp.ownedUniqueSoulCount ?? 0}`, unit: t(`诅咒 ${exp.ownedCursedSoulCount ?? 0}`, `Cursed ${exp.ownedCursedSoulCount ?? 0}`) },
        ]),
      );
    } else {
      statsHost.replaceChildren(
        ui.statgrid([
          { k: t('回环端口', 'Loopback Port'), v: snap.bridgeRunning && snap.bridgePort > 0 ? `:${snap.bridgePort}` : '—', unit: '127.0.0.1' },
          { k: t('运行后端', 'Backend'), v: snap.config.bridgeBackend === 'inprocess_dll' ? t('进程内直调', 'In-Process') : t('外置探针', 'Ext Probe'), accent: true },
          { k: t('辅助分档', 'Assist Tier'), v: effTier.toUpperCase().replace('AUTO_', '').replace('STRATEGY_', '').replace('ADVISOR_', '').replace('PURE_MODEL_', ''), unit: `${snap.config.timeDilation}x` },
          { k: t('历史战绩', 'Recaps'), v: snap.historyTotal, unit: t('条', 'items') },
        ]),
      );
    }
  }

  function renderDeck(snap: DgrPanelSnapshot): void {
    const cfg = snap.config;
    const isFemme = cfg.bridgeMode === 'soul_takeover';
    const isHumanSeat = cfg.bridgeMode === 'advisor_watch';
    const isPetSeat = cfg.bridgeMode === 'pet_play' || cfg.bridgeMode === 'solver_autopilot';

    seatHumanBtn.setAttribute('aria-pressed', isHumanSeat ? 'true' : 'false');
    seatPetBtn.setAttribute('aria-pressed', isPetSeat ? 'true' : 'false');
    seatFemmeBtn.setAttribute('aria-pressed', isFemme ? 'true' : 'false');
    seatHumanBtn.disabled = busy;
    seatPetBtn.disabled = busy;
    seatFemmeBtn.disabled = busy;

    tierSection.hidden = isFemme;
    const activeTier = cfg.effectiveSolverAssistLevel;
    for (const [tierId, btn] of tierButtons.entries()) {
      btn.setAttribute('aria-checked', !isFemme && activeTier === tierId ? 'true' : 'false');
      btn.disabled = busy;
    }

    const hardwareLockBlocking = cfg.effectiveBridgeMode !== cfg.bridgeMode;
    lockNotice.hidden = !hardwareLockBlocking;
    if (hardwareLockBlocking) {
      const body = ui.h('div', 'un-dgr-banner-body');
      body.append(
        svgIcon(doc, 'nori-star-warning', 15, 'un-dgr-ico'),
        doc.createTextNode(
          t(
            '当前选定了需要自动操作的档位，但「允许自动操作游戏」安全总锁尚未开启，因此暂时降级为只读参谋态；开启安全锁后立即生效。',
            'Autonomous input safety gate is off, so this mode stays in read-only Advisor Watch until enabled below.',
          ),
        ),
      );
      lockNotice.replaceChildren(body);
    }

    const showAutopilot = !isFemme && (cfg.bridgeMode === 'solver_autopilot' || activeTier === 'auto_l0' || activeTier === 'strategy_l1');
    const showPlayer = !isFemme && !showAutopilot;

    autopilotPanel.hidden = !showAutopilot;
    playerPanel.hidden = !showPlayer;
    femmePanel.hidden = !isFemme;

    const speedKey = SPEED_OPTIONS.find((o) => Number(o.value) === cfg.timeDilation)?.value ?? String(Math.round(cfg.timeDilation));

    // Autopilot L0/L1 panel
    if (showAutopilot) {
      const active = isAutoGrindActive(snap);
      const pausedSolver = cfg.effectiveBridgeMode === 'solver_autopilot' && cfg.autopilotPaused;
      const isL1 = cfg.effectiveSolverAssistLevel === 'strategy_l1';

      autoSwitchBtn.setAttribute('aria-checked', active ? 'true' : 'false');
      autoSwitchBtn.disabled = busy;
      autoSpeedSelect.disabled = busy;
      autoEndingSelect.disabled = busy;
      fastSkipToggle.input.disabled = busy;
      autoRadarToggle.input.disabled = busy;

      if (doc.activeElement !== autoSpeedSelect && SPEED_OPTIONS.some((o) => o.value === speedKey)) {
        autoSpeedSelect.value = speedKey;
      }
      if (doc.activeElement !== autoEndingSelect) {
        autoEndingSelect.value = cfg.effectiveTargetEnding;
      }
      fastSkipToggle.setChecked(cfg.enableFastSkip);
      autoRadarToggle.setChecked(cfg.enableSearchRadar);

      autoGrindDesc.textContent = isL1
        ? t(
            'L1 策略指挥：桌宠通过 dgr_autopilot 决定目标结局与启停，结算会回报桌宠；本地求解器负责具体出牌选杯。',
            'L1 Strategy Command: pet steers target ending and pause/resume with round recaps while the local solver plays.',
          )
        : t(
            'L0 全自动速刷：纯进程内原生直调 · 不抢鼠标键盘 · 全程静默零 Token。',
            'L0 Full Autopilot: pure in-process native calls · zero input hijack · silent 0-token.',
          );

      if (active) {
        autoSwitchLabel.textContent = t('停止速刷', 'Stop');
        if (snap.connected && snap.capabilities.inProcessNative === true) {
          setUnPill(autoGrindPill, t(`运行中 · ${cfg.timeDilation}x`, `Active · ${cfg.timeDilation}x`), 'mint', 'nori-bolt');
        } else if (snap.connected) {
          setUnPill(autoGrindPill, t('需进程内注入', 'Needs Native Bridge'), 'amber', 'nori-star-warning');
        } else {
          setUnPill(autoGrindPill, t('已武装 · 待游戏连入', 'Armed · Waiting Game'), 'sky', 'nori-robot');
        }
      } else if (pausedSolver) {
        autoSwitchLabel.textContent = t('继续速刷', 'Resume');
        setUnPill(autoGrindPill, t('已急停挂起', 'Paused'), 'amber', 'nori-pause');
      } else {
        autoSwitchLabel.textContent = t('开启速刷', 'Start');
        setUnPill(autoGrindPill, t('已关闭', 'Off'), 'slate');
      }

      const detail = snap.state?.autopilotDetailZh?.trim() ?? '';
      if (active && snap.connected && detail) {
        autoGrindLive.hidden = false;
        autoGrindLive.textContent = t(`当前动作：${detail}`, `Action: ${detail}`);
      } else if (active && !snap.connected) {
        autoGrindLive.hidden = false;
        autoGrindLive.textContent =
          snap.install.status === 'installed'
            ? t('已开启待命：从 Steam 启动游戏并进入牌桌或酒吧后自动接管。', 'Armed: launch from Steam and enter a match or bar to start automatically.')
            : t('请先在下方完成「一键注入桥接」，再从 Steam 启动游戏。', 'Complete One-Click Inject below, then launch from Steam.');
      } else {
        autoGrindLive.hidden = true;
        autoGrindLive.textContent = '';
      }
    }

    // L2 / L3 Player Seat panel
    if (showPlayer) {
      if (doc.activeElement !== playerSeatSelect) {
        playerSeatSelect.value = cfg.bridgeMode === 'pet_play' ? 'pet_play' : 'advisor_watch';
      }
      if (doc.activeElement !== playerEndingSelect) {
        playerEndingSelect.value = cfg.effectiveTargetEnding;
      }
      if (doc.activeElement !== timeoutSelect) {
        timeoutSelect.value = cfg.petTimeoutPolicy;
      }
      hwToggle.setChecked(cfg.allowAutopilotInput);
      radarToggle.setChecked(cfg.enableSearchRadar);
      playerSpeakToggle.setChecked(cfg.allowModelSpeak);

      playerSeatSelect.disabled = busy;
      playerEndingSelect.disabled = busy;
      timeoutSelect.disabled = busy || cfg.bridgeMode !== 'pet_play';
      hwToggle.input.disabled = busy;
      radarToggle.input.disabled = busy;
      playerSpeakToggle.input.disabled = busy;

      pureModelNotice.hidden = activeTier !== 'pure_model_l3';
    }

    // Femme Seat panel
    if (isFemme) {
      renderFemmeDiagnostic(snap.femmeDiagnostic, snap);
      if (doc.activeElement !== personaSelect) personaSelect.value = cfg.personaMode;
      if (doc.activeElement !== speakerInput) speakerInput.value = cfg.speakerName;
      modelActToggle.setChecked(cfg.allowModelAct);
      modelSpeakToggle.setChecked(cfg.allowModelSpeak);

      personaSelect.disabled = busy;
      speakerInput.disabled = busy;
      speakerApplyBtn.disabled = busy;
      modelActToggle.input.disabled = busy;
      modelSpeakToggle.input.disabled = busy;
    }
  }

  function renderLiveDetails(snap: DgrPanelSnapshot): void {
    const nodes: HTMLElement[] = [];
    const s = snap.state;

    if (s?.uiFocus?.isDangerSaveResetModal || s?.uiFocus?.isSettingConfirmModalOpen) {
      const alertBox = ui.h('div', 'un-dgr-alert');
      alertBox.append(
        svgIcon(doc, 'nori-shield-alert', 16, 'un-dgr-ico'),
        doc.createTextNode(
          t(
            '检测到系统设置 / 存档重置确认弹窗（SettingConfirmDialog），第 5 道安全护栏已硬阻断所有自动输入。',
            'SettingConfirmDialog detected: Guardrail #5 has hard-blocked all automated input.',
          ),
        ),
      );
      nodes.push(alertBox);
    }

    if (!snap.connected || !s) {
      nodes.push(
        ui.placeholder(
          snap.connected
            ? t('已连入游戏桥接，等待首帧盘面状态同步。', 'Connected to game bridge; waiting for first state frame.')
            : t(
                '游戏尚未连入。请先在下方确认「一键注入桥接」，再从 Steam 启动《酒鬼女神的酒诡》。',
                'Game not connected yet. Confirm One-Click Inject below, then launch Drunken Goddess Reflux from Steam.',
              ),
        ),
      );
      liveHost.replaceChildren(...nodes);
      return;
    }

    if (s.inMatch) {
      if (s.view !== 'femme' && snap.config.effectiveSolverAssistLevel === 'pure_model_l3') {
        const viewerNote = ui.h('div', 'un-dgr-banner');
        viewerNote.dataset.tone = 'lavender';
        const body = ui.h('div', 'un-dgr-banner-body');
        body.append(
          svgIcon(doc, 'nori-memory-jar', 15, 'un-dgr-ico'),
          doc.createTextNode(
            t(
              '观众 / 复盘视角：下方概率与建议仅供你对照看戏，桌宠实际收到的 dgr_state 与 dgr.turn_prompt 已彻底屏蔽求解器数据。',
              'Viewer perspective: posteriors and advice below are for your reference only; stripped from all pet tools and events in L3 Pure Model.',
            ),
          ),
        );
        viewerNote.append(body);
        nodes.push(viewerNote);
      }

      const cups = s.cups ?? [];
      if (cups.length > 0) {
        const head = ui.h('div', 'un-dgr-subhead');
        setIconContent(head, 'nori-wine', t('酒杯后验与爆杯率', 'Cup Posteriors & Bust Odds'), 14);
        nodes.push(head);
        const cupTable = ui.table({
          head: [t('杯位', 'Slot'), t('度数 / 分布', 'Proof / Dist'), t('来源', 'Knowledge'), t('玩家爆率', 'Player Bust'), t('醺儿爆率', 'Femme Bust')],
        });
        for (const cup of cups) {
          const pos =
            cup.label ??
            (cup.slot === 0 ? t('左杯', 'Left') : cup.slot === 1 ? t('中杯', 'Mid') : cup.slot === 2 ? t('右杯', 'Right') : `#${cup.slot + 1}`);
          const srcPill = cup.consumed
            ? makeUnPill(t('已饮', 'Drunk'), 'slate')
            : cup.knowledgeSource === 'revealed'
              ? makeUnPill(t('已验明', 'Revealed'), 'mint')
              : cup.knowledgeSource === 'deduced'
                ? makeUnPill(t('推明', 'Deduced'), 'sky')
                : makeUnPill(t('未明', 'Unknown'), 'slate');
          cupTable.addRow([
            { text: pos, cls: 'mono' },
            { text: formatCupProof(cup, isEn), cls: 'mono un-dgr-tabular' },
            srcPill,
            { text: cup.consumed ? '—' : `${Math.round(cup.playerBustProb * 100)}%`, cls: 'mono un-dgr-tabular' },
            { text: cup.consumed ? '—' : `${Math.round(cup.femmeBustProb * 100)}%`, cls: 'mono un-dgr-tabular' },
          ]);
        }
        nodes.push(cupTable.el);
      }

      const topK = (s.solverTopK ?? []).slice(0, 3);
      if (topK.length > 0) {
        const head = ui.h('div', 'un-dgr-subhead');
        setIconContent(head, 'nori-sparkle', t('求解器 Top-3 建议', 'Solver Top-3 Advice'), 14);
        nodes.push(head);
        const topTable = ui.table({
          head: [t('顺位', 'Rank'), t('推荐动作', 'Action'), t('胜率', 'Win%'), t('风险', 'Risk'), t('依据', 'Reason')],
        });
        for (const c of topK) {
          topTable.addRow([
            makeUnPill(`#${c.rank}`, c.rank === 1 ? 'mint' : 'slate'),
            { text: c.labelZh ?? c.actionId, cls: 'mono' },
            { text: `${Math.round(c.winProb * 100)}%`, cls: 'mono un-dgr-tabular' },
            makeUnPill(c.riskTag, c.immediateBustProb >= 0.4 ? 'danger' : c.immediateBustProb > 0 ? 'amber' : 'mint'),
            c.reasonZh || '—',
          ]);
        }
        nodes.push(topTable.el);
      }

      const kvRows: WebUiKvRow[] = [];
      if (s.view === 'femme') {
        if (s.publicProofs?.length) {
          kvRows.push({ k: t('倒酒时公开度数', 'Public Pour'), v: s.publicProofs.map((p) => `${p}°`).join(' / ') });
        }
        if (s.femmeCups?.length) {
          const positions = [t('左杯', 'Left'), t('中杯', 'Mid'), t('右杯', 'Right')];
          kvRows.push({
            k: t('女主视野', 'Femme View'),
            v: s.femmeCups
              .map((c) => {
                const proof = c.knownProof == null ? t('未知', 'Unknown') : `${c.knownProof}°`;
                return `${positions[c.slot]} ${c.consumed ? t('已选', 'Picked') : proof}`;
              })
              .join(' · '),
          });
        }
      }

      const tricks = s.player?.tricks ?? [];
      const handLimit = typeof s.player?.handLimit === 'number' ? s.player.handLimit : null;
      const soulBonus = typeof s.player?.soulHandLimitBonus === 'number' ? s.player.soulHandLimitBonus : 0;
      if (s.isDiscardMode) {
        const capStr = handLimit !== null ? `${tricks.length}/${handLimit}` : String(tricks.length);
        kvRows.push({
          k: t('弃牌阶段', 'Discard Mode'),
          v: t(
            `手牌 ${capStr} 超限：需弃 ${s.discardRequiredCount ?? 0} 张，已选 ${s.discardSelectedCount ?? 0} 张`,
            `Hand ${capStr} overflow: discard ${s.discardRequiredCount ?? 0}, selected ${s.discardSelectedCount ?? 0}`,
          ),
        });
      }
      if (tricks.length > 0 || handLimit !== null) {
        const capLabel =
          handLimit !== null
            ? `${tricks.length}/${handLimit}${soulBonus !== 0 ? ` (${soulBonus > 0 ? '+' : ''}${soulBonus})` : ''}`
            : String(tricks.length);
        kvRows.push({
          k: t(`玩家手牌 ${capLabel}`, `Player Hand ${capLabel}`),
          v:
            tricks.length > 0
              ? tricks
                  .map(
                    (tr) =>
                      `${tr.name}${tr.isPassive ? t('[被动]', '[P]') : tr.usable ? '' : t('[不可用]', '[X]')}${tr.coinCost > 0 ? `(${tr.coinCost})` : ''}`,
                  )
                  .join(' · ')
              : t('空手牌', 'Empty'),
        });
      }
      if (s.remainingPool && s.remainingPool.length > 0) {
        kvRows.push({
          k: t('剩余酒池', 'Remaining Pool'),
          v: s.remainingPool.map((b) => `${b.label ?? b.bottleId}(${b.effectiveProof >= 0 ? '+' : ''}${b.effectiveProof}°)`).join(' · '),
        });
      }
      if (s.rackPreview && s.rackPreview.bottles.length > 0) {
        kvRows.push({
          k: t('酒架预览', 'Rack Preview'),
          v: `${s.rackPreview.bottles.map((b) => `${b.label ?? b.bottleId}(${b.effectiveProof}°)`).join(' / ')} · ${t(`重随 ${s.rackPreview.rerollCoinCost} 币`, `Reroll ${s.rackPreview.rerollCoinCost}c`)}`,
        });
      }
      if (s.ruleSuggestion) {
        const { name, rawDesc, changeCoinCost, canChange } = s.ruleSuggestion;
        const price = changeCoinCost < 0 ? t('费用未知', 'Price unknown') : t(`改换 ${changeCoinCost} 币`, `Change ${changeCoinCost}c`);
        kvRows.push({
          k: t('规则提案', 'Rule Proposal'),
          v: `${name}${rawDesc ? ` · ${rawDesc}` : ''} · ${price}${canChange ? '' : t(' · 暂不可更改', ' · Unavailable')}`,
        });
      }
      if (s.endingPlan && s.endingPlan.resolvedEndingKey !== 'none') {
        kvRows.push({
          k: t('结局路线进度', 'Ending Route'),
          v: `${s.endingPlan.resolvedEndingKey} ${s.endingPlan.resolvedEndingNameZh} · ${s.endingPlan.stageSummaryZh} → ${s.endingPlan.nextActionZh}`,
        });
      }
      if (snap.pendingDecision) {
        kvRows.push({
          k: t('待拍板回合', 'Pending Turn'),
          v: `${snap.pendingDecision.actor} · ${t(`${snap.pendingDecision.legalCount} 个合法动作`, `${snap.pendingDecision.legalCount} legal`)} · ${snap.pendingDecision.waitForever ? t('纯等桌宠', 'Wait Forever') : `${Math.round(snap.pendingDecision.deadlineMs)}ms`}`,
        });
      }
      if (s.autopilotDetailZh) {
        kvRows.push({ k: t('托管回执', 'Autopilot Note'), v: s.autopilotDetailZh });
      }
      if (kvRows.length > 0) {
        nodes.push(ui.kv(kvRows));
      }
    } else if (s.exploration) {
      const exp = s.exploration;
      const expRows: WebUiKvRow[] = [
        {
          k: t('探索进度', 'Search Progress'),
          v: `${exp.remainingSearchCount} / ${exp.maxSearchCount} · Lv.${exp.gameLevel}${exp.isChallengeMode ? t(' · 挑战模式', ' · Challenge') : ''}`,
        },
        {
          k: t('关键道具', 'Key Items'),
          v: exp.ownedKeyItems && exp.ownedKeyItems.length > 0 ? exp.ownedKeyItems.join('、') : t('暂无', 'None'),
        },
        {
          k: t('灵魂与标记', 'Souls & Flags'),
          v: t(
            `灵魂 ${exp.ownedUniqueSoulCount ?? 0} · 诅咒 ${exp.ownedCursedSoulCount ?? 0} · 画作 ${exp.seenPaintingCount ?? 0} · 过夜 ${exp.oneNightCount ?? 0}`,
            `Souls ${exp.ownedUniqueSoulCount ?? 0} · Cursed ${exp.ownedCursedSoulCount ?? 0} · Paintings ${exp.seenPaintingCount ?? 0} · Nights ${exp.oneNightCount ?? 0}`,
          ),
        },
      ];
      if (exp.activeSoulChoice) {
        const sc = exp.activeSoulChoice;
        expRows.push({
          k: t('当前灵魂弹窗', 'Active Soul Popup'),
          v: `${sc.name} (${sc.coinCost}${t('币', 'c')}${sc.isCursed ? t(' · 诅咒', ' · Cursed') : ''}${sc.isKeySoul ? t(' · 关键', ' · Key') : ''}) · ${sc.effect}`,
        });
      }
      if (s.endingPlan && s.endingPlan.resolvedEndingKey !== 'none') {
        expRows.push({
          k: t('结局路线进度', 'Ending Route'),
          v: `${s.endingPlan.resolvedEndingKey} ${s.endingPlan.resolvedEndingNameZh} · ${s.endingPlan.nextActionZh}`,
        });
      }
      if (exp.advisories && exp.advisories.length > 0) {
        expRows.push({ k: t('探索提醒', 'Advisories'), v: exp.advisories.slice(0, 3).join('；') });
      }
      nodes.push(ui.kv(expRows));

      if (exp.radarEnabled && exp.radarTargets && exp.radarTargets.length > 0) {
        const head = ui.h('div', 'un-dgr-subhead');
        setIconContent(head, 'nori-compass', t('探索雷达推荐', 'Exploration Radar Targets'), 14);
        nodes.push(head);
        const radarTable = ui.table({
          head: [t('点位', 'Spot'), t('目标', 'Target'), t('花费', 'Cost'), t('优先级', 'Prio'), t('理由', 'Reason')],
        });
        for (const rt of exp.radarTargets.slice(0, 6)) {
          radarTable.addRow([
            rt.spot,
            rt.soulName,
            { text: `${rt.coinCost}`, cls: 'mono un-dgr-tabular' },
            makeUnPill(String(rt.priority), rt.isKeySoul ? 'mint' : rt.isCursed ? 'amber' : 'sky'),
            rt.reason || rt.effect || '—',
          ]);
        }
        nodes.push(radarTable.el);
      }
    } else {
      const menuRows: WebUiKvRow[] = [
        { k: t('当前画面', 'Current Scene'), v: s.sceneLabel || t('主菜单 / 过场中', 'Menu / Cutscene') },
      ];
      if (s.endingPlan && s.endingPlan.resolvedEndingKey !== 'none') {
        menuRows.push({
          k: t('结局路线进度', 'Ending Route'),
          v: `${s.endingPlan.resolvedEndingKey} ${s.endingPlan.resolvedEndingNameZh} · ${s.endingPlan.nextActionZh}`,
        });
      }
      if (s.uiFocus?.activeWidgetClass) {
        menuRows.push({ k: t('活动界面控件', 'Active Widget'), v: s.uiFocus.activeSubWidgetClass || s.uiFocus.activeWidgetClass });
      }
      if (s.autopilotDetailZh) {
        menuRows.push({ k: t('托管回执', 'Autopilot Note'), v: s.autopilotDetailZh });
      }
      nodes.push(ui.kv(menuRows));
    }

    liveHost.replaceChildren(...nodes);
  }

  function renderHistory(snap: DgrPanelSnapshot): void {
    setUnPill(historyCountPill, String(snap.historyTotal), snap.historyTotal > 0 ? 'sky' : 'slate');
    historyTable.clear(snap.recentHistory.length === 0 ? t('暂无对局结算记录。', 'No completed round recaps yet.') : undefined);
    for (const item of snap.recentHistory) {
      const outcomePill =
        item.winner === 'player'
          ? makeUnPill(t('玩家胜', 'Player Win'), 'mint')
          : item.winner === 'femme'
            ? makeUnPill(t('醺儿胜', 'Femme Win'), 'sakura')
            : makeUnPill(item.kind === 'match_ended' ? t('终局', 'Match End') : t('回合结束', 'Round End'), 'slate');
      historyTable.addRow([
        { text: ui.fmt.clock(item.ts), cls: 'mono un-dgr-tabular' },
        { text: `R${item.round}`, cls: 'mono un-dgr-tabular' },
        outcomePill,
        item.endingId ? `[${item.endingId}] ${item.summaryZh}` : item.summaryZh,
      ]);
    }
  }

  function applySnapshot(snap: DgrPanelSnapshot): void {
    currentState = snap;
    renderTopCard(snap);
    renderDeck(snap);
    renderLiveDetails(snap);
    renderInstall(snap.install, snap.connected, snap.capabilities);
    renderHistory(snap);
    if (!installMsg.textContent) {
      setMsg(installMsg, snap.install.note, snap.install.status === 'invalid_game_dir' || snap.install.status === 'bridge_not_built');
    }
  }

  // =========================================================================
  // 异步操作（防连点 + abort 守卫 + 序号防过期覆盖）
  // =========================================================================
  async function runAction(method: string, args: unknown[], targetMsg = installMsg): Promise<ActionResponse | null> {
    if (busy) return null;
    busy = true;
    const mySeq = ++stateSeq;
    const lock = ui.disable(
      seatHumanBtn,
      seatPetBtn,
      seatFemmeBtn,
      ...tierButtons.values(),
      autoSwitchBtn,
      autoSpeedSelect,
      autoEndingSelect,
      fastSkipToggle.input,
      autoRadarToggle.input,
      playerSeatSelect,
      playerEndingSelect,
      timeoutSelect,
      hwToggle.input,
      radarToggle.input,
      playerSpeakToggle.input,
      inviteBtn,
      personaSelect,
      speakerInput,
      speakerApplyBtn,
      modelActToggle.input,
      modelSpeakToggle.input,
      injectBtn,
      saveDirBtn,
      pickBtn,
      redetectBtn,
      refreshBtn,
      pauseBtn,
      uninstallBtn,
    );
    try {
      const res = await ctx.invoke<ActionResponse>(method, args);
      if (ctx.signal.aborted) return null;
      if (res?.state && mySeq >= stateSeq) {
        applySnapshot(res.state);
      }
      if (typeof res?.message === 'string') {
        setMsg(targetMsg, res.message, !res.ok);
        ui.toast(res.message, res.ok ? 'ok' : 'bad');
      }
      void ctx.refresh();
      return res;
    } catch (err) {
      if (ctx.signal.aborted) return null;
      const msg = err instanceof Error ? err.message : String(err);
      setMsg(targetMsg, msg, true);
      ui.toast(msg, 'bad');
      return null;
    } finally {
      lock.dispose();
      busy = false;
      if (!ctx.signal.aborted && currentState) {
        renderTopCard(currentState);
        renderDeck(currentState);
        renderInstall(currentState.install, currentState.connected, currentState.capabilities);
      }
    }
  }

  async function refreshSnapshot(): Promise<void> {
    const mySeq = ++stateSeq;
    const lock = ui.disable(refreshBtn);
    try {
      const snap = await ctx.invoke<DgrPanelSnapshot>('state');
      if (ctx.signal.aborted || mySeq !== stateSeq || !snap) return;
      applySnapshot(snap);
      setMsg(installMsg, snap.install.note, snap.install.status === 'invalid_game_dir' || snap.install.status === 'bridge_not_built');
    } catch (err) {
      if (ctx.signal.aborted || mySeq !== stateSeq) return;
      setMsg(installMsg, err instanceof Error ? err.message : String(err), true);
    } finally {
      lock.dispose();
    }
  }

  async function onPickDir(): Promise<void> {
    const picked = await ctx.pickPath({
      kind: 'directory',
      title: t('选择《酒鬼女神的酒诡》安装目录', 'Select Drunken Goddess Reflux Folder'),
      currentPath: pathInput.value.trim() || currentState?.install.gameDir || undefined,
    });
    if (ctx.signal.aborted || !picked) return;
    pathInput.value = picked;
    await runAction('setGameDir', [picked]);
  }

  async function onConfirmUninstall(): Promise<void> {
    const confirmed = await ui.confirm({
      title: t('清空进程内注入并还原？', 'Uninstall In-Process Bridge?'),
      body: t(
        '将移除游戏 Binaries/Win64 下的 version.dll 与受管 dgr_bridge/ 文件，若存在 version.dll.pre_cortico.bak 则自动原样还原。',
        'Removes version.dll and managed files in dgr_bridge/, and restores version.dll.pre_cortico.bak if backed up.',
      ),
      danger: true,
    });
    if (ctx.signal.aborted || !confirmed) return;
    await runAction('uninstall', []);
  }

  async function onQuickParamChange(patch: Record<string, unknown>): Promise<void> {
    await runAction('setQuickParams', [patch], paramMsg);
  }

  async function onTierCardClick(tier: SolverAssistLevel): Promise<void> {
    const curMode = currentState?.config.bridgeMode ?? 'advisor_watch';
    if (tier === 'auto_l0' || tier === 'strategy_l1') {
      await onModeOrTierSwitch('solver_autopilot', tier);
      return;
    }
    const nextMode: BridgeMode = curMode === 'pet_play' ? 'pet_play' : 'advisor_watch';
    await onQuickParamChange({ bridgeMode: nextMode, solverAssistLevel: tier });
  }

  async function onModeOrTierSwitch(nextMode: BridgeMode, nextTier: SolverAssistLevel): Promise<void> {
    const needsHwGate = nextMode === 'solver_autopilot' || nextMode === 'pet_play';
    if (needsHwGate && currentState?.config.allowAutopilotInput !== true) {
      const confirmed = await ui.confirm({
        title: t(`切换为「${modeTierLabel(nextMode, nextTier, false)}」并解锁自动操作？`, `Enable ${modeTierLabel(nextMode, nextTier, true)} & Autonomous Input?`),
        body:
          nextMode === 'solver_autopilot'
            ? nextTier === 'strategy_l1'
              ? t(
                  'L1 策略指挥需开启「允许自动操作游戏」总锁。本地求解器执行出牌选杯，每轮结算会回报桌宠，桌宠可通过 dgr_autopilot 指挥目标结局或随时暂停。',
                  'L1 Strategy Command requires Allow Autonomous Input. Local solver executes moves while reporting round recaps so your pet can steer routes.',
                )
              : t(
                  'L0 全自动速刷需开启「允许自动操作游戏」总锁。运行期间完全静默，不向桌宠发送消息（零 Token、不抢键鼠），随时可按急停热键暂停。',
                  'L0 Full Autopilot requires Allow Autonomous Input. Runs silently with zero pet events and zero input hijack.',
                )
            : t(
                '桌宠亲手玩需开启「允许自动操作游戏」总锁，由桌宠通过 dgr_act 拍板后执行动作。随时可按急停热键暂停。',
                'Pet Play requires Allow Autonomous Input so actions approved by your pet execute automatically.',
              ),
        danger: true,
      });
      if (ctx.signal.aborted) return;
      if (!confirmed) {
        if (currentState) renderDeck(currentState);
        return;
      }
      await runAction('setQuickParams', [{ bridgeMode: nextMode, solverAssistLevel: nextTier, allowAutopilotInput: true }], paramMsg);
      return;
    }
    await runAction('setQuickParams', [{ bridgeMode: nextMode, solverAssistLevel: nextTier }], paramMsg);
  }

  async function onToggleHardwareAuth(wantEnable: boolean): Promise<void> {
    if (wantEnable) {
      const confirmed = await ui.confirm({
        title: t('开启自动操作游戏总锁？', 'Enable Autonomous Game Input?'),
        body: t(
          '开启后允许「桌宠亲手玩」与「L0/L1 托管」通过进程内原生直调或离散输入操控游戏（存档与结局进度会正常写入）。随时可按急停热键暂停。',
          'Allows Pet Play and L0/L1 Autopilot to control the game directly (saves and endings will progress normally). Use the emergency stop hotkey anytime.',
        ),
        danger: true,
      });
      if (ctx.signal.aborted) return;
      if (!confirmed) {
        hwToggle.setChecked(false);
        return;
      }
    }
    await runAction('setQuickParams', [{ allowAutopilotInput: wantEnable }], paramMsg);
  }

  // 实时流订阅 + 首屏拉取
  ctx.stream({
    message(raw) {
      try {
        const msg = JSON.parse(raw) as { type?: string; snapshot?: DgrPanelSnapshot };
        if (msg.type === 'snapshot' && msg.snapshot) {
          stateSeq++;
          applySnapshot(msg.snapshot);
        }
      } catch {
        // ignore malformed frames
      }
    },
  });

  void refreshSnapshot();
}

const bundle: WebUiClientBundle = {
  panels: {
    home: { mount: mountHome },
  },
};

export default bundle;

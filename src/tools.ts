/** 固定工具声明表（单一短前缀 dgr_，极简中文描述，全量 additionalProperties: false）。 */
import type { ToolDef } from 'cortico/core/types.ts';
import {
  EMOTION_TAGS,
  MAX_LINE_LENGTH,
  RESCUE_ACTION_IDS,
  RESCUE_KEY_IDS,
  TARGET_ENDING_IDS,
} from './protocol.ts';

export type DgrToolDecl = Omit<ToolDef, 'handler'>;

export const DGR_TOOL_DECLS: ReadonlyArray<DgrToolDecl> = [
  {
    name: 'dgr_state',
    description: '读取本席盘面、双方醉酒度与待决策令牌。女主席仅见公开及己方已知杯。',
    tags: ['read', 'snapshot'],
    parameters: {
      type: 'object',
      additionalProperties: false,
      properties: {
        details: {
          type: 'boolean',
          description: '玩家席展开概率与手牌',
        },
      },
    },
  },
  {
    name: 'dgr_act',
    description: '按待决策令牌提交本席合法动作。可只选杯，附言与独立发言共用冷却。',
    tags: ['act', 'speak'],
    parameters: {
      type: 'object',
      additionalProperties: false,
      required: ['turnToken', 'actionId'],
      properties: {
        turnToken: {
          type: 'string',
          description: '本回合待决策令牌',
        },
        actionId: {
          type: 'string',
          description: '合法动作白名单中的ID',
        },
        emotionTag: {
          type: 'string',
          enum: [...EMOTION_TAGS],
          description: '可省略，当前不触发表情',
        },
        line: {
          type: 'string',
          maxLength: MAX_LINE_LENGTH,
          description: '可选字幕正文，自动署名',
        },
      },
    },
  },
  {
    name: 'dgr_say',
    description: '发一句自动署名的原生字幕，原版对白和提示优先。以显示回执为准。',
    tags: ['speak'],
    parameters: {
      type: 'object',
      additionalProperties: false,
      required: ['line'],
      properties: {
        line: {
          type: 'string',
          minLength: 1,
          maxLength: MAX_LINE_LENGTH,
          description: '局内短句文本',
        },
        emotionTag: {
          type: 'string',
          enum: [...EMOTION_TAGS],
          description: '可省略，当前不触发表情',
        },
      },
    },
  },
  {
    name: 'dgr_history',
    description: '分页查询本地记录的酒桌结算与翻盘历史，默认返回最近 10 条。',
    tags: ['read'],
    parameters: {
      type: 'object',
      additionalProperties: false,
      properties: {
        limit: {
          type: 'integer',
          minimum: 1,
          maximum: 50,
          description: '返回条数，默认10',
        },
        offset: {
          type: 'integer',
          minimum: 0,
          description: '分页偏移量，默认0',
        },
      },
    },
  },
  {
    name: 'dgr_autopilot',
    description: '接受或退出女主席位，设定结局路线或暂停托管；玩家席硬件操作需授权。',
    tags: ['act'],
    parameters: {
      type: 'object',
      additionalProperties: false,
      properties: {
        femmeEnabled: {
          type: 'boolean',
          description: '魂穿模式下接受或退出女主选杯',
        },
        targetEnding: {
          type: 'string',
          enum: [...TARGET_ENDING_IDS],
          description: '目标结局ID、auto_next_unowned或none',
        },
        mode: {
          type: 'string',
          enum: ['advisor_watch', 'pet_play', 'solver_autopilot'],
          description: '协作模式，可省略',
        },
        paused: {
          type: 'boolean',
          description: '是否暂停自动托管',
        },
      },
    },
  },
  {
    name: 'dgr_screen_rescue',
    description: '仅截游戏窗口画面或执行受控救场按键/点击；动作原语须先开硬件锁，绝不截桌面。',
    tags: ['read', 'act'],
    barrierAfter: true,
    parameters: {
      type: 'object',
      additionalProperties: false,
      required: ['action'],
      properties: {
        action: {
          type: 'string',
          enum: [...RESCUE_ACTION_IDS],
          description: '救场动作类型',
        },
        rescueToken: {
          type: 'string',
          description: 'L2救场令牌，只读capture可省',
        },
        key: {
          type: 'string',
          enum: [...RESCUE_KEY_IDS],
          description: '按键名(W/A/S/D/Enter/Tab等)',
        },
        durationMs: {
          type: 'integer',
          minimum: 100,
          maximum: 1200,
          description: 'hold_move长按毫秒',
        },
        deltaYaw: {
          type: 'number',
          minimum: -90,
          maximum: 90,
          description: '水平转向角度',
        },
        deltaPitch: {
          type: 'number',
          minimum: -45,
          maximum: 45,
          description: '垂直俯仰角度',
        },
        nx: {
          type: 'number',
          minimum: 0.02,
          maximum: 0.98,
          description: '客户区横向归一化坐标',
        },
        ny: {
          type: 'number',
          minimum: 0.02,
          maximum: 0.98,
          description: '客户区纵向归一化坐标',
        },
        showGrid: {
          type: 'boolean',
          description: '是否叠加0.1网格，默认true',
        },
        reasonZh: {
          type: 'string',
          maxLength: MAX_LINE_LENGTH,
          description: '简短救场说明，可省略',
        },
      },
    },
  },
];

export const DGR_TOOL_SUMMARIES: Readonly<Record<string, { zh: string; en: string }>> = {
  dgr_state: {
    zh: '读取当前席位可见的盘面、梵诡与待决策动作。',
    en: 'Read the board, active rules and pending choices visible to the current seat.',
  },
  dgr_act: {
    zh: '提交本席合法动作，可附一条署名字幕。',
    en: 'Submit a legal action for the current seat with an optional signed subtitle.',
  },
  dgr_say: {
    zh: '发送署名字幕，查看显示结果。',
    en: 'Send a signed in-game subtitle and check its display status.',
  },
  dgr_history: {
    zh: '分页回看近期酒局胜负与关键翻盘事实，用于桌后复盘。',
    en: 'Paginated query over objective recent round and match recaps.',
  },
  dgr_autopilot: {
    zh: '接受或退出女主选杯，设置路线及已授权的托管模式。',
    en: 'Join or leave the Femme seat, set a route, or manage authorized autopilot modes.',
  },
  dgr_screen_rescue: {
    zh: '隐私隔离截取游戏窗口客户区画面并执行受控视觉救场原语（按键、点击或安全交回真人）。',
    en: 'Capture strictly the game client window for multimodal inspection and execute guarded visual-rescue actions.',
  },
};

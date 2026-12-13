import { randomUUID } from 'node:crypto';
import type { ToolOutcome } from 'cortico/core/types.ts';
import { DGR_DEFAULTS, resolveClampedNumber, type DgrConfigSection } from './config.ts';
import { MAX_SPEAKER_LENGTH, redactSensitive, sanitizeLine, type SayAckMessage } from './protocol.ts';

type Subtitle = { requestId: string; speakerName: string; line: string };
type Receipt = SayAckMessage['status'] | 'uncertain';
const labels: Record<Receipt, string> = {
  accepted: '桥接已接收，尚未确认显示',
  displayed: '原生控件已显示',
  expired: '等待窗口已过期',
  interrupted: '字幕已中断',
  unavailable: '当前无法显示',
  failed: '字幕执行失败',
  uncertain: '未收到显示确认',
};

/** One receipt per id, plus a possible interruption after display. No automatic replay. */
export class DgrSubtitles {
  private lastSentAt = -Infinity;
  private readonly pending = new Map<string, {
    timer: NodeJS.Timeout;
    resolve?: (result: ToolOutcome) => void;
    displayed: boolean;
  }>();

  constructor(private readonly cfg: DgrConfigSection, private readonly notify: (text: string) => void) {}

  prepare(raw: unknown, available: boolean, token: string): Subtitle | string {
    if (!this.cfg.allowModelSpeak) return '局内发言未启用';
    if (!available) return '当前桥接不支持原生字幕';
    const line = sanitizeLine(typeof raw === 'string' ? redactSensitive(raw, token) : '');
    if (!line) return '字幕正文为空';
    const cooldown = resolveClampedNumber(this.cfg.sayCooldownSec, DGR_DEFAULTS.sayCooldownSec, 0, 120);
    const left = cooldown * 1000 - (performance.now() - this.lastSentAt);
    if (left > 0) return `局内发言冷却中，剩余${(left / 1000).toFixed(1)}秒`;
    if (this.pending.size >= 8) return '字幕回执队列已满';
    const rawName = typeof this.cfg.speakerName === 'string' ? this.cfg.speakerName : '';
    const speakerName = sanitizeLine(redactSensitive(rawName, token).replace(/[:：]/g, ''), MAX_SPEAKER_LENGTH)
      || DGR_DEFAULTS.speakerName;
    return { requestId: randomUUID(), speakerName, line };
  }

  sent(id: string, resolve?: (result: ToolOutcome) => void): void {
    this.lastSentAt = performance.now();
    const timer = setTimeout(() => this.finish(id, 'uncertain'), 2200);
    this.pending.set(id, { timer: timer.unref(), resolve, displayed: false });
  }

  ack({ requestId, status }: SayAckMessage): void {
    if (status !== 'accepted') this.finish(requestId, status);
  }

  clear(): void {
    for (const [id, item] of this.pending) {
      clearTimeout(item.timer);
      if (!item.resolve && !item.displayed) this.notify(`字幕 ${id}：${labels.uncertain}`);
      item.resolve?.({ text: JSON.stringify({ requestId: id, status: 'uncertain', detail: labels.uncertain }) });
    }
    this.pending.clear();
  }

  private finish(id: string, status: Receipt): void {
    const item = this.pending.get(id);
    if (!item || (item.displayed && status !== 'interrupted' && status !== 'failed')) return;
    clearTimeout(item.timer);
    if (item.resolve) {
      item.resolve({
        text: JSON.stringify({ requestId: id, status, detail: labels[status] }),
        ...(status !== 'displayed' && status !== 'uncertain' ? { failed: true } : {}),
      });
      item.resolve = undefined;
    } else {
      this.notify(`字幕 ${id}：${labels[status]}`);
    }
    if (status === 'displayed') {
      item.displayed = true;
      item.timer = setTimeout(() => this.pending.delete(id), 4000).unref();
    } else {
      this.pending.delete(id);
    }
  }
}

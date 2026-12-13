/**
 * 轻量原子落盘战绩库（<dataDir>/dgr/history.json）。
 * 严格只存外部客观对局结算事实，绝不替代 Persona/Memory；100% 申报于 webUi().storage。
 */
import { existsSync, mkdirSync, readFileSync, renameSync, rmSync, statSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { randomUUID } from 'node:crypto';
import type { SeatId } from './protocol.ts';

export interface HistoryRecord {
  id: string;
  ts: string;
  kind: 'round_ended' | 'match_ended';
  round: number;
  winner: SeatId | null;
  loser: SeatId | null;
  summaryZh: string;
  endingId?: string;
}

interface HistoryFilePayload {
  schemaVersion: 1;
  items: HistoryRecord[];
}

export class DgrHistoryStore {
  readonly filePath: string;
  private items: HistoryRecord[] = [];

  constructor(dataDir: string) {
    this.filePath = join(dataDir, 'dgr', 'history.json');
    this.loadFromDisk();
  }

  append(record: Omit<HistoryRecord, 'id'>, maxItems: number): HistoryRecord {
    const entry: HistoryRecord = {
      id: `dgr_${Date.now().toString(36)}_${randomUUID().slice(0, 6)}`,
      ...record,
    };
    this.items.unshift(entry);
    const cap = Math.max(10, Math.min(500, Math.trunc(maxItems)));
    if (this.items.length > cap) {
      this.items = this.items.slice(0, cap);
    }
    this.saveToDisk();
    return entry;
  }

  list(opts: { limit: number; offset: number }): { total: number; items: HistoryRecord[] } {
    const offset = Math.max(0, Math.trunc(opts.offset));
    const limit = Math.max(1, Math.min(50, Math.trunc(opts.limit)));
    return {
      total: this.items.length,
      items: this.items.slice(offset, offset + limit),
    };
  }

  stat(): { exists: boolean; count: number; bytes: number } {
    if (!existsSync(this.filePath)) {
      return { exists: false, count: this.items.length, bytes: 0 };
    }
    try {
      const st = statSync(this.filePath);
      return { exists: st.isFile(), count: this.items.length, bytes: st.size };
    } catch {
      return { exists: false, count: this.items.length, bytes: 0 };
    }
  }

  /** 诚实清理：先确认文件存在再删除，绝不在无文件时伪报已清理。 */
  clear(): boolean {
    const hadFile = existsSync(this.filePath);
    this.items = [];
    if (!hadFile) return false;
    rmSync(this.filePath, { force: true });
    return true;
  }

  private loadFromDisk(): void {
    if (!existsSync(this.filePath)) return;
    try {
      const raw = readFileSync(this.filePath, 'utf8');
      const parsed = JSON.parse(raw) as Partial<HistoryFilePayload>;
      if (parsed && parsed.schemaVersion === 1 && Array.isArray(parsed.items)) {
        this.items = parsed.items.filter(
          (item): item is HistoryRecord =>
            Boolean(item) &&
            typeof item.id === 'string' &&
            typeof item.ts === 'string' &&
            typeof item.summaryZh === 'string',
        );
      }
    } catch {
      // 文件损坏时退回空表，不崩 World 启动。
      this.items = [];
    }
  }

  private saveToDisk(): void {
    const dir = dirname(this.filePath);
    mkdirSync(dir, { recursive: true });
    const tmp = `${this.filePath}.${process.pid}.${randomUUID().slice(0, 8)}.tmp`;
    const payload: HistoryFilePayload = { schemaVersion: 1, items: this.items };
    try {
      writeFileSync(tmp, JSON.stringify(payload), { encoding: 'utf8', flag: 'wx', mode: 0o600 });
      renameSync(tmp, this.filePath);
    } finally {
      if (existsSync(tmp)) {
        try {
          rmSync(tmp, { force: true });
        } catch {
          // 清理失败忽略
        }
      }
    }
  }
}

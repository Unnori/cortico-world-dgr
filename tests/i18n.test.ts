import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { validateLocaleParity } from '../src/locales/i18n-kit.ts';
import { createDgrI18n, DGR_LOCALE_EN, DGR_LOCALE_ZH, dgrUserLocaleDir } from '../src/strings.ts';

describe('DGR i18n parity and external user override guardrails', () => {
  it('keeps zh.json and en.json keys and placeholders 100% aligned', () => {
    const parity = validateLocaleParity(DGR_LOCALE_ZH, DGR_LOCALE_EN);
    expect(parity).toEqual({ ok: true, missingInEn: [], extraInEn: [], placeholderMismatches: [] });

    // Verify terminology hygiene in zh.json (no banned terms)
    const allZh = Object.values(DGR_LOCALE_ZH).join('\n');
    for (const banned of ['主人', '大肥鱼', '伴侣', '伙伴', '终端', '工作台']) {
      expect(allZh).not.toContain(banned);
    }
  });

  it('loads valid external user override and safely rejects broken JSON or placeholder mismatch', () => {
    const dataDir = mkdtempSync(join(tmpdir(), 'dgr-i18n-'));
    try {
      const localeDir = dgrUserLocaleDir(dataDir);
      mkdirSync(localeDir, { recursive: true });
      writeFileSync(
        join(localeDir, 'ja.json'),
        JSON.stringify({
          'world.label': 'PUKEY GODDESS SHOT TRICK',
          'storage.history.stat': '全 {count} 件（{kib} KiB）',
          // Intentional bad placeholder -> must be ignored and fall back to en
          'lamp.connected': '接続済み {unexpectedVar}',
        }),
        'utf8',
      );

      const i18n = createDgrI18n(dataDir);
      const ja = i18n.resolve('ja');
      expect(ja['world.label']).toBe('PUKEY GODDESS SHOT TRICK');
      expect(ja['storage.history.stat']).toBe('全 {count} 件（{kib} KiB）');
      expect(ja['lamp.connected']).toBe(DGR_LOCALE_EN['lamp.connected']);

      // Broken JSON must not throw
      writeFileSync(join(localeDir, 'ko.json'), '{not-valid-json', 'utf8');
      expect(i18n.resolve('ko')['world.label']).toBe(DGR_LOCALE_EN['world.label']);
    } finally {
      rmSync(dataDir, { recursive: true, force: true });
    }
  });
});

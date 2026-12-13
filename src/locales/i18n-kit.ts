/**
 * Unnori 多语言运行时与安全用户覆写工具包（i18n-kit）
 *
 * 设计约定：
 * 1. 简体中文（`zh`）为单一主源表（Single Source of Truth），官方维护英语（`en`）；
 * 2. 代码层按 Cortico `LANGUAGES`（11 语种）预留其余 9 种可选挂点，缺失键由官方 `pick()` 自动回退（`zh-Hant -> zh`，其余 -> `en`）；
 * 3. 用户侧 AI 翻译写入 npm 包外的持久数据目录（World: `<dataDir>/<id>/locales/<lang>.json`；
 *    Provider: `<stateRoot>/_locales/<id>/<lang>.json`），扩展升级永不覆盖；
 * 4. 5 道运行时护栏：文件名白名单、体积与坏 JSON 容错、键白名单与防原型污染、非空字符串过滤、`{placeholder}` 占位符一致性逐键校验。
 *
 * 复用说明：
 * - Node 服务端直接复制本文件到 `src/locales/i18n-kit.ts`；
 * - 浏览器端严禁导入 `node:fs` 或运行时 `cortico/*`，只需内联底部同款的 10 行 `formatMessage` + `mergeClientLocale`。
 */
import { existsSync, readFileSync, statSync } from 'node:fs';
import { join } from 'node:path';
import {
  baseLanguage,
  isLanguage,
  LANGUAGES,
  pick,
  type Language,
  type LanguageTable,
  type OptionalLanguage,
} from 'cortico/core/language.ts';

export type LocaleDict = Readonly<Record<string, string>>;
export type PartialLocaleDict<T extends LocaleDict> = Partial<T>;
export type OptionalLocaleMap<T extends LocaleDict> = Partial<Record<OptionalLanguage, Partial<T>>>;

export interface CreateI18nOptions<T extends LocaleDict> {
  /** 扩展包名或 World/Provider ID，用于模板 `_meta` 标注。 */
  extensionId: string;
  /** 简体中文主源表（Single Source of Truth）。 */
  zh: T;
  /** 官方英文表（须与 `zh` 键集及 `{placeholder}` 完全一致）。 */
  en: T;
  /** 可选：代码层预留的其余 9 语种内置翻译槽位（默认全空 `{}`，支持社区 PR 直接补齐）。 */
  extra?: OptionalLocaleMap<T>;
  /** 可选：持久目录根路径（World 传 `join(ctx.dataDir, worldId, 'locales')`；Provider 传 `join(stateRoot, '_locales', providerId)`）。 */
  overrideDir?: () => string | null | undefined;
  /** 单文件最大字节数，防止超大恶意/误写文件阻塞读取（默认 256 KiB）。 */
  maxFileBytes?: number;
  /** 覆写文件解析或校验异常时的静默日志回调（绝不抛异常）。 */
  onWarn?: (message: string) => void;
}

export interface LocaleTemplate {
  _meta: {
    schemaVersion: 1;
    extension: string;
    language: Language;
    sourceLanguage: 'zh';
    fallbackLanguage: 'zh' | 'en';
    supportedLanguages: readonly Language[];
    rules: string;
  };
  [key: string]: unknown;
}

const DEFAULT_MAX_FILE_BYTES = 256 * 1024;
const PLACEHOLDER_RE = /\{([A-Za-z0-9_.-]+)\}/g;
const FORBIDDEN_KEYS = new Set(['__proto__', 'constructor', 'prototype', '_meta']);

/** 抽取模板字符串中的 `{var}` 占位符集合；括号不配对时返回 null。 */
export function extractPlaceholders(template: string): Set<string> | null {
  const vars = new Set<string>();
  let depth = 0;
  for (let i = 0; i < template.length; i++) {
    const ch = template[i];
    if (ch === '{') {
      if (depth > 0) return null;
      depth++;
    } else if (ch === '}') {
      if (depth === 0) return null;
      depth--;
    }
  }
  if (depth !== 0) return null;
  PLACEHOLDER_RE.lastIndex = 0;
  let match: RegExpExecArray | null;
  while ((match = PLACEHOLDER_RE.exec(template)) !== null) {
    vars.add(match[1]);
  }
  return vars;
}

function samePlaceholderSet(a: Set<string> | null, b: Set<string> | null): boolean {
  if (!a || !b || a.size !== b.size) return false;
  for (const key of a) {
    if (!b.has(key)) return false;
  }
  return true;
}

/** 纯静态 `{var}` 模板插值，未提供变量时保留原占位符，绝不执行任意代码。 */
export function formatMessage(
  template: string,
  vars?: Readonly<Record<string, string | number>>,
): string {
  if (!vars) return template;
  return template.replace(PLACEHOLDER_RE, (raw, name: string) => {
    if (!Object.prototype.hasOwnProperty.call(vars, name)) return raw;
    const val = vars[name];
    return val === undefined || val === null ? raw : String(val);
  });
}

/** 校验内建 `zh` 与 `en` 键集与 `{var}` 占位符一致性，供单测门禁直接断言。 */
export function validateLocaleParity<T extends LocaleDict>(
  zh: T,
  en: T,
): { ok: boolean; missingInEn: string[]; extraInEn: string[]; placeholderMismatches: string[] } {
  const zhKeys = new Set(Object.keys(zh));
  const enKeys = new Set(Object.keys(en));
  const missingInEn = [...zhKeys].filter((k) => !enKeys.has(k));
  const extraInEn = [...enKeys].filter((k) => !zhKeys.has(k));
  const placeholderMismatches: string[] = [];

  for (const key of zhKeys) {
    if (!enKeys.has(key)) continue;
    const zhVars = extractPlaceholders(zh[key]);
    const enVars = extractPlaceholders(en[key]);
    if (!samePlaceholderSet(zhVars, enVars)) {
      placeholderMismatches.push(key);
    }
  }

  return {
    ok: missingInEn.length === 0 && extraInEn.length === 0 && placeholderMismatches.length === 0,
    missingInEn,
    extraInEn,
    placeholderMismatches,
  };
}

/** 生成给用户或用户 AI Agent 填写的空槽位 JSON 模板（不会破坏任何原结构）。 */
export function buildLocaleTemplate<T extends LocaleDict>(
  extensionId: string,
  zh: T,
  targetLanguage: Language,
): LocaleTemplate {
  const out: LocaleTemplate = {
    _meta: {
      schemaVersion: 1,
      extension: extensionId,
      language: targetLanguage,
      sourceLanguage: 'zh',
      fallbackLanguage: baseLanguage(targetLanguage),
      supportedLanguages: LANGUAGES,
      rules:
        '仅翻译字符串值；严禁改动或删除键名；严禁增删或改写 {var} 占位符；留空字符串 "" 将自动回退官方默认语言（zh-Hant 回退 zh，其余回退 en）。',
    },
  };
  for (const key of Object.keys(zh)) {
    out[key] = '';
  }
  return out;
}

/**
 * 创建具备「主中 + 官英 + 9 语种代码槽位 + 外部持久 JSON 安全覆写」能力的 i18n 实例。
 */
export function createI18n<T extends LocaleDict>(options: CreateI18nOptions<T>) {
  const { extensionId, zh, en, extra, overrideDir, onWarn } = options;
  const maxBytes = options.maxFileBytes ?? DEFAULT_MAX_FILE_BYTES;
  const allowedKeys = new Set(Object.keys(zh));
  const expectedPlaceholders = new Map<string, Set<string> | null>();
  for (const key of allowedKeys) {
    expectedPlaceholders.set(key, extractPlaceholders(zh[key]));
  }

  // 构建 Cortico 原生 11 语种 LanguageTable（zh/en 必选，其余 9 种预留可选空位）
  const table = {
    zh,
    en,
    ...(extra ?? {}),
  } as unknown as LanguageTable<T>;

  // 按文件 mtime + size 轻量缓存，避免每次请求重复 readFileSync，同时用户改完文件立即热生效
  const fileCache = new Map<string, { sig: string; dict: PartialLocaleDict<T> }>();
  const warnedSigs = new Set<string>();

  const warnOnce = (sig: string, msg: string): void => {
    if (!onWarn || warnedSigs.has(sig)) return;
    warnedSigs.add(sig);
    onWarn(msg);
  };

  /** 安全读取外部用户翻译 JSON，经 5 道护栏清洗后仅返回合法覆盖键值；异常一律返回 null。 */
  function loadOverlay(language: Language): PartialLocaleDict<T> | null {
    if (!isLanguage(language) || !overrideDir) return null;
    const dir = overrideDir();
    if (!dir) return null;

    const filePath = join(dir, `${language}.json`);
    if (!existsSync(filePath)) {
      fileCache.delete(filePath);
      return null;
    }

    let sig = '';
    try {
      const st = statSync(filePath);
      if (!st.isFile() || st.size <= 0) return null;
      if (st.size > maxBytes) {
        warnOnce(`${filePath}:size:${st.size}`, `[i18n] Skip ${filePath}: exceeds ${maxBytes} bytes`);
        return null;
      }
      sig = `${st.mtimeMs}:${st.size}`;
      const cached = fileCache.get(filePath);
      if (cached && cached.sig === sig) return cached.dict;

      const raw: unknown = JSON.parse(readFileSync(filePath, 'utf8'));
      if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
        warnOnce(`${filePath}:shape:${sig}`, `[i18n] Ignore ${filePath}: top-level JSON must be a plain object`);
        return null;
      }

      const sanitized: Record<string, string> = Object.create(null) as Record<string, string>;
      let rejectedPlaceholders = 0;
      for (const [key, val] of Object.entries(raw as Record<string, unknown>)) {
        if (FORBIDDEN_KEYS.has(key) || !allowedKeys.has(key)) continue;
        if (typeof val !== 'string' || val.trim().length === 0) continue;
        const expected = expectedPlaceholders.get(key) ?? null;
        const actual = extractPlaceholders(val);
        if (!samePlaceholderSet(expected, actual)) {
          rejectedPlaceholders++;
          continue;
        }
        sanitized[key] = val;
      }

      if (rejectedPlaceholders > 0) {
        warnOnce(
          `${filePath}:ph:${sig}`,
          `[i18n] ${filePath}: ${rejectedPlaceholders} key(s) fell back due to placeholder mismatch`,
        );
      }

      const dict = { ...sanitized } as PartialLocaleDict<T>;
      fileCache.set(filePath, { sig, dict });
      return dict;
    } catch (err) {
      warnOnce(
        `${filePath}:err:${sig}`,
        `[i18n] Ignore invalid locale file ${filePath}: ${err instanceof Error ? err.message : String(err)}`,
      );
      return null;
    }
  }

  /** 返回合并后的完整词典（用户外部覆写 > 包内可选语种 > 官方基础回退）。 */
  function resolve(language: Language): T {
    const safeLang: Language = isLanguage(language) ? language : 'zh';
    const builtin = pick(safeLang, table);
    const overlay = loadOverlay(safeLang);
    if (!overlay || Object.keys(overlay).length === 0) return builtin;
    return { ...builtin, ...overlay };
  }

  /** 导出供浏览器端 WebUI 叠加的已清洗扁平覆写（可按前缀过滤，如只透传 `panel.`）。 */
  function clientOverlay(language: Language, keyPrefix?: string): Record<string, string> | undefined {
    const safeLang: Language = isLanguage(language) ? language : 'zh';
    const overlay = loadOverlay(safeLang);
    if (!overlay) return undefined;
    const out: Record<string, string> = {};
    for (const [k, v] of Object.entries(overlay)) {
      if (v === undefined) continue;
      if (keyPrefix && !k.startsWith(keyPrefix)) continue;
      out[k] = v;
    }
    return Object.keys(out).length > 0 ? out : undefined;
  }

  /** 按键读取并插值。 */
  function t<K extends keyof T & string>(
    language: Language,
    key: K,
    vars?: Readonly<Record<string, string | number>>,
  ): string {
    return formatMessage(resolve(language)[key], vars);
  }

  /** 返回空白槽位翻译模板，供按需导出或单测检查。 */
  function template(targetLanguage: Language): LocaleTemplate {
    return buildLocaleTemplate(extensionId, zh, targetLanguage);
  }

  return { resolve, t, format: formatMessage, loadOverlay, clientOverlay, template };
}

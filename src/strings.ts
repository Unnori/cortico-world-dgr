import { readFileSync } from 'node:fs';
import { join } from 'node:path';
import type { Language } from 'cortico/core/language.ts';
import { createI18n, formatMessage, type OptionalLocaleMap } from './locales/i18n-kit.ts';

function readBuiltinLocale(file: string): Record<string, string> {
  return JSON.parse(readFileSync(new URL(`./locales/${file}`, import.meta.url), 'utf8')) as Record<string, string>;
}

export const DGR_LOCALE_ZH = readBuiltinLocale('zh.json') as Readonly<{
  'world.label': string;
  'lamp.connected': string;
  'lamp.waiting': string;
  'lamp.stopped': string;
  'lamp.install.label': string;
  'lamp.bridge.label': string;
  'badge.bridge.label': string;
  'badge.bridge.onlineNative': string;
  'badge.bridge.onlineProbe': string;
  'badge.bridge.installed': string;
  'badge.bridge.notInstalled': string;
  'badge.mode.label': string;
  'panel.home.title': string;
  'panel.home.desc': string;
  'config.title': string;
  'config.desc': string;
  'config.gameDir.title': string;
  'config.gameDir.desc': string;
  'config.bridgeMode.title': string;
  'config.bridgeMode.desc': string;
  'config.solverAssistLevel.title': string;
  'config.solverAssistLevel.desc': string;
  'config.personaMode.title': string;
  'config.personaMode.desc': string;
  'config.allowModelAct.title': string;
  'config.allowModelAct.desc': string;
  'config.allowModelSpeak.title': string;
  'config.allowModelSpeak.desc': string;
  'config.speakerName.title': string;
  'config.speakerName.desc': string;
  'config.decisionSoftDeadlineMs.title': string;
  'config.decisionSoftDeadlineMs.desc': string;
  'config.decisionHardDeadlineMs.title': string;
  'config.decisionHardDeadlineMs.desc': string;
  'config.sayCooldownSec.title': string;
  'config.sayCooldownSec.desc': string;
  'config.updateDebounceMs.title': string;
  'config.updateDebounceMs.desc': string;
  'config.bridgeFile.title': string;
  'config.bridgeFile.desc': string;
  'config.maxHistoryItems.title': string;
  'config.maxHistoryItems.desc': string;
  'config.bridgeBackend.title': string;
  'config.bridgeBackend.desc': string;
  'config.autoLaunchProbe.title': string;
  'config.autoLaunchProbe.desc': string;
  'config.enableSearchRadar.title': string;
  'config.enableSearchRadar.desc': string;
  'config.allowAutopilotInput.title': string;
  'config.allowAutopilotInput.desc': string;
  'config.targetEnding.title': string;
  'config.targetEnding.desc': string;
  'config.petTimeoutPolicy.title': string;
  'config.petTimeoutPolicy.desc': string;
  'config.pauseBeforeEndingChoice.title': string;
  'config.pauseBeforeEndingChoice.desc': string;
  'config.enableVisualRescue.title': string;
  'config.enableVisualRescue.desc': string;
  'config.maxRescueSteps.title': string;
  'config.maxRescueSteps.desc': string;
  'config.emergencyStopHotkey.title': string;
  'config.emergencyStopHotkey.desc': string;
  'config.timeDilation.title': string;
  'config.timeDilation.desc': string;
  'config.enableFastSkip.title': string;
  'config.enableFastSkip.desc': string;
  'prompt.title': string;
  'prompt.desc': string;
  'prompt.var.mode': string;
  'prompt.var.persona': string;
  'storage.history.label': string;
  'storage.history.note': string;
  'storage.history.stat': string;
  'storage.history.empty': string;
  'storage.history.cleared': string;
  'storage.history.nothingToClear': string;
}>;

export type DgrLocaleDict = typeof DGR_LOCALE_ZH;
export type DgrLocaleKey = keyof DgrLocaleDict & string;

export const DGR_LOCALE_EN = readBuiltinLocale('en.json') as DgrLocaleDict;
export const DGR_EXTRA_LOCALES: OptionalLocaleMap<DgrLocaleDict> = {};

export function dgrUserLocaleDir(dataDir: string): string {
  return join(dataDir, 'dgr', 'locales');
}

export function createDgrI18n(dataDir?: string) {
  return createI18n({
    extensionId: 'cortico-world-dgr',
    zh: DGR_LOCALE_ZH,
    en: DGR_LOCALE_EN,
    extra: DGR_EXTRA_LOCALES,
    overrideDir: dataDir ? () => dgrUserLocaleDir(dataDir) : undefined,
  });
}

const DEFAULT_I18N = createDgrI18n();

export function dgrStrings(language: Language, dataDir?: string): DgrLocaleDict {
  return dataDir ? createDgrI18n(dataDir).resolve(language) : DEFAULT_I18N.resolve(language);
}

export { formatMessage };

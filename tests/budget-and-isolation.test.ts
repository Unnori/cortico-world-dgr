import { existsSync, readFileSync } from 'node:fs';
import { mkdtempSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { describe, expect, it } from 'vitest';
import { renderTemplate } from 'cortico/core/template.ts';
import { estimateTokens } from 'cortico/core/util.ts';
import { DGR_DEFAULTS } from '../src/config.ts';
import { DGR } from '../src/definition.ts';
import { DGR_EVENT_LIST } from '../src/events.ts';
import { DGR_TOOL_DECLS } from '../src/tools.ts';

const ENV_PROMPT_PATH = new URL('../src/ENV_PROMPT.md', import.meta.url);
const DESCRIBE_PATH = new URL('../describe.json', import.meta.url);

describe('Prompt budget, zero cross-world isolation, and describe.json parity', () => {
  it('stays well inside lightweight ENV_PROMPT and tool schema token budgets', async () => {
    const dir = mkdtempSync(join(tmpdir(), 'dgr-budget-'));
    try {
      const world = DGR.create({
        cfg: { ...DGR_DEFAULTS, enabled: true },
        timezone: 'Asia/Shanghai',
        dataDir: dir,
      } as never);

      const rawPrompt = readFileSync(ENV_PROMPT_PATH, 'utf8');
      const vars = (await world.envPromptVars!()) ?? {};
      const rendered = renderTemplate(rawPrompt, vars);
      const promptTokens = estimateTokens(rendered);
      const lineCount = rendered.trim().split(/\r?\n/).length;

      expect(lineCount).toBeLessThanOrEqual(8);
      // DGR is a multi-mode/multi-tier UE5 game bridge; allow up to 300 est. tokens
      // (within Unnori standard-tier 350 cap) so smaller models get clear rule & seat guidance.
      expect(promptTokens).toBeLessThanOrEqual(300);

      // Tool description average length <= 70 chars; full schema JSON <= 1200 est. tokens
      const avgDesc =
        DGR_TOOL_DECLS.reduce((sum, t) => sum + t.description.length, 0) / DGR_TOOL_DECLS.length;
      expect(avgDesc).toBeLessThanOrEqual(70);
      expect(estimateTokens(JSON.stringify(DGR_TOOL_DECLS))).toBeLessThanOrEqual(1200);

      // Zero banned pronouns / nicknames in ENV_PROMPT
      for (const banned of ['主人', '大肥鱼', '伴侣', '伙伴', '他', '她']) {
        expect(rendered).not.toContain(banned);
      }
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it('uses only the DGR config for identity, even when the host exposes a name', async () => {
    const dir = mkdtempSync(join(tmpdir(), 'dgr-iso-'));
    try {
      const trappedCtx = {
        cfg: { ...DGR_DEFAULTS, enabled: true },
        timezone: 'Asia/Shanghai',
        dataDir: dir,
      };
      for (const key of ['botDir', 'botName', 'worlds']) {
        Object.defineProperty(trappedCtx, key, {
          get() { throw new Error(`FORBIDDEN: World accessed ctx.${key}`); },
        });
      }
      const world = DGR.create(trappedCtx as never);
      const vars = (await world.envPromptVars!()) ?? {};
      expect(vars['dgr.mode']).toBeTruthy();
      expect(world.webUi!('zh').config?.length).toBe(1);
      expect(world.webUi!('zh').config?.[0]?.schema.properties['worlds.dgr.speakerName']?.['x-hot']).toBe(true);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it('keeps describe.json synchronized with ENV_PROMPT.md, tools, and events once generated', () => {
    if (!existsSync(DESCRIBE_PATH)) return;
    const desc = JSON.parse(readFileSync(DESCRIBE_PATH, 'utf8')) as {
      prompts?: Array<{ content: string }>;
      tools?: Array<{ name: string }>;
      events?: Array<{ type: string }>;
    };
    const rawPrompt = readFileSync(ENV_PROMPT_PATH, 'utf8').replace(/\r\n/g, '\n');
    expect(desc.prompts?.[0]?.content.replace(/\r\n/g, '\n')).toBe(rawPrompt);
    expect((desc.tools ?? []).map((t) => t.name)).toEqual(DGR_TOOL_DECLS.map((t) => t.name));
    expect((desc.events ?? []).map((e) => e.type)).toEqual(DGR_EVENT_LIST.map((e) => e.type));
  });
});

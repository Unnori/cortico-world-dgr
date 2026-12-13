import { describeTools, type WorldDefinition } from 'cortico/world.ts';
import { DGR_DEFAULTS, type DgrConfigSection } from './config.ts';
import { DGR_EVENT_LIST } from './events.ts';
import { DGR_TOOL_DECLS, DGR_TOOL_SUMMARIES } from './tools.ts';
import { DgrWorld } from './world.ts';

export const DGR: WorldDefinition<DgrConfigSection> = {
  id: 'dgr',
  label: '酒鬼女神的酒诡',
  defaults: () => ({ ...DGR_DEFAULTS }),
  create: (ctx) =>
    new DgrWorld({
      cfg: ctx.cfg,
      timezone: ctx.timezone,
      dataDir: ctx.dataDir,
      persist: typeof ctx.persist === 'function' ? (patch) => ctx.persist(patch) : undefined,
    }),
  describe: {
    tools: describeTools(DGR_TOOL_DECLS, DGR_TOOL_SUMMARIES),
    events: DGR_EVENT_LIST.map((ev) => ({
      type: ev.type,
      trigger: ev.trigger,
      description: ev.description,
      ...(ev.tags ? { tags: [...ev.tags] } : {}),
    })),
  },
};

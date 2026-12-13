import { mkdtemp, rm } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, describe, expect, it } from 'vitest';
import type { EventEnvelope, ToolOutcome, TriggerMode, WorldHost } from 'cortico/core/types.ts';
import { DGR_DEFAULTS } from '../src/config.ts';
import { DgrUe5ProbeRunner } from '../src/ue5-probe.ts';
import { DgrWorld } from '../src/world.ts';

function asOutcome(raw: string | ToolOutcome): ToolOutcome {
  return typeof raw === 'string' ? { text: raw } : raw;
}

async function waitFor(predicate: () => boolean, timeoutMs = 8000): Promise<void> {
  const end = Date.now() + timeoutMs;
  while (Date.now() < end) {
    if (predicate()) return;
    await new Promise((r) => setTimeout(r, 25));
  }
  throw new Error('waitFor timeout');
}

describe('Dgr.Ue5Probe --mock <-> DgrWorld loopback end-to-end telemetry & live solverTopK', () => {
  const cleanupDirs: string[] = [];
  const activeWorlds: DgrWorld[] = [];
  const activeProbes: DgrUe5ProbeRunner[] = [];

  afterEach(async () => {
    for (const p of activeProbes.splice(0)) {
      await p.stop();
    }
    for (const w of activeWorlds.splice(0)) {
      await w.stop();
    }
    for (const d of cleanupDirs.splice(0)) {
      await rm(d, { recursive: true, force: true });
    }
  });

  it('streams verified v1.0.0 state + Expectiminimax Top-3 advice into dgr_state and dgr.table_update', async () => {
    const dir = await mkdtemp(join(tmpdir(), 'dgr-probe-e2e-'));
    cleanupDirs.push(dir);

    const bridgeFile = join(dir, 'dgr-bridge.json');
    const world = new DgrWorld({
      cfg: { ...DGR_DEFAULTS, enabled: true, bridgeMode: 'advisor_watch', bridgeFile, autoLaunchProbe: false, updateDebounceMs: 0 },
      timezone: 'Asia/Shanghai',
      dataDir: dir,
    });
    activeWorlds.push(world);

    const events: Array<{ event: Omit<EventEnvelope, 'cursor'>; trigger?: TriggerMode }> = [];
    const host = {
      log: { info: () => {}, warn: () => {}, error: () => {}, debug: () => {} },
      pushEvent: async (event: Omit<EventEnvelope, 'cursor'>, opts?: { trigger?: TriggerMode }) => {
        events.push({ event, trigger: opts?.trigger });
        return { ...event, cursor: events.length };
      },
    } as unknown as WorldHost;

    await world.start(host);
    const tools = new Map(world.tools().map((t) => [t.name, t]));

    let exited = false;
    let exitCode: number | null = null;
    let capturedSummary: Record<string, unknown> | null = null;
    let capturedFull: Record<string, unknown> | null = null;
    const probe = new DgrUe5ProbeRunner();
    activeProbes.push(probe);

    probe.start({
      discoveryFile: bridgeFile,
      mock: true,
      onExit: (code) => {
        exited = true;
        exitCode = code;
      },
    });

    // Wait for turn_advice event (arrives right after state + match_started while socket is still open for 150ms)
    await waitFor(() =>
      events.some((e) => e.event.type === 'dgr.table_update' && e.event.text.includes('Top-3:')),
    );

    if (world.isGameConnected) {
      capturedSummary = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({ details: false }, {} as never)).text);
      capturedFull = JSON.parse(asOutcome(await tools.get('dgr_state')!.handler({ details: true }, {} as never)).text);
    }

    await waitFor(() => exited, 8000);
    expect(exitCode).toBe(0);
    expect(events.some((e) => e.event.type === 'dgr.bridge_status' && e.event.text.includes('0.4.0-ue5-probe-m2'))).toBe(
      true,
    );
    expect(events.some((e) => e.event.type === 'dgr.table_update' && e.event.text.includes('UE5 探针联调自检'))).toBe(
      true,
    );
    const adviceEv = events.find((e) => e.event.type === 'dgr.table_update' && e.event.text.includes('Top-3:'));
    expect(adviceEv).toBeTruthy();
    expect(adviceEv!.event.text).toContain('发动查验');
    expect(adviceEv!.event.text).toContain('手牌:查验 Lv.1');
    expect(adviceEv!.event.text).toContain('验1杯酒种');

    expect(capturedSummary).not.toBeNull();
    expect(capturedFull).not.toBeNull();
    expect(capturedSummary!.status).toBe('ok');
    expect(capturedSummary!.playerDrunk).toBe('5/15');
    expect(capturedSummary!.femmeDrunk).toBe('4/12');
    expect(capturedSummary!.trickTaxCoinCost).toBe(0);
    expect(capturedSummary!.solverSeat).toBe('player');
    expect(Number(capturedSummary!.solverBaselineWinProb)).toBeGreaterThan(0.5);
    const handSummary = capturedSummary!.handSummary as Array<{ name: string; effect?: string; usable: boolean }>;
    expect(Array.isArray(handSummary)).toBe(true);
    expect(handSummary[0]?.name).toBe('查验 Lv.1');
    expect(handSummary[0]?.effect).toContain('验1杯酒种');
    expect(handSummary[0]?.usable).toBe(true);
    expect(Array.isArray(capturedSummary!.cupSummary)).toBe(true);
    const cupSummary = capturedSummary!.cupSummary as Array<{ pos: string; state: string }>;
    expect(cupSummary.length).toBe(3);
    expect(cupSummary.map((c) => c.pos)).toEqual(['左杯', '中杯', '右杯']);
    expect(cupSummary[0]!.state).toContain('2°:67%');
    expect(cupSummary[0]!.state).toContain('10°:33%');

    const topK = capturedSummary!.solverTopK as Array<{ rank: number; actionId: string; riskTag: string }>;
    expect(topK.length).toBe(3);
    expect(topK[0]!.rank).toBe(1);
    expect(topK[0]!.actionId).toContain('trick:check#sk_0_1@cup_');
    expect(topK[0]!.riskTag).toBe('info_gain');
    expect((capturedFull!.cups as unknown[]).length).toBe(3);
  });

  it('returns clean attached=false JSON from --once when target process does not exist', async () => {
    const probe = new DgrUe5ProbeRunner();
    const res = await probe.readOnce({ processName: 'NON_EXISTENT_DGR_PROCESS_XYZ' });
    expect(res.ok).toBe(false);
    expect(res.attached).toBe(false);
  });
});

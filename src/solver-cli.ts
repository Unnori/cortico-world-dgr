/**
 * 《酒鬼女神的酒诡》独立求解器 CLI（Dgr.Solver.Cli --stdio）Node 侧桥接客户端。
 * 让 World 或任意非 C# 引擎探针（Python/Electron/Godot/视觉OCR）均可毫秒级调用纯 C# 精确后验与 Expectiminimax。
 */
import { spawn, type ChildProcessWithoutNullStreams } from 'node:child_process';
import { existsSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { createInterface, type Interface } from 'node:readline';
import { fileURLToPath } from 'node:url';

const PACKAGE_ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');

export interface SolverCliCandidate {
  rank: number;
  actionId: string;
  coinWantFront?: boolean | null;
  coinAimSuccess?: number | null;
  labelZh: string;
  winProb: number;
  immediateBustProb: number;
  expectedSelfDrunkDelta: number;
  expectedOppDrunkDelta: number;
  spendsOnly: boolean;
  riskTag: string;
  reasonZh: string;
}

export interface SolverCliCupPosterior {
  slot: number;
  consumed: boolean;
  knownBaseProof: number | null;
  knownEffectiveProof: number | null;
  expectedProof: number;
  playerBustProb: number;
  femmeBustProb: number;
  proofDistribution: Record<string, number>;
}

export interface SolverCliReport {
  actingSeat: 'player' | 'femme';
  baselineWinProb: number;
  rankedCandidates: SolverCliCandidate[];
  allLegalActions: Array<{ actionId: string; labelZh: string }>;
  cupPosteriors: SolverCliCupPosterior[];
  nodesVisited: number;
  elapsedMs: number;
  truncated: boolean;
  usedMonteCarloFallback: boolean;
  assumptions: string[];
}

export interface SolverCliPingResponse {
  ok: boolean;
  version: string;
  tricks: string[];
  femmeRules: string[];
}

export interface SolverCliCatalogResponse {
  ok: boolean;
  drinks: Array<{
    drinkId: number;
    code: string;
    nameZh: string;
    baseProof: number;
    isDynamicFemmeHalf: boolean;
    isSpecial: boolean;
  }>;
  tricks: Array<{
    skillId: number;
    ruleId: string;
    nameZh: string;
    isActive: boolean;
    rankRequiredAlcohol: number[];
    usesOffsetFromCap: boolean;
  }>;
  femmeRules: Array<{
    famRuleId: number;
    ruleId: string;
    nameZh: string;
    proofMultiplier: number;
    coinMultiplier: number;
    triggerMode: string;
  }>;
}

export interface SolverCliOptions {
  dotnetCommand?: string;
  cliProjectOrDll?: string;
  requestTimeoutMs?: number;
}

interface PendingReq {
  resolve: (val: Record<string, unknown>) => void;
  reject: (err: Error) => void;
  timer: NodeJS.Timeout;
}

export function resolveSolverCliBinary(packageRoot: string = PACKAGE_ROOT): {
  mode: 'exe' | 'dll' | 'project';
  path: string;
} {
  const candidates: Array<{ mode: 'exe' | 'dll' | 'project'; path: string }> = [
    { mode: 'exe', path: resolve(packageRoot, 'solver/Dgr.Solver.Cli/bin/Release/net8.0/Dgr.Solver.Cli.exe') },
    { mode: 'dll', path: resolve(packageRoot, 'solver/Dgr.Solver.Cli/bin/Release/net8.0/Dgr.Solver.Cli.dll') },
    { mode: 'exe', path: resolve(packageRoot, 'solver/Dgr.Solver.Cli/bin/Debug/net8.0/Dgr.Solver.Cli.exe') },
    { mode: 'dll', path: resolve(packageRoot, 'solver/Dgr.Solver.Cli/bin/Debug/net8.0/Dgr.Solver.Cli.dll') },
    { mode: 'project', path: resolve(packageRoot, 'solver/Dgr.Solver.Cli/Dgr.Solver.Cli.csproj') },
  ];
  for (const c of candidates) {
    if (existsSync(c.path)) return c;
  }
  return candidates[candidates.length - 1]!;
}

export class DgrSolverCliClient {
  private proc: ChildProcessWithoutNullStreams | null = null;
  private rl: Interface | null = null;
  private readonly pending = new Map<string, PendingReq>();
  private nextId = 1;
  private readonly timeoutMs: number;
  private readonly dotnetCmd: string;
  private readonly explicitTarget?: string;

  constructor(opts: SolverCliOptions = {}) {
    this.dotnetCmd = opts.dotnetCommand ?? 'dotnet';
    this.explicitTarget = opts.cliProjectOrDll;
    this.timeoutMs = opts.requestTimeoutMs ?? 5000;
  }

  get isRunning(): boolean {
    return this.proc !== null && !this.proc.killed;
  }

  start(): void {
    if (this.proc) return;
    const target = this.explicitTarget
      ? { mode: (this.explicitTarget.endsWith('.exe') ? 'exe' : this.explicitTarget.endsWith('.dll') ? 'dll' : 'project') as 'exe' | 'dll' | 'project', path: this.explicitTarget }
      : resolveSolverCliBinary();

    const child =
      target.mode === 'exe'
        ? spawn(target.path, ['--stdio'], { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true })
        : target.mode === 'dll'
          ? spawn(this.dotnetCmd, [target.path, '--stdio'], { stdio: ['pipe', 'pipe', 'pipe'], windowsHide: true })
          : spawn(this.dotnetCmd, ['run', '--project', target.path, '-c', 'Release', '--', '--stdio'], {
              stdio: ['pipe', 'pipe', 'pipe'],
              windowsHide: true,
            });

    this.proc = child;
    this.rl = createInterface({ input: child.stdout, crlfDelay: Infinity });
    this.rl.on('line', (line) => {
      const trimmed = line.trim();
      if (!trimmed) return;
      try {
        const parsed = JSON.parse(trimmed) as Record<string, unknown>;
        const id = typeof parsed.id === 'string' ? parsed.id : '';
        const req = this.pending.get(id);
        if (!req) return;
        this.pending.delete(id);
        clearTimeout(req.timer);
        req.resolve(parsed);
      } catch {
        // Ignore malformed non-JSON line
      }
    });

    child.on('exit', (code) => {
      this.cleanupPending(new Error(`Dgr.Solver.Cli exited with code ${code ?? -1}`));
      this.proc = null;
      this.rl?.close();
      this.rl = null;
    });
    child.on('error', (err) => {
      this.cleanupPending(err);
      this.proc = null;
      this.rl?.close();
      this.rl = null;
    });
  }

  async stop(): Promise<void> {
    const child = this.proc;
    this.proc = null;
    this.rl?.close();
    this.rl = null;
    this.cleanupPending(new Error('DgrSolverCliClient stopped'));
    if (!child) return;
    try {
      child.stdin.end();
    } catch {
      // ignore
    }
    try {
      child.kill();
    } catch {
      // ignore
    }
  }

  async request(payload: Record<string, unknown>): Promise<Record<string, unknown>> {
    if (!this.proc) this.start();
    const child = this.proc;
    if (!child) throw new Error('Dgr.Solver.Cli failed to start');

    const id = `cli_${this.nextId++}`;
    const body = JSON.stringify({ ...payload, id });

    return new Promise<Record<string, unknown>>((resolvePromise, rejectPromise) => {
      const timer = setTimeout(() => {
        if (this.pending.delete(id)) {
          rejectPromise(new Error(`Dgr.Solver.Cli request timed out (${this.timeoutMs}ms)`));
        }
      }, this.timeoutMs);
      timer.unref();

      this.pending.set(id, { resolve: resolvePromise, reject: rejectPromise, timer });
      try {
        child.stdin.write(`${body}\n`);
      } catch (err) {
        this.pending.delete(id);
        clearTimeout(timer);
        rejectPromise(err instanceof Error ? err : new Error(String(err)));
      }
    });
  }

  async ping(): Promise<SolverCliPingResponse> {
    const res = await this.request({ cmd: 'ping' });
    if (res.ok !== true) throw new Error(String(res.error ?? 'ping failed'));
    return res as unknown as SolverCliPingResponse;
  }

  async catalog(): Promise<SolverCliCatalogResponse> {
    const res = await this.request({ cmd: 'catalog' });
    if (res.ok !== true) throw new Error(String(res.error ?? 'catalog failed'));
    return res as unknown as SolverCliCatalogResponse;
  }

  async solve(params: {
    state: Record<string, unknown>;
    actingSeat?: 'player' | 'femme';
    rules?: Record<string, unknown>;
    budget?: Record<string, unknown>;
  }): Promise<SolverCliReport> {
    const res = await this.request({ cmd: 'solve', ...params });
    if (res.ok !== true || !res.report) {
      throw new Error(String(res.error ?? 'solve failed'));
    }
    return res.report as SolverCliReport;
  }

  async validate(params: {
    turnToken: string;
    expectedTurnToken: string;
    actionId: string;
    legalActionIds: string[];
    emotionTag?: string;
    line?: string;
    fallbackActionId: string;
  }): Promise<{
    executedActionId: string;
    emotionTag: string;
    line: string;
    fallbackUsed: boolean;
    fallbackReason: string;
    rejectedStaleTurn: boolean;
  }> {
    const res = await this.request({ cmd: 'validate', ...params });
    if (res.ok !== true || !res.decision) {
      throw new Error(String(res.error ?? 'validate failed'));
    }
    return res.decision as {
      executedActionId: string;
      emotionTag: string;
      line: string;
      fallbackUsed: boolean;
      fallbackReason: string;
      rejectedStaleTurn: boolean;
    };
  }

  private cleanupPending(err: Error): void {
    for (const [id, req] of this.pending.entries()) {
      this.pending.delete(id);
      clearTimeout(req.timer);
      req.reject(err);
    }
  }
}

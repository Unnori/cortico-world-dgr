/**
 * 《酒鬼女神的酒诡》UE 5.8 零注入只读内存探针（bridge/Dgr.Ue5Probe）Node 侧进程管理器：
 * - 自动解析已编译的 Dgr.Ue5Probe.exe / .dll（或回退 dotnet run）；
 * - 支持常驻守护模式（自动附着运行中的游戏进程并推流至本地 127.0.0.1 WS 桥接）、单帧采样（--once）与 --mock 联调模式；
 * - 所有子进程严格 windowsHide: true，且 stop() 时彻底回收句柄与定时器。
 */
import { execFile, spawn, type ChildProcess } from 'node:child_process';
import { existsSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { createInterface, type Interface } from 'node:readline';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import { DGR_UE5_PROCESS_NAME } from './installer.ts';

const execFileAsync = promisify(execFile);
const PACKAGE_ROOT = resolve(dirname(fileURLToPath(import.meta.url)), '..');

export interface Ue5ProbeBinaryTarget {
  mode: 'exe' | 'dll' | 'project';
  path: string;
}

export interface Ue5ProbeRunnerOptions {
  dotnetCommand?: string;
  probeBinaryOrProject?: string;
  packageRoot?: string;
}

export interface Ue5ProbeStartOptions {
  discoveryFile: string;
  processName?: string;
  intervalMs?: number;
  offsetsFile?: string;
  mock?: boolean;
  searchRadar?: boolean;
  targetEnding?: string;
  onLog?: (line: string) => void;
  onExit?: (code: number | null) => void;
}

export interface Ue5ProbeOnceResult {
  ok: boolean;
  attached: boolean;
  processName: string;
  status: string;
  snapshot?: Record<string, unknown> | null;
}

export function resolveUe5ProbeBinary(packageRoot: string = PACKAGE_ROOT): Ue5ProbeBinaryTarget {
  const candidates: Ue5ProbeBinaryTarget[] = [
    { mode: 'exe', path: resolve(packageRoot, 'bridge/Dgr.Ue5Probe/bin/Release/net8.0/Dgr.Ue5Probe.exe') },
    { mode: 'dll', path: resolve(packageRoot, 'bridge/Dgr.Ue5Probe/bin/Release/net8.0/Dgr.Ue5Probe.dll') },
    { mode: 'exe', path: resolve(packageRoot, 'bridge/Dgr.Ue5Probe/bin/Debug/net8.0/Dgr.Ue5Probe.exe') },
    { mode: 'dll', path: resolve(packageRoot, 'bridge/Dgr.Ue5Probe/bin/Debug/net8.0/Dgr.Ue5Probe.dll') },
    { mode: 'project', path: resolve(packageRoot, 'bridge/Dgr.Ue5Probe/Dgr.Ue5Probe.csproj') },
  ];
  for (const c of candidates) {
    if (existsSync(c.path)) return c;
  }
  return candidates[candidates.length - 1]!;
}

export class DgrUe5ProbeRunner {
  private proc: ChildProcess | null = null;
  private stderrRl: Interface | null = null;
  private readonly dotnetCmd: string;
  private readonly explicitTarget?: string;
  private readonly packageRoot: string;

  constructor(opts: Ue5ProbeRunnerOptions = {}) {
    this.dotnetCmd = opts.dotnetCommand ?? 'dotnet';
    this.explicitTarget = opts.probeBinaryOrProject;
    this.packageRoot = opts.packageRoot ?? PACKAGE_ROOT;
  }

  get isRunning(): boolean {
    return this.proc !== null && this.proc.exitCode === null && !this.proc.killed;
  }

  private resolveTarget(): Ue5ProbeBinaryTarget {
    if (this.explicitTarget) {
      const mode = this.explicitTarget.endsWith('.exe')
        ? 'exe'
        : this.explicitTarget.endsWith('.dll')
          ? 'dll'
          : 'project';
      return { mode, path: this.explicitTarget };
    }
    return resolveUe5ProbeBinary(this.packageRoot);
  }

  private buildSpawnSpec(cliArgs: string[]): { command: string; args: string[] } {
    const target = this.resolveTarget();
    if (target.mode === 'exe') {
      return { command: target.path, args: cliArgs };
    }
    if (target.mode === 'dll') {
      return { command: this.dotnetCmd, args: [target.path, ...cliArgs] };
    }
    return {
      command: this.dotnetCmd,
      args: ['run', '--project', target.path, '-c', 'Release', '--', ...cliArgs],
    };
  }

  start(opts: Ue5ProbeStartOptions): void {
    if (this.proc) return;
    const cliArgs: string[] = ['--discovery', opts.discoveryFile];
    if (opts.processName?.trim()) {
      cliArgs.push('--process', opts.processName.trim());
    }
    if (typeof opts.intervalMs === 'number' && Number.isFinite(opts.intervalMs)) {
      cliArgs.push('--interval-ms', String(Math.max(100, Math.min(5000, Math.trunc(opts.intervalMs)))));
    }
    if (opts.offsetsFile?.trim()) {
      cliArgs.push('--offsets', opts.offsetsFile.trim());
    }
    if (opts.mock) {
      cliArgs.push('--mock');
    }
    if (opts.searchRadar) {
      cliArgs.push('--search-radar');
    }
    if (opts.targetEnding && opts.targetEnding.trim() && opts.targetEnding.trim() !== 'none') {
      cliArgs.push('--target-ending', opts.targetEnding.trim());
    }

    const spec = this.buildSpawnSpec(cliArgs);
    const child = spawn(spec.command, spec.args, {
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });
    this.proc = child;

    if (child.stderr) {
      this.stderrRl = createInterface({ input: child.stderr, crlfDelay: Infinity });
      this.stderrRl.on('line', (line) => {
        const trimmed = line.trim();
        if (trimmed) opts.onLog?.(trimmed);
      });
    }

    child.on('exit', (code) => {
      if (this.proc === child) {
        this.proc = null;
        this.stderrRl?.close();
        this.stderrRl = null;
      }
      opts.onExit?.(code);
    });
    child.on('error', (err) => {
      opts.onLog?.(`[dgr-ue5-probe] spawn error: ${err.message}`);
      if (this.proc === child) {
        this.proc = null;
        this.stderrRl?.close();
        this.stderrRl = null;
      }
    });
  }

  async stop(): Promise<void> {
    const child = this.proc;
    this.proc = null;
    this.stderrRl?.close();
    this.stderrRl = null;
    if (!child || child.exitCode !== null) return;

    await new Promise<void>((done) => {
      let settled = false;
      const finish = () => {
        if (settled) return;
        settled = true;
        done();
      };
      const timer = setTimeout(finish, 1500);
      timer.unref();
      child.once('exit', () => {
        clearTimeout(timer);
        finish();
      });
      try {
        child.kill();
      } catch {
        clearTimeout(timer);
        finish();
      }
    });
  }

  async readOnce(opts: {
    processName?: string;
    offsetsFile?: string;
    timeoutMs?: number;
  } = {}): Promise<Ue5ProbeOnceResult> {
    const cliArgs = ['--once', '--process', opts.processName?.trim() || DGR_UE5_PROCESS_NAME];
    if (opts.offsetsFile?.trim()) {
      cliArgs.push('--offsets', opts.offsetsFile.trim());
    }
    const spec = this.buildSpawnSpec(cliArgs);
    const { stdout } = await execFileAsync(spec.command, spec.args, {
      windowsHide: true,
      timeout: opts.timeoutMs ?? 8000,
      maxBuffer: 1024 * 1024,
    });
    const parsed = JSON.parse(stdout.trim()) as Ue5ProbeOnceResult;
    return parsed;
  }

  async runDiagnostics(opts: {
    processName?: string;
    offsetsFile?: string;
    timeoutMs?: number;
  } = {}): Promise<string> {
    const cliArgs = ['--diag', '--process', opts.processName?.trim() || DGR_UE5_PROCESS_NAME];
    if (opts.offsetsFile?.trim()) {
      cliArgs.push('--offsets', opts.offsetsFile.trim());
    }
    const spec = this.buildSpawnSpec(cliArgs);
    const { stdout } = await execFileAsync(spec.command, spec.args, {
      windowsHide: true,
      timeout: opts.timeoutMs ?? 10000,
      maxBuffer: 1024 * 1024,
    });
    return stdout.trim();
  }
}

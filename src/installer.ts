/**
 * 《酒鬼女神的酒诡》（Steam AppID 4150720，UE 5.8）目录探测、只读探针检查与进程内桥接安装：
 * - 自动识别 Steam 注册表 / libraryfolders.vdf / appmanifest_4150720.acf 中的 UE 5.8 安装目录；
 * - 校验 Shipping 主程序（*-Win64-Shipping.exe）与 Content/Paks（.pak/.utoc）布局；
 * - 外部探针仅检查本地产物；进程内桥接按受管清单安装、校验及卸载，保留第三方 DLL 备份。
 */
import { createHash } from 'node:crypto';
import { execFile } from 'node:child_process';
import { existsSync, readdirSync, readFileSync } from 'node:fs';
import { copyFile, mkdir, readdir, readFile, rename, rm, stat, writeFile } from 'node:fs/promises';
import { dirname, isAbsolute, join, relative, resolve } from 'node:path';
import { promisify } from 'node:util';

const execFileAsync = promisify(execFile);

export const DGR_STEAM_APP_ID = '4150720';
export const DGR_UE5_PROJECT_DIR = 'PUKEY_GODDESS_SHOT_TRICK';
export const DGR_UE5_SHIPPING_EXE = 'PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping.exe';
export const DGR_UE5_PROCESS_NAME = 'PUKEY_GODDESS_SHOT_TRICK-Win64-Shipping';
export const BUNDLED_INPROCESS_BRIDGE_VERSION = readFileSync(new URL('./bridge-version.txt', import.meta.url), 'utf8').trim();
export const INPROCESS_VERSION_DLL_NAME = 'version.dll';
export const INPROCESS_BACKUP_VERSION_DLL_NAME = 'version.dll.pre_cortico.bak';
export const INPROCESS_BRIDGE_SUBDIR = 'dgr_bridge';
export const INPROCESS_MANIFEST_NAME = '.managed_by_cortico.json';
export const INPROCESS_MANAGED_PAYLOAD_FILES = [
  'Dgr.InProcessHost.dll',
  'Dgr.InProcessHost.runtimeconfig.json',
  'Dgr.InProcessHost.deps.json',
  'Dgr.Ue5Probe.dll',
  'Dgr.Solver.dll',
] as const;
export const DGR_DEFAULT_INSTALL_NAMES = [
  'PUKEY_GODDESS_SHOT_TRICK',
  'Drunken Goddess Reflux',
  'PUKEY GODDESS SHOT TRICK',
  '酒鬼女神的酒诡',
] as const;

export type DgrEngineKind = 'ue5_shipping' | 'unknown';
export type DgrBridgeTrack = 'ue5_readonly_probe';

export interface DgrGameLayout {
  valid: boolean;
  engineKind: DgrEngineKind;
  projectSubdir: string | null;
  primaryExeName: string | null;
  shippingExePath: string | null;
  launcherExeName: string | null;
  hasIoStore: boolean;
  pakCount: number;
}

export interface DgrProbeStatus {
  status:
    | 'no_game_dir'
    | 'invalid_game_dir'
    | 'probe_not_built'
    | 'ready_idle'
    | 'ready_game_running';
  zeroInjection: true;
  track: DgrBridgeTrack;
  gameDir: string | null;
  detectedSource: 'configured' | 'steam_registry' | 'steam_library' | 'none';
  engineKind: DgrEngineKind;
  primaryExeName: string | null;
  shippingExePath: string | null;
  gameRunning: boolean;
  probeBuilt: boolean;
  probeBinaryPath: string | null;
  solverCliBuilt: boolean;
  bundledVersion: string;
  note: string;
}

export interface SteamDetectDeps {
  readRegSteamPath?: () => Promise<string | null>;
  isProcessRunning?: (exeName: string) => Promise<boolean>;
  platform?: NodeJS.Platform;
  env?: NodeJS.ProcessEnv;
}

async function readTextSafe(p: string): Promise<string | null> {
  try {
    return await readFile(p, 'utf8');
  } catch {
    return null;
  }
}

/** 路径防穿越校验：解析后必须严格位于 rootDir 内部（不可逃逸到父目录）。 */
export function resolveContainedPath(rootDir: string, relPath: string): string {
  const cleanRel = relPath.replace(/\\/g, '/').replace(/^\/+/, '');
  if (!cleanRel || cleanRel.includes('\0')) {
    throw new Error(`Invalid relative path: ${relPath}`);
  }
  const base = resolve(rootDir);
  const target = resolve(base, cleanRel);
  const rel = relative(base, target);
  if (!rel || rel === '.' || rel.startsWith('..') || isAbsolute(rel)) {
    throw new Error(`Path traversal rejected: ${relPath}`);
  }
  return target;
}

export function parseLibraryFoldersVdf(text: string): string[] {
  const paths: string[] = [];
  const seen = new Set<string>();
  const re = /"path"\s+"([^"]+)"/gi;
  let m: RegExpExecArray | null;
  while ((m = re.exec(text)) !== null) {
    const raw = m[1]?.replace(/\\\\/g, '\\').trim();
    if (raw && !seen.has(raw.toLowerCase())) {
      seen.add(raw.toLowerCase());
      paths.push(raw);
    }
  }
  return paths;
}

export function parseAppManifestInstallDir(acfText: string): string | null {
  const m = acfText.match(/"installdir"\s+"([^"]+)"/i);
  return m?.[1]?.trim() || null;
}

export async function queryWindowsSteamPath(): Promise<string | null> {
  if (process.platform !== 'win32') return null;
  const regKeys = [
    'HKCU\\Software\\Valve\\Steam',
    'HKLM\\SOFTWARE\\WOW6432Node\\Valve\\Steam',
    'HKLM\\SOFTWARE\\Valve\\Steam',
  ];
  for (const key of regKeys) {
    try {
      const { stdout } = await execFileAsync('reg', ['query', key, '/v', 'SteamPath'], {
        windowsHide: true,
        timeout: 2500,
      });
      const m = stdout.match(/SteamPath\s+REG_\w+\s+(.+)/i);
      if (m?.[1]) {
        const cleaned = m[1].trim().replace(/\//g, '\\');
        if (cleaned) return cleaned;
      }
    } catch {
      // Try next registry hive
    }
  }
  return null;
}

export async function isExeProcessRunning(exeName: string | null): Promise<boolean> {
  if (!exeName || process.platform !== 'win32') return false;
  try {
    const { stdout } = await execFileAsync(
      'tasklist',
      ['/FI', `IMAGENAME eq ${exeName}`, '/FO', 'CSV', '/NH'],
      { windowsHide: true, timeout: 2500 },
    );
    return stdout.toLowerCase().includes(exeName.toLowerCase());
  } catch {
    return false;
  }
}

export function inspectGameDirectoryLayout(gameDir: string | null | undefined): DgrGameLayout {
  const empty: DgrGameLayout = {
    valid: false,
    engineKind: 'unknown',
    projectSubdir: null,
    primaryExeName: null,
    shippingExePath: null,
    launcherExeName: null,
    hasIoStore: false,
    pakCount: 0,
  };
  if (!gameDir || !existsSync(gameDir)) {
    return empty;
  }

  let entries;
  try {
    entries = readdirSync(gameDir, { withFileTypes: true });
  } catch {
    return empty;
  }

  const rootExes = entries
    .filter((e) => e.isFile() && e.name.toLowerCase().endsWith('.exe') && !/crashreport|unins|prereq/i.test(e.name))
    .map((e) => e.name)
    .sort((a, b) => a.length - b.length);
  const launcherExeName = rootExes[0] ?? null;

  // Prefer canonical UE 5.8 project subdir, then scan sibling subdirs for Binaries/Win64/*-Win64-Shipping.exe
  const subdirs = entries
    .filter((e) => e.isDirectory() && e.name !== 'Engine')
    .map((e) => e.name)
    .sort((a, b) => (a === DGR_UE5_PROJECT_DIR ? -1 : b === DGR_UE5_PROJECT_DIR ? 1 : a.localeCompare(b)));

  for (const sub of subdirs) {
    const binDir = join(gameDir, sub, 'Binaries', 'Win64');
    if (!existsSync(binDir)) continue;
    let binEntries: string[] = [];
    try {
      binEntries = readdirSync(binDir);
    } catch {
      continue;
    }
    const shippingExe =
      binEntries.find((n) => n.toLowerCase() === DGR_UE5_SHIPPING_EXE.toLowerCase()) ??
      binEntries.find((n) => /-win64-shipping\.exe$/i.test(n));
    if (!shippingExe) continue;

    const paksDir = join(gameDir, sub, 'Content', 'Paks');
    let pakCount = 0;
    let hasIoStore = false;
    if (existsSync(paksDir)) {
      try {
        const pakFiles = readdirSync(paksDir);
        pakCount = pakFiles.filter((n) => n.toLowerCase().endsWith('.pak')).length;
        hasIoStore = pakFiles.some((n) => n.toLowerCase().endsWith('.utoc'));
      } catch {
        // Ignore unreadable Paks dir
      }
    }

    return {
      valid: true,
      engineKind: 'ue5_shipping',
      projectSubdir: sub,
      primaryExeName: shippingExe,
      shippingExePath: join(binDir, shippingExe),
      launcherExeName,
      hasIoStore,
      pakCount,
    };
  }

  return {
    ...empty,
    launcherExeName,
  };
}

export async function detectSteamDgrDir(
  configuredDir?: string,
  deps: SteamDetectDeps = {},
): Promise<{ gameDir: string | null; source: DgrProbeStatus['detectedSource'] }> {
  const trimmed = configuredDir?.trim() ?? '';
  if (trimmed) {
    return { gameDir: resolve(trimmed), source: 'configured' };
  }

  const readReg = deps.readRegSteamPath ?? queryWindowsSteamPath;
  const steamPath = await readReg();
  const candidateLibs: string[] = [];
  const pushLib = (p: string | null | undefined) => {
    if (!p) return;
    const norm = resolve(p);
    if (!candidateLibs.some((x) => x.toLowerCase() === norm.toLowerCase())) {
      candidateLibs.push(norm);
    }
  };

  if (steamPath) {
    pushLib(steamPath);
    const vdfText = await readTextSafe(join(steamPath, 'steamapps', 'libraryfolders.vdf'));
    if (vdfText) {
      for (const lib of parseLibraryFoldersVdf(vdfText)) {
        pushLib(lib);
      }
    }
  }

  if (candidateLibs.length === 0 && (deps.platform ?? process.platform) === 'win32') {
    const env = deps.env ?? process.env;
    const pf86 = env['ProgramFiles(x86)'] ?? 'C:\\Program Files (x86)';
    const fallbackRoots = [
      join(pf86, 'Steam'),
      ...['C', 'D', 'E', 'F'].flatMap((d) => [`${d}:\\Steam`, `${d}:\\SteamLibrary`]),
    ];
    for (const guess of fallbackRoots) {
      if (existsSync(guess)) pushLib(guess);
    }
  }

  for (let i = 0; i < candidateLibs.length; i++) {
    const lib = candidateLibs[i]!;
    const acfText = await readTextSafe(join(lib, 'steamapps', `appmanifest_${DGR_STEAM_APP_ID}.acf`));
    if (acfText) {
      const installDir = parseAppManifestInstallDir(acfText);
      if (installDir) {
        const cand = join(lib, 'steamapps', 'common', installDir);
        if (inspectGameDirectoryLayout(cand).valid) {
          return { gameDir: cand, source: i === 0 && steamPath ? 'steam_registry' : 'steam_library' };
        }
      }
    }

    for (const name of DGR_DEFAULT_INSTALL_NAMES) {
      const direct = join(lib, 'steamapps', 'common', name);
      if (inspectGameDirectoryLayout(direct).valid) {
        return { gameDir: direct, source: i === 0 && steamPath ? 'steam_registry' : 'steam_library' };
      }
    }
  }

  return { gameDir: null, source: 'none' };
}

export function bundledProbeArtifacts(packageDir: string) {
  const pkgRoot = resolve(packageDir);
  return {
    probeExe: resolve(pkgRoot, 'bridge/Dgr.Ue5Probe/bin/Release/net8.0/Dgr.Ue5Probe.exe'),
    probeDll: resolve(pkgRoot, 'bridge/Dgr.Ue5Probe/bin/Release/net8.0/Dgr.Ue5Probe.dll'),
    probeProject: resolve(pkgRoot, 'bridge/Dgr.Ue5Probe/Dgr.Ue5Probe.csproj'),
    solverCliExe: resolve(pkgRoot, 'solver/Dgr.Solver.Cli/bin/Release/net8.0/Dgr.Solver.Cli.exe'),
    solverCliDll: resolve(pkgRoot, 'solver/Dgr.Solver.Cli/bin/Release/net8.0/Dgr.Solver.Cli.dll'),
    solverDll: resolve(pkgRoot, 'solver/Dgr.Solver/bin/Release/netstandard2.1/Dgr.Solver.dll'),
  };
}

export async function inspectDgrProbeStatus(opts: {
  packageDir: string;
  configuredDir?: string;
  bundledVersion?: string;
  deps?: SteamDetectDeps;
  lang?: 'zh' | 'en';
}): Promise<DgrProbeStatus> {
  const isEn = opts.lang === 'en';
  const bundledVersion = opts.bundledVersion ?? '0.2.0';
  const artifacts = bundledProbeArtifacts(opts.packageDir);
  const probeBinaryPath = existsSync(artifacts.probeExe)
    ? artifacts.probeExe
    : existsSync(artifacts.probeDll)
      ? artifacts.probeDll
      : null;
  const probeBuilt = probeBinaryPath !== null;
  const solverCliBuilt = existsSync(artifacts.solverCliExe) || existsSync(artifacts.solverCliDll);

  const detected = await detectSteamDgrDir(opts.configuredDir, opts.deps);
  if (!detected.gameDir) {
    return {
      status: 'no_game_dir',
      zeroInjection: true,
      track: 'ue5_readonly_probe',
      gameDir: null,
      detectedSource: 'none',
      engineKind: 'unknown',
      primaryExeName: null,
      shippingExePath: null,
      gameRunning: false,
      probeBuilt,
      probeBinaryPath,
      solverCliBuilt,
      bundledVersion,
      note: isEn
        ? `Steam game (AppID ${DGR_STEAM_APP_ID}) not auto-detected. Point to the PUKEY_GODDESS_SHOT_TRICK folder manually.`
        : `未自动发现 Steam 版《酒鬼女神的酒诡》（AppID ${DGR_STEAM_APP_ID}），请手动指定游戏目录。`,
    };
  }

  const layout = inspectGameDirectoryLayout(detected.gameDir);
  if (!layout.valid) {
    return {
      status: 'invalid_game_dir',
      zeroInjection: true,
      track: 'ue5_readonly_probe',
      gameDir: detected.gameDir,
      detectedSource: detected.source,
      engineKind: layout.engineKind,
      primaryExeName: null,
      shippingExePath: null,
      gameRunning: false,
      probeBuilt,
      probeBinaryPath,
      solverCliBuilt,
      bundledVersion,
      note: isEn
        ? `No UE 5.8 Shipping executable (*-Win64-Shipping.exe) found under: ${detected.gameDir}`
        : `目录中未发现 UE 5.8 Shipping 主程序（*-Win64-Shipping.exe）：${detected.gameDir}`,
    };
  }

  const gameRunning = layout.primaryExeName
    ? await (opts.deps?.isProcessRunning ?? isExeProcessRunning)(layout.primaryExeName)
    : false;

  if (!probeBuilt) {
    return {
      status: 'probe_not_built',
      zeroInjection: true,
      track: 'ue5_readonly_probe',
      gameDir: detected.gameDir,
      detectedSource: detected.source,
      engineKind: layout.engineKind,
      primaryExeName: layout.primaryExeName,
      shippingExePath: layout.shippingExePath,
      gameRunning,
      probeBuilt: false,
      probeBinaryPath: null,
      solverCliBuilt,
      bundledVersion,
      note: isEn
        ? 'UE 5.8 game detected. Build bridge/Dgr.Ue5Probe (dotnet build -c Release) to start zero-injection telemetry.'
        : '已识别 UE 5.8 游戏目录，请先编译 bridge/Dgr.Ue5Probe（dotnet build -c Release）以启用零注入只读探针。',
    };
  }

  return {
    status: gameRunning ? 'ready_game_running' : 'ready_idle',
    zeroInjection: true,
    track: 'ue5_readonly_probe',
    gameDir: detected.gameDir,
    detectedSource: detected.source,
    engineKind: layout.engineKind,
    primaryExeName: layout.primaryExeName,
    shippingExePath: layout.shippingExePath,
    gameRunning,
    probeBuilt: true,
    probeBinaryPath,
    solverCliBuilt,
    bundledVersion,
    note: gameRunning
      ? (isEn
          ? `Zero-injection UE 5.8 probe v${bundledVersion} ready; ${layout.primaryExeName} is running and can attach live.`
          : `UE 5.8 零注入只读探针 v${bundledVersion} 已就绪，检测到 ${layout.primaryExeName} 正在运行，可直接附着读取。`)
      : (isEn
          ? `Zero-injection UE 5.8 probe v${bundledVersion} ready (zero files modified in game folder). Launch game to attach.`
          : `UE 5.8 零注入只读探针 v${bundledVersion} 已就绪（未改动游戏目录任何文件），启动游戏后即可自动附着。`),
  };
}

// ── Stage 3: 可逆进程内注入桥接（version.dll + dgr_bridge/）安装、校验与卸载 ──

export type DgrInProcessInstallState =
  | 'no_game_dir'
  | 'invalid_game_dir'
  | 'bridge_not_built'
  | 'not_installed'
  | 'foreign_version_dll'
  | 'outdated'
  | 'installed';

export interface DgrInProcessInstallStatus {
  status: DgrInProcessInstallState;
  gameDir: string | null;
  binDir: string | null;
  detectedSource: DgrProbeStatus['detectedSource'];
  primaryExeName: string | null;
  gameRunning: boolean;
  bridgeBuilt: boolean;
  hasForeignVersionDll: boolean;
  hasForeignBackup: boolean;
  installedVersion: string | null;
  bundledVersion: string;
  managedFiles: string[];
  note: string;
}

export interface DgrInProcessActionResult {
  ok: boolean;
  message: string;
  install: DgrInProcessInstallStatus;
}

interface ManagedInProcessManifest {
  managedBy: string;
  version: string;
  versionDllSha256: string;
  installedAt: string;
  backedUpForeignVersionDll: boolean;
  managedFiles: string[];
  fileHashes: Record<string, string>;
}

function sha256Buffer(buf: Buffer): string {
  return createHash('sha256').update(buf).digest('hex');
}

async function fileExistsAsync(p: string): Promise<boolean> {
  try {
    await stat(p);
    return true;
  } catch {
    return false;
  }
}

async function readJsonSafe<T>(p: string): Promise<T | null> {
  const txt = await readTextSafe(p);
  if (!txt) return null;
  try {
    return JSON.parse(txt) as T;
  } catch {
    return null;
  }
}

export function bundledInProcessArtifacts(packageDir: string) {
  const pkgRoot = resolve(packageDir);
  const pkgOut = resolve(pkgRoot, 'bridge/Dgr.NativeBridge/package');
  const bridgeDir = join(pkgOut, INPROCESS_BRIDGE_SUBDIR);
  return {
    packageOutDir: pkgOut,
    versionDll: join(pkgOut, INPROCESS_VERSION_DLL_NAME),
    bridgeDir,
    payloadFiles: INPROCESS_MANAGED_PAYLOAD_FILES.map((name) => ({
      name,
      relPath: `${INPROCESS_BRIDGE_SUBDIR}/${name}`,
      srcPath: join(bridgeDir, name),
    })),
  };
}

export async function inspectInProcessBridge(opts: {
  packageDir: string;
  configuredDir?: string;
  bundledVersion?: string;
  deps?: SteamDetectDeps;
  lang?: 'zh' | 'en';
}): Promise<DgrInProcessInstallStatus> {
  const isEn = opts.lang === 'en';
  const bundledVersion = opts.bundledVersion ?? BUNDLED_INPROCESS_BRIDGE_VERSION;
  const artifacts = bundledInProcessArtifacts(opts.packageDir);

  const hasBundledVersionDll = await fileExistsAsync(artifacts.versionDll);
  let allPayloadsBuilt = hasBundledVersionDll;
  const bundledHashes: Record<string, string> = {};
  if (hasBundledVersionDll) {
    bundledHashes[INPROCESS_VERSION_DLL_NAME] = sha256Buffer(await readFile(artifacts.versionDll));
  }
  for (const item of artifacts.payloadFiles) {
    if (await fileExistsAsync(item.srcPath)) {
      bundledHashes[item.relPath] = sha256Buffer(await readFile(item.srcPath));
    } else {
      allPayloadsBuilt = false;
    }
  }
  const bridgeBuilt = allPayloadsBuilt;

  const detected = await detectSteamDgrDir(opts.configuredDir, opts.deps);
  if (!detected.gameDir) {
    return {
      status: 'no_game_dir',
      gameDir: null,
      binDir: null,
      detectedSource: 'none',
      primaryExeName: null,
      gameRunning: false,
      bridgeBuilt,
      hasForeignVersionDll: false,
      hasForeignBackup: false,
      installedVersion: null,
      bundledVersion,
      managedFiles: [],
      note: isEn
        ? `Steam game (AppID ${DGR_STEAM_APP_ID}) not auto-detected. Point to the PUKEY_GODDESS_SHOT_TRICK folder manually.`
        : `未自动发现 Steam 版《酒鬼女神的酒诡》（AppID ${DGR_STEAM_APP_ID}），请手动指定游戏目录。`,
    };
  }

  const layout = inspectGameDirectoryLayout(detected.gameDir);
  if (!layout.valid || !layout.shippingExePath) {
    return {
      status: 'invalid_game_dir',
      gameDir: detected.gameDir,
      binDir: null,
      detectedSource: detected.source,
      primaryExeName: null,
      gameRunning: false,
      bridgeBuilt,
      hasForeignVersionDll: false,
      hasForeignBackup: false,
      installedVersion: null,
      bundledVersion,
      managedFiles: [],
      note: isEn
        ? `No UE 5.8 Shipping executable (*-Win64-Shipping.exe) found under: ${detected.gameDir}`
        : `目录中未发现 UE 5.8 Shipping 主程序（*-Win64-Shipping.exe）：${detected.gameDir}`,
    };
  }

  const binDir = dirname(layout.shippingExePath);
  const gameRunning = layout.primaryExeName
    ? await (opts.deps?.isProcessRunning ?? isExeProcessRunning)(layout.primaryExeName)
    : false;

  const destVersionDll = resolveContainedPath(binDir, INPROCESS_VERSION_DLL_NAME);
  const destBackup = resolveContainedPath(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME);
  const destManifest = resolveContainedPath(binDir, `${INPROCESS_BRIDGE_SUBDIR}/${INPROCESS_MANIFEST_NAME}`);

  const hasVersionDll = await fileExistsAsync(destVersionDll);
  const hasForeignBackup = await fileExistsAsync(destBackup);
  const manifest = await readJsonSafe<ManagedInProcessManifest>(destManifest);
  const isCorticoManifest = manifest?.managedBy === 'cortico-world-dgr';

  if (!hasVersionDll && !isCorticoManifest) {
    if (!bridgeBuilt) {
      return {
        status: 'bridge_not_built',
        gameDir: detected.gameDir,
        binDir,
        detectedSource: detected.source,
        primaryExeName: layout.primaryExeName,
        gameRunning,
        bridgeBuilt: false,
        hasForeignVersionDll: false,
        hasForeignBackup,
        installedVersion: null,
        bundledVersion,
        managedFiles: [],
        note: isEn
          ? 'In-process bridge binaries are not built yet. Run bridge/Dgr.NativeBridge/build.bat first.'
          : '进程内桥接产物尚未编译，请先执行 bridge/Dgr.NativeBridge/build.bat。',
      };
    }
    return {
      status: 'not_installed',
      gameDir: detected.gameDir,
      binDir,
      detectedSource: detected.source,
      primaryExeName: layout.primaryExeName,
      gameRunning,
      bridgeBuilt: true,
      hasForeignVersionDll: false,
      hasForeignBackup,
      installedVersion: null,
      bundledVersion,
      managedFiles: [],
      note: isEn
        ? 'UE 5.8 game directory ready. In-process version.dll bridge is not installed yet.'
        : '已定位 UE 5.8 游戏目录，尚未部署进程内 version.dll 桥接。',
    };
  }

  if (hasVersionDll && !isCorticoManifest) {
    const existingHash = sha256Buffer(await readFile(destVersionDll));
    if (bundledHashes[INPROCESS_VERSION_DLL_NAME] && existingHash === bundledHashes[INPROCESS_VERSION_DLL_NAME]) {
      return {
        status: 'outdated',
        gameDir: detected.gameDir,
        binDir,
        detectedSource: detected.source,
        primaryExeName: layout.primaryExeName,
        gameRunning,
        bridgeBuilt,
        hasForeignVersionDll: false,
        hasForeignBackup,
        installedVersion: null,
        bundledVersion,
        managedFiles: [],
        note: isEn
          ? 'Matching version.dll found without Cortico manifest; run install once to record managed cleanup list.'
          : '检测到与当前版本一致的 version.dll 但缺少 Cortico 托管清单，建议执行一次安装/校验以记录可逆清理清单。',
      };
    }
    return {
      status: 'foreign_version_dll',
      gameDir: detected.gameDir,
      binDir,
      detectedSource: detected.source,
      primaryExeName: layout.primaryExeName,
      gameRunning,
      bridgeBuilt,
      hasForeignVersionDll: true,
      hasForeignBackup,
      installedVersion: null,
      bundledVersion,
      managedFiles: [],
      note: isEn
        ? 'A non-Cortico version.dll already exists in Binaries/Win64. Installing backs it up as version.dll.pre_cortico.bak and restores it on uninstall.'
        : '游戏 Binaries/Win64 目录已存在非 Cortico 管理的 version.dll；安装时会自动备份为 version.dll.pre_cortico.bak 并在卸载时原样还原。',
    };
  }

  // Manifest exists -> verify all managed files exist and match SHA-256
  let upToDate = bridgeBuilt && hasVersionDll && manifest?.version === bundledVersion;
  if (upToDate) {
    for (const [relPath, expectedHash] of Object.entries(bundledHashes)) {
      const destFile = resolveContainedPath(binDir, relPath);
      if (!(await fileExistsAsync(destFile))) {
        upToDate = false;
        break;
      }
      const actualHash = sha256Buffer(await readFile(destFile));
      if (actualHash !== expectedHash) {
        upToDate = false;
        break;
      }
    }
  }

  return {
    status: upToDate ? 'installed' : 'outdated',
    gameDir: detected.gameDir,
    binDir,
    detectedSource: detected.source,
    primaryExeName: layout.primaryExeName,
    gameRunning,
    bridgeBuilt,
    hasForeignVersionDll: false,
    hasForeignBackup,
    installedVersion: manifest?.version ?? null,
    bundledVersion,
    managedFiles: manifest?.managedFiles ?? [],
    note: upToDate
      ? (isEn
          ? `In-process UE 5.8 native bridge v${bundledVersion} installed and SHA-256 verified.`
          : `进程内 UE 5.8 原生桥接 v${bundledVersion} 已安装并通过全部文件 SHA-256 校验。`)
      : (isEn
          ? `Installed v${manifest?.version ?? '?'} differs from bundled v${bundledVersion} (or files missing). Close the game to update.`
          : `已安装版本 v${manifest?.version ?? '未知'} 与内置 v${bundledVersion} 不一致或文件缺失，关闭游戏后可执行更新修复。`),
  };
}

export async function installInProcessBridge(opts: {
  packageDir: string;
  configuredDir?: string;
  bundledVersion?: string;
  deps?: SteamDetectDeps;
  lang?: 'zh' | 'en';
}): Promise<DgrInProcessActionResult> {
  const isEn = opts.lang === 'en';
  const langTag: 'zh' | 'en' = isEn ? 'en' : 'zh';
  const bundledVersion = opts.bundledVersion ?? BUNDLED_INPROCESS_BRIDGE_VERSION;
  const before = await inspectInProcessBridge({ ...opts, bundledVersion, lang: langTag });

  if (!before.gameDir || !before.binDir) {
    return { ok: false, message: before.note, install: before };
  }
  if (!before.bridgeBuilt) {
    return {
      ok: false,
      message: isEn
        ? 'In-process bridge artifacts are missing under bridge/Dgr.NativeBridge/package/. Run build.bat first.'
        : '缺少 bridge/Dgr.NativeBridge/package/ 下的编译产物，请先运行 build.bat。',
      install: before,
    };
  }
  if (before.gameRunning) {
    return {
      ok: false,
      message: isEn
        ? `${before.primaryExeName ?? DGR_UE5_SHIPPING_EXE} is currently running. Close the game before installing or updating.`
        : `检测到 ${before.primaryExeName ?? DGR_UE5_SHIPPING_EXE} 正在运行，请先退出游戏后再安装或更新。`,
      install: before,
    };
  }

  const artifacts = bundledInProcessArtifacts(opts.packageDir);
  const binDir = before.binDir;
  const destVersionDll = resolveContainedPath(binDir, INPROCESS_VERSION_DLL_NAME);
  const destBackup = resolveContainedPath(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME);
  const destBridgeDir = resolveContainedPath(binDir, INPROCESS_BRIDGE_SUBDIR);
  const destManifest = resolveContainedPath(binDir, `${INPROCESS_BRIDGE_SUBDIR}/${INPROCESS_MANIFEST_NAME}`);

  const existingManifest = await readJsonSafe<ManagedInProcessManifest>(destManifest);
  const isExistingCortico = existingManifest?.managedBy === 'cortico-world-dgr';
  let backedUpForeignVersionDll = isExistingCortico ? Boolean(existingManifest?.backedUpForeignVersionDll) : false;

  const bundledVersionBuf = await readFile(artifacts.versionDll);
  const bundledVersionHash = sha256Buffer(bundledVersionBuf);

  // Back up any unmanaged third-party version.dll before replacing it
  if ((await fileExistsAsync(destVersionDll)) && !isExistingCortico) {
    const existingHash = sha256Buffer(await readFile(destVersionDll));
    if (existingHash !== bundledVersionHash) {
      if (!(await fileExistsAsync(destBackup))) {
        await copyFile(destVersionDll, destBackup);
      }
      backedUpForeignVersionDll = true;
    }
  }

  await copyFile(artifacts.versionDll, destVersionDll);
  await mkdir(destBridgeDir, { recursive: true });

  const managedFiles: string[] = [INPROCESS_VERSION_DLL_NAME];
  const fileHashes: Record<string, string> = {
    [INPROCESS_VERSION_DLL_NAME]: bundledVersionHash,
  };

  for (const item of artifacts.payloadFiles) {
    const destFile = resolveContainedPath(binDir, item.relPath);
    const buf = await readFile(item.srcPath);
    await copyFile(item.srcPath, destFile);
    managedFiles.push(item.relPath);
    fileHashes[item.relPath] = sha256Buffer(buf);
  }

  const manifest: ManagedInProcessManifest = {
    managedBy: 'cortico-world-dgr',
    version: bundledVersion,
    versionDllSha256: bundledVersionHash,
    installedAt: new Date().toISOString(),
    backedUpForeignVersionDll,
    managedFiles,
    fileHashes,
  };
  const tmpManifest = resolveContainedPath(binDir, `${INPROCESS_BRIDGE_SUBDIR}/${INPROCESS_MANIFEST_NAME}.tmp`);
  await writeFile(tmpManifest, `${JSON.stringify(manifest, null, 2)}\n`, 'utf8');
  await rename(tmpManifest, destManifest);

  const after = await inspectInProcessBridge({ ...opts, bundledVersion, lang: langTag });
  return {
    ok: true,
    message: isEn
      ? `Installed DGR in-process bridge v${bundledVersion} (${managedFiles.length} managed files) into Binaries/Win64${
          backedUpForeignVersionDll ? ' (backed up pre-existing version.dll)' : ''
        }.`
      : `已将《酒鬼女神的酒诡》进程内原生桥接 v${bundledVersion}（共 ${managedFiles.length} 个受管文件）部署至 Binaries/Win64${
          backedUpForeignVersionDll ? '（已自动备份原有 version.dll）' : ''
        }。`,
    install: after,
  };
}

export async function uninstallInProcessBridge(opts: {
  packageDir: string;
  configuredDir?: string;
  bundledVersion?: string;
  deps?: SteamDetectDeps;
  lang?: 'zh' | 'en';
}): Promise<DgrInProcessActionResult> {
  const isEn = opts.lang === 'en';
  const langTag: 'zh' | 'en' = isEn ? 'en' : 'zh';
  const bundledVersion = opts.bundledVersion ?? BUNDLED_INPROCESS_BRIDGE_VERSION;
  const before = await inspectInProcessBridge({ ...opts, bundledVersion, lang: langTag });

  if (!before.gameDir || !before.binDir) {
    return { ok: false, message: before.note, install: before };
  }
  if (before.gameRunning) {
    return {
      ok: false,
      message: isEn
        ? `${before.primaryExeName ?? DGR_UE5_SHIPPING_EXE} is currently running. Close the game before uninstalling.`
        : `检测到 ${before.primaryExeName ?? DGR_UE5_SHIPPING_EXE} 正在运行，请先退出游戏后再卸载还原。`,
      install: before,
    };
  }

  const binDir = before.binDir;
  const destVersionDll = resolveContainedPath(binDir, INPROCESS_VERSION_DLL_NAME);
  const destBackup = resolveContainedPath(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME);
  const destBridgeDir = resolveContainedPath(binDir, INPROCESS_BRIDGE_SUBDIR);
  const destManifest = resolveContainedPath(binDir, `${INPROCESS_BRIDGE_SUBDIR}/${INPROCESS_MANIFEST_NAME}`);

  const manifest = await readJsonSafe<ManagedInProcessManifest>(destManifest);
  const isCorticoManifest = manifest?.managedBy === 'cortico-world-dgr';

  const artifacts = bundledInProcessArtifacts(opts.packageDir);
  const bundledHash = (await fileExistsAsync(artifacts.versionDll))
    ? sha256Buffer(await readFile(artifacts.versionDll))
    : '';

  if (before.status === 'foreign_version_dll') {
    return {
      ok: false,
      message: isEn
        ? 'Refused to delete non-Cortico version.dll without a Cortico manifest.'
        : '当前 version.dll 不属于 Cortico 托管文件，已拒绝删除以保护原有文件。',
      install: before,
    };
  }

  let removedCount = 0;
  if (isCorticoManifest && Array.isArray(manifest?.managedFiles)) {
    for (const relPath of manifest.managedFiles) {
      let target: string;
      try {
        target = resolveContainedPath(binDir, relPath);
      } catch {
        continue;
      }
      if (await fileExistsAsync(target)) {
        await rm(target, { force: true });
        removedCount += 1;
      }
    }
  } else if (await fileExistsAsync(destVersionDll)) {
    const curHash = sha256Buffer(await readFile(destVersionDll));
    if (bundledHash && curHash === bundledHash) {
      await rm(destVersionDll, { force: true });
      removedCount += 1;
    }
  }

  if (await fileExistsAsync(destManifest)) {
    await rm(destManifest, { force: true });
  }

  // Remove dgr_bridge directory ONLY when empty (preserves any user custom files like offsets.json)
  if (await fileExistsAsync(destBridgeDir)) {
    const remaining = await readdir(destBridgeDir).catch(() => ['__keep__']);
    if (remaining.length === 0) {
      await rm(destBridgeDir, { recursive: true, force: true });
    }
  }

  let restoredForeign = false;
  if ((await fileExistsAsync(destBackup)) && !(await fileExistsAsync(destVersionDll))) {
    await rename(destBackup, destVersionDll);
    restoredForeign = true;
  }

  const after = await inspectInProcessBridge({ ...opts, bundledVersion, lang: langTag });
  return {
    ok: true,
    message: isEn
      ? `Removed ${removedCount} managed in-process bridge file(s)${
          restoredForeign ? ' and restored pre-existing version.dll from backup' : ''
        }.`
      : `已清理 ${removedCount} 个进程内桥接受管文件${
          restoredForeign ? '并原样还原了备份的原版/第三方 version.dll' : ''
        }。`,
    install: after,
  };
}

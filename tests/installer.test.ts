import { existsSync } from 'node:fs';
import { mkdir, mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { afterEach, describe, expect, it } from 'vitest';
import {
  BUNDLED_INPROCESS_BRIDGE_VERSION,
  DGR_UE5_SHIPPING_EXE,
  INPROCESS_BACKUP_VERSION_DLL_NAME,
  INPROCESS_BRIDGE_SUBDIR,
  INPROCESS_MANAGED_PAYLOAD_FILES,
  INPROCESS_MANIFEST_NAME,
  INPROCESS_VERSION_DLL_NAME,
  detectSteamDgrDir,
  inspectDgrProbeStatus,
  inspectGameDirectoryLayout,
  inspectInProcessBridge,
  installInProcessBridge,
  parseAppManifestInstallDir,
  parseLibraryFoldersVdf,
  resolveContainedPath,
  uninstallInProcessBridge,
} from '../src/installer.ts';

describe('DGR Steam 4150720 UE 5.8 detector & zero-injection probe status', () => {
  const tempDirs: string[] = [];

  afterEach(async () => {
    for (const d of tempDirs.splice(0)) {
      await rm(d, { recursive: true, force: true });
    }
  });

  async function makeTmp(): Promise<string> {
    const d = await mkdtemp(join(tmpdir(), 'dgr-ue5-inst-'));
    tempDirs.push(d);
    return d;
  }

  it('rejects path traversal and parses Steam VDF / ACF manifests', () => {
    expect(() => resolveContainedPath('/tmp/game', '../outside.dll')).toThrow(/traversal/i);
    expect(() => resolveContainedPath('/tmp/game', '')).toThrow();

    const libs = parseLibraryFoldersVdf(`
      "libraryfolders" {
        "0" { "path" "C:\\\\Steam" }
        "1" { "path" "D:\\\\SteamLibrary" }
      }
    `);
    expect(libs).toEqual(['C:\\Steam', 'D:\\SteamLibrary']);
    expect(parseAppManifestInstallDir('"installdir" "PUKEY_GODDESS_SHOT_TRICK"')).toBe('PUKEY_GODDESS_SHOT_TRICK');
  });

  it('detects AppID 4150720 UE 5.8 shipping layout from Steam library and reports probe readiness without touching game files', async () => {
    const root = await makeTmp();
    const steamDir = join(root, 'Steam');
    const gameDir = join(steamDir, 'steamapps', 'common', 'PUKEY_GODDESS_SHOT_TRICK');
    const binDir = join(gameDir, 'PUKEY_GODDESS_SHOT_TRICK', 'Binaries', 'Win64');
    const paksDir = join(gameDir, 'PUKEY_GODDESS_SHOT_TRICK', 'Content', 'Paks');

    await mkdir(binDir, { recursive: true });
    await mkdir(paksDir, { recursive: true });
    await writeFile(join(gameDir, 'PUKEY_GODDESS_SHOT_TRICK.exe'), 'MZ-launcher');
    await writeFile(join(binDir, DGR_UE5_SHIPPING_EXE), 'MZ-ue5-shipping');
    await writeFile(join(paksDir, 'PUKEY_GODDESS_SHOT_TRICK-Windows.pak'), 'PAK');
    await writeFile(join(paksDir, 'PUKEY_GODDESS_SHOT_TRICK-Windows.utoc'), 'UTOC');

    await mkdir(join(steamDir, 'steamapps'), { recursive: true });
    await writeFile(
      join(steamDir, 'steamapps', 'libraryfolders.vdf'),
      `"libraryfolders" { "0" { "path" "${steamDir.replace(/\\/g, '\\\\')}" } }`,
    );
    await writeFile(
      join(steamDir, 'steamapps', 'appmanifest_4150720.acf'),
      `"AppState" { "appid" "4150720" "installdir" "PUKEY_GODDESS_SHOT_TRICK" }`,
    );

    const layout = inspectGameDirectoryLayout(gameDir);
    expect(layout.valid).toBe(true);
    expect(layout.engineKind).toBe('ue5_shipping');
    expect(layout.primaryExeName).toBe(DGR_UE5_SHIPPING_EXE);
    expect(layout.hasIoStore).toBe(true);
    expect(layout.pakCount).toBe(1);

    const detected = await detectSteamDgrDir(undefined, { readRegSteamPath: async () => steamDir });
    expect(detected.gameDir).toBe(gameDir);
    expect(detected.source).toBe('steam_registry');

    const pkgDir = join(root, 'pkg');
    await mkdir(pkgDir, { recursive: true });

    // Probe not built yet
    const notBuilt = await inspectDgrProbeStatus({
      packageDir: pkgDir,
      deps: { readRegSteamPath: async () => steamDir, isProcessRunning: async () => false },
    });
    expect(notBuilt.status).toBe('probe_not_built');
    expect(notBuilt.zeroInjection).toBe(true);
    expect(notBuilt.probeBuilt).toBe(false);

    // Build artifacts present -> ready_idle & ready_game_running
    await mkdir(join(pkgDir, 'bridge', 'Dgr.Ue5Probe', 'bin', 'Release', 'net8.0'), { recursive: true });
    await mkdir(join(pkgDir, 'solver', 'Dgr.Solver.Cli', 'bin', 'Release', 'net8.0'), { recursive: true });
    await writeFile(join(pkgDir, 'bridge', 'Dgr.Ue5Probe', 'bin', 'Release', 'net8.0', 'Dgr.Ue5Probe.exe'), 'MZ-probe');
    await writeFile(join(pkgDir, 'solver', 'Dgr.Solver.Cli', 'bin', 'Release', 'net8.0', 'Dgr.Solver.Cli.exe'), 'MZ-cli');

    const idle = await inspectDgrProbeStatus({
      packageDir: pkgDir,
      deps: { readRegSteamPath: async () => steamDir, isProcessRunning: async () => false },
    });
    expect(idle.status).toBe('ready_idle');
    expect(idle.probeBuilt).toBe(true);
    expect(idle.solverCliBuilt).toBe(true);
    expect(idle.gameRunning).toBe(false);

    const running = await inspectDgrProbeStatus({
      packageDir: pkgDir,
      deps: { readRegSteamPath: async () => steamDir, isProcessRunning: async () => true },
      lang: 'en',
    });
    expect(running.status).toBe('ready_game_running');
    expect(running.gameRunning).toBe(true);
    expect(running.note).toContain('running');
  });

  it('flags non-UE5 or empty directories as invalid_game_dir', async () => {
    const root = await makeTmp();
    const emptyDir = join(root, 'EmptyGame');
    await mkdir(emptyDir, { recursive: true });
    await writeFile(join(emptyDir, 'RandomApp.exe'), 'MZ');

    const status = await inspectDgrProbeStatus({
      packageDir: root,
      configuredDir: emptyDir,
      deps: { isProcessRunning: async () => false },
    });
    expect(status.status).toBe('invalid_game_dir');
    expect(status.engineKind).toBe('unknown');
  });

  it('installs, SHA-256 verifies, backs up foreign version.dll, blocks running game, and cleanly uninstalls Stage 3 in-process bridge', async () => {
    const root = await makeTmp();
    const gameDir = join(root, 'Game');
    const binDir = join(gameDir, 'PUKEY_GODDESS_SHOT_TRICK', 'Binaries', 'Win64');
    await mkdir(binDir, { recursive: true });
    await writeFile(join(binDir, DGR_UE5_SHIPPING_EXE), 'MZ-ue5-shipping');

    const pkgDir = join(root, 'pkg');
    const nativePkg = join(pkgDir, 'bridge', 'Dgr.NativeBridge', 'package');
    const nativeBridge = join(nativePkg, INPROCESS_BRIDGE_SUBDIR);

    // 1. Before build -> bridge_not_built
    const notBuilt = await inspectInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      deps: { isProcessRunning: async () => false },
    });
    expect(notBuilt.status).toBe('bridge_not_built');
    expect(notBuilt.bridgeBuilt).toBe(false);

    // Populate simulated build outputs (version.dll + 5 managed payload files)
    await mkdir(nativeBridge, { recursive: true });
    await writeFile(join(nativePkg, INPROCESS_VERSION_DLL_NAME), 'MZ-cortico-version-dll-v0.6.0');
    for (const file of INPROCESS_MANAGED_PAYLOAD_FILES) {
      await writeFile(join(nativeBridge, file), `payload:${file}`);
    }

    // 2. Pre-existing third-party version.dll -> foreign_version_dll (uninstall MUST refuse to delete it!)
    const foreignBytes = 'MZ-third-party-reshade-or-mod-version-dll';
    await writeFile(join(binDir, INPROCESS_VERSION_DLL_NAME), foreignBytes);

    const foreignInspect = await inspectInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      deps: { isProcessRunning: async () => false },
    });
    expect(foreignInspect.status).toBe('foreign_version_dll');
    expect(foreignInspect.hasForeignVersionDll).toBe(true);

    const refuseUninstallForeign = await uninstallInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      deps: { isProcessRunning: async () => false },
    });
    expect(refuseUninstallForeign.ok).toBe(false);
    expect(await readFile(join(binDir, INPROCESS_VERSION_DLL_NAME), 'utf8')).toBe(foreignBytes);

    // 3. Running game -> install MUST refuse
    const blockedRunning = await installInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      deps: { isProcessRunning: async () => true },
    });
    expect(blockedRunning.ok).toBe(false);
    expect(blockedRunning.install.gameRunning).toBe(true);

    // 4. Install with game closed -> backs up foreign DLL, writes version.dll + 5 files + .managed_by_cortico.json
    const previous = await installInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      bundledVersion: '0.6.0',
      deps: { isProcessRunning: async () => false },
    });
    expect(previous.ok).toBe(true);
    expect(previous.install.status).toBe('installed');
    expect(previous.install.installedVersion).toBe('0.6.0');
    const opts = { packageDir: pkgDir, configuredDir: gameDir, deps: { isProcessRunning: async () => false } };
    expect((await inspectInProcessBridge(opts)).status).toBe('outdated');
    const newBinary = `MZ-cortico-version-dll-v${BUNDLED_INPROCESS_BRIDGE_VERSION}`;
    await writeFile(join(nativePkg, INPROCESS_VERSION_DLL_NAME), newBinary);
    const installed = await installInProcessBridge(opts);
    expect(installed.ok).toBe(true);
    expect(await readFile(join(binDir, INPROCESS_VERSION_DLL_NAME), 'utf8')).toBe(newBinary);
    expect(installed.install.status).toBe('installed');
    expect(installed.install.installedVersion).toBe(BUNDLED_INPROCESS_BRIDGE_VERSION);
    expect(installed.install.hasForeignBackup).toBe(true);
    expect(existsSync(join(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME))).toBe(true);
    expect(await readFile(join(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME), 'utf8')).toBe(foreignBytes);
    expect(existsSync(join(binDir, INPROCESS_BRIDGE_SUBDIR, INPROCESS_MANIFEST_NAME))).toBe(true);

    // 5. Tamper with one managed DLL -> SHA-256 inspect detects outdated
    await writeFile(join(binDir, INPROCESS_BRIDGE_SUBDIR, 'Dgr.Solver.dll'), 'corrupted');
    const tampered = await inspectInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      deps: { isProcessRunning: async () => false },
    });
    expect(tampered.status).toBe('outdated');

    // Re-install repairs corrupted file without overwriting original foreign backup
    const repaired = await installInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      deps: { isProcessRunning: async () => false },
    });
    expect(repaired.ok).toBe(true);
    expect(repaired.install.status).toBe('installed');
    expect(await readFile(join(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME), 'utf8')).toBe(foreignBytes);

    // 6. Running game -> uninstall MUST refuse
    const refuseUninstallRunning = await uninstallInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      deps: { isProcessRunning: async () => true },
    });
    expect(refuseUninstallRunning.ok).toBe(false);

    // 7. Uninstall with game closed -> removes all managed files, removes empty dgr_bridge/, restores original foreign version.dll!
    const uninstalled = await uninstallInProcessBridge({
      packageDir: pkgDir,
      configuredDir: gameDir,
      deps: { isProcessRunning: async () => false },
    });
    expect(uninstalled.ok).toBe(true);
    expect(uninstalled.install.status).toBe('foreign_version_dll');
    expect(uninstalled.install.hasForeignBackup).toBe(false);
    expect(existsSync(join(binDir, INPROCESS_BACKUP_VERSION_DLL_NAME))).toBe(false);
    expect(existsSync(join(binDir, INPROCESS_BRIDGE_SUBDIR))).toBe(false);
    expect(await readFile(join(binDir, INPROCESS_VERSION_DLL_NAME), 'utf8')).toBe(foreignBytes);
  });
});

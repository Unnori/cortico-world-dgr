using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Dgr.Ue5Probe;
using Dgr.Ue5Probe.Actuator;

namespace Dgr.InProcessHost
{
    /// <summary>
    /// Unmanaged entry points loaded inside UE 5.8 by version.dll via hostfxr.dll.
    /// Zero external probe process needed: reuses Ue5MemoryReader, Dgr.Solver, EndingRoutePlanner, and BridgeSession directly.
    /// </summary>
    public static unsafe class NativeEntry
    {
        private const uint ExpectedAbiVersion = 4;

        private static readonly object InitLock = new();
        private static bool _initialized;
        private static NativeGameBridgeAdapter? _nativeBridge;
        private static Ue5MemoryReader? _reader;
        private static InProcessNativeSupervisor? _supervisor;
        private static BridgeSession? _session;
        private static CancellationTokenSource? _cts;
        private static Task? _wsTask;

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
        public static int Initialize(NativeApiTable* apiPtr, ManagedCallbacks* outCallbacks)
        {
            if (apiPtr == null || outCallbacks == null || apiPtr->AbiVersion != ExpectedAbiVersion)
            {
                return -1;
            }

            lock (InitLock)
            {
                if (_initialized)
                {
                    outCallbacks->OnGameThreadTick = &OnGameThreadTick;
                    outCallbacks->OnShutdown = &OnShutdown;
                    return 1;
                }

                try
                {
                    NativeApiTable api = *apiPtr;
                    _nativeBridge = new NativeGameBridgeAdapter(api);

                    var accessor = new InProcessMemoryAccessor(api);
                    _reader = new Ue5MemoryReader(accessor) { OffsetsPath = ResolveOptionalOffsetsPath() };
                    if (!_reader.TryAttach(out string status))
                    {
                        _nativeBridge.Log(2, status);
                        _reader.Dispose();
                        _reader = null;
                        return -3;
                    }
                    _supervisor = new InProcessNativeSupervisor(_nativeBridge);

                    var noopDriver = new NoopInputDriver();
                    var noopMonitor = new NoopHumanOverrideMonitor();
                    var capturer = new GameWindowCapturer(noopDriver);

                    string discoveryPath = BridgeSession.DefaultDiscoveryPath();
                    _session = new BridgeSession(
                        discoveryPath: discoveryPath,
                        reader: _reader,
                        intervalMs: 60,
                        inputDriver: noopDriver,
                        overrideMonitor: noopMonitor,
                        capturer: capturer,
                        supervisor: _supervisor,
                        inProcessNativeMode: true,
                        stage: _nativeBridge,
                        logCallback: msg => _nativeBridge.Log(0, msg));

                    _cts = new CancellationTokenSource();
                    _wsTask = Task.Run(() => _session.RunLoopAsync(_cts.Token, mockMode: false));

                    outCallbacks->OnGameThreadTick = &OnGameThreadTick;
                    outCallbacks->OnShutdown = &OnShutdown;
                    _initialized = true;
                    NativeRuntimeTelemetry stats = _nativeBridge.GetRuntimeStats();
                    _nativeBridge.Log(0, $"Dgr.InProcessHost {BridgeSession.NativeModVersion} ready (game={_reader.GameVersion}, pid={Environment.ProcessId}, processEvent={(stats.ProcessEventHooked ? "on" : "off")})");
                    return 1;
                }
                catch (Exception ex)
                {
                    _nativeBridge?.Log(2, $"Initialize exception: {ex.Message}");
                    return -2;
                }
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
        private static void OnGameThreadTick(float deltaTime, int dirtyFlags)
        {
            try
            {
                _session?.OnGameThreadTick(dirtyFlags);
            }
            catch (Exception ex)
            {
                _nativeBridge?.Log(2, $"GameThread tick exception: {ex.Message}");
            }
        }

        [UnmanagedCallersOnly(CallConvs = new[] { typeof(CallConvStdcall) })]
        private static void OnShutdown()
        {
            lock (InitLock)
            {
                if (!_initialized) return;
                _initialized = false;
                try
                {
                    _cts?.Cancel();
                    _wsTask?.Wait(800);
                }
                catch
                {
                    // Best-effort clean shutdown
                }
                try
                {
                    _session?.Dispose();
                    _reader?.Dispose();
                    _cts?.Dispose();
                }
                catch
                {
                }
                _session = null;
                _reader = null;
                _supervisor = null;
                _cts = null;
                _wsTask = null;
            }
        }

        private static string? ResolveOptionalOffsetsPath()
        {
            try
            {
                string? asmDir = Path.GetDirectoryName(typeof(NativeEntry).Assembly.Location);
                if (!string.IsNullOrEmpty(asmDir))
                {
                    string candidate = Path.Combine(asmDir, "offsets.json");
                    if (File.Exists(candidate)) return candidate;
                }
            }
            catch
            {
            }
            return null;
        }
    }
}

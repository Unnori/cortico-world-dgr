using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Dgr.Ue5Probe;
using Dgr.Ue5Probe.Actuator;

namespace Dgr.InProcessHost
{
    [StructLayout(LayoutKind.Sequential)]
    public struct NativeRuntimeStatsStruct
    {
        public int ProcessEventHooked;
        public int CoinFlipSnipeState;
        public int LastSnipedFrame;
        public int SnipeHitCount;
        public ulong ProcessEventHits;
        public ulong DirtyWakeups;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct NativeApiTable
    {
        public uint AbiVersion;
        public uint Reserved;
        public ulong ModuleBase;
        public ulong MainThreadId;
        public delegate* unmanaged[Stdcall]<ulong, void*, uint, int> SafeReadMemory;
        public delegate* unmanaged[Stdcall]<ulong, int> IsValidUObject;
        public delegate* unmanaged[Stdcall]<int, byte*, void> LogLine;
        public delegate* unmanaged[Stdcall]<ulong, ulong, int> SelectAndConfirmActor;
        public delegate* unmanaged[Stdcall]<ulong, ulong, ulong, int> ClickUINavComponent;
        public delegate* unmanaged[Stdcall]<ulong, int> SimulateUINavReturn;
        public delegate* unmanaged[Stdcall]<ulong, byte, int> InteractSearchSpot;
        public delegate* unmanaged[Stdcall]<ulong, int, int> SendNextInputEvent;
        public delegate* unmanaged[Stdcall]<ulong, int, int> CompleteDialogueReveal;
        public delegate* unmanaged[Stdcall]<ulong, int> RequestComicSkip;
        public delegate* unmanaged[Stdcall]<float, int> SetTimeDilation;
        public delegate* unmanaged[Stdcall]<ulong, ulong, void*, int> ProcessEventRaw;
        public delegate* unmanaged[Stdcall]<ulong> GetCurrentWorld;
        public delegate* unmanaged[Stdcall]<ulong*, int*, int, int> SetWatchObjects;
        public delegate* unmanaged[Stdcall]<ulong, int, byte*, int> FindPropertyOffset;
        public delegate* unmanaged[Stdcall]<int, ulong, int, int, int, int, int, ulong, int, int> ArmCoinFlipSnipe;
        public delegate* unmanaged[Stdcall]<NativeRuntimeStatsStruct*, void> GetRuntimeStats;
        public delegate* unmanaged[Stdcall]<ulong, ulong, int> ToggleDiscardCard;
        public delegate* unmanaged[Stdcall]<ulong, int> ConfirmDiscard;
        public delegate* unmanaged[Stdcall]<int, ulong, ulong, char*, int, int> Subtitle;
        public delegate* unmanaged[Stdcall]<int, ulong, int, ulong, ulong, FemmeWindow*, int> FemmeChoice;
    }

    [StructLayout(LayoutKind.Sequential)]
    public unsafe struct ManagedCallbacks
    {
        public delegate* unmanaged[Stdcall]<float, int, void> OnGameThreadTick;
        public delegate* unmanaged[Stdcall]<void> OnShutdown;
    }

    /// <summary>
    /// SEH-guarded in-process IMemoryAccessor backed by C++ SafeReadMemory (zero ReadProcessMemory syscalls).
    /// </summary>
    internal sealed unsafe class InProcessMemoryAccessor : IMemoryAccessor
    {
        private readonly NativeApiTable _api;
        private readonly int _pid;

        public InProcessMemoryAccessor(NativeApiTable api)
        {
            _api = api;
            _pid = Environment.ProcessId;
        }

        public bool IsAttached => _api.ModuleBase != 0 && _api.SafeReadMemory != null;
        public int AttachedPid => _pid;
        public ulong ModuleBase => _api.ModuleBase;

        public bool TryAttach(out string statusMsg)
        {
            statusMsg = IsAttached
                ? $"in-process pid={_pid} base=0x{_api.ModuleBase:X}"
                : "in-process native API table not initialized";
            return IsAttached;
        }

        public bool TryReadBytes(ulong address, byte[] buffer, int length)
        {
            if (!IsAttached || address == 0 || length <= 0 || buffer.Length < length)
            {
                return false;
            }
            fixed (byte* dst = buffer)
            {
                return _api.SafeReadMemory(address, dst, (uint)length) != 0;
            }
        }

        public void Detach() { }
        public void Dispose() { }
    }

    /// <summary>
    /// GameThread-only native action adapter.
    /// </summary>
    internal sealed unsafe class NativeGameBridgeAdapter : INativeGameBridge, INativeStage
    {
        private readonly NativeApiTable _api;

        public NativeGameBridgeAdapter(NativeApiTable api)
        {
            _api = api;
        }

        public bool IsValidUObject(ulong objPtr) =>
            objPtr != 0 && _api.IsValidUObject != null && _api.IsValidUObject(objPtr) != 0;

        public bool SupportsFemme => _api.FemmeChoice != null && GetRuntimeStats().ProcessEventHooked;
        public bool SupportsSubtitle => _api.Subtitle != null;

        public FemmeResult Choose(FemmeOp op, ulong main, int timeoutMs, ulong id, ulong glass, out FemmeWindow window)
        {
            FemmeWindow result = default;
            var status = _api.FemmeChoice == null ? FemmeResult.Cancelled :
                (FemmeResult)_api.FemmeChoice((int)op, main, timeoutMs, id, glass, &result);
            window = result;
            return status;
        }

        public SubtitleState Subtitle(SubtitleOp op, ulong dialogue, ulong lease, string? line = null)
        {
            if (_api.Subtitle == null) return SubtitleState.Unavailable;
            fixed (char* ptr = line)
                return (SubtitleState)_api.Subtitle((int)op, dialogue, lease, ptr, line?.Length ?? 0);
        }

        public void Log(int level, string message)
        {
            if (_api.LogLine == null || string.IsNullOrEmpty(message)) return;
            byte[] utf8 = Encoding.UTF8.GetBytes(message + "\0");
            fixed (byte* p = utf8)
            {
                _api.LogLine(level, p);
            }
        }

        public bool SelectAndConfirmActor(ulong actorSelSubsys, ulong targetActor) =>
            _api.SelectAndConfirmActor != null && _api.SelectAndConfirmActor(actorSelSubsys, targetActor) > 0;

        public bool ClickUINavComponent(ulong uinavPc, ulong activeWidget, ulong targetComp) =>
            _api.ClickUINavComponent != null && _api.ClickUINavComponent(uinavPc, activeWidget, targetComp) > 0;

        public bool SimulateUINavReturn(ulong uinavPc) =>
            _api.SimulateUINavReturn != null && _api.SimulateUINavReturn(uinavPc) > 0;

        public bool InteractSearchSpot(ulong searchSubsys, byte spotId) =>
            _api.InteractSearchSpot != null && _api.InteractSearchSpot(searchSubsys, spotId) > 0;

        public bool SendNextInputEvent(ulong ascOrActor, bool isActor) =>
            _api.SendNextInputEvent != null && _api.SendNextInputEvent(ascOrActor, isActor ? 1 : 0) > 0;

        public bool CompleteDialogueReveal(ulong dialogueSubsys, int requestId) =>
            _api.CompleteDialogueReveal != null && _api.CompleteDialogueReveal(dialogueSubsys, requestId) > 0;

        public bool RequestComicSkip(ulong comicSkipSubsys) =>
            _api.RequestComicSkip != null && _api.RequestComicSkip(comicSkipSubsys) > 0;

        public bool SetTimeDilation(float rate) =>
            _api.SetTimeDilation != null && _api.SetTimeDilation(rate) > 0;

        public int SetWatchObjects(ReadOnlySpan<ulong> objPtrs, ReadOnlySpan<int> dirtyBits)
        {
            if (_api.SetWatchObjects == null) return 0;
            int count = Math.Min(objPtrs.Length, dirtyBits.Length);
            if (count <= 0)
            {
                return _api.SetWatchObjects(null, null, 0);
            }
            fixed (ulong* pObjs = objPtrs)
            fixed (int* pBits = dirtyBits)
            {
                return _api.SetWatchObjects(pObjs, pBits, count);
            }
        }

        public int FindPropertyOffset(ulong uobjectOrStructPtr, bool isStructPtr, string propertyName)
        {
            if (_api.FindPropertyOffset == null || uobjectOrStructPtr == 0 || string.IsNullOrWhiteSpace(propertyName))
            {
                return -1;
            }
            byte[] utf8 = Encoding.UTF8.GetBytes(propertyName + "\0");
            fixed (byte* p = utf8)
            {
                return _api.FindPropertyOffset(uobjectOrStructPtr, isStructPtr ? 1 : 0, p);
            }
        }

        public bool ArmCoinFlipSnipe(
            ulong flipbookWidgetPtr,
            int counterOffset,
            int minFrame,
            int maxFrame,
            int wrapMinFrame,
            int wrapMaxFrame,
            ulong ascOrActorPtr,
            bool isActor)
        {
            if (_api.ArmCoinFlipSnipe == null) return false;
            return _api.ArmCoinFlipSnipe(
                1,
                flipbookWidgetPtr,
                counterOffset,
                minFrame,
                maxFrame,
                wrapMinFrame,
                wrapMaxFrame,
                ascOrActorPtr,
                isActor ? 1 : 0) > 0;
        }

        public void DisarmCoinFlipSnipe()
        {
            if (_api.ArmCoinFlipSnipe == null) return;
            _api.ArmCoinFlipSnipe(0, 0, -1, 0, 0, -1, -1, 0, 0);
        }

        public NativeRuntimeTelemetry GetRuntimeStats()
        {
            if (_api.GetRuntimeStats == null)
            {
                return default;
            }
            NativeRuntimeStatsStruct raw = default;
            _api.GetRuntimeStats(&raw);
            return new NativeRuntimeTelemetry(
                ProcessEventHooked: raw.ProcessEventHooked != 0,
                CoinFlipSnipeState: raw.CoinFlipSnipeState,
                LastSnipedFrame: raw.LastSnipedFrame,
                SnipeHitCount: raw.SnipeHitCount,
                ProcessEventHits: raw.ProcessEventHits,
                DirtyWakeups: raw.DirtyWakeups);
        }

        public bool ToggleDiscardCard(ulong handCardsWidget, ulong skillCardWidget) =>
            _api.ToggleDiscardCard != null && _api.ToggleDiscardCard(handCardsWidget, skillCardWidget) > 0;

        public bool ConfirmDiscard(ulong handCardsWidget) =>
            _api.ConfirmDiscard != null && _api.ConfirmDiscard(handCardsWidget) > 0;
    }

    internal sealed class NoopInputDriver : IInputDriver
    {
        public int HeldKeyCount => 0;
        public bool TapKey(ActuatorKey key, int holdMs = 55) => false;
        public bool HoldKey(ActuatorKey key, int durationMs) => false;
        public bool MoveMouseRelative(int dx, int dy) => false;
        public bool ClickClientNormalized(IntPtr hwnd, double nx, double ny) => false;
        public void ReleaseAllHeldKeys() { }
        public bool TryGetForegroundGameWindow(int gamePid, out IntPtr hwnd) { hwnd = IntPtr.Zero; return false; }
        public bool TryFindGameWindow(int gamePid, out IntPtr hwnd)
        {
            try
            {
                using Process p = Process.GetCurrentProcess();
                hwnd = p.MainWindowHandle;
                return hwnd != IntPtr.Zero;
            }
            catch
            {
                hwnd = IntPtr.Zero;
                return false;
            }
        }
        public void Dispose() { }
    }

    internal sealed class NoopHumanOverrideMonitor : IHumanOverrideMonitor
    {
        public bool Armed { get; set; }
        public bool IsActive => false;
        public event Action<string>? HumanTakeoverDetected { add { } remove { } }
        public event Action? EmergencyStopToggled { add { } remove { } }
        public void Start(string emergencyStopHotkey) { }
        public void UpdateHotkey(string emergencyStopHotkey) { }
        public void Dispose() { }
    }
}

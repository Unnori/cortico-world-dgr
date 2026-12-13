using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

namespace Dgr.Ue5Probe.Actuator
{
    /// <summary>
    /// Strictly zero-injection Win32 SendInput hardware scan-code driver with exclusive signature
    /// (dwExtraInfo = 0x44475232 'DGR2'), foreground PID lock, and ProcessExit/Dispose Finally Guarantee.
    /// </summary>
    public sealed class Win32InputDriver : IInputDriver
    {
        public const long SyntheticExtraInfo = 0x44475232L; // 'DGR2'

        private const uint INPUT_MOUSE = 0;
        private const uint INPUT_KEYBOARD = 1;
        private const uint KEYEVENTF_EXTENDEDKEY = 0x0001;
        private const uint KEYEVENTF_KEYUP = 0x0002;
        private const uint KEYEVENTF_SCANCODE = 0x0008;
        private const uint MOUSEEVENTF_MOVE = 0x0001;
        private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        private const uint MOUSEEVENTF_LEFTUP = 0x0004;
        private const uint MOUSEEVENTF_VIRTUALDESK = 0x4000;
        private const uint MOUSEEVENTF_ABSOLUTE = 0x8000;
        private const uint MAPVK_VK_TO_VSC = 0;
        private const int SM_XVIRTUALSCREEN = 76;
        private const int SM_YVIRTUALSCREEN = 77;
        private const int SM_CXVIRTUALSCREEN = 78;
        private const int SM_CYVIRTUALSCREEN = 79;

        [StructLayout(LayoutKind.Sequential)]
        private struct INPUT
        {
            public uint type;
            public InputUnion U;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputUnion
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint nInputs, [MarshalAs(UnmanagedType.LPArray), In] INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        private static extern uint MapVirtualKeyW(uint uCode, uint uMapType);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int nIndex);

        private readonly object _lock = new();
        private readonly HashSet<ActuatorKey> _heldKeys = new();
        private bool _leftMouseHeld;
        private volatile bool _abortHoldRequested;
        private bool _disposed;

        public Win32InputDriver()
        {
            AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
        }

        public int HeldKeyCount
        {
            get
            {
                lock (_lock) return _heldKeys.Count + (_leftMouseHeld ? 1 : 0);
            }
        }

        public bool TapKey(ActuatorKey key, int holdMs = 55)
        {
            int clampedMs = Math.Clamp(holdMs, 25, 250);
            return HoldKeyInternal(key, clampedMs);
        }

        public bool HoldKey(ActuatorKey key, int durationMs)
        {
            int clampedMs = Math.Clamp(durationMs, 100, 1200);
            return HoldKeyInternal(key, clampedMs);
        }

        private bool HoldKeyInternal(ActuatorKey key, int durationMs)
        {
            if (_disposed) return false;
            _abortHoldRequested = false;

            if (!SendScanKey(key, keyUp: false))
            {
                return false;
            }
            lock (_lock)
            {
                _heldKeys.Add(key);
            }

            try
            {
                int remaining = durationMs;
                while (remaining > 0 && !_abortHoldRequested && !_disposed)
                {
                    int slice = Math.Min(remaining, 25);
                    Thread.Sleep(slice);
                    remaining -= slice;
                }
                return !_abortHoldRequested;
            }
            finally
            {
                SendScanKey(key, keyUp: true);
                lock (_lock)
                {
                    _heldKeys.Remove(key);
                }
            }
        }

        public bool MoveMouseRelative(int dx, int dy)
        {
            if (_disposed) return false;
            int cdx = Math.Clamp(dx, -600, 600);
            int cdy = Math.Clamp(dy, -600, 600);
            var inputs = new INPUT[1];
            inputs[0].type = INPUT_MOUSE;
            inputs[0].U.mi = new MOUSEINPUT
            {
                dx = cdx,
                dy = cdy,
                dwFlags = MOUSEEVENTF_MOVE,
                dwExtraInfo = new IntPtr(SyntheticExtraInfo)
            };
            return SendInput(1, inputs, Marshal.SizeOf<INPUT>()) == 1;
        }

        public bool ClickClientNormalized(IntPtr hwnd, double nx, double ny)
        {
            if (_disposed || hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            {
                return false;
            }
            if (!GetClientRect(hwnd, out RECT rc)) return false;
            int w = rc.Right - rc.Left;
            int h = rc.Bottom - rc.Top;
            if (w < 64 || h < 64) return false;

            double cx = Math.Clamp(nx, 0.02, 0.98);
            double cy = Math.Clamp(ny, 0.02, 0.98);
            var pt = new POINT
            {
                X = (int)Math.Round(cx * w),
                Y = (int)Math.Round(cy * h)
            };
            if (!ClientToScreen(hwnd, ref pt)) return false;

            int vx = GetSystemMetrics(SM_XVIRTUALSCREEN);
            int vy = GetSystemMetrics(SM_YVIRTUALSCREEN);
            int vw = Math.Max(1, GetSystemMetrics(SM_CXVIRTUALSCREEN));
            int vh = Math.Max(1, GetSystemMetrics(SM_CYVIRTUALSCREEN));
            int absX = (int)Math.Clamp(Math.Round((pt.X - vx) * 65535.0 / Math.Max(1, vw - 1)), 0, 65535);
            int absY = (int)Math.Clamp(Math.Round((pt.Y - vy) * 65535.0 / Math.Max(1, vh - 1)), 0, 65535);

            var moveIn = new INPUT[1];
            moveIn[0].type = INPUT_MOUSE;
            moveIn[0].U.mi = new MOUSEINPUT
            {
                dx = absX,
                dy = absY,
                dwFlags = MOUSEEVENTF_MOVE | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                dwExtraInfo = new IntPtr(SyntheticExtraInfo)
            };
            if (SendInput(1, moveIn, Marshal.SizeOf<INPUT>()) != 1) return false;
            Thread.Sleep(25);

            var downIn = new INPUT[1];
            downIn[0].type = INPUT_MOUSE;
            downIn[0].U.mi = new MOUSEINPUT
            {
                dx = absX,
                dy = absY,
                dwFlags = MOUSEEVENTF_LEFTDOWN | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                dwExtraInfo = new IntPtr(SyntheticExtraInfo)
            };
            if (SendInput(1, downIn, Marshal.SizeOf<INPUT>()) != 1) return false;
            lock (_lock) _leftMouseHeld = true;

            try
            {
                Thread.Sleep(45);
                return true;
            }
            finally
            {
                var upIn = new INPUT[1];
                upIn[0].type = INPUT_MOUSE;
                upIn[0].U.mi = new MOUSEINPUT
                {
                    dx = absX,
                    dy = absY,
                    dwFlags = MOUSEEVENTF_LEFTUP | MOUSEEVENTF_ABSOLUTE | MOUSEEVENTF_VIRTUALDESK,
                    dwExtraInfo = new IntPtr(SyntheticExtraInfo)
                };
                SendInput(1, upIn, Marshal.SizeOf<INPUT>());
                lock (_lock) _leftMouseHeld = false;
            }
        }

        public void ReleaseAllHeldKeys()
        {
            _abortHoldRequested = true;
            ActuatorKey[] snapshot;
            bool releaseMouse;
            lock (_lock)
            {
                snapshot = new ActuatorKey[_heldKeys.Count];
                _heldKeys.CopyTo(snapshot);
                _heldKeys.Clear();
                releaseMouse = _leftMouseHeld;
                _leftMouseHeld = false;
            }

            foreach (ActuatorKey k in snapshot)
            {
                try { SendScanKey(k, keyUp: true); } catch { }
            }
            if (releaseMouse)
            {
                try
                {
                    var upIn = new INPUT[1];
                    upIn[0].type = INPUT_MOUSE;
                    upIn[0].U.mi = new MOUSEINPUT
                    {
                        dwFlags = MOUSEEVENTF_LEFTUP,
                        dwExtraInfo = new IntPtr(SyntheticExtraInfo)
                    };
                    SendInput(1, upIn, Marshal.SizeOf<INPUT>());
                }
                catch { }
            }
        }

        public bool TryGetForegroundGameWindow(int gamePid, out IntPtr hwnd)
        {
            hwnd = IntPtr.Zero;
            if (gamePid <= 0) return false;
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || IsIconic(fg)) return false;
            GetWindowThreadProcessId(fg, out uint fgPid);
            if ((int)fgPid != gamePid) return false;
            hwnd = fg;
            return true;
        }

        public bool TryFindGameWindow(int gamePid, out IntPtr hwnd)
        {
            if (TryGetForegroundGameWindow(gamePid, out hwnd))
            {
                return true;
            }
            hwnd = IntPtr.Zero;
            if (gamePid <= 0) return false;

            IntPtr best = IntPtr.Zero;
            long bestArea = 0;
            EnumWindows((h, _) =>
            {
                if (!IsWindowVisible(h) || IsIconic(h)) return true;
                GetWindowThreadProcessId(h, out uint pid);
                if ((int)pid != gamePid) return true;
                if (!GetClientRect(h, out RECT rc)) return true;
                int w = rc.Right - rc.Left;
                int hgt = rc.Bottom - rc.Top;
                long area = (long)w * hgt;
                if (w >= 320 && hgt >= 200 && area > bestArea)
                {
                    bestArea = area;
                    best = h;
                }
                return true;
            }, IntPtr.Zero);

            if (best != IntPtr.Zero)
            {
                hwnd = best;
                return true;
            }
            return false;
        }

        private static bool SendScanKey(ActuatorKey key, bool keyUp)
        {
            ushort vk = key.ToVirtualKey();
            uint scan = MapVirtualKeyW(vk, MAPVK_VK_TO_VSC);
            uint flags = KEYEVENTF_SCANCODE | (keyUp ? KEYEVENTF_KEYUP : 0u);
            if ((scan & 0xFF00) == 0xE000)
            {
                flags |= KEYEVENTF_EXTENDEDKEY;
            }

            var inputs = new INPUT[1];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].U.ki = new KEYBDINPUT
            {
                wVk = 0,
                wScan = (ushort)(scan & 0xFF),
                dwFlags = flags,
                time = 0,
                dwExtraInfo = new IntPtr(SyntheticExtraInfo)
            };
            return SendInput(1, inputs, Marshal.SizeOf<INPUT>()) == 1;
        }

        private void OnProcessExit(object? sender, EventArgs e)
        {
            ReleaseAllHeldKeys();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
            ReleaseAllHeldKeys();
        }
    }

    /// <summary>
    /// Low-level Win32 keyboard &amp; mouse hook (Guardrail #3: millisecond human takeover &amp; F8 emergency stop).
    /// Strictly ignores synthetic events carrying Win32InputDriver.SyntheticExtraInfo (0x44475232).
    /// Any real physical key press, mouse click, or mouse move &gt; 12px triggers HumanTakeoverDetected.
    /// </summary>
    public sealed class Win32HumanOverrideMonitor : IHumanOverrideMonitor
    {
        private const int WH_KEYBOARD_LL = 13;
        private const int WH_MOUSE_LL = 14;
        private const int WM_KEYDOWN = 0x0100;
        private const int WM_SYSKEYDOWN = 0x0104;
        private const int WM_MOUSEMOVE = 0x0200;
        private const int WM_LBUTTONDOWN = 0x0201;
        private const int WM_RBUTTONDOWN = 0x0204;
        private const int WM_MBUTTONDOWN = 0x0207;
        private const int WM_MOUSEWHEEL = 0x020A;
        private const uint WM_QUIT = 0x0012;
        private const int MouseMoveThresholdPx = 12;

        private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential)]
        private struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MSG
        {
            public IntPtr hwnd;
            public uint message;
            public IntPtr wParam;
            public IntPtr lParam;
            public uint time;
            public POINT pt;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookExW(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        private static extern int GetMessageW(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

        [DllImport("user32.dll")]
        private static extern bool PostThreadMessageW(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandleW(string? lpModuleName);

        private readonly HookProc _kbProc;
        private readonly HookProc _mouseProc;
        private Thread? _hookThread;
        private volatile uint _hookThreadId;
        private IntPtr _kbHook = IntPtr.Zero;
        private IntPtr _mouseHook = IntPtr.Zero;
        private volatile uint _emergencyStopVk = 0x77; // VK_F8
        private long _lastHotkeyTicks;
        private bool _hasAnchorMouse;
        private int _anchorMouseX;
        private int _anchorMouseY;
        private volatile bool _armed;
        private volatile bool _disposed;

        public Win32HumanOverrideMonitor()
        {
            _kbProc = KeyboardHookCallback;
            _mouseProc = MouseHookCallback;
        }

        public bool Armed
        {
            get => _armed;
            set
            {
                if (value && !_armed)
                {
                    _hasAnchorMouse = false;
                }
                _armed = value;
            }
        }

        public bool IsActive => _kbHook != IntPtr.Zero && _mouseHook != IntPtr.Zero && !_disposed;

        public event Action<string>? HumanTakeoverDetected;
        public event Action? EmergencyStopToggled;

        public void Start(string emergencyStopHotkey)
        {
            if (_disposed || _hookThread != null) return;
            _emergencyStopVk = ActuatorKeyParser.ParseEmergencyStopVirtualKey(emergencyStopHotkey);
            _hookThread = new Thread(RunHookLoop)
            {
                IsBackground = true,
                Name = "Dgr.HumanOverrideHook"
            };
            _hookThread.Start();
        }

        public void UpdateHotkey(string emergencyStopHotkey)
        {
            _emergencyStopVk = ActuatorKeyParser.ParseEmergencyStopVirtualKey(emergencyStopHotkey);
        }

        private void RunHookLoop()
        {
            _hookThreadId = GetCurrentThreadId();
            IntPtr hMod = GetModuleHandleW(null);
            _kbHook = SetWindowsHookExW(WH_KEYBOARD_LL, _kbProc, hMod, 0);
            _mouseHook = SetWindowsHookExW(WH_MOUSE_LL, _mouseProc, hMod, 0);

            try
            {
                while (!_disposed && GetMessageW(out _, IntPtr.Zero, 0, 0) > 0)
                {
                    // Message loop pumps WH_KEYBOARD_LL & WH_MOUSE_LL callbacks on this thread.
                }
            }
            finally
            {
                if (_kbHook != IntPtr.Zero) { UnhookWindowsHookEx(_kbHook); _kbHook = IntPtr.Zero; }
                if (_mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(_mouseHook); _mouseHook = IntPtr.Zero; }
            }
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && lParam != IntPtr.Zero)
            {
                int msg = wParam.ToInt32();
                if (msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN)
                {
                    var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                    if (kb.dwExtraInfo.ToInt64() != Win32InputDriver.SyntheticExtraInfo)
                    {
                        if (kb.vkCode == _emergencyStopVk)
                        {
                            long now = Environment.TickCount64;
                            if (now - Interlocked.Read(ref _lastHotkeyTicks) >= 250)
                            {
                                Interlocked.Exchange(ref _lastHotkeyTicks, now);
                                EmergencyStopToggled?.Invoke();
                            }
                        }
                        else if (_armed)
                        {
                            HumanTakeoverDetected?.Invoke($"检测到物理按键(VK=0x{kb.vkCode:X2})");
                        }
                    }
                }
            }
            return CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && lParam != IntPtr.Zero && _armed)
            {
                int msg = wParam.ToInt32();
                var ms = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
                if (ms.dwExtraInfo.ToInt64() != Win32InputDriver.SyntheticExtraInfo)
                {
                    if (msg == WM_LBUTTONDOWN || msg == WM_RBUTTONDOWN || msg == WM_MBUTTONDOWN || msg == WM_MOUSEWHEEL)
                    {
                        HumanTakeoverDetected?.Invoke("检测到物理鼠标点击/滚轮");
                    }
                    else if (msg == WM_MOUSEMOVE)
                    {
                        if (!_hasAnchorMouse)
                        {
                            _anchorMouseX = ms.pt.X;
                            _anchorMouseY = ms.pt.Y;
                            _hasAnchorMouse = true;
                        }
                        else
                        {
                            int dx = ms.pt.X - _anchorMouseX;
                            int dy = ms.pt.Y - _anchorMouseY;
                            if (dx * dx + dy * dy > MouseMoveThresholdPx * MouseMoveThresholdPx)
                            {
                                _anchorMouseX = ms.pt.X;
                                _anchorMouseY = ms.pt.Y;
                                HumanTakeoverDetected?.Invoke("检测到物理鼠标移动(>12px)");
                            }
                        }
                    }
                }
            }
            return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _armed = false;
            uint tid = _hookThreadId;
            if (tid != 0)
            {
                PostThreadMessageW(tid, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
            }
            try { _hookThread?.Join(500); } catch { }
        }
    }
}

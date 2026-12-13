using System;

namespace Dgr.Ue5Probe.Actuator
{
    /// <summary>
    /// Verified v1.0.0 UE 5.8 Enhanced Input keys (PHASE2_DESIGN.md §7.4).
    /// Note: IMC_Menu / IC_UINav bind ONLY W/A/S/D + Enter/Space + Tab/Escape + E/Q (NO Arrow Keys),
    /// and IMC_Common IA_Select_Up binds ONLY W. Prefer Tab over Escape to avoid IMC_SettingMenu.
    /// </summary>
    public enum ActuatorKey
    {
        W,
        A,
        S,
        D,
        Enter,
        Space,
        Tab,
        E,
        Q,
        Escape
    }

    public static class ActuatorKeyParser
    {
        public static bool TryParse(string? raw, out ActuatorKey key)
        {
            key = default;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            switch (raw.Trim().ToLowerInvariant())
            {
                case "w":
                case "up":
                    key = ActuatorKey.W;
                    return true;
                case "a":
                case "left":
                    key = ActuatorKey.A;
                    return true;
                case "s":
                case "down":
                    key = ActuatorKey.S;
                    return true;
                case "d":
                case "right":
                    key = ActuatorKey.D;
                    return true;
                case "enter":
                case "return":
                    key = ActuatorKey.Enter;
                    return true;
                case "space":
                case "spacebar":
                    key = ActuatorKey.Space;
                    return true;
                case "tab":
                    key = ActuatorKey.Tab;
                    return true;
                case "e":
                    key = ActuatorKey.E;
                    return true;
                case "q":
                    key = ActuatorKey.Q;
                    return true;
                case "escape":
                case "esc":
                    key = ActuatorKey.Escape;
                    return true;
                default:
                    return false;
            }
        }

        public static string ToProtocolId(this ActuatorKey key) => key switch
        {
            ActuatorKey.W => "w",
            ActuatorKey.A => "a",
            ActuatorKey.S => "s",
            ActuatorKey.D => "d",
            ActuatorKey.Enter => "enter",
            ActuatorKey.Space => "space",
            ActuatorKey.Tab => "tab",
            ActuatorKey.E => "e",
            ActuatorKey.Q => "q",
            ActuatorKey.Escape => "escape",
            _ => "enter"
        };

        public static ushort ToVirtualKey(this ActuatorKey key) => key switch
        {
            ActuatorKey.W => 0x57,
            ActuatorKey.A => 0x41,
            ActuatorKey.S => 0x53,
            ActuatorKey.D => 0x44,
            ActuatorKey.Enter => 0x0D,
            ActuatorKey.Space => 0x20,
            ActuatorKey.Tab => 0x09,
            ActuatorKey.E => 0x45,
            ActuatorKey.Q => 0x51,
            ActuatorKey.Escape => 0x1B,
            _ => 0x0D
        };

        /// <summary>
        /// Parses configurable emergency stop hotkey string (e.g. "F8", "F9", "F10", "Pause", "ScrollLock").
        /// Defaults to VK_F8 (0x77).
        /// </summary>
        public static uint ParseEmergencyStopVirtualKey(string? hotkey)
        {
            if (string.IsNullOrWhiteSpace(hotkey)) return 0x77; // VK_F8
            string norm = hotkey.Trim().ToUpperInvariant();
            if (norm.Length >= 2 && norm[0] == 'F' && int.TryParse(norm.Substring(1), out int fNum) && fNum >= 1 && fNum <= 12)
            {
                return (uint)(0x70 + (fNum - 1));
            }
            return norm switch
            {
                "PAUSE" => 0x13,
                "SCROLL" or "SCROLLLOCK" => 0x91,
                "END" => 0x23,
                "HOME" => 0x24,
                "INSERT" => 0x2D,
                _ => 0x77
            };
        }
    }

    public interface IInputDriver : IDisposable
    {
        bool TapKey(ActuatorKey key, int holdMs = 55);
        bool HoldKey(ActuatorKey key, int durationMs);
        bool MoveMouseRelative(int dx, int dy);
        bool ClickClientNormalized(IntPtr hwnd, double nx, double ny);
        void ReleaseAllHeldKeys();
        bool TryGetForegroundGameWindow(int gamePid, out IntPtr hwnd);
        bool TryFindGameWindow(int gamePid, out IntPtr hwnd);
        int HeldKeyCount { get; }
    }

    public interface IHumanOverrideMonitor : IDisposable
    {
        bool Armed { get; set; }
        bool IsActive { get; }
        void Start(string emergencyStopHotkey);
        void UpdateHotkey(string emergencyStopHotkey);
        event Action<string>? HumanTakeoverDetected;
        event Action? EmergencyStopToggled;
    }
}

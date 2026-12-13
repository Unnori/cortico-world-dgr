using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Dgr.Ue5Probe
{
    /// <summary>
    /// Abstraction over UE 5.8 process memory reading so Ue5MemoryReader is 100% shared between:
    /// - External zero-injection Dgr.Ue5Probe.exe (Win32 ReadProcessMemory), and
    /// - In-process Dgr.InProcessHost.dll (SEH-guarded direct memory reads on GameThread).
    /// </summary>
    public interface IMemoryAccessor : IDisposable
    {
        bool IsAttached { get; }
        int AttachedPid { get; }
        ulong ModuleBase { get; }
        bool TryAttach(out string statusMsg);
        bool TryReadBytes(ulong address, byte[] buffer, int length);
        void Detach();
    }

    /// <summary>
    /// Default strictly read-only external Win32 ReadProcessMemory accessor for Dgr.Ue5Probe.exe.
    /// </summary>
    public sealed class ExternalProcessMemoryAccessor : IMemoryAccessor
    {
        private const uint PROCESS_VM_READ = 0x0010;
        private const uint PROCESS_QUERY_INFORMATION = 0x0400;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadProcessMemory(
            IntPtr hProcess,
            UIntPtr lpBaseAddress,
            [Out] byte[] lpBuffer,
            UIntPtr nSize,
            out UIntPtr lpNumberOfBytesRead);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr hObject);

        private readonly string _processName;
        private IntPtr _handle = IntPtr.Zero;
        private int _pid;
        private ulong _moduleBase;

        public ExternalProcessMemoryAccessor(string processName)
        {
            _processName = processName;
        }

        public bool IsAttached => _handle != IntPtr.Zero && IsPidAlive(_pid);
        public int AttachedPid => IsAttached ? _pid : 0;
        public ulong ModuleBase => _moduleBase;

        public bool TryAttach(out string statusMsg)
        {
            if (IsAttached)
            {
                statusMsg = $"attached pid={_pid}";
                return true;
            }

            Detach();
            Process[] procs = Process.GetProcessesByName(_processName);
            if (procs.Length == 0)
            {
                statusMsg = $"process '{_processName}' not running";
                return false;
            }

            Process target = procs[0];
            try
            {
                IntPtr h = OpenProcess(PROCESS_VM_READ | PROCESS_QUERY_INFORMATION, false, target.Id);
                if (h == IntPtr.Zero)
                {
                    statusMsg = $"OpenProcess failed (win32={Marshal.GetLastWin32Error()})";
                    return false;
                }

                ulong baseAddr = (ulong)(target.MainModule?.BaseAddress.ToInt64() ?? 0);
                if (baseAddr == 0)
                {
                    CloseHandle(h);
                    statusMsg = "unable to resolve MainModule.BaseAddress";
                    return false;
                }

                _handle = h;
                _pid = target.Id;
                _moduleBase = baseAddr;
                statusMsg = $"attached pid={_pid} base=0x{_moduleBase:X}";
                return true;
            }
            catch (Exception ex)
            {
                statusMsg = $"attach error: {ex.Message}";
                return false;
            }
            finally
            {
                foreach (Process p in procs) p.Dispose();
            }
        }

        public bool TryReadBytes(ulong address, byte[] buffer, int length)
        {
            if (_handle == IntPtr.Zero || address == 0 || length <= 0 || buffer.Length < length)
            {
                return false;
            }
            if (!ReadProcessMemory(_handle, new UIntPtr(address), buffer, new UIntPtr((uint)length), out UIntPtr read))
            {
                return false;
            }
            return (int)read.ToUInt64() == length;
        }

        public void Detach()
        {
            if (_handle != IntPtr.Zero)
            {
                CloseHandle(_handle);
                _handle = IntPtr.Zero;
            }
            _pid = 0;
            _moduleBase = 0;
        }

        public void Dispose() => Detach();

        private static bool IsPidAlive(int pid)
        {
            if (pid <= 0) return false;
            try
            {
                using Process p = Process.GetProcessById(pid);
                return !p.HasExited;
            }
            catch
            {
                return false;
            }
        }
    }
}

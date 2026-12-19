using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;

namespace AdgConsole
{
    internal sealed class ProcSnapshot
    {
        public int Pid;
        public long WorkingSetBytes;
        public long CreateFileTimeUtc;
    }

    internal static class NativeMethods
    {
        [DllImport("kernel32.dll")]
        public static extern bool AttachConsole(int dwProcessId);

        [DllImport("psapi.dll")]
        private static extern bool EmptyWorkingSet(IntPtr hProcess);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetCurrentProcess();

        [StructLayout(LayoutKind.Sequential)]
        private struct SERVICE_STATUS_PROCESS
        {
            public uint dwServiceType;
            public uint dwCurrentState;
            public uint dwControlsAccepted;
            public uint dwWin32ExitCode;
            public uint dwServiceSpecificExitCode;
            public uint dwCheckPoint;
            public uint dwWaitHint;
            public uint dwProcessId;
            public uint dwServiceFlags;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenSCManager(string machineName, string databaseName, uint dwDesiredAccess);
        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr OpenService(IntPtr hSCManager, string lpServiceName, uint dwDesiredAccess);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool QueryServiceStatusEx(IntPtr hService, int infoLevel, IntPtr lpBuffer, uint cbBufSize, out uint pcbBytesNeeded);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern bool CloseServiceHandle(IntPtr hSCObject);

        public static int GetServicePid(string serviceName)
        {
            IntPtr scm = IntPtr.Zero, svc = IntPtr.Zero, buf = IntPtr.Zero;
            try
            {
                scm = OpenSCManager(null, null, 0x0001);
                if (scm == IntPtr.Zero) return 0;
                svc = OpenService(scm, serviceName, 0x0004);
                if (svc == IntPtr.Zero) return 0;
                int size = Marshal.SizeOf(typeof(SERVICE_STATUS_PROCESS));
                buf = Marshal.AllocHGlobal(size);
                uint needed;
                if (!QueryServiceStatusEx(svc, 0, buf, (uint)size, out needed)) return 0;
                SERVICE_STATUS_PROCESS ssp = (SERVICE_STATUS_PROCESS)Marshal.PtrToStructure(buf, typeof(SERVICE_STATUS_PROCESS));
                return (int)ssp.dwProcessId;
            }
            catch { return 0; }
            finally
            {
                if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf);
                if (svc != IntPtr.Zero) CloseServiceHandle(svc);
                if (scm != IntPtr.Zero) CloseServiceHandle(scm);
            }
        }

        [DllImport("ntdll.dll")]
        private static extern int NtQuerySystemInformation(int infoClass, IntPtr buffer, int bufferSize, out int returnLength);

        // x64 SYSTEM_PROCESS_INFORMATION: CreateTime @0x20, UniqueProcessId @0x50, WorkingSetSize @0x90
        public static bool QueryProcessNative(int targetPid, out long workingSet, out long createTime)
        {
            workingSet = 0;
            createTime = 0;
            int size = 1 << 20;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                int status = 0, ret = 0;
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    status = NtQuerySystemInformation(5, buf, size, out ret);
                    if (status == unchecked((int)0xC0000004) || ret > size)
                    {
                        size = Math.Max(size * 2, ret + 65536);
                        buf = Marshal.ReAllocHGlobal(buf, (IntPtr)size);
                        continue;
                    }
                    break;
                }
                if (status != 0) return false;
                long off = 0;
                while (true)
                {
                    IntPtr p = (IntPtr)((long)buf + off);
                    int next = Marshal.ReadInt32(p, 0x00);
                    long pid = Marshal.ReadIntPtr(p, 0x50).ToInt64();
                    if (pid == targetPid)
                    {
                        createTime = Marshal.ReadInt64(p, 0x20);
                        workingSet = Marshal.ReadInt64(p, 0x90);
                        return workingSet > 0;
                    }
                    if (next == 0) break;
                    off += next;
                }
            }
            catch { }
            finally { Marshal.FreeHGlobal(buf); }
            return false;
        }

        public static void TrimOwnWorkingSet()
        {
            try { EmptyWorkingSet(GetCurrentProcess()); } catch { }
        }
    }

    /// <summary>后台低频采样服务进程的 PID / 内存 / 启动时间，避免在 UI 线程枚举全部进程。</summary>
    internal sealed class ProcWatcher
    {
        private readonly string _serviceName;
        private readonly int _intervalMs;
        private readonly AutoResetEvent _wake = new AutoResetEvent(false);
        private readonly object _gate = new object();
        private Thread _thread;
        private volatile bool _stop;
        private ProcSnapshot _snap = new ProcSnapshot();

        public event EventHandler Updated;

        public ProcWatcher(string serviceName, int intervalMs)
        {
            _serviceName = serviceName;
            _intervalMs = Math.Max(5000, intervalMs);
        }

        public ProcSnapshot Snapshot
        {
            get
            {
                lock (_gate)
                {
                    return new ProcSnapshot { Pid = _snap.Pid, WorkingSetBytes = _snap.WorkingSetBytes, CreateFileTimeUtc = _snap.CreateFileTimeUtc };
                }
            }
        }

        public void Start()
        {
            if (_thread != null) return;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "AdgProcWatcher";
            _thread.Start();
        }

        public void RequestRefresh() { _wake.Set(); }

        public void Stop()
        {
            _stop = true;
            _wake.Set();
        }

        private void Loop()
        {
            while (!_stop)
            {
                try
                {
                    int pid = NativeMethods.GetServicePid(_serviceName);
                    long ws = 0, create = 0;
                    if (pid > 0)
                    {
                        if (IntPtr.Size == 8) NativeMethods.QueryProcessNative(pid, out ws, out create);
                        if (ws <= 0 || create <= 0)
                        {
                            // 32 位或原生查询失败时的兜底（较慢，但只在后台线程执行）
                            try
                            {
                                Process[] ps = Process.GetProcessesByName("AdGuardHome");
                                if (ps.Length > 0)
                                {
                                    try { if (ws <= 0) ws = ps[0].WorkingSet64; } catch { }
                                    try { if (create <= 0) create = ps[0].StartTime.ToFileTime(); } catch { }
                                    for (int i = 0; i < ps.Length; i++) { try { ps[i].Dispose(); } catch { } }
                                }
                            }
                            catch { }
                        }
                    }
                    lock (_gate)
                    {
                        _snap = new ProcSnapshot { Pid = pid, WorkingSetBytes = ws, CreateFileTimeUtc = create };
                    }
                    EventHandler h = Updated;
                    if (h != null) { try { h(this, EventArgs.Empty); } catch { } }
                }
                catch { }
                if (_stop) break;
                _wake.WaitOne(_intervalMs);
            }
        }
    }
}

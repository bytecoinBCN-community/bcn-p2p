using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace BcnP2P
{
    // Child processes (walletd, bcn-escrow) die with this app, even when it is killed or crashes: they are put in a
    // Windows job that is closed by the system when the app ends. A walletd left running would hold the escrow wallet
    // file and every later start on it would fail ("walletd exited").
    static class ChildJob
    {
        [StructLayout(LayoutKind.Sequential)]
        struct BasicLimit { public long PerProcessUserTimeLimit, PerJobUserTimeLimit; public uint LimitFlags; public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize; public uint ActiveProcessLimit; public UIntPtr Affinity; public uint PriorityClass, SchedulingClass; }
        [StructLayout(LayoutKind.Sequential)]
        struct IoCounters { public ulong a, b, c, d, e, f; }
        [StructLayout(LayoutKind.Sequential)]
        struct ExtendedLimit { public BasicLimit Basic; public IoCounters Io; public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed; }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int cls, ref ExtendedLimit info, int len);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        static readonly object gate = new object();
        static IntPtr job = IntPtr.Zero;

        public static void Add(Process p)
        {
            try
            {
                lock (gate)
                {
                    if (job == IntPtr.Zero)
                    {
                        var j = CreateJobObject(IntPtr.Zero, null);
                        var info = new ExtendedLimit(); info.Basic.LimitFlags = 0x2000;   // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                        if (j != IntPtr.Zero && SetInformationJobObject(j, 9, ref info, Marshal.SizeOf(typeof(ExtendedLimit)))) job = j;
                    }
                    if (job != IntPtr.Zero) AssignProcessToJobObject(job, p.Handle);
                }
            }
            catch { }
        }

        // a walletd left behind on the same wallet file by a crash: by the pid file next to the data, or (versions before
        // 26.11.2026 wrote none) by its command line
        public static void KillLeftover(string pidFile, string walletFile)
        {
            try
            {
                using (var q = new System.Management.ManagementObjectSearcher("SELECT ProcessId, CommandLine FROM Win32_Process WHERE Name = 'walletd.exe'"))
                    foreach (System.Management.ManagementObject o in q.Get())
                    {
                        var cl = o["CommandLine"] as string;
                        if (cl == null || cl.IndexOf("--wallet-file=" + walletFile, StringComparison.OrdinalIgnoreCase) < 0 && cl.IndexOf("--wallet-file=\"" + walletFile + "\"", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        try { var old = Process.GetProcessById(Convert.ToInt32(o["ProcessId"])); old.Kill(); old.WaitForExit(5000); } catch { }
                    }
            }
            catch { }
            try
            {
                if (!File.Exists(pidFile)) return;
                var parts = File.ReadAllText(pidFile).Split(' ');
                var old = Process.GetProcessById(int.Parse(parts[0]));
                if (old.ProcessName.Equals("walletd", StringComparison.OrdinalIgnoreCase) && old.StartTime.ToUniversalTime().Ticks.ToString() == parts[1].Trim())
                { old.Kill(); old.WaitForExit(5000); }
            }
            catch { }
            try { File.Delete(pidFile); } catch { }
        }

        public static void WritePid(string pidFile, Process p)
        {
            try { File.WriteAllText(pidFile, p.Id + " " + p.StartTime.ToUniversalTime().Ticks); } catch { }
        }
    }
}

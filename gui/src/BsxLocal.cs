// BasicSwap that ships inside the BCN P2P archive (basicswap\ next to BCNP2P.exe), built by basicswap-bcn/winpkg.
// The app sets it up once (Prepare.cmd in its own console window: downloads Particl/Litecoin/Bitcoin Core, prints the
// recovery phrase) and later starts it (Run.cmd, own minimized window; closing that window stops BasicSwap).
// Data: %LOCALAPPDATA%\BasicSwap-BCN (env.cmd). Nothing here runs unless the user turns swaps on.
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;

namespace BcnP2P
{
    public static class BsxLocal
    {
        public const string Url = "http://127.0.0.1:12700";
        public static string Dir { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "basicswap"); } }
        public static string Home { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BasicSwap-BCN"); } }

        // the archive carries it (Windows build of the main network only)
        public static bool Available { get { return File.Exists(Path.Combine(Dir, "python", "python.exe")) && File.Exists(Path.Combine(Dir, "Run.cmd")); } }
        public static bool Prepared { get { return File.Exists(Path.Combine(Home, "data", "basicswap.json")); } }
        // this app's settings point at it
        public static bool InUse(Settings s) { return Available && string.Equals((s.BasicSwapUrl ?? "").TrimEnd('/'), Url, StringComparison.OrdinalIgnoreCase); }

        public static bool Running()
        {
            try { using (var c = new TcpClient()) { var r = c.BeginConnect("127.0.0.1", 12700, null, null); return r.AsyncWaitHandle.WaitOne(700) && c.Connected; } }
            catch { return false; }
        }

        static Process Cmd(string script, ProcessWindowStyle style)
        {
            var psi = new ProcessStartInfo("cmd.exe", "/c \"\"" + Path.Combine(Dir, script) + "\"\"") { UseShellExecute = true, WorkingDirectory = Dir, WindowStyle = style };
            return Process.Start(psi);
        }

        // first-time setup in a visible console; blocks until the user closes it. True when the data folder is ready.
        public static bool Setup()
        {
            if (Prepared) return true;
            using (var p = Cmd("Prepare.cmd", ProcessWindowStyle.Normal)) p.WaitForExit();
            return Prepared;
        }

        // starts BasicSwap in its own minimized window unless it already answers; waits up to 12 minutes for its web port
        // (after an unclean stop particld checks its database first; BasicSwap itself waits up to 10 minutes for it)
        public static bool Start()
        {
            if (Running()) return true;
            if (!Prepared) return false;
            Cmd("Run.cmd", ProcessWindowStyle.Minimized).Dispose();
            var until = DateTime.UtcNow.AddMinutes(12);
            while (DateTime.UtcNow < until) { if (Running()) return true; System.Threading.Thread.Sleep(2000); }
            return Running();
        }

        // a clean stop through BasicSwap's own shutdown link (its page carries a one-time token): BasicSwap then stops
        // its walletd and particld itself. Waits up to 3 minutes for the web port to close. True when it is stopped.
        public static bool Stop()
        {
            if (!Running()) return true;
            using (var wc = new System.Net.WebClient())
            {
                var page = wc.DownloadString(Url + "/");
                var m = System.Text.RegularExpressions.Regex.Match(page, "/shutdown/([0-9a-f]{16})");
                if (!m.Success) throw new Exception("BasicSwap: no shutdown link on its page");
                try { wc.DownloadString(Url + "/shutdown/" + m.Groups[1].Value); } catch (System.Net.WebException) { }   // it may close the connection while stopping
            }
            var until = DateTime.UtcNow.AddMinutes(3);
            while (DateTime.UtcNow < until) { if (!Running()) return true; System.Threading.Thread.Sleep(2000); }
            return !Running();
        }
    }
}

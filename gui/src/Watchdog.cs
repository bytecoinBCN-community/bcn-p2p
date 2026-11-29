using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace BcnP2P
{
    // A command or a sync that takes far too long is a bug: every wait in the engine has its own limit. Seen once
    // (28.11.2026): an engine "sync" waited for over an hour with no connection and no child process. The watchdog
    // writes where the stuck thread is (its stack) to crash.log; an --engine command then ends with an error instead
    // of hanging for ever.
    public static class Watchdog
    {
        // watch the calling thread; dispose when the work is done. onStuck runs once, on the watchdog's thread.
        public static IDisposable Watch(string what, TimeSpan limit, string dataDir, Action<string> onStuck = null)
        {
            var target = Thread.CurrentThread; var done = new ManualResetEvent(false);
            var w = new Thread(() =>
            {
                if (done.WaitOne(limit)) return;
                string stack = "(no stack)";
#pragma warning disable 618   // Suspend/Resume and StackTrace(Thread) are obsolete, but the only way to read another thread's stack here
                try { target.Suspend(); try { stack = new StackTrace(target, true).ToString(); } finally { target.Resume(); } } catch (Exception ex) { stack = "(stack not read: " + ex.Message + ")"; }
#pragma warning restore 618
                var msg = DateTime.Now.ToString("u") + " STUCK: " + what + " has run for " + (int)limit.TotalMinutes + " min; stack of the stuck thread:" + Environment.NewLine + stack;
                try { File.AppendAllText(Path.Combine(dataDir, "crash.log"), msg + Environment.NewLine, Encoding.UTF8); } catch { }
                if (onStuck != null) try { onStuck(msg); } catch { }
            }) { IsBackground = true, Name = "watchdog" };
            w.Start();
            return new Stop(done);
        }

        sealed class Stop : IDisposable
        {
            readonly ManualResetEvent e; public Stop(ManualResetEvent e) { this.e = e; }
            public void Dispose() { e.Set(); }
        }
    }
}

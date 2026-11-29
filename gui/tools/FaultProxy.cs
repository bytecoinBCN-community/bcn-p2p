// TEST ONLY. A TCP proxy that breaks the network on command, for net_test.ps1.
//   FaultProxy.exe LISTEN_PORT TARGET_HOST TARGET_PORT MODE_FILE
// MODE_FILE holds one word, read every 200 ms:
//   pass       forward as is
//   drop       refuse new connections and close the open ones (a cable pulled out)
//   hang       accept, forward nothing, answer nothing (a dead router: the worst case, no error ever comes)
//   slow:MS    wait MS milliseconds before each piece of data
//   cut:N      close a connection after N bytes came back from the server (a break in the middle of an answer)
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;

static class FaultProxy
{
    static string mode = "pass";
    static readonly List<TcpClient> open = new List<TcpClient>();

    static int Main(string[] a)
    {
        int port = int.Parse(a[0]); string host = a[1]; int tport = int.Parse(a[2]); string file = a[3];
        new Thread(() => { while (true) { try { var m = File.ReadAllText(file).Trim(); if (m != mode) { mode = m; Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " mode " + m); if (m == "drop") CloseAll(); } } catch { } Thread.Sleep(200); } }) { IsBackground = true }.Start();
        var l = new TcpListener(IPAddress.Loopback, port); l.Start();
        Console.WriteLine("listening " + port + " -> " + host + ":" + tport);
        while (true)
        {
            var c = l.AcceptTcpClient();
            if (mode == "drop") { c.Close(); continue; }
            new Thread(() => Serve(c, host, tport)) { IsBackground = true }.Start();
        }
    }

    static void CloseAll() { lock (open) { foreach (var c in open) try { c.Close(); } catch { } open.Clear(); } }

    static void Serve(TcpClient c, string host, int tport)
    {
        lock (open) open.Add(c);
        if (mode == "hang") { try { var buf = new byte[4096]; var s = c.GetStream(); while (s.Read(buf, 0, buf.Length) > 0) { } } catch { } return; }
        TcpClient t;
        try { t = new TcpClient(host, tport); } catch { c.Close(); return; }
        lock (open) open.Add(t);
        long back = 0;
        new Thread(() => Pump(c, t, false, ref back)) { IsBackground = true }.Start();
        var t0 = DateTime.Now;
        Pump(t, c, true, ref back);
        Console.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " conn " + (int)(DateTime.Now - t0).TotalMilliseconds + " ms, " + back + " bytes back, mode " + mode);
    }

    static void Pump(TcpClient from, TcpClient to, bool fromServer, ref long count)
    {
        var buf = new byte[8192];
        try
        {
            var fs = from.GetStream(); var ts = to.GetStream();
            while (true)
            {
                int n = fs.Read(buf, 0, buf.Length);
                if (n <= 0) break;
                var m = mode;
                if (m == "hang") { Thread.Sleep(Timeout.Infinite); }
                if (m.StartsWith("slow:")) Thread.Sleep(int.Parse(m.Substring(5)));
                if (fromServer && m.StartsWith("cut:"))
                {
                    long lim = long.Parse(m.Substring(4));
                    if (count + n > lim) { int part = (int)Math.Max(0, lim - count); if (part > 0) ts.Write(buf, 0, part); break; }
                }
                ts.Write(buf, 0, n);
                if (fromServer) count += n;
            }
        }
        catch { }
        try { from.Close(); } catch { }
        try { to.Close(); } catch { }
    }
}

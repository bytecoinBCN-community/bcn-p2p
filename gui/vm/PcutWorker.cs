// TEST ONLY. Runs inside the Windows VM that is switched off hard at random moments (power cut test).
//   PcutWorker.exe DIR      DIR holds BCNP2P.exe, node\ and gets data\, sends.log
// A fake walletd on 127.0.0.1:19600 writes every send_transaction to sends.log and flushes it to the disk BEFORE it
// answers: a logged send = coins that went. The loop makes READY trades and deposits them with the real app
// (BCNP2P.exe --engine deposit), with a dead relay, and syncs every third time (seen.json, settings, trade saves).
using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

static class PcutWorker
{
    static string dir;

    static int Main(string[] a)
    {
        dir = a[0];
        var data = Path.Combine(dir, "data"); Directory.CreateDirectory(Path.Combine(data, "trades"));
        var l = new HttpListener(); l.Prefixes.Add("http://127.0.0.1:19600/"); l.Start();
        new Thread(() => { while (true) { var c = l.GetContext(); ThreadPool.QueueUserWorkItem(_ => Serve(c)); } }) { IsBackground = true }.Start();
        var st = Path.Combine(data, "settings.json");
        if (!File.Exists(st))   // the app makes the keys itself on the first start (Settings.Load, EnsureEscrowKey)
            WriteSynced(st, "{\"net\":\"test\",\"language\":\"en\",\"relays\":[\"ws://127.0.0.1:9\"],\"node\":\"127.0.0.1:19600\",\"walletd\":\"http://127.0.0.1:19600\",\"market\":false,\"bin\":\"" + Path.Combine(dir, "node").Replace("\\", "/") + "\"}");
        for (int n = 0; ; n++)
        {
            var key = DateTime.UtcNow.Ticks.ToString("x16") + Guid.NewGuid().ToString("N").Substring(0, 16);
            var t = "{\"key\":\"" + key + "\",\"offer_id\":\"" + key + "\",\"role\":\"maker\",\"side\":\"seller\",\"state\":\"READY\",\"last_state\":\"READY\",\"amount\":\"1000\",\"coin\":\"BTC\",\"total\":\"0.01\",\"address\":\"bcnZescrow" + key + "\",\"proto\":\"escrow\",\"pv\":2,\"nostr_sk\":\"" + new string('1', 64) + "\",\"peer_pk\":\"79be667ef9dcbbac55a06295ce870b07029bfcdb2dce28d959f2815b16f81798\",\"trade_id\":\"" + new string('5', 64) + "\",\"created\":" + DateTimeOffset.UtcNow.ToUnixTimeSeconds() + "}";
            var p = Path.Combine(data, "trades", key + ".json");
            WriteSynced(p + ".tmp", t); File.Move(p + ".tmp", p);
            Run("deposit " + key);
            if (n % 3 == 2) Run("sync");
        }
    }

    static void WriteSynced(string p, string text)
    {
        var b = new UTF8Encoding(false).GetBytes(text);
        using (var f = new FileStream(p, FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(b, 0, b.Length); f.Flush(true); }
    }

    static void Run(string args)
    {
        var psi = new ProcessStartInfo(Path.Combine(dir, "BCNP2P.exe"), "--data \"" + Path.Combine(dir, "data") + "\" --engine " + args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        using (var p = Process.Start(psi)) { p.StandardOutput.ReadToEnd(); p.WaitForExit(60000); }
    }

    static void Serve(HttpListenerContext c)
    {
        string q; using (var r = new StreamReader(c.Request.InputStream)) q = r.ReadToEnd();
        var m = Regex.Match(q, "\"method\":\"(\\w+)\"").Groups[1].Value; string res;
        if (m == "create_transaction")
        {
            var dst = Regex.Match(q, "\"address\":\"(\\w+)\"").Groups[1].Value;
            res = "\"result\":{\"binary_transaction\":\"00" + dst + "\",\"transaction\":{\"hash\":\"" + (dst + new string('0', 64)).Substring(0, 64) + "\",\"fee\":1000}}";
        }
        else if (m == "send_transaction")
        {
            var bin = Regex.Match(q, "\"binary_transaction\":\"00(\\w+)\"").Groups[1].Value;
            lock (typeof(PcutWorker))
                using (var f = new FileStream(Path.Combine(dir, "sends.log"), FileMode.Append, FileAccess.Write, FileShare.Read))
                { var b = Encoding.ASCII.GetBytes(bin + "\n"); f.Write(b, 0, b.Length); f.Flush(true); }
            res = "\"result\":{\"send_result\":\"broadcast\"}";
        }
        else if (m == "get_addresses") res = "\"result\":{\"addresses\":[\"bcnZfake\"]}";
        else if (m == "get_status") res = "\"result\":{\"top_block_height\":100}";
        else if (m == "get_balance") res = "\"result\":{\"spendable\":999999999999,\"locked_or_unconfirmed\":0}";
        else res = "\"error\":{\"code\":-1,\"message\":\"x\"}";
        var o = Encoding.UTF8.GetBytes("{\"id\":1,\"jsonrpc\":\"2.0\"," + res + "}");
        try { c.Response.OutputStream.Write(o, 0, o.Length); c.Response.Close(); } catch { }
    }
}

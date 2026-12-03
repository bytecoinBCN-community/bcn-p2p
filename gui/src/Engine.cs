using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace BcnP2P
{
    // The trade protocol, a port of cli/bcnp2p.py (same messages, so the GUI and the console tool trade with each other).
    // A trade is a JSON object in <data>/trades/<key>.json; field names match the Python version.
    public partial class Engine
    {
        public const int KOffer = 38383, KMsg = 4383, KChat = 14;
        public const string AppTag = "bcn-p2p";
        public const long Atomic = 100000000;
        public const int Anonymity = 3;
        // GRAM = former Toncoin (TON), renamed 15.06.2026; the network is still TON
        public static readonly string[] Coins = { "BTC", "XMR", "LTC", "ETH", "USDT-TRC20", "USDT-TON", "GRAM" };
        public static readonly int[] Confirmations = { 3, 10, 6, 12, 20, 10, 10 };

        public readonly Settings S;
        readonly object gate = new object();
        Mutex dataMutex;

        // One engine at a time works on a data folder, across processes too: a second window (a double click, another
        // user session) or an --engine command next to the window would handle the same messages twice and write the
        // same trade files. In-process threads wait on the monitor, other processes on the named mutex.
        sealed class DataLock : IDisposable
        {
            readonly Engine e; bool mx;
            public DataLock(Engine e)
            {
                this.e = e; Monitor.Enter(e.gate);
                try
                {
                    if (e.dataMutex == null) e.dataMutex = new Mutex(false, "Local\\BcnP2P-data-" + Settings.DataKey(e.S.DataDir));
                    try { mx = e.dataMutex.WaitOne(TimeSpan.FromMinutes(5)); } catch (AbandonedMutexException) { mx = true; }   // its owner died: the files are still whole (atomic saves)
                    if (!mx) throw new Exception("the data folder is busy: another BCN P2P works with it");
                }
                catch { Monitor.Exit(e.gate); throw; }
            }
            public void Dispose() { if (mx) try { e.dataMutex.ReleaseMutex(); } catch { } Monitor.Exit(e.gate); }
        }
        DataLock Gate() { return new DataLock(this); }

        // The escrow key is made once per profile. Two programs starting at once on a new profile each made one, and the
        // later save replaced the other's key; now it is made under the data lock, after a look at what is on disk.
        public void EnsureEscrowKey()
        {
            using (Gate())
            {
                if (!string.IsNullOrEmpty(S.EscrowSk)) return;
                var disk = Settings.Load(S.DataDir);
                if (!string.IsNullOrEmpty(disk.EscrowSk)) { S.EscrowSk = disk.EscrowSk; S.EscrowPub = disk.EscrowPub; return; }
                var k = Esc("keygen");
                S.EscrowSk = Json.S(k, "secret"); S.EscrowPub = Json.S(k, "public"); S.Save();
            }
        }
        public event Action<string, string> Log;     // trade key (or ""), text
        public event Action<string, string> Chat;    // trade key, text (incoming)

        public Engine(Settings s) { S = s; Protocols.SwapEnabled = !string.IsNullOrEmpty(s.BasicSwapUrl); }

        public static int Conf(string coin) { int i = Array.IndexOf(Coins, coin); return i >= 0 ? Confirmations[i] : 0; }

        // ------------------------------------------------------------ storage
        string TradesDir { get { return Path.Combine(S.DataDir, "trades"); } }
        string TPath(string key) { return Path.Combine(TradesDir, key + ".json"); }

        public List<Dictionary<string, object>> Trades()
        {
            var r = new List<Dictionary<string, object>>();
            if (!Directory.Exists(TradesDir)) return r;
            // a .tmp or .bak without its .json: a crash of an older version between delete and rename
            var names = Directory.GetFiles(TradesDir).Select(f => Path.GetFileName(f)).Select(n => n.EndsWith(".json.tmp") || n.EndsWith(".json.bak") ? n.Substring(0, n.Length - 4) : n)
                .Where(n => n.EndsWith(".json")).Distinct().OrderBy(x => x);
            foreach (var n in names) { var t = ReadTrade(Path.Combine(TradesDir, n)); if (t != null) r.Add(t); }
            return r;
        }

        // a cheap fingerprint of the trade files (names, times, sizes): the window redraws only when it changes
        public string TradesSig()
        {
            if (!Directory.Exists(TradesDir)) return "";
            long h = 17; int n = 0;
            foreach (var f in new DirectoryInfo(TradesDir).EnumerateFiles())
            { unchecked { h = h * 31 + f.Name.GetHashCode(); h = h * 31 + f.LastWriteTimeUtc.Ticks; h = h * 31 + f.Length; } n++; }
            return n + ":" + h;
        }

        public Dictionary<string, object> Load(string key)
        {
            return ReadTrade(TPath(key));
        }

        public Func<string, Dictionary<string, object>> RateNow;   // coin -> rate to keep with a trade, or null

        // When each state began, by this computer's clock. A trade from before 25.11.2026 gets no invented date for the
        // state it is already in. The rate is kept when the trade starts and when it ends.
        void Stamp(Dictionary<string, object> t, bool isNew)
        {
            var st = State(t); var last = G(t, "last_state");
            if (st == null || st == last) return;
            t["last_state"] = st;
            if (last == null && !isNew) return;
            var times = Json.Obj(t, "times") ?? new Dictionary<string, object>();
            if (!times.ContainsKey(st)) times[st] = Nostr.Now();
            t["times"] = times;
            if (RateNow == null) return;
            try
            {
                bool start = st == "TAKING" || st == "TAKEN" || st == "SWAP_BID", end = st == "DONE" || st == "CLOSED" || st == "SWAP_DONE";
                if (start && !t.ContainsKey("rate")) { var r = RateNow(G(t, "coin")); if (r != null) t["rate"] = r; }
                if (end) { var r = RateNow(G(t, "coin")); if (r != null) t["rate_end"] = r; }
            }
            catch { }
        }

        public void SetNote(string key, string text)
        {
            using (Gate()) { var t = Load(key); if (t == null) return; t["note"] = (text ?? "").Length > 2000 ? text.Substring(0, 2000) : text ?? ""; Save(t); }
        }

        public void Save(Dictionary<string, object> t)
        {
            Directory.CreateDirectory(TradesDir);
            var p = TPath((string)t["key"]);
            Stamp(t, !File.Exists(p));
            // written to disk in full first, then swapped in one step: a crash or power loss leaves the old or the new file,
            // never none or half of one (the old one stays as .bak)
            var b = new UTF8Encoding(false).GetBytes(Json.Write(t));
            // an antivirus or a backup tool may hold the file for a moment: try again for up to ~6 s before giving up
            for (int i = 0; ; i++)
            {
                try
                {
                    using (var f = new FileStream(p + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(b, 0, b.Length); f.Flush(true); }
                    if (File.Exists(p)) File.Replace(p + ".tmp", p, p + ".bak", true); else File.Move(p + ".tmp", p);
                    return;
                }
                catch (Exception ex)
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException) || i >= 20) throw new Exception("cannot save the trade " + ((string)t["key"]).Substring(0, 8) + ": " + ex.Message);
                    Thread.Sleep(300);
                }
            }
        }

        // Parsed trade files by path, with the file's time and size: an unchanged file is not parsed again (with 2000
        // trades each sync parsed them all several times). Callers change what they get, so they get a copy.
        static readonly Dictionary<string, Tuple<long, long, Dictionary<string, object>>> parsed = new Dictionary<string, Tuple<long, long, Dictionary<string, object>>>();

        static object Clone(object o)
        {
            var d = o as Dictionary<string, object>;
            if (d != null) { var c = new Dictionary<string, object>(d.Count); foreach (var kv in d) c[kv.Key] = Clone(kv.Value); return c; }
            var a = o as object[];
            if (a != null) { var c = new object[a.Length]; for (int i = 0; i < a.Length; i++) c[i] = Clone(a[i]); return c; }
            var l = o as List<object>;
            if (l != null) return l.Select(Clone).ToList();
            return o;   // strings, numbers, booleans: not changed in place
        }

        static Dictionary<string, object> ReadCached(string f)
        {
            var fi = new FileInfo(f);
            if (!fi.Exists) return null;
            long t = fi.LastWriteTimeUtc.Ticks, n = fi.Length;
            Tuple<long, long, Dictionary<string, object>> c;
            lock (parsed) if (parsed.TryGetValue(f, out c) && c.Item1 == t && c.Item2 == n) return (Dictionary<string, object>)Clone(c.Item3);
            var d = Json.Obj(Json.Parse(File.ReadAllText(f, Encoding.UTF8)));
            if (d != null) lock (parsed) parsed[f] = Tuple.Create(t, n, d);
            return d == null ? null : (Dictionary<string, object>)Clone(d);
        }

        // a trade file, or after a crash the copy next to it
        static Dictionary<string, object> ReadTrade(string p)
        {
            foreach (var f in new[] { p, p + ".tmp", p + ".bak" })
            {
                // held by another program (an antivirus, a backup): wait for it, a missing trade would look like none
                for (int i = 0; i < 20; i++)
                {
                    try { var t = ReadCached(f); if (t != null && t.ContainsKey("key")) return t; break; }
                    catch (IOException) { Thread.Sleep(300); }
                    catch { break; }
                }
            }
            return null;
        }

        void LogT(Dictionary<string, object> t, string msg)
        {
            var list = t.ContainsKey("log") && t["log"] is IList ? ((IEnumerable)t["log"]).Cast<object>().ToList() : new List<object>();
            list.Add(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) + " " + msg);
            t["log"] = list;
            var h = Log; if (h != null) h((string)t["key"], msg);
        }

        void Info(string msg) { var h = Log; if (h != null) h("", msg); }

        static string G(Dictionary<string, object> t, string k) { return Json.S(t, k); }
        static string State(Dictionary<string, object> t) { return G(t, "state"); }

        // ------------------------------------------------------------ BCN side
        public Dictionary<string, object> Esc(params string[] args)
        {
            var r = RunTool(Path.Combine(S.BinDir, "bcn-escrow.exe"), args, null, 60000);
            var lines = r.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var o = lines.Count > 0 ? Json.Obj(Json.Parse(lines.Last())) : null;
            if (o == null) throw new Exception("bcn-escrow " + args[0] + ": no output");
            if (o.ContainsKey("error")) throw new Exception("bcn-escrow " + args[0] + ": " + o["error"]);
            return o;
        }

        static string Quote(string a) { return a.Length > 0 && a.IndexOfAny(new[] { ' ', '"', '\t' }) < 0 ? a : "\"" + a.Replace("\"", "\\\"") + "\""; }

        static string RunTool(string exe, string[] args, string stdin, int timeoutMs)
        {
            var psi = new ProcessStartInfo(exe, string.Join(" ", args.Select(Quote)))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
                RedirectStandardInput = stdin != null, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Path.GetDirectoryName(exe)
            };
            using (var p = Process.Start(psi))
            {
                ChildJob.Add(p);
                if (stdin != null) { p.StandardInput.Write(stdin); p.StandardInput.Close(); }
                var errTask = p.StandardError.ReadToEndAsync();
                var outp = p.StandardOutput.ReadToEnd();
                if (!p.WaitForExit(timeoutMs)) { try { p.Kill(); } catch { } }
                return outp + errTask.Result;
            }
        }

        public static object Rpc(string url, string method, object prms = null) { return RpcT(url, method, 120000, prms); }

        public static object RpcT(string url, string method, int timeoutMs, object prms = null)
        {
            var body = Json.Write(new Dictionary<string, object> { { "jsonrpc", "2.0" }, { "id", 1 }, { "method", method }, { "params", prms ?? new Dictionary<string, object>() } });
            string auth = null;
            if (url == BcnWalletLink.Name) { var l = BcnWalletLink.Read(); url = l[0]; auth = l[1]; }
            var req = (HttpWebRequest)WebRequest.Create(url.TrimEnd('/') + "/json_rpc");
            if (auth != null) req.Headers["Authorization"] = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes(auth));
            // Timeout covers the connection and the headers, ReadWriteTimeout the body: both, or a stalled answer waits for ever
            req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = timeoutMs; req.ReadWriteTimeout = timeoutMs; req.Proxy = null;
            var b = Encoding.UTF8.GetBytes(body);
            using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
            string text;
            using (var resp = req.GetResponse()) using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) text = r.ReadToEnd();
            var o = Json.Obj(Json.Parse(text));
            if (o.ContainsKey("error")) throw new Exception(method + ": " + Json.Write(o["error"]));
            return o["result"];
        }

        // S.Node is host:port, or https://host:port for a public node (walletd takes both forms)
        string NodeUrl { get { return S.Node.Contains("://") ? S.Node : "http://" + S.Node; } }
        public long NodeHeight() { return Json.Long(Json.Obj(Rpc(NodeUrl, "get_status")), "top_block_height"); }

        // How far this computer's clock is from the network's. A web server's "Date" header is exact to a second; without
        // it the newest block's time is used, only when it says something certain: a block cannot be from the future,
        // and a chain does not stand still for 6 hours.
        public long CheckClock()
        {
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(NodeUrl.TrimEnd('/') + "/json_rpc");
                req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 20000; req.ReadWriteTimeout = 20000; req.Proxy = null;
                var b = Encoding.UTF8.GetBytes("{\"jsonrpc\":\"2.0\",\"id\":1,\"method\":\"get_status\",\"params\":{}}");
                using (var s = req.GetRequestStream()) s.Write(b, 0, b.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    var o = Json.Obj(Json.Obj(Json.Parse(r.ReadToEnd())), "result");
                    long now = Nostr.Now(), skew = 0;
                    DateTime d;
                    if (DateTime.TryParse(resp.Headers["Date"] ?? "", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d))
                        skew = now - (long)(d - new DateTime(1970, 1, 1)).TotalSeconds;
                    else
                    {
                        long bt = Json.Long(o, "top_block_timestamp");
                        if (bt > 0 && (now - bt < -600 || now - bt > 6 * 3600)) skew = now - bt;
                    }
                    Nostr.ClockSkew = skew;
                    return skew;
                }
            }
            catch { return Nostr.ClockSkew; }
        }

        // publishing with a clock more than 15 min off fails or misleads (relays refuse "future" events; an offer of a
        // clock behind by a day looks expired to others): stop with the reason instead
        void NeedClock()
        {
            var s = CheckClock();
            if (Math.Abs(s) > 900) throw new Exception("clock " + s);
        }

        // walletd must be on the same chain as the node: a mainnet walletd in test mode would lock real BCN in a test trade
        void SameChain()
        {
            long node = NodeHeight(), mine = Json.Long(Json.Obj(Rpc(S.Walletd, "get_status")), "top_block_height");
            if (S.Net == "test" && Math.Max(node, mine) > 1000000) throw new Exception("testnet is selected, but " + (mine > 1000000 ? "walletd" : "the node") + " is on the main network: real BCN would be used; stopped");
            if (S.Net == "main" && Math.Min(node, mine) < 1000000) throw new Exception("the main network is selected, but " + (mine < 1000000 ? "walletd" : "the node") + " is not on it (block " + Math.Min(node, mine) + "); stopped");
            if (Math.Abs(node - mine) > 100) throw new Exception("walletd (block " + mine + ") and the node (block " + node + ") are on different chains or not synced; check walletd in Settings");
        }

        public string MyAddress() { SameChain(); return Json.List(Json.Obj(Rpc(S.Walletd, "get_addresses")), "addresses").Cast<object>().First() as string; }

        public long[] MyBalance()
        {
            var b = Json.Obj(Rpc(S.Walletd, "get_balance"));
            return new[] { Json.Long(b, "spendable"), Json.Long(b, "locked_or_unconfirmed") };
        }

        static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); int p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

        // walletd on an escrow wallet file (view-only or full), started for one operation.
        class EscrowWallet : IDisposable
        {
            readonly Engine e; readonly string file, data, pw; Process p; public string Url;
            public EscrowWallet(Engine e, Dictionary<string, object> t, string kind, string importLine)
            {
                this.e = e;
                var wdir = Path.Combine(e.S.DataDir, "wallets", (string)t["key"]);
                file = Path.Combine(wdir, kind + ".wallet"); data = Path.Combine(wdir, "wd-" + kind);
                Directory.CreateDirectory(data);
                if (!t.ContainsKey("wallet_pw")) t["wallet_pw"] = Nostr.Hex(Nostr.Random(8));
                pw = (string)t["wallet_pw"];
                if (!File.Exists(file))
                {
                    // The escrow address is new for this trade, so nothing can reach it before the trade started:
                    // scan from the trade's start minus a day (block time skew), not from genesis.
                    long created = t.ContainsKey("created") ? Json.Long(t, "created") : 0;
                    var create = new List<string> { "--create-wallet", "--wallet-type=escrow", "--import-keys" };
                    // a clock found ahead of the network made "created" late: scan from that much earlier, or the deposit is missed
                    if (created > 86400) create.Add("--creation-timestamp=" + (created - 86400 - Math.Max(0, Nostr.ClockSkew)));
                    var outp = RunTool(e.WalletdExe, Base().Concat(create).ToArray(),
                        importLine + "\n" + pw + "\n" + pw + "\n", 120000);
                    if (!File.Exists(file)) throw new Exception("walletd create: " + Tail(outp));
                }
                var pidFile = Path.Combine(data, "walletd.pid");
                ChildJob.KillLeftover(pidFile, file);
                int port = FreePort();
                Url = "http://127.0.0.1:" + port;
                var psi = new ProcessStartInfo(e.WalletdExe, string.Join(" ", Base().Concat(new[] { "--bytecoind-remote-address=" + e.S.Node, "--walletd-bind-address=127.0.0.1:" + port }).Select(Quote)))
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
                p = Process.Start(psi);
                ChildJob.Add(p); ChildJob.WritePid(pidFile, p);
                p.OutputDataReceived += (a, b) => { }; p.ErrorDataReceived += (a, b) => { };
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                p.StandardInput.Write(pw + "\n\n"); p.StandardInput.Close();
                // at most 5 minutes in all, however the node answers: a node that accepts and never answers would make each
                // question wait for its own timeout, and 300 of them would hold the trade for hours
                var until = DateTime.UtcNow.AddMinutes(5); long nodeH = -1; var asked = DateTime.MinValue;
                while (DateTime.UtcNow < until)
                {
                    if ((DateTime.UtcNow - asked).TotalSeconds >= 15) { asked = DateTime.UtcNow; try { nodeH = Json.Long(Json.Obj(RpcT(e.NodeUrl, "get_status", 20000)), "top_block_height"); } catch { } }
                    try { if (nodeH >= 0 && Json.Long(Json.Obj(RpcT(Url, "get_status", 10000)), "top_block_height") >= nodeH) return; } catch { }
                    if (p.HasExited) throw new Exception("walletd exited");
                    Thread.Sleep(1000);
                }
                Dispose();
                throw new Exception("walletd did not sync");
            }
            string[] Base() { return new[] { "--net=" + e.S.Net, "--wallet-file=" + file, "--data-folder=" + data }; }
            public long[] Balance() { var b = Json.Obj(Rpc(Url, "get_balance")); return new[] { Json.Long(b, "spendable"), Json.Long(b, "locked_or_unconfirmed") }; }
            public void Dispose() { try { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(5000); } } catch { } try { File.Delete(Path.Combine(data, "walletd.pid")); } catch { } }
        }

        static string Tail(string s) { return s.Length > 300 ? s.Substring(s.Length - 300) : s; }
        string WalletdExe { get { return Path.Combine(S.BinDir, "walletd.exe"); } }

        // ------------------------------------------------------------ Nostr side
        void Send(Dictionary<string, object> t, string toPk, Dictionary<string, object> msg, string sk = null)
        {
            msg["offer"] = G(t, "offer_id"); msg["trade"] = G(t, "trade_id");
            var ev = Nostr.GiftWrap(sk ?? G(t, "nostr_sk"), toPk, KMsg, Json.Write(msg), new List<string[]> { new[] { "p", toPk } });
            if (Nostr.Publish(S.Relays, ev) == 0) throw new Exception("no relay accepted the message");
        }

        // For messages about something already done (coins sent, share given): the trade is saved first, and a message no
        // relay accepted waits in the trade ("outbox") and is sent at a later sync. Keeps the order.
        void SendQ(Dictionary<string, object> t, string toPk, Dictionary<string, object> msg)
        {
            Save(t);
            var box = Json.List(t, "outbox").Cast<object>().ToList();
            try { if (box.Count > 0) throw new Exception("earlier messages wait"); Send(t, toPk, msg); Sent(t, toPk, Json.Write(msg)); Save(t); }
            catch (Exception ex)
            {
                msg["offer"] = G(t, "offer_id"); msg["trade"] = G(t, "trade_id");
                box.Add(M("to", toPk, "msg", Json.Write(msg))); t["outbox"] = box;
                LogT(t, "message '" + Json.S(msg, "t") + "' not delivered yet (" + ex.Message + "), will be sent later"); Save(t);
            }
        }

        void Flush(Dictionary<string, object> t)
        {
            var box = Json.List(t, "outbox").Cast<object>().Select(Json.Obj).ToList();
            if (box.Count == 0) return;
            while (box.Count > 0)
            {
                var pk = Json.S(box[0], "to");
                var ev = Nostr.GiftWrap(G(t, "nostr_sk"), pk, KMsg, Json.S(box[0], "msg"), new List<string[]> { new[] { "p", pk } });
                int n; try { n = Nostr.Publish(S.Relays, ev); } catch { n = 0; }
                if (n == 0) break;
                LogT(t, "waiting message delivered"); Sent(t, pk, Json.S(box[0], "msg")); box.RemoveAt(0);
            }
            if (box.Count == 0) t.Remove("outbox"); else t["outbox"] = box.Cast<object>().ToList();
            Save(t);
        }

        // The last message to each party is kept ("sent"). Relays keep events for days, not for ever (the test stand: 7):
        // a party away longer would never get it. So while the trade is open, it is published again every 3 days.
        // A repeat is harmless: a message out of place for the receiver's state is ignored (MsgRules).
        void Sent(Dictionary<string, object> t, string toPk, string json)
        {
            var s = Json.Obj(t, "sent") ?? new Dictionary<string, object>();
            s[toPk] = M("msg", json, "at", Nostr.Now()); t["sent"] = s;
        }

        void Repeat(Dictionary<string, object> t)
        {
            var s = Json.Obj(t, "sent");
            if (s == null || t.ContainsKey("outbox") || Array.IndexOf(FinalStates, State(t)) >= 0) return;
            bool changed = false;
            foreach (var pk in s.Keys.ToList())
            {
                var e = Json.Obj(s[pk]);
                if (e == null || Nostr.Now() - Json.Long(e, "at") < 3 * 86400) continue;
                var ev = Nostr.GiftWrap(G(t, "nostr_sk"), pk, KMsg, Json.S(e, "msg"), new List<string[]> { new[] { "p", pk } });
                int n; try { n = Nostr.Publish(S.Relays, ev); } catch { n = 0; }
                if (n == 0) continue;
                e["at"] = Nostr.Now(); changed = true;
                LogT(t, "no answer for 3 days: message '" + Json.S(Json.Obj(Json.Parse(Json.S(e, "msg"))), "t") + "' published again");
            }
            if (changed) Save(t);
        }

        static Dictionary<string, object> M(params object[] kv)
        {
            var d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        static bool IsHex(string s, int len) { return s != null && s.Length == len && s.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')); }
        public static string Sha(string s) { return Nostr.Hex(Nostr.Sha256(Encoding.UTF8.GetBytes(s))); }
        static string ProtoOf(Dictionary<string, object> t) { return G(t, "proto") ?? "escrow"; }
        static int PvOf(Dictionary<string, object> t) { return Protocols.ParsePv(G(t, "pv")); }
        static string ViewSeedOf(string tid) { return Nostr.Hex(Nostr.Sha256(Encoding.ASCII.GetBytes("bcn-p2p-view-seed-v1"), Nostr.FromHex(tid))); }

        // the test stand's arbitrators, used only on testnet and only without a list of one's own
        static string StandArbiters()
        {
            using (var st = System.Reflection.Assembly.GetExecutingAssembly().GetManifestResourceStream(Settings.MainOnly ? "BcnP2P.main-arbiters.json" : "BcnP2P.stand-arbiters.json"))
            using (var r = new StreamReader(st, Encoding.UTF8)) return r.ReadToEnd();
        }

        public List<Dictionary<string, object>> Arbiters()
        {
            try { return Json.List(new Dictionary<string, object> { { "a", Json.Parse(!File.Exists(S.ArbitersFile) && (S.Net == "test" || Settings.MainOnly) ? StandArbiters() : File.ReadAllText(S.ArbitersFile, Encoding.UTF8)) } }, "a").Cast<object>().Select(Json.Obj).ToList(); }
            catch { return new List<Dictionary<string, object>>(); }
        }

        Dictionary<string, object> PickArbiter(string tid)
        {
            var a = Arbiters();
            if (a.Count == 0) throw new Exception("arbitrator list is empty");
            var n = Nostr.Int(Nostr.FromHex(tid));
            return a[(int)(n % a.Count)];
        }

        static Dictionary<string, string> OfferTags(Dictionary<string, object> ev)
        {
            var d = new Dictionary<string, string>();
            foreach (var t in Json.List(ev, "tags")) { var a = t as IList; if (a != null && a.Count > 1 && !d.ContainsKey((string)a[0])) d[(string)a[0]] = a[1] as string; }
            return d;
        }

        // ------------------------------------------------------------ protocol engine
        static string[] Roles(Dictionary<string, object> t) { return G(t, "side") == "seller" ? new[] { "S", "B" } : new[] { "B", "S" }; }
        static Dictionary<string, object> Shares(Dictionary<string, object> t) { return Json.Obj(t, "shares"); }
        static string Share(Dictionary<string, object> t, string pair, string field = "share") { return Json.S(Json.Obj(Shares(t), pair), field); }

        void OnTradeId(Dictionary<string, object> t)
        {
            var me = Roles(t)[0];
            var tid = Protocols.TradeId(G(t, "offer_id"), G(t, "nonce_m"), G(t, "nonce_t"), ProtoOf(t), PvOf(t));
            t["trade_id"] = tid;
            var arb = PickArbiter(tid);
            t["arb"] = arb;
            t["shares"] = new Dictionary<string, object> {
                { "SB", Esc("share", tid, G(t, "esc_sk"), G(t, "peer_esc")) },
                { me + "A", Esc("share", tid, G(t, "esc_sk"), Json.S(arb, "escrow")) } };
            bool seller = G(t, "side") == "seller";
            Send(t, Json.S(arb, "nostr"), M("t", "arb_setup", "nonce_m", G(t, "nonce_m"), "nonce_t", G(t, "nonce_t"),
                "proto", ProtoOf(t), "pv", (long)PvOf(t), "side", G(t, "side"),
                "seller_esc", seller ? G(t, "esc_pub") : G(t, "peer_esc"), "buyer_esc", seller ? G(t, "peer_esc") : G(t, "esc_pub"),
                "amount", G(t, "amount"), "coin", G(t, "coin")));
            t["state"] = "TAKEN";
            LogT(t, "trade " + tid.Substring(0, 12) + ", arbitrator " + Json.S(arb, "name") + "; asked arbitrator for share commitments");
        }

        void Abort(Dictionary<string, object> t, string why) { t["state"] = "ABORTED"; LogT(t, "ABORT: " + why); }

        // Before the deposit nothing is locked, so a trade that waits for an answer in vain is ended: before 28.11.2026 an
        // arbitrator that never answered (or a maker that never accepted) left it waiting for ever, the offer taken.
        public const int SetupTimeout = 3600;
        static readonly int Recheck = int.TryParse(Environment.GetEnvironmentVariable("BCNP2P_RECHECK_SEC"), out Recheck0) ? Recheck0 : 600;
        static int Recheck0;
        static readonly Dictionary<string, string> SetupWaits = new Dictionary<string, string> {
            { "TAKING", "the maker did not answer the take" }, { "TAKEN", "the arbitrator did not answer" }, { "KEYS", "the counterparty stopped answering while the escrow key was made" } };

        void Advance(Dictionary<string, object> t)
        {
            string wait;
            if (SetupWaits.TryGetValue(State(t) ?? "", out wait))
            {
                long since = Json.Long(Json.Obj(t, "times") ?? new Dictionary<string, object>(), State(t)); if (since <= 0) since = Json.Long(t, "created");
                if (since > 0 && Nostr.Now() - since > SetupTimeout) { Abort(t, wait + " in " + SetupTimeout / 60 + " min; no coins were locked, nothing is lost"); return; }
            }
            var r = Roles(t); string me = r[0], peer = r[1];
            if (State(t) == "TAKEN" && t.ContainsKey("arb_commit") && !t.ContainsKey("sH"))
            {
                var ac = Json.Obj(t, "arb_commit");
                if (Json.S(ac, me + "A") != Share(t, me + "A", "commitment")) { Abort(t, "arbitrator commitment for " + me + "A does not match mine"); return; }
                // computed first, kept only after p1 went out: a p1 no relay took used to leave sH saved with the state
                // still TAKEN, so this step never ran again and the trade waited until it was aborted
                var sH = Json.S(Esc("sum-points", Share(t, "SB", "commitment"), Json.S(ac, "SA"), Json.S(ac, "BA")), "point");
                var vs = ViewSeedOf(G(t, "trade_id"));
                var addr = Json.S(Esc("address", S.Net, vs, sH), "address");
                var nonce = Esc("proof-nonce");
                Send(t, G(t, "peer_pk"), M("t", "p1", "commit", Json.S(nonce, "commit"), "sH", sH));
                t["sH"] = sH; t["view_seed"] = vs; t["address"] = addr; t["nonce"] = nonce;
                t["state"] = "KEYS";
                LogT(t, "escrow address " + G(t, "address") + "; proof round 1 sent");
            }
            if (State(t) == "KEYS" && t.ContainsKey("peer_p1") && !Json.Bool(t, "sent_p2"))
            {
                if (Json.S(Json.Obj(t, "peer_p1"), "sH") != G(t, "sH")) { Abort(t, "peer computed a different escrow key sH"); return; }
                Send(t, G(t, "peer_pk"), M("t", "p2", "R", Json.S(Json.Obj(t, "nonce"), "R"))); t["sent_p2"] = true;
            }
            if (State(t) == "KEYS" && Json.Bool(t, "sent_p2") && t.ContainsKey("peer_p2") && !Json.Bool(t, "sent_p3"))
            {
                var peerR = Json.S(Json.Obj(t, "peer_p2"), "R");
                if (!Json.Bool(Esc("proof-check-commit", peerR, Json.S(Json.Obj(t, "peer_p1"), "commit")), "valid")) { Abort(t, "peer nonce does not match its commitment"); return; }
                var myR = Json.S(Json.Obj(t, "nonce"), "R");
                t["c"] = Json.S(Esc("proof-challenge", G(t, "sH"), me == "S" ? myR : peerR, me == "S" ? peerR : myR), "c");
                var x = me == "S" ? Json.S(Esc("sum-secrets", Share(t, "SB"), Share(t, "SA")), "secret") : Share(t, "BA");
                t["my_r"] = Json.S(Esc("proof-respond", G(t, "c"), Json.S(Json.Obj(t, "nonce"), "k"), x), "r");
                Send(t, G(t, "peer_pk"), M("t", "p3", "r", G(t, "my_r"))); t["sent_p3"] = true;
            }
            if (State(t) == "KEYS" && Json.Bool(t, "sent_p3") && t.ContainsKey("peer_p3"))
            {
                var outp = RunTool(Path.Combine(S.BinDir, "bcn-escrow.exe"), new[] { "proof-combine", G(t, "sH"), G(t, "c"), G(t, "my_r"), Json.S(Json.Obj(t, "peer_p3"), "r") }, null, 60000);
                var pr = Json.Obj(Json.Parse(outp.Trim().Split('\n').Last()));
                if (!Json.Bool(pr, "valid")) { Abort(t, "joint proof of sH is invalid"); return; }
                t["view_line"] = Json.S(Esc("import-view", G(t, "view_seed"), G(t, "sH"), Json.S(pr, "proof")), "import");
                t["state"] = "READY";
                LogT(t, "escrow key ready (joint proof valid)" + (me == "S" ? "; next: deposit" : "; waiting for seller's deposit"));
            }
            // a confirmed deposit can still vanish (chain reorganisation, a double spend by the seller): while the buyer
            // has not got the BCN, the escrow is looked at again every 10 min
            if ((State(t) == "FUNDED" || State(t) == "PAID") && me == "B" && Nostr.Now() - Json.Long(t, "escrow_checked") > Recheck)
            {
                long[] eb;
                using (var w = new EscrowWallet(this, t, "view", G(t, "view_line"))) eb = w.Balance();
                t["escrow_checked"] = Nostr.Now();
                if (eb[0] + eb[1] < ToAtomic(G(t, "amount")))
                {
                    if (State(t) == "FUNDED") { t["state"] = "LOCKED"; t["deposit_vanished"] = Nostr.Now(); LogT(t, "WARNING: the deposit is no longer in the chain (reorganisation or double spend): do NOT pay"); }
                    else if (!Json.Bool(t, "escrow_lost")) { t["escrow_lost"] = true; LogT(t, "WARNING: the deposit vanished from the chain after you paid: open a dispute"); }
                }
            }
            if (State(t) == "LOCKED" && me == "B")
            {
                long[] bal;
                using (var w = new EscrowWallet(this, t, "view", G(t, "view_line"))) bal = w.Balance();
                long need = ToAtomic(G(t, "amount"));
                if (bal[0] >= need) { t["state"] = "FUNDED"; LogT(t, "escrow funded: " + Bcn(bal[0]) + " BCN confirmed"); }
                else t["pending_info"] = Bcn(bal[0]) + " / " + Bcn(bal[1]);
            }
            if (State(t) == "CLAIMABLE" && !Json.Bool(t, "claim_hint")) { t["claim_hint"] = true; LogT(t, "you hold all three key shares; next: claim"); }
        }

        public static long ToAtomic(string amount)
        {
            var d = Amounts.Parse(amount, "BCN");
            if (d == null) throw new Exception("bad BCN amount: " + amount);
            return (long)(d.Value * Atomic);
        }

        // amounts of an offer, ours or someone else's: canonical numbers and a payment that can be sent at all
        string PayTo(string xaddr, string coin)
        {
            var a = PayAddress.Clean(xaddr);
            if (a == "") throw new Exception("xaddr");
            if (!PayAddress.Safe(a)) throw new Exception("the payment address is too long or has characters an address cannot have");
            if (S.Net == "main" && PayAddress.Test(a, coin).R != PayAddress.Res.Ok) throw new Exception("not a valid " + coin + " address: " + a);
            return a;
        }

        static void CheckAmounts(string amount, string coin, string total)
        {
            var t = Amounts.Parse(total, coin);
            if (Amounts.Parse(amount, "BCN") == null || t == null) throw new Exception("bad amount or total: " + amount + " BCN, " + total + " " + coin);
            if (Amounts.Dust(coin, t.Value)) throw new Exception("the total is too small to be sent: the minimum is " + Amounts.Text(Amounts.Min(coin)) + " " + coin);
        }
        public static string Bcn(long atomic) { return (atomic / (decimal)Atomic).ToString("0.########", CultureInfo.InvariantCulture); }

        // Main network, first trial version: small trades only. Checked when an offer is made and when one is taken (here)
        // and again by the arbitrator, who ignores a larger trade or one past the day's count (cli/bcnp2p.py).
        public const decimal MainMaxBcn = 50000m;
        public const int MainMaxPerDay = 50;
        void CheckMainLimits(string amount)
        {
            if (S.Net != "main") return;
            var a = Amounts.Parse(amount, "BCN");
            if (a != null && a.Value > MainMaxBcn) throw new Exception("over the limit: at most " + MainMaxBcn.ToString(CultureInfo.InvariantCulture) + " BCN per trade on the main network for now");
            // every offer made and every take counts, finished or not: the arbitrator counts the same way
            long since = Nostr.Now() - 86400;
            int n = Trades().Count(t => G(t, "role") != "arbiter" && Json.Long(t, "created") > since);
            if (n >= MainMaxPerDay) throw new Exception("over the limit: at most " + MainMaxPerDay + " trades in 24 hours on the main network for now");
        }

        // Atomic swaps on the main network, community test: tighter than escrow trades (they count there too).
        public const decimal SwapMaxBcn = 20000m;
        public const int SwapMaxPerDay = 20;
        void CheckSwapLimits(string amount)
        {
            CheckMainLimits(amount);
            if (S.Net != "main") return;
            var a = Amounts.Parse(amount, "BCN");
            if (a != null && a.Value > SwapMaxBcn) throw new Exception("over the swap limit: at most " + SwapMaxBcn.ToString(CultureInfo.InvariantCulture) + " BCN per swap on the main network for now");
            long since = Nostr.Now() - 86400;
            int n = Trades().Count(t => G(t, "role") != "arbiter" && G(t, "proto") == "swap" && Json.Long(t, "created") > since);
            if (n >= SwapMaxPerDay) throw new Exception("over the swap limit: at most " + SwapMaxPerDay + " swaps in 24 hours on the main network for now");
        }

        Dictionary<string, object> FullSecret(Dictionary<string, object> t)
        {
            return Esc("sum-secrets", Share(t, "SB"), Share(t, "SA"), Share(t, "BA"));
        }

        bool TakeShare(Dictionary<string, object> t, string pair, string share, string who)
        {
            // only the share this side lacks: the buyer gets SA, the seller BA; never overwrite one we hold
            var missing = G(t, "side") == "seller" ? "BA" : "SA";
            var sh = Shares(t);
            if (pair != missing || sh.ContainsKey(pair) || string.IsNullOrEmpty(share)) { LogT(t, "share " + pair + " from " + who + " is not the one we lack, ignored"); return false; }
            sh[pair] = new Dictionary<string, object> { { "share", share } };
            bool ok;
            try { ok = Json.S(FullSecret(t), "sH") == G(t, "sH"); } catch { ok = false; }
            if (!ok) { sh.Remove(pair); LogT(t, "share from " + who + " does not rebuild the escrow key, ignored"); return false; }
            t["state"] = "CLAIMABLE";
            return true;
        }

        void Handle(string sk, Dictionary<string, object> rumor)
        {
            var recs = Trades().Where(x => x.ContainsKey("nostr_sk")).ToDictionary(x => G(x, "nostr_sk"));
            Dictionary<string, object> t;
            recs.TryGetValue(sk, out t);
            long kind = Json.Long(rumor, "kind");
            if (kind == KChat)
            {
                if (t == null) return;
                // the trade key of a maker is public (it signs the offer): anyone can write to it, so only the
                // counterparty's and the arbitrator's messages are shown, never a stranger's ("pay here instead")
                var from = G(rumor, "pubkey");
                bool fromArb = from == Json.S(Json.Obj(t, "arb"), "nostr");
                if (from != G(t, "peer_pk") && !fromArb) { LogT(t, "ignored a chat message from an unknown key " + from.Substring(0, 8) + "…"); Save(t); return; }
                var chat = Json.List(t, "chat").Cast<object>().ToList();
                chat.Add(M("in", true, "text", G(rumor, "content"), "at", Nostr.Now(), "arb", fromArb));
                t["chat"] = chat; Save(t);
                var h = Chat; if (h != null) h(G(t, "key"), G(rumor, "content"));
                return;
            }
            if (kind != KMsg) return;
            Dictionary<string, object> m;
            try { m = Json.Obj(Json.Parse(G(rumor, "content"))); } catch { return; }
            if (m == null) return;
            var typ = Json.S(m, "t"); var author = G(rumor, "pubkey");
            if (sk == S.NostrSk && (typ == "arb_setup" || typ == "dispute")) { ArbiterHandle(author, m); return; }
            if (t == null) return;
            if (typ == "take" && G(t, "role") == "maker")
            {
                if (State(t) != "OFFER") { LogT(t, "ignored a second take (offer already taken)"); Save(t); return; }
                if (ProtoOf(m) != ProtoOf(t) || PvOf(m) != PvOf(t))
                {   // e.g. an old client taking a v2 offer: it would derive another trade id
                    LogT(t, "ignored a take for protocol " + ProtoOf(m) + " v" + PvOf(m) + " (offer is " + ProtoOf(t) + " v" + PvOf(t) + ")"); Save(t); return;
                }
                // check the take before answering or marking the offer taken: a broken take must not hide the offer
                if (!IsHex(Json.S(m, "nonce_t"), 64) || !IsHex(Json.S(m, "esc_pub"), 64))
                { LogT(t, "ignored a malformed take from " + author.Substring(0, 8) + "…"); Save(t); return; }
                if (G(t, "side") == "buyer" && !PayAddress.Safe(Json.S(m, "xaddr")))
                { LogT(t, "ignored a take without a usable payment address from " + author.Substring(0, 8) + "…"); Save(t); return; }
                try { Esc("share", Sha(G(t, "offer_id")), G(t, "esc_sk"), Json.S(m, "esc_pub")); }
                catch { LogT(t, "ignored a take with an invalid escrow key from " + author.Substring(0, 8) + "…"); Save(t); return; }
                t["peer_pk"] = author; t["nonce_t"] = Json.S(m, "nonce_t"); t["peer_esc"] = Json.S(m, "esc_pub");
                if (G(t, "side") == "buyer") t["xaddr"] = Json.S(m, "xaddr");
                Send(t, author, M("t", "accept", "nonce_m", G(t, "nonce_m"), "esc_pub", G(t, "esc_pub"), "xaddr", G(t, "side") == "seller" ? G(t, "xaddr") : null));
                var tags = Json.List(t, "offer_tags").Cast<object>().Select(x => ((IEnumerable)x).Cast<object>().Select(y => (string)y).ToArray())
                    .Select(x => x[0] == "s" ? new[] { "s", "in-progress" } : x).ToList();
                Nostr.Publish(S.Relays, Nostr.MakeEvent(G(t, "nostr_sk"), KOffer, "", tags));
                LogT(t, "offer taken by " + author.Substring(0, 8) + "…, accepted");
                OnTradeId(t);
            }
            else if (!Acceptable(t, typ, author, m, rumor)) { Save(t); return; }
            else if (typ == "accept" && G(t, "role") == "taker" && State(t) == "TAKING")
            {
                if (Nostr.Hex(Nostr.Sha256(Nostr.FromHex(Json.S(m, "nonce_m")))) != G(t, "nonce_m_commit")) { Abort(t, "maker nonce does not match the offer's commitment"); Save(t); return; }
                if (G(t, "side") == "buyer" && !PayAddress.Safe(Json.S(m, "xaddr"))) { Abort(t, "the seller sent no usable payment address"); Save(t); return; }
                t["nonce_m"] = Json.S(m, "nonce_m"); t["peer_esc"] = Json.S(m, "esc_pub");
                if (G(t, "side") == "buyer") t["xaddr"] = Json.S(m, "xaddr");
                OnTradeId(t);
            }
            else if (typ == "arb_commit")
                t["arb_commit"] = M("SA", Json.S(m, "C_SA"), "BA", Json.S(m, "C_BA"));
            else if (typ == "p1" || typ == "p2" || typ == "p3")
                t["peer_" + typ] = m;
            else if (typ == "locked")
            { t["state"] = "LOCKED"; t["deposit_tx"] = Json.S(m, "txid"); LogT(t, "seller reports deposit " + (Json.S(m, "txid") ?? "").PadRight(16).Substring(0, 16)); }
            else if (typ == "paid")
            { t["state"] = "PAID"; t["xtxid"] = Json.S(m, "xtxid"); LogT(t, "buyer reports " + G(t, "coin") + " payment " + Json.S(m, "xtxid")); }
            else if (typ == "release")
            { if (TakeShare(t, "SA", Json.S(m, "share"), "seller")) LogT(t, "seller released the escrow"); }
            else if (typ == "cancel")
            { if (TakeShare(t, "BA", Json.S(m, "share"), "buyer")) LogT(t, "buyer cancelled the trade; BCN can be taken back"); }
            else if (typ == "arb_share")
            { if (TakeShare(t, Json.S(m, "pair"), Json.S(m, "share"), "arbitrator")) LogT(t, "arbitrator decided in your favour"); }
            else if (typ == "resolved")
            { t["state"] = "LOST"; LogT(t, "arbitrator decided for the other side: " + Json.S(m, "note")); }
            else if (typ == "dispute")
            { t["state"] = "DISPUTE"; LogT(t, "counterparty opened a dispute: " + Json.S(m, "reason")); }
            else if (typ == "claimed")
            { t["state"] = "CLOSED"; LogT(t, "counterparty swept the escrow"); }
            Save(t);
        }

        // Who may send each message, for which side, and in which of our states it means something.
        // Everything else is ignored (and logged): a message from a stranger, the arbitrator speaking for the
        // counterparty, a message of another trade, or one that would move the trade back (e.g. "paid" or
        // "dispute" after we already hold all key shares, "claimed" while we wait for the arbitrator).
        // A message that comes early (our side has not got there yet, e.g. the seller's "locked" in the same sync as
        // the p3 that makes us READY, or after the app was closed) is kept in the trade ("deferred") and tried
        // again after each sync, while we are in one of its "early" states; it is never lost.
        static readonly Dictionary<string, string[]> MsgRules = new Dictionary<string, string[]> {
            // type:      { from ("peer" | "arb"), our side ("" = any), our states ("" = any not final), early states }
            { "accept",     new[] { "peer", "", "TAKING", "" } },
            { "arb_commit", new[] { "arb",  "", "TAKEN", "TAKING" } },
            { "p1",         new[] { "peer", "", "TAKEN KEYS", "TAKING" } },
            { "p2",         new[] { "peer", "", "TAKEN KEYS", "TAKING" } },
            { "p3",         new[] { "peer", "", "TAKEN KEYS", "TAKING" } },
            { "locked",     new[] { "peer", "buyer", "READY", "TAKING TAKEN KEYS" } },
            { "paid",       new[] { "peer", "seller", "LOCKED", "" } },
            { "release",    new[] { "peer", "buyer", "READY LOCKED FUNDED PAID DISPUTE", "TAKING TAKEN KEYS" } },
            { "cancel",     new[] { "peer", "seller", "READY LOCKED PAID DISPUTE", "TAKING TAKEN KEYS" } },
            { "dispute",    new[] { "peer", "", "READY LOCKED FUNDED PAID RELEASED", "TAKING TAKEN KEYS" } },
            { "claimed",    new[] { "peer", "", "RELEASED CANCELLED LOST", "" } },
            { "arb_share",  new[] { "arb",  "", "", "" } },
            { "resolved",   new[] { "arb",  "", "READY LOCKED FUNDED PAID RELEASED DISPUTE", "TAKING TAKEN KEYS" } } };
        static readonly string[] FinalStates = { "DONE", "CLOSED", "ABORTED", "LOST", "CANCELLED", "RESOLVED", "EXPIRED" };

        bool Acceptable(Dictionary<string, object> t, string typ, string author, Dictionary<string, object> m, Dictionary<string, object> rumor = null)
        {
            string[] rule;
            if (typ == null || !MsgRules.TryGetValue(typ, out rule)) return false;
            string why = null;
            var from = rule[0] == "peer" ? G(t, "peer_pk") : Json.S(Json.Obj(t, "arb"), "nostr");
            if (from == null || author != from) why = "not from the " + (rule[0] == "peer" ? "counterparty" : "arbitrator");
            else if (G(t, "trade_id") != null && Json.S(m, "trade") != G(t, "trade_id")) why = "for another trade";
            else if (rule[1] != "" && G(t, "side") != rule[1]) why = "not for the " + G(t, "side");
            else if (rule[2] != "" && Array.IndexOf(rule[2].Split(' '), State(t)) < 0)
            {
                if (rumor != null && Array.IndexOf(rule[3].Split(' '), State(t)) >= 0)
                {
                    var d = Json.List(t, "deferred").Cast<object>().ToList();
                    if (d.Count < 32) { d.Add(rumor); t["deferred"] = d; }
                    LogT(t, "'" + typ + "' came early (state " + State(t) + "), kept for later");
                    return false;
                }
                why = "out of place in state " + State(t);
            }
            else if (rule[2] == "" && Array.IndexOf(FinalStates, State(t)) >= 0) why = "trade is finished";
            else if ((typ == "p1" || typ == "p2" || typ == "p3") && t.ContainsKey("peer_" + typ)) why = "already received";
            else if (typ == "arb_commit" && t.ContainsKey("arb_commit")) why = "already received";
            if (why == null) return true;
            LogT(t, "ignored '" + typ + "' from " + (author ?? "?").PadRight(8).Substring(0, 8) + "…: " + why);
            return false;
        }

        void ArbiterHandle(string author, Dictionary<string, object> m)
        {
            var typ = Json.S(m, "t");
            if (typ == "arb_setup" && (ProtoOf(m) != "escrow" || !Protocols.Supported(ProtoOf(m), PvOf(m))))
            { Info("arb_setup for protocol " + ProtoOf(m) + " v" + PvOf(m) + ": arbitrators serve escrow trades only, ignored"); return; }
            var tid = typ == "arb_setup" ? Protocols.TradeId(Json.S(m, "offer"), Json.S(m, "nonce_m") ?? "", Json.S(m, "nonce_t") ?? "", ProtoOf(m), PvOf(m)) : Json.S(m, "trade");
            if (tid == null || (typ == "arb_setup" && tid != Json.S(m, "trade"))) return;
            var t = Load(tid);
            if (typ == "arb_setup")
            {
                var mine = Nostr.PubKey(S.NostrSk);
                if (!Arbiters().Any(a => Json.S(a, "nostr") == mine) || Json.S(PickArbiter(tid), "nostr") != mine) return;
                if (t == null)
                {
                    if (S.Net == "main")
                    {
                        var a = Amounts.Parse(Json.S(m, "amount"), "BCN");
                        long since = Nostr.Now() - 86400;
                        if (a == null || a.Value > MainMaxBcn || Trades().Count(x => G(x, "role") == "arbiter" && Json.Long(x, "created") > since) >= MainMaxPerDay)
                        { Info("arb_setup for " + tid.Substring(0, 8) + " (" + Json.S(m, "amount") + " BCN): over the main network limits, ignored"); return; }
                    }
                    t = M("key", tid, "role", "arbiter", "trade_id", tid, "offer_id", Json.S(m, "offer"), "parties", new List<object>(),
                        "seller_esc", Json.S(m, "seller_esc"), "buyer_esc", Json.S(m, "buyer_esc"), "amount", Json.S(m, "amount"),
                        "coin", Json.S(m, "coin"), "state", "WATCHING", "created", Nostr.Now());
                    t["shares"] = new Dictionary<string, object> {
                        { "SA", Esc("share", tid, S.EscrowSk, Json.S(m, "seller_esc")) },
                        { "BA", Esc("share", tid, S.EscrowSk, Json.S(m, "buyer_esc")) } };
                    LogT(t, "new trade " + tid.Substring(0, 12) + " " + Json.S(m, "amount") + " BCN for " + Json.S(m, "coin"));
                }
                if (Json.S(m, "seller_esc") != G(t, "seller_esc") || Json.S(m, "buyer_esc") != G(t, "buyer_esc")) { t["conflict"] = true; LogT(t, "WARNING: parties sent different escrow keys"); }
                // each party says its side once; a side already held by another key is refused, so a party
                // cannot later file a dispute in the other side's name (who gets the key share depends on it)
                var sides = Json.Obj(t, "sides") ?? new Dictionary<string, object>();
                var side = Json.S(m, "side");
                if (side != null)
                {
                    if (side != "seller" && side != "buyer") return;
                    var holder = Json.S(sides, side);
                    var other = Json.S(sides, side == "seller" ? "buyer" : "seller");
                    if ((holder != null && holder != author) || other == author)
                    { t["conflict"] = true; LogT(t, "WARNING: " + author.Substring(0, 8) + "… claims the " + side + " side, already taken: ignored"); Save(t); return; }
                    sides[side] = author; t["sides"] = sides;
                }
                var parties = Json.List(t, "parties").Cast<object>().ToList();
                if (!parties.Contains(author) && parties.Count < 2) parties.Add(author);
                t["parties"] = parties;
                if (parties.Contains(author))
                    Send(t, author, M("t", "arb_commit", "C_SA", Share(t, "SA", "commitment"), "C_BA", Share(t, "BA", "commitment")), S.NostrSk);
            }
            else if (typ == "dispute" && t != null && Json.List(t, "parties").Cast<object>().Contains(author))
            {
                // the side is the one this key registered with; a claimed side counts only for an old client
                // that registered none, and only if that side is still free
                var sides = Json.Obj(t, "sides") ?? new Dictionary<string, object>();
                string side = sides.Where(kv => (string)kv.Value == author).Select(kv => kv.Key).FirstOrDefault();
                if (side == null)
                {
                    side = Json.S(m, "side");
                    if ((side != "seller" && side != "buyer") || (Json.S(sides, side) != null && Json.S(sides, side) != author)) { LogT(t, "ignored a dispute whose side does not match the sender"); Save(t); return; }
                }
                m["side"] = side;
                t["state"] = "DISPUTE";
                var by = Json.Obj(t, "by_side") ?? new Dictionary<string, object>();
                by[side] = author; t["by_side"] = by;
                var ds = Json.List(t, "disputes").Cast<object>().ToList();
                ds.Add(M("from", author, "side", Json.S(m, "side"), "reason", Json.S(m, "reason"), "xtxid", Json.S(m, "xtxid"))); t["disputes"] = ds;
                LogT(t, "DISPUTE from " + Json.S(m, "side") + ": " + Json.S(m, "reason") + " (x tx: " + Json.S(m, "xtxid") + ")");
            }
            else return;
            Save(t);
        }

        // ------------------------------------------------------------ public operations (call from a background thread)
        HashSet<string> Seen()
        {
            var p = Path.Combine(S.DataDir, "seen.json");
            try { return new HashSet<string>(Json.List(new Dictionary<string, object> { { "a", Json.Parse(File.ReadAllText(p)) } }, "a").Cast<object>().Select(x => (string)x)); }
            catch { return new HashSet<string>(); }
        }

        DateTime lastClock = DateTime.MinValue;

        public void Sync()
        {
            using (Gate())
            {
                if ((DateTime.UtcNow - lastClock).TotalMinutes >= 5) { lastClock = DateTime.UtcNow; CheckClock(); }
                var keys = new Dictionary<string, string> { { Nostr.PubKey(S.NostrSk), S.NostrSk } };
                // A gift wrap carries a time up to 2 days before it was sent (NIP-59), so the search starts 2 days before
                // the oldest open trade began: a computer that was off for days still finds every message (at most 30 days)
                long since = Nostr.Now() - 3 * 86400;
                foreach (var t in Trades())
                    if (t.ContainsKey("nostr_sk") && Array.IndexOf(new[] { "DONE", "CLOSED", "ABORTED", "LOST", "EXPIRED" }, State(t)) < 0)
                    {
                        keys[Nostr.PubKey(G(t, "nostr_sk"))] = G(t, "nostr_sk");
                        var c = Json.Long(t, "created"); if (c > 0) since = Math.Min(since, c - 2 * 86400 - 3600);
                    }
                since = Math.Max(since, Nostr.Now() - 30 * 86400);
                var seen = Seen();
                var evs = Nostr.QueryAll(S.Relays, M("kinds", new object[] { 1059 }, "#p", keys.Keys.Cast<object>().ToArray(), "since", since));
                var rumors = new List<Tuple<string, Dictionary<string, object>, string>>();
                foreach (var ev in evs)
                {
                    var id = (string)ev["id"];
                    if (!seen.Add(id)) continue;
                    string sk;
                    if (!keys.TryGetValue(Nostr.Tag(ev, "p") ?? "", out sk)) continue;
                    try { rumors.Add(Tuple.Create(sk, Nostr.GiftUnwrap(sk, ev), id)); } catch { }
                }
                File.WriteAllText(Path.Combine(S.DataDir, "seen.json"), Json.Write(seen.OrderBy(x => x).ToArray()));
                // a message whose handling failed (most often: the answer found no relay) is taken again at the next
                // sync; before, a take answered while the relay was down was lost and the offer stayed open for nobody
                // and the later messages to the same key wait with it, so the order holds
                bool retry = false; var held = new HashSet<string>();
                foreach (var r in rumors.OrderBy(x => Json.Long(x.Item2, "created_at")))
                {
                    if (held.Contains(r.Item1)) { seen.Remove(r.Item3); continue; }
                    try { Handle(r.Item1, r.Item2); }
                    catch (Exception ex)
                    {   // only a failure of the network is tried again, never a broken message (it would fail forever)
                        bool net = ex.Message.Contains("no relay accepted") || ex is WebException || ex is IOException || ex is System.Net.Sockets.SocketException;
                        Info("message: " + ex.Message + (net ? " (will try again)" : ""));
                        if (net) { seen.Remove(r.Item3); retry = true; held.Add(r.Item1); }
                    }
                }
                if (retry) File.WriteAllText(Path.Combine(S.DataDir, "seen.json"), Json.Write(seen.OrderBy(x => x).ToArray()));
                foreach (var t in Trades())
                {
                    if (G(t, "role") == "arbiter") continue;
                    if (t.ContainsKey("outbox")) Flush(t);
                    Repeat(t);
                    // an offer nobody took in 24 hours (its "expiration" tag) is over: nobody sees it, a late take is refused
                    if (State(t) == "OFFER" && Json.Long(t, "created") > 0 && Nostr.Now() > Json.Long(t, "created") + 86400 + 600) { t["state"] = "EXPIRED"; LogT(t, "offer expired: nobody took it in 24 hours"); Save(t); continue; }
                    if (ProtoOf(t) == "swap")
                    {   // BasicSwap runs the swap; keep the last error instead of logging it every 6 s
                        try { SwapAdvance(t); t.Remove("bsx_error"); } catch (Exception ex) { t["bsx_error"] = ex.Message; }
                        Save(t); continue;
                    }
                    try { Advance(t); } catch (Exception ex) { LogT(t, "error: " + ex.Message); }
                    Save(t);
                }
                // messages that came early: try them again now that Advance may have moved the trade on
                foreach (var t in Trades())
                {
                    var d = Json.List(t, "deferred").Cast<object>().Select(Json.Obj).Where(x => x != null).ToList();
                    if (d.Count == 0 || !t.ContainsKey("nostr_sk")) continue;
                    t.Remove("deferred"); Save(t);
                    foreach (var r in d)
                        try { Handle(G(t, "nostr_sk"), r); } catch (Exception ex) { Info("message: " + ex.Message); }
                }
            }
        }

        public class Offer
        {
            public string Id, Side, Coin, Amount, Total, Maker, Created, Proto, Bsx; public int Pv;
            public Dictionary<string, object> Ev; public bool Mine;
            public bool Supported { get { return Protocols.Supported(Proto, Pv); } }
        }

        public List<Offer> Offers()
        {
            var evs = Nostr.QueryAll(S.Relays, M("kinds", new object[] { KOffer }, "#y", new object[] { AppTag }, "#network", new object[] { S.Net }));
            var mine = new HashSet<string>(Trades().Where(t => G(t, "role") == "maker").Select(t => Nostr.PubKey(G(t, "nostr_sk"))));
            var now = Nostr.Now();
            var r = new List<Offer>();
            foreach (var e in evs)
            {
                var o = OfferTags(e);
                string s, exp;
                if (!o.TryGetValue("s", out s) || s != "pending") continue;
                if (o.TryGetValue("expiration", out exp) && long.Parse(exp, CultureInfo.InvariantCulture) < now) continue;
                string proto, pv, bsx;
                proto = o.TryGetValue("proto", out proto) ? proto : "escrow";
                // escrow offers commit to the maker nonce ("mc"); swap offers point at a BasicSwap offer ("bsx")
                if (!o.ContainsKey("d") || !o.ContainsKey("amt") || !o.ContainsKey("fa") || !o.ContainsKey("f") || !o.ContainsKey("k")
                    || (proto != "swap" && !o.ContainsKey("mc"))) continue;
                // "1000,5" and the like would be read differently by different programs: such offers are not shown
                if (Amounts.Parse(o["amt"], "BCN") == null || Amounts.Parse(o["fa"], o["f"]) == null) continue;
                r.Add(new Offer { Id = o["d"], Side = o["k"], Coin = o["f"], Amount = o["amt"], Total = o["fa"], Maker = (string)e["pubkey"], Ev = e,
                    Mine = mine.Contains((string)e["pubkey"]), Proto = proto, Pv = Protocols.ParsePv(o.TryGetValue("pv", out pv) ? pv : null),
                    Bsx = o.TryGetValue("bsx", out bsx) ? bsx : null });
            }
            return r;
        }

        static Dictionary<string, object> NewTradeKeys(Engine e)
        {
            var k = e.Esc("keygen");
            return M("nostr_sk", Nostr.NewSecret(), "esc_sk", Json.S(k, "secret"), "esc_pub", Json.S(k, "public"));
        }

        public string CreateOffer(string side, string amount, string coin, string total, string xaddr, string proto = "escrow")
        {
            using (Gate())
            {
                NeedClock();
                CheckAmounts(amount, coin, total);
                CheckMainLimits(amount);
                var p = Protocols.Get(proto);
                if (p == null || !p.Available) throw new Exception("trade protocol '" + proto + "' is not available yet");
                if (p.Id == "swap") return CreateSwapOffer(side, amount, coin, total);
                if (side == "sell") xaddr = PayTo(xaddr, coin);
                var offerId = Nostr.Hex(Nostr.Random(16)); var nonceM = Nostr.Hex(Nostr.Random(32));
                var pv = p.Current.ToString(CultureInfo.InvariantCulture);
                var tags = new List<string[]> {
                    new[] {"d", offerId}, new[] {"k", side}, new[] {"f", coin}, new[] {"s", "pending"}, new[] {"amt", amount}, new[] {"fa", total},
                    new[] {"pm", coin}, new[] {"network", S.Net}, new[] {"layer", "onchain"}, new[] {"y", AppTag}, new[] {"z", "order"},
                    new[] {"proto", p.Id}, new[] {"pv", pv},
                    new[] {"mc", Nostr.Hex(Nostr.Sha256(Nostr.FromHex(nonceM)))}, new[] {"expiration", (Nostr.Now() + 86400).ToString(CultureInfo.InvariantCulture)} };
                var t = NewTradeKeys(this);
                foreach (var kv in M("key", offerId, "offer_id", offerId, "role", "maker", "side", side == "sell" ? "seller" : "buyer", "amount", amount,
                    "coin", coin, "total", total, "xaddr", xaddr, "nonce_m", nonceM, "offer_tags", tags, "state", "OFFER", "created", Nostr.Now(),
                    "proto", p.Id, "pv", (long)p.Current)) t[kv.Key] = kv.Value;
                var ev = Nostr.MakeEvent(G(t, "nostr_sk"), KOffer, "", tags);
                if (Nostr.Publish(S.Relays, ev) == 0) throw new Exception("no relay accepted the offer");
                Save(t);
                return offerId;
            }
        }

        public string Take(Offer o, string xaddr)
        {
            using (Gate())
            {
                NeedClock();
                if (!o.Supported) throw new Exception("this offer uses trade protocol " + o.Proto + " v" + o.Pv + ", not supported by this client yet");
                CheckAmounts(o.Amount, o.Coin, o.Total);
                CheckMainLimits(o.Amount);
                if (o.Proto == "swap") return TakeSwap(o);
                var side = o.Side == "sell" ? "buyer" : "seller";
                if (side == "seller") xaddr = PayTo(xaddr, o.Coin);
                var tags = OfferTags(o.Ev);
                var t = NewTradeKeys(this);
                foreach (var kv in M("key", o.Id, "offer_id", o.Id, "role", "taker", "side", side, "amount", o.Amount, "coin", o.Coin, "total", o.Total,
                    "peer_pk", o.Maker, "nonce_m_commit", tags["mc"], "nonce_t", Nostr.Hex(Nostr.Random(32)), "xaddr", side == "seller" ? xaddr : null,
                    "state", "TAKING", "created", Nostr.Now(), "proto", o.Proto, "pv", (long)o.Pv)) t[kv.Key] = kv.Value;
                Send(t, o.Maker, M("t", "take", "nonce_t", G(t, "nonce_t"), "esc_pub", G(t, "esc_pub"), "xaddr", G(t, "xaddr"),
                    "proto", o.Proto, "pv", (long)o.Pv));
                Save(t);
                return o.Id;
            }
        }

        void Need(Dictionary<string, object> t, string side, params string[] states)
        {
            if (Array.IndexOf(states, State(t)) < 0) throw new Exception("trade is " + State(t));
            if (side != null && G(t, "side") != side) throw new Exception("only the " + side + " can do this");
        }

        public void Deposit(string key)
        {
            using (Gate())
            {
                var t = Load(key); Need(t, "seller", "READY");
                var src = MyAddress();
                var tx = Json.Obj(Rpc(S.Walletd, "create_transaction", M(
                    "transaction", M("transfers", new object[] { M("address", G(t, "address"), "amount", ToAtomic(G(t, "amount"))) }, "anonymity", Anonymity),
                    "spend_addresses", new object[] { src }, "change_address", src)));
                // saved as locked BEFORE the coins go: a crash or a dead relay must never offer the deposit a second time
                t["deposit_tx"] = Json.S(Json.Obj(tx, "transaction"), "hash"); t["deposit_fee"] = Json.Long(Json.Obj(tx, "transaction"), "fee");
                t["state"] = "LOCKED"; Save(t);
                try { Rpc(S.Walletd, "send_transaction", M("binary_transaction", Json.S(tx, "binary_transaction"))); }
                catch (Exception ex)
                {
                    var we = ex as WebException;
                    if (we != null && we.Status != WebExceptionStatus.ConnectFailure)
                    {   // no answer: it may have been sent; stay locked, the buyer's view of the escrow decides
                        LogT(t, "deposit " + G(t, "deposit_tx") + ": no answer from walletd, it may or may not have been sent; check the wallet"); Save(t); throw;
                    }
                    t.Remove("deposit_tx"); t.Remove("deposit_fee"); t["state"] = "READY"; t["last_state"] = "READY";
                    var tm = Json.Obj(t, "times"); if (tm != null) tm.Remove("LOCKED");
                    Save(t); throw;
                }
                LogT(t, "deposited " + G(t, "amount") + " BCN to escrow, tx " + G(t, "deposit_tx"));
                SendQ(t, G(t, "peer_pk"), M("t", "locked", "txid", G(t, "deposit_tx")));
            }
        }

        public void Paid(string key, string xtxid)
        {
            using (Gate())
            {
                var t = Load(key); Need(t, "buyer", "FUNDED");
                t["xtxid"] = xtxid; t["state"] = "PAID";
                LogT(t, "told seller: " + G(t, "coin") + " sent, tx " + xtxid);
                SendQ(t, G(t, "peer_pk"), M("t", "paid", "xtxid", xtxid));
            }
        }

        public void Release(string key)
        {
            using (Gate())
            {
                var t = Load(key); Need(t, "seller", "PAID", "FUNDED", "LOCKED", "DISPUTE");
                t["state"] = "RELEASED"; LogT(t, "released: buyer can now claim the BCN");
                SendQ(t, G(t, "peer_pk"), M("t", "release", "share", Share(t, "SA")));
            }
        }

        public void Cancel(string key)
        {
            using (Gate())
            {
                var t = Load(key); Need(t, "buyer", "READY", "LOCKED", "FUNDED", "DISPUTE");
                t["state"] = "CANCELLED"; LogT(t, "cancelled: seller can take the BCN back");
                SendQ(t, G(t, "peer_pk"), M("t", "cancel", "share", Share(t, "BA")));
            }
        }

        // The maker takes back an offer nobody has taken: the Nostr offer is replaced by one with status "canceled"
        // (it drops out of every list), a swap offer is revoked in BasicSwap too. Missing until 03.12.2026: an offer
        // could only run out after 24 hours. A take that arrives later is ignored (the trade is no longer OFFER).
        public void WithdrawOffer(string key)
        {
            using (Gate())
            {
                var t = Load(key);
                if (G(t, "role") != "maker") throw new Exception("only your own offer can be withdrawn");
                var st = G(t, "state");
                if (st != "OFFER" && st != "SWAP_OFFER") throw new Exception("the offer has been taken already");
                if (st == "SWAP_OFFER")
                {
                    var bsx = Bsx();
                    if (bsx.BidsForOffer(G(t, "bsx_offer")).Any()) throw new Exception("the offer has been taken already");
                    bsx.Call("revokeoffer/" + G(t, "bsx_offer"));
                }
                var tags = Json.List(t, "offer_tags").Cast<object>().Select(x => ((IEnumerable)x).Cast<object>().Select(y => (string)y).ToArray())
                    .Select(x => x[0] == "s" ? new[] { "s", "canceled" } : x).ToList();
                Nostr.Publish(S.Relays, Nostr.MakeEvent(G(t, "nostr_sk"), KOffer, "", tags));
                t["state"] = "WITHDRAWN"; LogT(t, "offer withdrawn: no longer listed" + (st == "SWAP_OFFER" ? ", BasicSwap offer revoked" : ""));
                Save(t);
            }
        }

        public void Dispute(string key, string reason)
        {
            using (Gate())
            {
                var t = Load(key); Need(t, null, "LOCKED", "FUNDED", "PAID", "RELEASED");
                var msg = M("t", "dispute", "side", G(t, "side"), "reason", reason, "xtxid", G(t, "xtxid"));
                t["state"] = "DISPUTE"; LogT(t, "dispute sent to arbitrator " + Json.S(Json.Obj(t, "arb"), "name"));
                SendQ(t, Json.S(Json.Obj(t, "arb"), "nostr"), msg);
                SendQ(t, G(t, "peer_pk"), M("t", "dispute", "side", G(t, "side"), "reason", reason, "xtxid", G(t, "xtxid")));
            }
        }

        public void Resolve(string key, string winner, string note)
        {
            using (Gate())
            {
                var t = Load(key);
                if (G(t, "role") != "arbiter") throw new Exception("not an arbitrated trade");
                Need(t, null, "DISPUTE");
                var parties = Json.List(t, "parties").Cast<object>().Select(x => (string)x).ToList();
                if (parties.Count != 2) throw new Exception("trade has " + parties.Count + " known parties");
                var by = Json.Obj(t, "by_side") ?? new Dictionary<string, object>();
                var loserSide = winner == "seller" ? "buyer" : "seller";
                // registered sides first (arb_setup), then the sides of the disputes
                var sides = Json.Obj(t, "sides") ?? new Dictionary<string, object>();
                var win = Json.S(sides, winner) ?? Json.S(by, winner); var lose = Json.S(sides, loserSide) ?? Json.S(by, loserSide);
                if (win == null) win = parties.First(p => p != lose);
                if (lose == null) lose = parties.First(p => p != win);
                var pair = winner == "seller" ? "BA" : "SA";
                Send(t, win, M("t", "arb_share", "pair", pair, "share", Share(t, pair)), S.NostrSk);
                Send(t, lose, M("t", "resolved", "winner", winner, "note", note ?? ""), S.NostrSk);
                t["state"] = "RESOLVED"; t["winner"] = winner; LogT(t, "resolved for the " + winner); Save(t);
            }
        }

        public void Claim(string key)
        {
            using (Gate())
            {
                var t = Load(key); Need(t, null, "CLAIMABLE");
                var s = FullSecret(t);
                if (Json.S(s, "sH") != G(t, "sH")) throw new Exception("shares do not rebuild the escrow key");
                var dst = MyAddress();
                string hash; long spend, fee;
                using (var w = new EscrowWallet(this, t, "full", Json.S(Esc("import-full", G(t, "view_seed"), Json.S(s, "secret")), "import")))
                {
                    var b = w.Balance(); spend = b[0];
                    if (spend == 0) throw new Exception("escrow has no spendable BCN yet (pending " + Bcn(b[1]) + ")");
                    var tx = Json.Obj(Rpc(w.Url, "create_transaction", M(
                        "transaction", M("transfers", new object[] { M("address", dst, "amount", spend) }, "anonymity", Anonymity),
                        "spend_addresses", new object[] { G(t, "address") }, "change_address", G(t, "address"), "subtract_fee_from_amount", true)));
                    Rpc(w.Url, "send_transaction", M("binary_transaction", Json.S(tx, "binary_transaction")));
                    hash = Json.S(Json.Obj(tx, "transaction"), "hash"); fee = Json.Long(Json.Obj(tx, "transaction"), "fee");
                }
                t["claim_tx"] = hash; t["claim_to"] = dst; t["claim_amount"] = spend; t["claim_fee"] = fee; t["state"] = "DONE";
                LogT(t, "swept " + Bcn(spend) + " BCN (minus fee) to your wallet, tx " + hash);
                SendQ(t, G(t, "peer_pk"), M("t", "claimed", "txid", hash));
            }
        }

        public void SendChat(string key, string text)
        {
            using (Gate())
            {
                var t = Load(key);
                Nostr.Publish(S.Relays, Nostr.GiftWrap(G(t, "nostr_sk"), G(t, "peer_pk"), KChat, text, new List<string[]> { new[] { "p", G(t, "peer_pk") } }));
                var chat = Json.List(t, "chat").Cast<object>().ToList();
                chat.Add(M("in", false, "text", text, "at", Nostr.Now()));
                t["chat"] = chat; Save(t);
            }
        }
    }
}

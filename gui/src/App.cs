using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Markup;

[assembly: AssemblyTitle("BCN P2P")]
[assembly: AssemblyProduct("BCN P2P")]
[assembly: AssemblyDescription("Peer-to-peer exchange BCN <-> other crypto: 2-of-3 escrow with an elected arbitrator, Nostr relays, no fee")]
[assembly: AssemblyCompany("Bytecoin Community")]
[assembly: AssemblyCopyright("Bytecoin Community, LGPL-3.0")]
[assembly: AssemblyVersion("0.1.1.0")]
[assembly: AssemblyFileVersion("0.1.1.0")]
#if MAINNET
[assembly: AssemblyInformationalVersion("0.1.1-main")]
#else
[assembly: AssemblyInformationalVersion("0.1.1-test")]
#endif

namespace BcnP2P
{
    public static class App
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
#if MAINNET
        public const string Version = "0.1.1-main";
#else
        public const string Version = "0.1.1-test";
#endif
        public const string SiteUrl = "https://bytecoin.community";

        // the community site in the UI language (same as BCN Wallet)
        public static string SiteLang
        {
            get { return L.Code == "en" ? SiteUrl + "/" : SiteUrl + "/" + L.Code + "/"; }
        }

        [STAThread]
        public static int Main(string[] args)
        {
            ForceUtf8Stdin();
            // .NET Framework exes built without a target framework default to old TLS: nodes and relays need 1.2
            System.Net.ServicePointManager.SecurityProtocol = System.Net.SecurityProtocolType.Tls12;
            string dir = null;
            for (int i = 0; i + 1 < args.Length; i++) if (args[i] == "--data") dir = args[i + 1];
            if (Array.IndexOf(args, "--selftest") >= 0)
            {
                var r = Nostr.SelfTest();
                File.WriteAllText(Path.Combine(Path.GetTempPath(), "bcnp2p-selftest.txt"), r ?? "OK");
                return r == null ? 0 : 1;
            }
            var settings = Settings.Load(dir);
            int ei = Array.IndexOf(args, "--engine");
            if (ei >= 0) return EngineCli(settings, args, ei + 1);
            L.Set(settings.Language);
            bool created;
            using (var mutex = new Mutex(true, "Local\\BcnP2P-window-" + Settings.DataKey(settings.DataDir), out created))
            {
                if (!created)
                {
                    // the window that is already open comes to the front; the message only when it cannot be found
                    var me = System.Diagnostics.Process.GetCurrentProcess();
                    var other = System.Diagnostics.Process.GetProcessesByName(me.ProcessName).FirstOrDefault(p => p.Id != me.Id && p.MainWindowHandle != IntPtr.Zero);
                    if (other != null) { ShowWindow(other.MainWindowHandle, 9); SetForegroundWindow(other.MainWindowHandle); return 0; }
                    MessageBox.Show(L.T("app.running"), "BCN P2P", MessageBoxButton.OK, MessageBoxImage.Information); return 0;
                }
                var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                app.DispatcherUnhandledException += (s, e) =>
                {
                    WriteCrash(settings, e.Exception);
                    MessageBox.Show(e.Exception.Message, "BCN P2P", MessageBoxButton.OK, MessageBoxImage.Error);
                    e.Handled = true;
                };
                using (var st = Assembly.GetExecutingAssembly().GetManifestResourceStream("BcnP2P.Styles.xaml"))
                    app.Resources.MergedDictionaries.Add((ResourceDictionary)XamlReader.Load(st));
                Theme.Apply(settings.Theme);
                var w = new MainWindow(settings);
                app.MainWindow = w;
                w.Show();
                return app.Run();
            }
        }

        // see BCN Wallet: walletd reads the password from stdin; no BOM, UTF-8
        static void ForceUtf8Stdin()
        {
            var utf8 = new UTF8Encoding(false);
            try { Console.InputEncoding = utf8; return; } catch { }
            foreach (var name in new[] { "_inputEncoding", "inputEncoding" })
            {
                try
                {
                    var f = typeof(Console).GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
                    if (f != null) { f.SetValue(null, utf8); return; }
                }
                catch { }
            }
        }

        // Headless engine commands for tests: BCNP2P.exe --data DIR --engine <cmd> [args]; output to stdout.
        //   setup RELAY NODE WALLETD BIN ARBITERS | bsx URL | whoami | sync | offers | take OFFER [XADDR] | offer SIDE AMOUNT COIN TOTAL [XADDR|-] [PROTO]
        //   deposit|release|cancel|claim KEY | paid KEY TX | dispute KEY REASON | resolve KEY WINNER | chat KEY TEXT | status
        static int EngineCli(Settings s, string[] args, int i)
        {
            var e = new Engine(s);
            e.Log += (k, m) => Console.WriteLine("  [" + (k.Length > 8 ? k.Substring(0, 8) : k) + "] " + m);
            e.Chat += (k, m) => Console.WriteLine("  [chat " + k.Substring(0, 8) + "] " + m);
            Func<int, string> a = n => i + n < args.Length ? args[i + n] : null;
            Func<string, string> key = p => { var t = e.Trades().FirstOrDefault(x => Json.S(x, "key").StartsWith(p)); if (t == null) throw new Exception("no trade " + p); return Json.S(t, "key"); };
            // no engine command may hang for ever: after the limit the stack goes to crash.log and the command ends
            int lim; if (!int.TryParse(Environment.GetEnvironmentVariable("BCNP2P_ENGINE_LIMIT_MIN"), out lim) || lim <= 0) lim = 15;
            using (Watchdog.Watch("engine command '" + string.Join(" ", args.Skip(i)) + "'", TimeSpan.FromMinutes(lim), s.DataDir,
                m => { Console.WriteLine("error: " + m.Replace(Environment.NewLine, " | ")); Console.Out.Flush(); Environment.Exit(3); }))
            try
            {
                if (string.IsNullOrEmpty(s.EscrowSk) && a(0) != "setup" && File.Exists(Path.Combine(s.BinDir, "bcn-escrow.exe")))
                e.EnsureEscrowKey();
                switch (a(0))
                {
                    case "setup":
                        s.Relays = new System.Collections.Generic.List<string> { a(1) }; s.Node = a(2); s.Walletd = a(3); s.BinDir = a(4); s.ArbitersFile = a(5); s.Save();
                        Console.WriteLine("ok"); break;
                    case "bsx": s.BasicSwapUrl = a(1) ?? ""; s.Save(); Console.WriteLine("basicswap " + s.BasicSwapUrl); break;
                    case "whoami": Console.WriteLine(Json.Write(new System.Collections.Generic.Dictionary<string, object> { { "nostr", Nostr.PubKey(s.NostrSk) }, { "escrow", s.EscrowPub } })); break;
                    case "sync": e.Sync(); break;
                    // the BasicSwap of this archive (BsxLocal): what the app checks, and its start as on app launch
                    case "bsx-status": Console.WriteLine("available " + BsxLocal.Available + ", prepared " + BsxLocal.Prepared + ", in use " + BsxLocal.InUse(s) + ", running " + BsxLocal.Running()); break;
                    case "bsx-start": Console.WriteLine("started " + BsxLocal.Start()); break;
                    // bsx-withdraw COIN ADDRESS AMOUNT|all
                    case "bsx-withdraw": Console.WriteLine("txid " + e.SwapWithdraw(a(1), a(2), a(3) == "all" ? null : a(3))); break;
                    case "clock": Console.WriteLine("skew " + e.CheckClock()); break;
                    case "stall": Thread.Sleep(int.Parse(a(1)) * 1000); break;   // TEST ONLY: proves the watchdog
                    case "offers":
                        foreach (var o in e.Offers())
                            Console.WriteLine(o.Id + "  " + o.Side + " " + o.Amount + " BCN for " + o.Total + " " + o.Coin +
                                "  [" + o.Proto + " v" + o.Pv + (o.Supported ? "" : " (not supported yet)") + "]");
                        break;
                    case "take": { var o = e.Offers().First(x => x.Id.StartsWith(a(1))); Console.WriteLine("take sent " + e.Take(o, a(2))); break; }
                    // test only (limits_test.ps1): take-test SIDE AMOUNT COIN TOTAL [PROTO] runs Take on an offer made up here,
                    // without relays: the limits are checked before anything goes out (it stops later, at the network)
                    case "take-test":
                    {
                        var proto = a(5) ?? "escrow"; var pr = Protocols.Get(proto);
                        var o = new Engine.Offer { Id = "test", Side = a(1), Amount = a(2), Coin = a(3), Total = a(4), Proto = proto, Pv = pr.Versions[pr.Versions.Length - 1],
                            Bsx = proto == "swap" ? "00" : null, Maker = new string('0', 64), Ev = new System.Collections.Generic.Dictionary<string, object> { { "tags", new System.Collections.Generic.List<object>() } } };
                        Console.WriteLine("take sent " + e.Take(o, "bc1qtest")); break;
                    }
                    // offer SIDE AMOUNT COIN TOTAL [XADDR|-] [PROTO]
                    case "offer": Console.WriteLine("offer " + e.CreateOffer(a(1), a(2), a(3), a(4), a(5) == "-" ? null : a(5), a(6) ?? "escrow") + ":"); break;
                    case "deposit": e.Deposit(key(a(1))); break;
                    case "release": e.Release(key(a(1))); break;
                    case "cancel": e.Cancel(key(a(1))); break;
                    case "withdraw": e.WithdrawOffer(key(a(1))); Console.WriteLine("withdrawn"); break;
                    case "claim": e.Claim(key(a(1))); break;
                    case "paid": e.Paid(key(a(1)), a(2)); break;
                    case "dispute": e.Dispute(key(a(1)), a(2)); break;
                    case "resolve": e.Resolve(key(a(1)), a(2), "gui"); break;
                    case "chat": e.SendChat(key(a(1)), a(2)); break;
                    case "market":
                        {
                            var md = Market.Fetch();
                            Console.WriteLine("reference " + Market.Price(md.Ref) + " USDT (" + md.RefMethod + ", " + md.RefMarkets + " markets" + (md.Indicative ? ", indicative" : "") + ")"
                                + "  vol24 " + Market.Usd(md.Vol24) + "  vol7 " + Market.Usd(md.Vol7));
                            foreach (var r in md.Rows)
                                Console.WriteLine("  " + r.Exchange + " " + r.Pair + "  " + Market.Price(r.PriceUsdt) + " USDT  dev " + (r.DevPct != null ? r.DevPct.Value.ToString("+0.0;-0.0", CultureInfo.InvariantCulture) : "-") + "%"
                                    + "  spread " + (r.SpreadPct != null ? r.SpreadPct.Value.ToString("0", CultureInfo.InvariantCulture) : "-") + "%  vol7 " + Market.Usd(r.Vol7Usdt) + "  last trade " + r.LastTrade + (r.Active ? "" : "  idle"));
                            Console.WriteLine("  CoinGecko " + Market.Price(md.CgPrice) + " USD  dev " + (md.CgDevPct != null ? md.CgDevPct.Value.ToString("+0.0;-0.0", CultureInfo.InvariantCulture) : "-") + "%  chart points " + md.Chart.Count);
                            Console.WriteLine("  coins USD: " + string.Join(", ", md.CoinUsd.Select(kv => kv.Key + "=" + kv.Value.ToString(CultureInfo.InvariantCulture))));
                            foreach (var e2 in md.Errors) Console.WriteLine("  error: " + e2);
                            break;
                        }
                    case "status":
                        foreach (var t in e.Trades())
                            Console.WriteLine(Json.S(t, "key").Substring(0, 12) + "  " + Json.S(t, "role") + " " + Json.S(t, "side") + " " + Json.S(t, "state") + " " + Json.S(t, "amount") + " BCN " + Json.S(t, "address"));
                        break;
                    default: Console.WriteLine("unknown command"); return 2;
                }
                return 0;
            }
            catch (Exception ex) { Console.WriteLine("error: " + ex.Message); return 1; }
        }

        static void WriteCrash(Settings s, Exception ex)
        {
            try { File.AppendAllText(Path.Combine(s.DataDir, "crash.log"), DateTime.Now.ToString("u") + " " + ex + Environment.NewLine, Encoding.UTF8); } catch { }
        }
    }
}

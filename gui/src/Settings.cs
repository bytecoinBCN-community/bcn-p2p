using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace BcnP2P
{
    // settings.json in the data folder: %APPDATA%\BCN P2P, or .\data next to the exe (portable mode).
    public class Settings
    {
        public string DataDir;
        public string NostrSk, EscrowSk, EscrowPub;
        public List<string> Relays = new List<string>();
        public string Net = "test";
        public string Walletd = "http://127.0.0.1:8070";
        public string Node = "127.0.0.1:8081";
        public string BinDir;
        public string ArbitersFile;
        public string Theme = "system";
        public string Language = "system";
        public string Name = "";
        public bool ShowMarket = true;  // BCN rate from HitBTC + CoinGecko (requests from this computer)
        public string BasicSwapUrl = "";
        public string OfferFilter = "";   // offers page: buy|sell|escrow|swap|coin ("1|1|1|1|all")  // e.g. http://127.0.0.1:12700; empty = swaps off

#if MAINNET
        // build.ps1 -Main: the main network only; no test network, test wallet or faucet in this build
        public const bool MainOnly = true;
#else
        public const bool MainOnly = false;
#endif
        public const string MainRelay = "wss://p2p.bytecoin.community/relay", MainNode = "https://node.bytecoin.community:443", MainWalletd = BcnWalletLink.Name;   // the wallet open in BCN Wallet (it must allow BCN P2P)

        public const string StandRelay = "wss://p2p-test.bytecoin.community/relay", StandNode = "https://p2p-test.bytecoin.community:443",
            StandFaucet = "https://p2p-test.bytecoin.community/faucet", StandWalletd = "http://127.0.0.1:18070";

        public static string DefaultDir
        {
            get
            {
                var portable = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");
                return Directory.Exists(portable) ? portable : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), MainOnly ? "BCN P2P Main" : "BCN P2P");
            }
        }

        string FilePath { get { return Path.Combine(DataDir, "settings.json"); } }

        // the same folder written differently ("C:\Data", "c:\data\", a relative path) gives the same key
        public static string DataKey(string dir)
        {
            string p;
            try { p = Path.GetFullPath(dir).TrimEnd('\\', '/').ToLowerInvariant(); } catch { p = (dir ?? "").ToLowerInvariant(); }
            using (var sha = System.Security.Cryptography.SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(p))).Replace("-", "").Substring(0, 24);
        }

        public static Settings Load(string dir = null)
        {
            var s = new Settings { DataDir = dir ?? DefaultDir };
            Directory.CreateDirectory(s.DataDir);
            s.BinDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "node");
            s.ArbitersFile = Path.Combine(s.DataDir, "arbiters.json");
            try
            {
                // after a crash the file may be missing or cut: the copy next to it keeps the keys
                Dictionary<string, object> d = null;
                foreach (var f in new[] { s.FilePath, s.FilePath + ".tmp", s.FilePath + ".bak" })
                {
                    try { if (File.Exists(f)) d = Json.Obj(Json.Parse(File.ReadAllText(f, Encoding.UTF8))); } catch { d = null; }
                    if (d != null) { s.Found = true; break; }   // readable = this profile (a missing key is made below)
                    d = null;
                }
                if (d != null)
                {
                    s.NostrSk = Json.S(d, "nostr_sk"); s.EscrowSk = Json.S(d, "escrow_sk"); s.EscrowPub = Json.S(d, "escrow_pub");
                    s.Relays = Json.List(d, "relays").Cast<object>().Select(x => (string)x).ToList();
                    s.Net = Json.S(d, "net") ?? s.Net; s.Walletd = Json.S(d, "walletd") ?? s.Walletd; s.Node = Json.S(d, "node") ?? s.Node;
                    s.BinDir = Json.S(d, "bin") ?? s.BinDir; s.ArbitersFile = Json.S(d, "arbiters") ?? s.ArbitersFile;
                    s.Theme = Json.S(d, "theme") ?? s.Theme; s.Language = Json.S(d, "language") ?? s.Language; s.Name = Json.S(d, "name") ?? "";
                    if (d.ContainsKey("market")) s.ShowMarket = Json.Bool(d, "market");
                    s.BasicSwapUrl = Json.S(d, "basicswap") ?? "";
                    s.OfferFilter = Json.S(d, "offer_filter") ?? "";
                }
            }
            catch { }
            // a moved portable folder: the saved path is gone, use the folder next to the exe
            if (!File.Exists(Path.Combine(s.BinDir, "walletd.exe"))) s.BinDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "node");
            // a moved data folder: the arbitrator list next to the data
            if (!File.Exists(s.ArbitersFile) && File.Exists(Path.Combine(s.DataDir, "arbiters.json"))) s.ArbitersFile = Path.Combine(s.DataDir, "arbiters.json");
            // a new profile starts on the public TEST stand (../stand); testnet only
            if (!s.Found)
            {
                // a file nobody can read is kept aside, never written over: it may hold the only copy of the keys
                try { if (File.Exists(s.FilePath)) File.Move(s.FilePath, s.FilePath + ".broken-" + DateTime.Now.ToString("yyyyMMdd-HHmmss")); } catch { }
                if (MainOnly) { s.Relays = new List<string> { MainRelay }; s.Node = MainNode; s.Walletd = MainWalletd; s.Net = "main"; }
                else
                {
                    s.Relays = new List<string> { StandRelay }; s.Node = StandNode;
                    s.Walletd = StandWalletd;   // not 8070: that is where a mainnet walletd listens
                }
            }
            if (MainOnly) s.Net = "main";   // whatever the file says
            // the first main builds used the test stand's name for the same relay: moved to the main name
            if (MainOnly) s.Relays = s.Relays.Select(r => r == StandRelay ? MainRelay : r).Distinct().ToList();
            if (string.IsNullOrEmpty(s.NostrSk))
            {
                // two programs starting at once on a new profile must not each make (and save over) their own key
                using (var m = new System.Threading.Mutex(false, "Local\\BcnP2P-data-" + DataKey(s.DataDir)))
                {
                    bool own; try { own = m.WaitOne(TimeSpan.FromMinutes(2)); } catch (System.Threading.AbandonedMutexException) { own = true; }
                    try
                    {
                        string other = null;
                        try { if (File.Exists(s.FilePath)) other = Json.S(Json.Obj(Json.Parse(File.ReadAllText(s.FilePath, Encoding.UTF8))), "nostr_sk"); } catch { }
                        if (!string.IsNullOrEmpty(other)) s.NostrSk = other; else { s.NostrSk = Nostr.NewSecret(); s.Save(); }
                    }
                    finally { if (own) m.ReleaseMutex(); }
                }
            }
            return s;
        }

        public void Save()
        {
            Directory.CreateDirectory(DataDir);
            var d = new Dictionary<string, object> {
                {"nostr_sk", NostrSk}, {"escrow_sk", EscrowSk}, {"escrow_pub", EscrowPub}, {"relays", Relays.ToArray()}, {"net", Net},
                {"walletd", Walletd}, {"node", Node}, {"bin", BinDir}, {"arbiters", ArbitersFile}, {"theme", Theme}, {"language", Language}, {"name", Name}, {"market", ShowMarket}, {"basicswap", BasicSwapUrl}, {"offer_filter", OfferFilter} };
            var b = new UTF8Encoding(false).GetBytes(Json.Write(d));
            for (int i = 0; ; i++)   // held for a moment by another program: try again for a few seconds
            {
                try
                {
                    using (var f = new FileStream(FilePath + ".tmp", FileMode.Create, FileAccess.Write, FileShare.None)) { f.Write(b, 0, b.Length); f.Flush(true); }
                    if (File.Exists(FilePath)) File.Replace(FilePath + ".tmp", FilePath, FilePath + ".bak", true); else File.Move(FilePath + ".tmp", FilePath);
                    break;
                }
                catch (IOException) { if (i >= 20) throw; System.Threading.Thread.Sleep(300); }
            }
            Found = true;
        }

        bool Found;   // settings were read (or saved): an existing profile, not a new one
    }
}

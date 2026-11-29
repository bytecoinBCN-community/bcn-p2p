using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace BcnP2P
{
    // walletd setting "bcn-wallet": the wallet open in BCN Wallet, when it allows BCN P2P (BCN Wallet -> Settings ->
    // Allow BCN P2P, asks the wallet password). BCN Wallet's walletd listens on a random port with a random password;
    // while the wallet is open both are in %LOCALAPPDATA%\BCN Wallet\p2p-link.json (this Windows user only).
    public static class BcnWalletLink
    {
        public const string Name = "bcn-wallet";
        const string None = "BCN Wallet: no wallet is open there, or Allow BCN P2P is off in its Settings";

        public static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BCN Wallet", "p2p-link.json"); }
        }

        // { url, "user:password" }
        public static string[] Read()
        {
            Dictionary<string, object> d = null;
            try { if (File.Exists(FilePath)) d = Json.Obj(Json.Parse(File.ReadAllText(FilePath, Encoding.UTF8))); } catch { d = null; }
            if (d == null) throw new Exception(None);
            // a file left by a BCN Wallet that crashed: its walletd is gone
            bool alive = false;
            try { using (var p = Process.GetProcessById((int)Json.Long(d, "pid"))) alive = !p.HasExited && p.ProcessName.Equals("walletd", StringComparison.OrdinalIgnoreCase); } catch { }
            if (!alive) throw new Exception(None);
            var url = Json.S(d, "url") ?? "";
            if (!url.StartsWith("http://127.0.0.1:")) throw new Exception("BCN Wallet: unexpected walletd address " + url);
            return new[] { url, Json.S(d, "auth") };
        }
    }
}

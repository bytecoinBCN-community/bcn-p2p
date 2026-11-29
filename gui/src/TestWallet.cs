using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace BcnP2P
{
    // TESTNET ONLY. A tester needs a testnet walletd: the app creates one wallet in <data>\testwallet and runs the bundled
    // walletd.exe on it while the app is open. Its coins are worthless, so its password is fixed.
    // Only for the default address (StandWalletd); a walletd the user set up is never touched.
    public static class TestWallet
    {
        const string Pw = "test";
        static Process p;

        public static bool Wanted(Settings s) { return s.Net == "test" && s.Walletd == Settings.StandWalletd; }

        // Blocking; returns null or the problem. Something already listening on the port is left alone.
        public static string Start(Settings s)
        {
            if (!Wanted(s) || (p != null && !p.HasExited) || Listening(new Uri(Settings.StandWalletd).Port)) return null;
            try
            {
                var exe = Path.Combine(s.BinDir, "walletd.exe");
                if (!File.Exists(exe)) return "walletd.exe not found: " + exe;
                var dir = Path.Combine(s.DataDir, "testwallet"); var file = Path.Combine(dir, "test.wallet");
                Directory.CreateDirectory(Path.Combine(dir, "wd"));
                var common = "--net=test \"--wallet-file=" + file + "\" \"--data-folder=" + Path.Combine(dir, "wd") + "\"";
                if (!File.Exists(file))
                {
                    var mn = Run(exe, "--create-mnemonic", null).Split('\n').Select(x => x.Trim()).Last(x => x.Length > 0);
                    File.WriteAllText(Path.Combine(dir, "mnemonic.txt"), mn + "\n", new UTF8Encoding(false));
                    var o = Run(exe, common + " --create-wallet", mn + "\n\n" + Pw + "\n" + Pw + "\n");
                    if (!File.Exists(file)) return "walletd: " + (o.Length > 200 ? o.Substring(o.Length - 200) : o);
                }
                var psi = new ProcessStartInfo(exe, common + " --bytecoind-remote-address=" + s.Node + " --walletd-bind-address=" + new Uri(Settings.StandWalletd).Authority)
                { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
                p = Process.Start(psi);
                ChildJob.Add(p);
                p.OutputDataReceived += (a, b) => { }; p.ErrorDataReceived += (a, b) => { };
                p.BeginOutputReadLine(); p.BeginErrorReadLine();
                p.StandardInput.Write(Pw + "\n\n"); p.StandardInput.Close();
                return null;
            }
            catch (Exception ex) { return ex.Message; }
        }

        public static void Stop() { try { if (p != null && !p.HasExited) { p.Kill(); p.WaitForExit(5000); } } catch { } p = null; }

        static bool Listening(int port)
        {
            try { using (var c = new TcpClient()) return c.ConnectAsync("127.0.0.1", port).Wait(1000) && c.Connected; } catch { return false; }
        }

        static string Run(string exe, string args, string stdin)
        {
            var psi = new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
            using (var q = Process.Start(psi))
            {
                if (stdin != null) q.StandardInput.Write(stdin);
                q.StandardInput.Close();
                var err = q.StandardError.ReadToEndAsync();
                var o = q.StandardOutput.ReadToEnd();
                if (!q.WaitForExit(60000)) { try { q.Kill(); } catch { } }
                return stdin == null ? o : o + err.Result;
            }
        }

        // Asks the stand's faucet; returns the amount sent. Throws with the faucet's own message.
        public static string Faucet(string address)
        {
            var req = (HttpWebRequest)WebRequest.Create(Settings.StandFaucet);
            req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 60000;
            var b = Encoding.UTF8.GetBytes(Json.Write(new System.Collections.Generic.Dictionary<string, object> { { "address", address } }));
            using (var st = req.GetRequestStream()) st.Write(b, 0, b.Length);
            WebResponse resp;
            try { resp = req.GetResponse(); } catch (WebException ex) { if (ex.Response == null) throw; resp = ex.Response; }
            using (resp) using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                var text = r.ReadToEnd();
                System.Collections.Generic.Dictionary<string, object> d = null;
                try { d = Json.Obj(Json.Parse(text)); } catch { }
                if (d == null) throw new Exception("HTTP " + (int)((HttpWebResponse)resp).StatusCode);
                if (d.ContainsKey("error")) throw new Exception(Json.S(d, "error"));
                return Convert.ToString(d["sent"]);
            }
        }
    }
}

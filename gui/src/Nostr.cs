using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace BcnP2P
{
    // Nostr for bcn-p2p, same as cli/nostr.py: NIP-01 events (BIP-340 Schnorr on secp256k1),
    // NIP-44 v2 encryption, NIP-59 gift wrap, relay client. TEST VERSION.
    public static class Nostr
    {
        // ------------------------------------------------------------ secp256k1 / BIP-340
        static readonly BigInteger P = BigInteger.Parse("0FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEFFFFFC2F", NumberStyles.HexNumber);
        static readonly BigInteger N = BigInteger.Parse("0FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFEBAAEDCE6AF48A03BBFD25E8CD0364141", NumberStyles.HexNumber);
        static readonly BigInteger[] G = {
            BigInteger.Parse("079BE667EF9DCBBAC55A06295CE870B07029BFCDB2DCE28D959F2815B16F81798", NumberStyles.HexNumber),
            BigInteger.Parse("0483ADA7726A3C4655DA4FBFC0E1108A8FD17B448A68554199C47D08FFB10D4B8", NumberStyles.HexNumber) };
        static readonly RandomNumberGenerator Rng = RandomNumberGenerator.Create();

        static BigInteger Mod(BigInteger a, BigInteger m) { var r = a % m; return r.Sign < 0 ? r + m : r; }
        static BigInteger Inv(BigInteger a, BigInteger m) { return BigInteger.ModPow(Mod(a, m), m - 2, m); }

        static BigInteger[] Add(BigInteger[] a, BigInteger[] b)
        {
            if (a == null) return b;
            if (b == null) return a;
            if (a[0] == b[0] && Mod(a[1] + b[1], P).IsZero) return null;
            BigInteger lam;
            if (a[0] == b[0] && a[1] == b[1]) lam = Mod(3 * a[0] * a[0] * Inv(2 * a[1], P), P);
            else lam = Mod((b[1] - a[1]) * Inv(b[0] - a[0], P), P);
            var x = Mod(lam * lam - a[0] - b[0], P);
            return new[] { x, Mod(lam * (a[0] - x) - a[1], P) };
        }

        // Scalar multiplication in Jacobian coordinates (X/Z², Y/Z³): one inversion at the end instead of one per step.
        // The affine version did ~380 modular exponentiations per multiplication; reading 350 messages took minutes.
        static BigInteger[] Mul(BigInteger[] pt, BigInteger k)
        {
            if (pt == null || k.IsZero) return null;
            BigInteger[] r = null, q = new[] { pt[0], pt[1], BigInteger.One };
            while (k > 0)
            {
                if (!k.IsEven) r = JAdd(r, q);
                q = JDouble(q);
                k >>= 1;
            }
            if (r == null || r[2].IsZero) return null;
            var zi = Inv(r[2], P); var zi2 = Mod(zi * zi, P);
            return new[] { Mod(r[0] * zi2, P), Mod(r[1] * zi2 * zi, P) };
        }

        static BigInteger[] JDouble(BigInteger[] p)
        {
            if (p == null || p[1].IsZero) return null;
            BigInteger a = Mod(p[0] * p[0], P), b = Mod(p[1] * p[1], P), c = Mod(b * b, P);
            var d = Mod(2 * (Mod((p[0] + b) * (p[0] + b), P) - a - c), P);
            var e = Mod(3 * a, P); var f = Mod(e * e, P);
            var x3 = Mod(f - 2 * d, P);
            return new[] { x3, Mod(e * (d - x3) - 8 * c, P), Mod(2 * p[1] * p[2], P) };
        }

        static BigInteger[] JAdd(BigInteger[] p, BigInteger[] q)
        {
            if (p == null) return q;
            if (q == null) return p;
            BigInteger z1z1 = Mod(p[2] * p[2], P), z2z2 = Mod(q[2] * q[2], P);
            BigInteger u1 = Mod(p[0] * z2z2, P), u2 = Mod(q[0] * z1z1, P);
            BigInteger s1 = Mod(p[1] * q[2] * z2z2, P), s2 = Mod(q[1] * p[2] * z1z1, P);
            if (u1 == u2) return s1 == s2 ? JDouble(p) : null;
            BigInteger h = Mod(u2 - u1, P), r = Mod(s2 - s1, P), h2 = Mod(h * h, P), h3 = Mod(h * h2, P), u1h2 = Mod(u1 * h2, P);
            var x3 = Mod(r * r - h3 - 2 * u1h2, P);
            return new[] { x3, Mod(r * (u1h2 - x3) - s1 * h3, P), Mod(h * p[2] * q[2], P) };
        }

        static BigInteger[] LiftX(BigInteger x)
        {
            if (x >= P) return null;
            var c = Mod(BigInteger.ModPow(x, 3, P) + 7, P);
            var y = BigInteger.ModPow(c, (P + 1) / 4, P);
            if (Mod(y * y, P) != c) return null;
            return new[] { x, y.IsEven ? y : P - y };
        }

        public static byte[] B32(BigInteger v)
        {
            var le = v.ToByteArray();
            var r = new byte[32];
            for (int i = 0; i < 32 && i < le.Length; i++) r[31 - i] = le[i];
            return r;
        }

        public static BigInteger Int(byte[] be)
        {
            var le = new byte[be.Length + 1];
            for (int i = 0; i < be.Length; i++) le[i] = be[be.Length - 1 - i];
            return new BigInteger(le);
        }

        public static byte[] Sha256(params byte[][] parts)
        {
            using (var h = SHA256.Create())
            {
                var all = parts.SelectMany(p => p).ToArray();
                return h.ComputeHash(all);
            }
        }

        static byte[] Tagged(string tag, params byte[][] msg)
        {
            var t = Sha256(Encoding.ASCII.GetBytes(tag));
            return Sha256(new[] { t, t }.Concat(msg).ToArray());
        }

        public static byte[] Random(int n) { var b = new byte[n]; Rng.GetBytes(b); return b; }

        public static string NewSecret()
        {
            while (true)
            {
                var k = Int(Random(32));
                if (k > 0 && k < N) return Hex(B32(k));
            }
        }

        // the same keys are asked for at every sync (one per open trade): remembered, a multiplication is ~8 ms
        static readonly Dictionary<string, string> pubs = new Dictionary<string, string>();
        public static string PubKey(string skHex)
        {
            string r;
            lock (pubs) if (pubs.TryGetValue(skHex, out r)) return r;
            r = Hex(B32(Mul(G, Int(FromHex(skHex)))[0]));
            lock (pubs) { if (pubs.Count > 20000) pubs.Clear(); pubs[skHex] = r; }
            return r;
        }

        public static string Sign(string skHex, byte[] msg, byte[] aux = null)
        {
            var d0 = Int(FromHex(skHex));
            var Pp = Mul(G, d0);
            var d = Pp[1].IsEven ? d0 : N - d0;
            aux = aux ?? Random(32);
            var t = B32(d ^ Int(Tagged("BIP0340/aux", aux)));
            var k0 = Mod(Int(Tagged("BIP0340/nonce", t, B32(Pp[0]), msg)), N);
            if (k0.IsZero) throw new InvalidOperationException("bad nonce");
            var R = Mul(G, k0);
            var k = R[1].IsEven ? k0 : N - k0;
            var e = Mod(Int(Tagged("BIP0340/challenge", B32(R[0]), B32(Pp[0]), msg)), N);
            return Hex(B32(R[0])) + Hex(B32(Mod(k + e * d, N)));
        }

        public static bool Verify(string pkHex, byte[] msg, string sigHex)
        {
            try
            {
                var Pp = LiftX(Int(FromHex(pkHex)));
                var sig = FromHex(sigHex);
                if (Pp == null || sig.Length != 64) return false;
                var r = Int(sig.Take(32).ToArray()); var s = Int(sig.Skip(32).ToArray());
                if (r >= P || s >= N) return false;
                var e = Mod(Int(Tagged("BIP0340/challenge", sig.Take(32).ToArray(), B32(Pp[0]), msg)), N);
                var R = Add(Mul(G, s), Mul(Pp, N - e));
                return R != null && R[1].IsEven && R[0] == r;
            }
            catch { return false; }
        }

        public static string Hex(byte[] b) { var sb = new StringBuilder(b.Length * 2); foreach (var x in b) sb.Append(x.ToString("x2")); return sb.ToString(); }

        public static byte[] FromHex(string h)
        {
            if (h == null || h.Length % 2 != 0) throw new FormatException("bad hex");
            var r = new byte[h.Length / 2];
            for (int i = 0; i < r.Length; i++) r[i] = byte.Parse(h.Substring(2 * i, 2), NumberStyles.HexNumber);
            return r;
        }

        // ------------------------------------------------------------ NIP-01 events
        public static string EventId(Dictionary<string, object> ev)
        {
            var s = Json.Write(new object[] { 0, ev["pubkey"], ev["created_at"], ev["kind"], ev["tags"], ev["content"] });
            return Hex(Sha256(Encoding.UTF8.GetBytes(s)));
        }

        public static long Now() { return (long)(DateTime.UtcNow - new DateTime(1970, 1, 1)).TotalSeconds + Shift; }

        // TEST ONLY: BCNP2P_TIME_SHIFT=+2d / -40m / 3600 moves this app's clock (not Windows'), to try a wrong or a far-off time
        public static readonly long Shift = ReadShift();
        static long ReadShift()
        {
            var v = (Environment.GetEnvironmentVariable("BCNP2P_TIME_SHIFT") ?? "").Trim();
            var m = System.Text.RegularExpressions.Regex.Match(v, @"\A([+-]?\d+)([smhd]?)\z");
            if (!m.Success) return 0;
            long n = long.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            switch (m.Groups[2].Value) { case "m": return n * 60; case "h": return n * 3600; case "d": return n * 86400; default: return n; }
        }

        // the clock of this computer minus the network's (the node's newest block); 0 when unknown. Blocks come every
        // ~2 minutes and their times may be a little off, so only a large difference means a wrong clock.
        public static long ClockSkew;

        public static Dictionary<string, object> MakeEvent(string sk, int kind, string content, IList<string[]> tags, long createdAt = 0)
        {
            var ev = new Dictionary<string, object> {
                {"pubkey", PubKey(sk)}, {"created_at", createdAt > 0 ? createdAt : Now()}, {"kind", kind},
                {"tags", (tags ?? new List<string[]>()).Select(t => (object)t.Cast<object>().ToArray()).ToArray()}, {"content", content} };
            ev["id"] = EventId(ev);
            ev["sig"] = Sign(sk, FromHex((string)ev["id"]));
            return ev;
        }

        public static bool VerifyEvent(Dictionary<string, object> ev)
        {
            try
            {
                // the id is a hash of the content, checked every time (cheap); the signature check (slow) is done once per
                // id+key+signature: the same events come back at every sync and offers list
                var id = (string)ev["id"];
                if (EventId(ev) != id) return false;
                var key = id + (string)ev["pubkey"] + (string)ev["sig"];
                lock (verified) if (verified.Contains(key)) return true;
                if (!Verify((string)ev["pubkey"], FromHex(id), (string)ev["sig"])) return false;
                lock (verified) { if (verified.Count > 50000) verified.Clear(); verified.Add(key); }
                return true;
            }
            catch { return false; }
        }
        static readonly HashSet<string> verified = new HashSet<string>();

        public static string Tag(Dictionary<string, object> ev, string name)
        {
            foreach (var t in Json.List(ev, "tags"))
            {
                var a = t as IList;
                if (a != null && a.Count > 1 && (string)a[0] == name) return a[1] as string;
            }
            return null;
        }

        // ------------------------------------------------------------ NIP-44 v2
        static uint Rotl(uint v, int c) { return (v << c) | (v >> (32 - c)); }
        static void Qr(uint[] s, int a, int b, int c, int d)
        {
            s[a] += s[b]; s[d] = Rotl(s[d] ^ s[a], 16); s[c] += s[d]; s[b] = Rotl(s[b] ^ s[c], 12);
            s[a] += s[b]; s[d] = Rotl(s[d] ^ s[a], 8); s[c] += s[d]; s[b] = Rotl(s[b] ^ s[c], 7);
        }

        public static byte[] ChaCha20(byte[] key, byte[] nonce, byte[] data)
        {
            var st = new uint[16];
            st[0] = 0x61707865; st[1] = 0x3320646e; st[2] = 0x79622d32; st[3] = 0x6b206574;
            for (int i = 0; i < 8; i++) st[4 + i] = BitConverter.ToUInt32(key, 4 * i);
            for (int i = 0; i < 3; i++) st[13 + i] = BitConverter.ToUInt32(nonce, 4 * i);
            var outp = new byte[data.Length];
            var w = new uint[16];
            uint counter = 0;
            for (int blk = 0; blk < data.Length; blk += 64, counter++)
            {
                st[12] = counter;
                Array.Copy(st, w, 16);
                for (int i = 0; i < 10; i++)
                {
                    Qr(w, 0, 4, 8, 12); Qr(w, 1, 5, 9, 13); Qr(w, 2, 6, 10, 14); Qr(w, 3, 7, 11, 15);
                    Qr(w, 0, 5, 10, 15); Qr(w, 1, 6, 11, 12); Qr(w, 2, 7, 8, 13); Qr(w, 3, 4, 9, 14);
                }
                for (int i = 0; i < 64 && blk + i < data.Length; i++)
                {
                    uint word = w[i / 4] + st[i / 4];
                    outp[blk + i] = (byte)(data[blk + i] ^ (byte)(word >> (8 * (i % 4))));
                }
            }
            return outp;
        }

        static byte[] Hmac(byte[] key, params byte[][] msg)
        {
            using (var h = new HMACSHA256(key)) return h.ComputeHash(msg.SelectMany(m => m).ToArray());
        }

        static byte[] HkdfExpand(byte[] prk, byte[] info, int len)
        {
            var outp = new List<byte>();
            var t = new byte[0];
            for (byte i = 1; outp.Count < len; i++) { t = Hmac(prk, t, info, new[] { i }); outp.AddRange(t); }
            return outp.Take(len).ToArray();
        }

        public static byte[] ConversationKey(string sk, string pk)
        {
            var pt = LiftX(Int(FromHex(pk)));
            if (pt == null) throw new FormatException("bad public key");
            return Hmac(Encoding.ASCII.GetBytes("nip44-v2"), B32(Mul(pt, Int(FromHex(sk)))[0]));
        }

        static int PaddedLen(int n)
        {
            if (n <= 32) return 32;
            int nxt = 1; while (nxt < n) nxt <<= 1;   // 1 << bit_length(n-1)
            int chunk = nxt <= 256 ? 32 : nxt / 8;
            return chunk * ((n - 1) / chunk + 1);
        }

        public static string Encrypt(string plaintext, byte[] ck)
        {
            var pt = Encoding.UTF8.GetBytes(plaintext);
            if (pt.Length < 1 || pt.Length > 65535) throw new ArgumentException("plaintext length");
            var nonce = Random(32);
            var keys = HkdfExpand(ck, nonce, 76);
            var padded = new byte[2 + PaddedLen(pt.Length)];
            padded[0] = (byte)(pt.Length >> 8); padded[1] = (byte)pt.Length;
            Array.Copy(pt, 0, padded, 2, pt.Length);
            var ct = ChaCha20(keys.Take(32).ToArray(), keys.Skip(32).Take(12).ToArray(), padded);
            var mac = Hmac(keys.Skip(44).ToArray(), nonce, ct);
            return Convert.ToBase64String(new byte[] { 2 }.Concat(nonce).Concat(ct).Concat(mac).ToArray());
        }

        public static string Decrypt(string payload, byte[] ck)
        {
            var raw = Convert.FromBase64String(payload);
            if (raw.Length < 99 || raw[0] != 2) throw new FormatException("unknown NIP-44 version");
            var nonce = raw.Skip(1).Take(32).ToArray();
            var ct = raw.Skip(33).Take(raw.Length - 65).ToArray();
            var mac = raw.Skip(raw.Length - 32).ToArray();
            var keys = HkdfExpand(ck, nonce, 76);
            if (!Hmac(keys.Skip(44).ToArray(), nonce, ct).SequenceEqual(mac)) throw new FormatException("bad MAC");
            var padded = ChaCha20(keys.Take(32).ToArray(), keys.Skip(32).Take(12).ToArray(), ct);
            int n = (padded[0] << 8) | padded[1];
            if (n == 0 || padded.Length != 2 + PaddedLen(n)) throw new FormatException("bad padding");
            return Encoding.UTF8.GetString(padded, 2, n);
        }

        // ------------------------------------------------------------ NIP-59 gift wrap
        static long Past() { return Now() - (long)(BitConverter.ToUInt32(Random(4), 0) % (2 * 86400)); }

        public static Dictionary<string, object> GiftWrap(string senderSk, string recipientPk, int kind, string content, IList<string[]> tags)
        {
            var rumor = new Dictionary<string, object> {
                {"pubkey", PubKey(senderSk)}, {"created_at", Now()}, {"kind", kind},
                {"tags", tags.Select(t => (object)t.Cast<object>().ToArray()).ToArray()}, {"content", content} };
            rumor["id"] = EventId(rumor);
            var seal = MakeEvent(senderSk, 13, Encrypt(Json.Write(rumor), ConversationKey(senderSk, recipientPk)), null, Past());
            var eph = NewSecret();
            return MakeEvent(eph, 1059, Encrypt(Json.Write(seal), ConversationKey(eph, recipientPk)),
                new List<string[]> { new[] { "p", recipientPk } }, Past());
        }

        public static Dictionary<string, object> GiftUnwrap(string mySk, Dictionary<string, object> wrap)
        {
            if (Json.Long(wrap, "kind") != 1059 || !VerifyEvent(wrap)) throw new FormatException("bad wrap");
            var seal = Json.Obj(Json.Parse(Decrypt((string)wrap["content"], ConversationKey(mySk, (string)wrap["pubkey"]))));
            if (Json.Long(seal, "kind") != 13 || !VerifyEvent(seal)) throw new FormatException("bad seal");
            var rumor = Json.Obj(Json.Parse(Decrypt((string)seal["content"], ConversationKey(mySk, (string)seal["pubkey"]))));
            if ((string)rumor["pubkey"] != (string)seal["pubkey"] || EventId(rumor) != (string)rumor["id"])
                throw new FormatException("rumor author does not match seal");
            return rumor;
        }

        // ------------------------------------------------------------ relays
        static ClientWebSocket Connect(string url, int timeoutMs)
        {
            var ws = new ClientWebSocket();
            if (!ws.ConnectAsync(new Uri(url), CancellationToken.None).Wait(timeoutMs)) { ws.Dispose(); throw new TimeoutException("relay " + url); }
            return ws;
        }

        static void Send(ClientWebSocket ws, object msg)
        {
            var b = Encoding.UTF8.GetBytes(Json.Write(msg));
            ws.SendAsync(new ArraySegment<byte>(b), WebSocketMessageType.Text, true, CancellationToken.None).Wait(10000);
        }

        static IList Recv(ClientWebSocket ws, int timeoutMs)
        {
            var buf = new byte[65536];
            var ms = new MemoryStream();
            using (var cts = new CancellationTokenSource(timeoutMs))
            {
                while (true)
                {
                    var r = ws.ReceiveAsync(new ArraySegment<byte>(buf), cts.Token).Result;
                    if (r.MessageType == WebSocketMessageType.Close) throw new IOException("relay closed");
                    ms.Write(buf, 0, r.Count);
                    if (r.EndOfMessage) break;
                }
            }
            return Json.Parse(Encoding.UTF8.GetString(ms.ToArray())) as IList;
        }

        static void Close(ClientWebSocket ws)
        {
            try { ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "", CancellationToken.None).Wait(2000); } catch { }
            ws.Dispose();
        }

        public static int Publish(IEnumerable<string> relays, Dictionary<string, object> ev)
        {
            int ok = 0;
            foreach (var url in relays)
            {
                try
                {
                    var ws = Connect(url, 10000);
                    try
                    {
                        Send(ws, new object[] { "EVENT", ev });
                        var end = DateTime.UtcNow.AddSeconds(20);   // a relay that trickles other messages must not hold a publish for ever
                        while (true)
                        {
                            var left = (int)(end - DateTime.UtcNow).TotalMilliseconds; if (left <= 0) throw new TimeoutException("relay " + url);
                            var m = Recv(ws, Math.Min(10000, left));
                            if (m != null && m.Count > 2 && (string)m[0] == "OK" && (string)m[1] == (string)ev["id"]) { if (m[2] is bool && (bool)m[2]) ok++; break; }
                        }
                    }
                    finally { Close(ws); }
                }
                catch { }
            }
            return ok;
        }

        // Relays cut an answer at their own limit (the stand: 2000, many public ones 500 or less), newest first. A long
        // answer is read page by page going back in time ("until"), so the oldest messages of a busy key are not lost.
        public static List<Dictionary<string, object>> QueryAll(IEnumerable<string> relays, Dictionary<string, object> filter, int pageMin = 100, int pages = 20)
        {
            var all = new Dictionary<string, Dictionary<string, object>>();
            long? until = null; int firstAnswered = -1;
            for (int i = 0; i < pages; i++)
            {
                var f = new Dictionary<string, object>(filter);
                if (until != null) f["until"] = until.Value;
                var r = Query(relays, f);
                if (firstAnswered < 0) firstAnswered = answered;
                int fresh = 0;
                foreach (var e in r) if (!all.ContainsKey((string)e["id"])) { all[(string)e["id"]] = e; fresh++; }
                if (r.Count < pageMin || fresh == 0) break;
                until = r.Min(e => Json.Long(e, "created_at"));   // inclusive: events of the same second are not skipped
            }
            answered = Math.Max(firstAnswered, 0);
            return all.Values.OrderBy(e => Json.Long(e, "created_at")).ToList();
        }

        // how many relays answered the last Query on this thread: an empty answer and no answer are not the same
        [ThreadStatic] static int answered;
        public static int LastAnswered { get { return answered; } }

        public static List<Dictionary<string, object>> Query(IEnumerable<string> relays, params Dictionary<string, object>[] filters)
        {
            var seen = new Dictionary<string, Dictionary<string, object>>();
            answered = 0;
            foreach (var url in relays)
            {
                try
                {
                    var ws = Connect(url, 10000);
                    try
                    {
                        var sub = Hex(Random(4));
                        var req = new List<object> { "REQ", sub };
                        req.AddRange(filters);
                        Send(ws, req);
                        var end = DateTime.UtcNow.AddSeconds(60);   // whole answer of one relay, however slowly it comes
                        while (true)
                        {
                            var left = (int)(end - DateTime.UtcNow).TotalMilliseconds; if (left <= 0) throw new TimeoutException("relay " + url);
                            var m = Recv(ws, Math.Min(15000, left));
                            if (m == null || m.Count < 2) continue;
                            if ((string)m[0] == "EVENT" && (string)m[1] == sub && m.Count > 2)
                            {
                                var ev = Json.Obj(m[2]);
                                if (ev != null && VerifyEvent(ev)) seen[(string)ev["id"]] = ev;
                            }
                            else if (((string)m[0] == "EOSE" || (string)m[0] == "CLOSED") && (string)m[1] == sub) { if ((string)m[0] == "EOSE") answered++; break; }
                        }
                        Send(ws, new object[] { "CLOSE", sub });
                    }
                    finally { Close(ws); }
                }
                catch { }
            }
            return seen.Values.OrderBy(e => Json.Long(e, "created_at")).ToList();
        }

        // BIP-340 vector 0 + NIP-44 round trip; run once at start (and by --selftest).
        public static string SelfTest()
        {
            var sk = new string('0', 63) + "3";
            if (PubKey(sk).ToUpperInvariant() != "F9308A019258C31049344F85F89D5229B531C845836F99B08601F113BCE036F9") return "pubkey";
            var sig = Sign(sk, new byte[32], new byte[32]).ToUpperInvariant();
            if (sig != "E907831F80848D1069A5371B402410364BDF1C5F8307B0084C55F1CE2DCA821525F66A4A85EA8B71E482A74F382D2CE5EBEEE8FDB2172F477DF4900D310536C0") return "sign";
            var a = NewSecret(); var b = NewSecret();
            var ck = ConversationKey(a, PubKey(b));
            if (!ck.SequenceEqual(ConversationKey(b, PubKey(a)))) return "ecdh";
            foreach (var n in new[] { 1, 33, 300, 5000 }) { var m = new string('x', n); if (Decrypt(Encrypt(m, ck), ck) != m) return "nip44"; }
            var w = GiftWrap(a, PubKey(b), 14, "привіт", new List<string[]> { new[] { "p", PubKey(b) } });
            var r = GiftUnwrap(b, w);
            if ((string)r["content"] != "привіт" || (string)r["pubkey"] != PubKey(a)) return "giftwrap";
            return null;
        }
    }
}

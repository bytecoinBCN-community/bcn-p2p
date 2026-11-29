using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BcnP2P
{
    // Payment addresses of the coins BCN is traded for: cleaning of pasted text and a checksum check, all on this computer.
    // A correct checksum means "not mistyped"; it cannot tell whose address it is.
    public static class PayAddress
    {
        public const int MaxLen = 128;

        public enum Res { Empty, Ok, Testnet, Bad, Other, Letters, TooLong }
        public class Check { public Res R; public string Other; public bool Good { get { return R == Res.Ok || R == Res.Testnet; } } }

        // spaces, line breaks and invisible characters are removed; "bitcoin:ADDR?amount=1" becomes ADDR
        public static string Clean(string s)
        {
            if (s == null) return "";
            var sb = new StringBuilder();
            foreach (var c in s)
            {
                if (char.IsWhiteSpace(c) || char.IsControl(c) || CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.Format) continue;
                sb.Append(c);
                if (sb.Length > 4096) break;
            }
            var t = sb.ToString().Trim('"', '\'', '<', '>', '«', '»', ',', ';');
            var m = Regex.Match(t, @"\A(bitcoin|litecoin|monero|ethereum|tron|ton):(//transfer/)?(pay-)?", RegexOptions.IgnoreCase);
            if (m.Success) { t = t.Substring(m.Length); int q = t.IndexOf('?'); if (q >= 0) t = t.Substring(0, q); }
            return t;
        }

        // what may be taken from a counterparty: short, printable ASCII
        public static bool Safe(string s) { return !string.IsNullOrEmpty(s) && s.Length <= MaxLen && s.All(c => c > 32 && c < 127); }

        public static Check Test(string a, string coin)
        {
            if (string.IsNullOrEmpty(a)) return new Check { R = Res.Empty };
            if (a.Length > MaxLen) return new Check { R = Res.TooLong };
            if (a.Any(c => c < 33 || c > 126)) return new Check { R = Res.Letters };
            var r = One(a, coin);
            if (r != Res.Bad) return new Check { R = r };
            foreach (var o in new[] { "BTC", "LTC", "XMR", "ETH", "USDT-TRC20", "GRAM" })
                if (o != Family(coin) && One(a, o) == Res.Ok) return new Check { R = Res.Other, Other = o == "USDT-TRC20" ? "TRON" : o == "GRAM" ? "TON" : o };
            if (Regex.IsMatch(a, @"\A(bcn|2)[1-9A-HJ-NP-Za-km-z]{90,115}\z")) return new Check { R = Res.Other, Other = "BCN" };
            return new Check { R = Res.Bad };
        }

        static string Family(string coin) { return coin == "USDT-TON" ? "GRAM" : coin; }

        static Res One(string a, string coin)
        {
            try
            {
                switch (Family(coin))
                {
                    case "BTC": return Script(a, "bc", "tb", "bcrt", new[] { 0x00, 0x05 }, new[] { 0x6f, 0xc4 });
                    case "LTC": return Script(a, "ltc", "tltc", "rltc", new[] { 0x30, 0x32, 0x05 }, new[] { 0x6f, 0x3a, 0xc4 });
                    case "XMR": return Monero(a);
                    case "ETH": return Eth(a);
                    case "USDT-TRC20": { var b = Base58Check(a); return b != null && b.Length == 21 && b[0] == 0x41 ? Res.Ok : Res.Bad; }
                    case "GRAM": return Ton(a);
                }
            }
            catch { }
            return Res.Bad;
        }

        // ------------------------------------------------------------ BTC, LTC
        static Res Script(string a, string hrp, string test, string reg, int[] main, int[] testV)
        {
            var low = a.ToLowerInvariant();
            foreach (var h in new[] { hrp, test, reg })
                if (low.StartsWith(h + "1")) return SegWit(a, h) ? (h == hrp ? Res.Ok : Res.Testnet) : Res.Bad;
            var b = Base58Check(a);
            if (b == null || b.Length != 21) return Res.Bad;
            return main.Contains(b[0]) ? Res.Ok : testV.Contains(b[0]) ? Res.Testnet : Res.Bad;
        }

        const string B58 = "123456789ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnopqrstuvwxyz";

        static byte[] Base58Check(string s)
        {
            if (s.Length < 26 || s.Length > 36) return null;
            BigInteger n = 0;
            foreach (var c in s) { int d = B58.IndexOf(c); if (d < 0) return null; n = n * 58 + d; }
            var raw = n.ToByteArray().Reverse().ToList();
            while (raw.Count > 0 && raw[0] == 0) raw.RemoveAt(0);
            raw.InsertRange(0, Enumerable.Repeat((byte)0, s.TakeWhile(c => c == '1').Count()));
            if (raw.Count < 5) return null;
            var body = raw.Take(raw.Count - 4).ToArray();
            using (var sha = SHA256.Create())
            {
                var h = sha.ComputeHash(sha.ComputeHash(body));
                return h.Take(4).SequenceEqual(raw.Skip(raw.Count - 4)) ? body : null;
            }
        }

        const string Bech = "qpzry9x8gf2tvdw0s3jn54khce6mua7l";

        static bool SegWit(string a, string hrp)
        {
            if (a.Length > 90 || (a.ToLowerInvariant() != a && a.ToUpperInvariant() != a)) return false;
            a = a.ToLowerInvariant();
            int sep = a.LastIndexOf('1');
            if (sep != hrp.Length || a.Length - sep - 1 < 8) return false;
            var v = a.Substring(sep + 1).Select(c => Bech.IndexOf(c)).ToArray();
            if (v.Any(x => x < 0)) return false;
            uint[] gen = { 0x3b6a57b2, 0x26508e6d, 0x1ea119fa, 0x3d4233dd, 0x2a1462b3 };
            uint chk = 1;
            foreach (var x in hrp.Select(c => c >> 5).Concat(new[] { 0 }).Concat(hrp.Select(c => c & 31)).Concat(v))
            {
                uint top = chk >> 25; chk = ((chk & 0x1ffffff) << 5) ^ (uint)x;
                for (int i = 0; i < 5; i++) if (((top >> i) & 1) != 0) chk ^= gen[i];
            }
            int ver = v[0];
            if (ver > 16 || chk != (ver == 0 ? 1u : 0x2bc830a3u)) return false;
            int acc = 0, bits = 0, len = 0;
            foreach (var x in v.Skip(1).Take(v.Length - 7)) { acc = ((acc << 5) | x) & 0xfff; bits += 5; if (bits >= 8) { bits -= 8; len++; } }
            if (bits >= 5 || (acc & ((1 << bits) - 1)) != 0 || len < 2 || len > 40) return false;
            return ver != 0 || len == 20 || len == 32;
        }

        // ------------------------------------------------------------ XMR
        static Res Monero(string a)
        {
            if (a.Length != 95 && a.Length != 106) return Res.Bad;
            int[] sizes = { 0, 2, 3, 5, 6, 7, 9, 10, 11 };     // characters of a block of 0..8 bytes
            var raw = new List<byte>();
            for (int i = 0; i < a.Length; i += 11)
            {
                var part = a.Substring(i, Math.Min(11, a.Length - i));
                int bytes = Array.IndexOf(sizes, part.Length);
                if (bytes < 1) return Res.Bad;
                BigInteger n = 0;
                foreach (var c in part) { int d = B58.IndexOf(c); if (d < 0) return Res.Bad; n = n * 58 + d; }
                if (n >= BigInteger.Pow(256, bytes)) return Res.Bad;
                for (int k = bytes - 1; k >= 0; k--) raw.Add((byte)((n >> (8 * k)) & 0xff));
            }
            var body = raw.Take(raw.Count - 4).ToArray();
            if (!Keccak(body).Take(4).SequenceEqual(raw.Skip(raw.Count - 4))) return Res.Bad;
            int p = raw[0]; bool integrated = a.Length == 106;
            if (integrated ? p == 19 : p == 18 || p == 42) return Res.Ok;
            if (integrated ? p == 54 || p == 25 : p == 53 || p == 63 || p == 24 || p == 36) return Res.Testnet;
            return Res.Bad;
        }

        // ------------------------------------------------------------ ETH
        static Res Eth(string a)
        {
            if (!Regex.IsMatch(a, @"\A0x[0-9a-fA-F]{40}\z")) return Res.Bad;
            var h = a.Substring(2); var low = h.ToLowerInvariant();
            if (h == low || h == h.ToUpperInvariant()) return Res.Ok;     // no checksum in it
            var k = Nostr.Hex(Keccak(Encoding.ASCII.GetBytes(low)));
            for (int i = 0; i < 40; i++)
                if (char.IsLetter(h[i]) && char.IsUpper(h[i]) != (Convert.ToInt32(k[i].ToString(), 16) >= 8)) return Res.Bad;
            return Res.Ok;
        }

        // ------------------------------------------------------------ TON
        static Res Ton(string a)
        {
            if (Regex.IsMatch(a, @"\A(0|-1):[0-9a-fA-F]{64}\z")) return Res.Ok;
            if (!Regex.IsMatch(a, @"\A[A-Za-z0-9_\-+/]{48}\z")) return Res.Bad;
            var b = Convert.FromBase64String(a.Replace('-', '+').Replace('_', '/'));
            if (b.Length != 36) return Res.Bad;
            int crc = 0;
            foreach (var x in b.Take(34)) { crc ^= x << 8; for (int i = 0; i < 8; i++) crc = (crc & 0x8000) != 0 ? ((crc << 1) ^ 0x1021) & 0xffff : (crc << 1) & 0xffff; }
            if (crc != (b[34] << 8 | b[35])) return Res.Bad;
            int tag = b[0]; bool test = (tag & 0x80) != 0; tag &= 0x7f;
            return tag != 0x11 && tag != 0x51 ? Res.Bad : test ? Res.Testnet : Res.Ok;
        }

        // ------------------------------------------------------------ Keccak-256 (original padding, as in ETH and XMR)
        public static byte[] Keccak(byte[] data)
        {
            const int rate = 136;
            var st = new ulong[25];
            var msg = new byte[(data.Length / rate + 1) * rate];
            Array.Copy(data, msg, data.Length);
            msg[data.Length] ^= 0x01; msg[msg.Length - 1] ^= 0x80;
            for (int off = 0; off < msg.Length; off += rate)
            {
                for (int i = 0; i < rate / 8; i++) st[i] ^= BitConverter.ToUInt64(msg, off + 8 * i);
                F(st);
            }
            var o = new byte[32];
            for (int i = 0; i < 4; i++) Array.Copy(BitConverter.GetBytes(st[i]), 0, o, 8 * i, 8);
            return o;
        }

        static readonly int[] Rot = { 1, 3, 6, 10, 15, 21, 28, 36, 45, 55, 2, 14, 27, 41, 56, 8, 25, 43, 62, 18, 39, 61, 20, 44 };
        static readonly int[] Pil = { 10, 7, 11, 17, 18, 3, 5, 16, 8, 21, 24, 4, 15, 23, 19, 13, 12, 2, 20, 14, 22, 9, 6, 1 };
        static ulong Rl(ulong x, int n) { return (x << n) | (x >> (64 - n)); }

        static void F(ulong[] s)
        {
            int lfsr = 1;
            for (int r = 0; r < 24; r++)
            {
                var c = new ulong[5];
                for (int x = 0; x < 5; x++) c[x] = s[x] ^ s[x + 5] ^ s[x + 10] ^ s[x + 15] ^ s[x + 20];
                for (int x = 0; x < 5; x++) { var d = c[(x + 4) % 5] ^ Rl(c[(x + 1) % 5], 1); for (int y = 0; y < 25; y += 5) s[x + y] ^= d; }
                var t = s[1];
                for (int i = 0; i < 24; i++) { var b = s[Pil[i]]; s[Pil[i]] = Rl(t, Rot[i]); t = b; }
                for (int y = 0; y < 25; y += 5)
                {
                    for (int x = 0; x < 5; x++) c[x] = s[y + x];
                    for (int x = 0; x < 5; x++) s[y + x] = c[x] ^ (~c[(x + 1) % 5] & c[(x + 2) % 5]);
                }
                for (int j = 0; j < 7; j++) { if ((lfsr & 1) != 0) s[0] ^= 1UL << ((1 << j) - 1); lfsr = (lfsr << 1) ^ ((lfsr >> 7) * 0x171); }
            }
        }

        // ------------------------------------------------------------ transaction hash: shape only
        public static bool TxLooksRight(string tx, string coin)
        {
            return coin == "ETH" ? Regex.IsMatch(tx, @"\A0x[0-9a-fA-F]{64}\z")
                : coin == "GRAM" || coin == "USDT-TON" ? Regex.IsMatch(tx, @"\A([0-9a-fA-F]{64}|[A-Za-z0-9_\-+/]{43}=?)\z")
                : Regex.IsMatch(tx, @"\A[0-9a-fA-F]{64}\z");
        }
    }
}

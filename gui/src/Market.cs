// BCN market data for the app (same method as basicswap-bcn/basicswap/interface/bcn/markets.py).
// BCN trades thinly (Nov 2026: HitBTC BCN/USDT, BCN/BTC, BCN/ETH, days between trades), so the app
// shows every market and derives a reference price only from markets with trades in the last 7 days,
// weighted by 7-day USDT volume: 3+ markets weighted median, 1-2 weighted average, none: median of last
// prices (indicative). Offer prices are converted to USDT with CoinGecko rates and compared to it.
// Requests go from the user's computer to api.hitbtc.com and api.coingecko.com; Settings can turn it off.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;

namespace BcnP2P
{
    public class MarketRow
    {
        public string Exchange, Pair, Symbol, Quote, Url, Level = "unknown";
        public double? Last, PriceUsdt, BidUsdt, AskUsdt, SpreadPct, DevPct;
        public double Vol24Usdt, Vol7Usdt, Vol7Bcn;
        public long LastTrade;  // unix seconds, 0 = unknown
        public bool Active;
    }

    public class MarketData
    {
        public long Updated;
        public double? Ref;           // reference price, USDT per BCN
        public int RefMarkets;        // markets the reference is built from
        public string RefMethod;      // "median" | "average" | "last" | "coingecko" | null
        public bool Indicative;
        public double Vol24, Vol7;
        public List<MarketRow> Rows = new List<MarketRow>();
        public double? CgPrice, CgDevPct; public string CgLevel = "unknown"; public long CgUpdated;
        public List<double[]> Chart = new List<double[]>();          // CoinGecko 30 days [ms, usd]
        public Dictionary<string, double> CoinUsd = new Dictionary<string, double>();  // app coin -> USD
        public List<string> Errors = new List<string>();

        // when the price the reference is built from was made (not when it was fetched): a CoinGecko figure or a last
        // trade can be days old though fetched a minute ago
        public long SourceTime
        {
            get
            {
                if (RefMethod == "coingecko") return CgUpdated;
                if (RefMethod == "last") return Rows.Count == 0 ? 0 : Rows.Max(r => r.LastTrade);
                return Updated;
            }
        }
        public bool Stale { get { var s = SourceTime; return Ref != null && s > 0 && Updated - s > 86400; } }
    }

    public static class Market
    {
        public const double WarnPct = 10, AlertPct = 25;
        const int ActiveDays = 7;
        const string Hit = "https://api.hitbtc.com/api/3/public";
        const string Cg = "https://api.coingecko.com/api/v3";
        static readonly string[] HitSymbols = { "BCNUSDT", "BCNBTC", "BCNETH" };
        static readonly Dictionary<string, string> QuoteToUsdt = new Dictionary<string, string> { { "BTC", "BTCUSDT" }, { "ETH", "ETHUSDT" } };
        // app coin -> CoinGecko id (GRAM is the renamed Toncoin: "the-open-network"; "gram" is an old, dead coin)
        public static readonly Dictionary<string, string> CoinIds = new Dictionary<string, string> {
            { "BTC", "bitcoin" }, { "XMR", "monero" }, { "LTC", "litecoin" }, { "ETH", "ethereum" },
            { "USDT-TRC20", "tether" }, { "USDT-TON", "tether" }, { "GRAM", "the-open-network" } };

        static List<double[]> chartCache; static long chartAt;

        static Market() { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; }

        static object Get(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "Mozilla/5.0"; req.Timeout = 10000; req.ReadWriteTimeout = 10000;
            using (var resp = req.GetResponse())
            using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return Json.Parse(r.ReadToEnd());
        }

        static double? D(object v)
        {
            if (v == null) return null;
            double x;
            return double.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture, out x) ? x : (double?)null;
        }

        static long Unix(string iso)
        {
            DateTime t;
            return DateTime.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)
                ? (long)(t - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds : 0;
        }

        static IEnumerable<Dictionary<string, object>> Items(object o)
        {
            var e = o as IEnumerable;
            if (e == null || o is string) yield break;
            foreach (var x in e) { var d = x as Dictionary<string, object>; if (d != null) yield return d; }
        }

        public static string Level(double? dev)
        {
            if (dev == null) return "unknown";
            var a = Math.Abs(dev.Value);
            return a >= AlertPct ? "alert" : a >= WarnPct ? "warn" : "ok";
        }

        public static MarketData Fetch()
        {
            var md = new MarketData { Updated = Nostr.Now() };
            long now = md.Updated;
            try { HitBtc(md, now); } catch (Exception ex) { md.Errors.Add("HitBTC: " + ex.Message); }
            try { CoinGecko(md); } catch (Exception ex) { md.Errors.Add("CoinGecko: " + ex.Message); }
            try
            {
                if (chartCache == null || now - chartAt > 3600)
                {
                    var js = Json.Obj(Get(Cg + "/coins/bytecoin/market_chart?vs_currency=usd&days=30"));
                    chartCache = Json.List(js, "prices").Cast<object>().Select(p => ((IEnumerable)p).Cast<object>().Select(x => D(x) ?? 0).ToArray())
                        .Where(p => p.Length == 2).ToList();
                    chartAt = now;
                }
                md.Chart = chartCache;
            }
            catch (Exception ex) { md.Errors.Add("CoinGecko chart: " + ex.Message); if (chartCache != null) md.Chart = chartCache; }
            Reference(md);
            return md;
        }

        static void HitBtc(MarketData md, long now)
        {
            var syms = Json.Obj(Get(Hit + "/symbol?symbols=" + string.Join(",", HitSymbols)))
                .Where(kv => Json.S(Json.Obj(kv.Value), "status") == "working").ToDictionary(kv => kv.Key, kv => Json.Obj(kv.Value));
            if (syms.Count == 0) return;
            var conv = syms.Values.Select(v => Json.S(v, "quote_currency")).Where(q => QuoteToUsdt.ContainsKey(q)).Select(q => QuoteToUsdt[q]).Distinct().ToList();
            var tick = Json.Obj(Get(Hit + "/ticker?symbols=" + string.Join(",", syms.Keys.Concat(conv))));
            var k = new Dictionary<string, double> { { "USDT", 1.0 } };
            foreach (var q in QuoteToUsdt) { var t = Json.Obj(tick, q.Value); var l = D(Json.S(t, "last")); if (l != null) k[q.Key] = l.Value; }
            // daily closes of BTC/ETH for old candles and volumes
            var convDays = new Dictionary<string, Dictionary<string, double>>();
            foreach (var q in QuoteToUsdt.Where(q => conv.Contains(q.Value)))
            {
                try { convDays[q.Key] = Items(Get(Hit + "/candles/" + q.Value + "?period=D1&limit=32")).ToDictionary(c => Json.S(c, "timestamp").Substring(0, 10), c => D(Json.S(c, "close")) ?? 0); }
                catch (Exception ex) { md.Errors.Add("HitBTC " + q.Value + ": " + ex.Message); }
            }
            var since = DateTime.UtcNow.AddDays(-30).ToString("yyyy-MM-dd'T'00:00:00'Z'", CultureInfo.InvariantCulture);
            foreach (var s in syms.OrderBy(x => x.Key))
            {
                var quote = Json.S(s.Value, "quote_currency");
                if (!k.ContainsKey(quote)) { md.Errors.Add("HitBTC " + s.Key + ": no " + quote + "/USDT rate"); continue; }
                double kq = k[quote];
                var t = Json.Obj(tick, s.Key) ?? new Dictionary<string, object>();
                var row = new MarketRow { Exchange = "HitBTC", Pair = Json.S(s.Value, "name") ?? s.Key, Symbol = s.Key, Quote = quote,
                    Url = "https://hitbtc.com/" + Json.S(s.Value, "base_currency").ToLowerInvariant() + "-to-" + quote.ToLowerInvariant() };
                row.Last = D(Json.S(t, "last"));
                double? bid = D(Json.S(t, "bid")), ask = D(Json.S(t, "ask"));
                row.PriceUsdt = row.Last * kq; row.BidUsdt = bid * kq; row.AskUsdt = ask * kq;
                if (bid > 0 && ask > 0) row.SpreadPct = (ask - bid) / ask * 100;
                row.Vol24Usdt = (D(Json.S(t, "volume_quote")) ?? 0) * kq;
                try
                {
                    var tr = Items(Get(Hit + "/trades/" + s.Key + "?limit=1")).FirstOrDefault();
                    if (tr != null) row.LastTrade = Unix(Json.S(tr, "timestamp"));
                }
                catch (Exception ex) { md.Errors.Add("HitBTC " + s.Key + " trades: " + ex.Message); }
                try
                {
                    foreach (var c in Items(Get(Hit + "/candles/" + s.Key + "?period=D1&from=" + since + "&limit=31")))
                    {
                        var ts = Unix(Json.S(c, "timestamp"));
                        if (now - ts > 31 * 86400) continue;
                        double kd = kq, x;
                        Dictionary<string, double> days;
                        if (quote != "USDT" && convDays.TryGetValue(quote, out days) && days.TryGetValue(Json.S(c, "timestamp").Substring(0, 10), out x) && x > 0) kd = x;
                        if (now - ts <= ActiveDays * 86400) { row.Vol7Usdt += (D(Json.S(c, "volume_quote")) ?? 0) * kd; row.Vol7Bcn += D(Json.S(c, "volume")) ?? 0; }
                    }
                }
                catch (Exception ex) { md.Errors.Add("HitBTC " + s.Key + " candles: " + ex.Message); }
                row.Active = row.LastTrade > 0 && now - row.LastTrade <= ActiveDays * 86400 && row.Vol7Usdt > 0;
                md.Rows.Add(row);
            }
        }

        static void CoinGecko(MarketData md)
        {
            var ids = string.Join(",", CoinIds.Values.Distinct().Concat(new[] { "bytecoin" }));
            var js = Json.Obj(Get(Cg + "/simple/price?ids=" + ids + "&vs_currencies=usd&include_last_updated_at=true"));
            foreach (var c in CoinIds) { var p = D(Json.Obj(js, c.Value) != null ? Json.Obj(js, c.Value)["usd"] : null); if (p > 0) md.CoinUsd[c.Key] = p.Value; }
            var b = Json.Obj(js, "bytecoin");
            if (b != null) { md.CgPrice = D(b.ContainsKey("usd") ? b["usd"] : null); md.CgUpdated = Json.Long(b, "last_updated_at"); }
        }

        static void Reference(MarketData md)
        {
            var active = md.Rows.Where(r => r.Active && r.PriceUsdt > 0).Select(r => new[] { r.PriceUsdt.Value, r.Vol7Usdt }).ToList();
            if (active.Count >= 3)
            {
                var sorted = active.OrderBy(a => a[0]).ToList(); double total = sorted.Sum(a => a[1]), acc = 0;
                foreach (var a in sorted) { acc += a[1]; if (acc >= total / 2) { md.Ref = a[0]; break; } }
                md.RefMethod = "median"; md.RefMarkets = active.Count;
            }
            else if (active.Count > 0)
            {
                md.Ref = active.Sum(a => a[0] * a[1]) / active.Sum(a => a[1]); md.RefMethod = "average"; md.RefMarkets = active.Count;
            }
            else
            {
                var prices = md.Rows.Where(r => r.PriceUsdt > 0).Select(r => r.PriceUsdt.Value).OrderBy(x => x).ToList();
                if (prices.Count > 0) { md.Ref = prices.Count % 2 == 1 ? prices[prices.Count / 2] : (prices[prices.Count / 2 - 1] + prices[prices.Count / 2]) / 2; md.RefMethod = "last"; }
                else if (md.CgPrice > 0) { md.Ref = md.CgPrice; md.RefMethod = "coingecko"; }
                md.Indicative = true;
            }
            foreach (var r in md.Rows) { r.DevPct = Dev(md, r.PriceUsdt); r.Level = Level(r.DevPct); }
            md.CgDevPct = Dev(md, md.CgPrice); md.CgLevel = Level(md.CgDevPct);
            md.Vol24 = md.Rows.Sum(r => r.Vol24Usdt); md.Vol7 = md.Rows.Sum(r => r.Vol7Usdt);
        }

        public static double? Dev(MarketData md, double? priceUsdt)
        {
            if (md == null || md.Ref == null || md.Ref <= 0 || priceUsdt == null || priceUsdt <= 0) return null;
            return (priceUsdt.Value - md.Ref.Value) / md.Ref.Value * 100;
        }

        // Price of 1 BCN in USDT for an offer of `amount` BCN for `total` of `coin`.
        public static double? OfferUsdt(MarketData md, string amount, string total, string coin)
        {
            double a, t, k;
            if (md == null || !md.CoinUsd.TryGetValue(coin, out k)) return null;
            if (!double.TryParse(amount, NumberStyles.Float, CultureInfo.InvariantCulture, out a) || a <= 0) return null;
            if (!double.TryParse(total, NumberStyles.Float, CultureInfo.InvariantCulture, out t) || t <= 0) return null;
            return t * k / a;
        }

        // Market price of 1 BCN in `coin` (from the reference), for the create form.
        public static double? RefInCoin(MarketData md, string coin)
        {
            double k;
            if (md == null || md.Ref == null || !md.CoinUsd.TryGetValue(coin, out k) || k <= 0) return null;
            return md.Ref.Value / k;
        }

        // Total for `amount` BCN at the reference price: 4 significant digits, within the coin's decimals; null if it rounds to 0.
        public static string TotalAtMarket(MarketData md, string coin, decimal amount)
        {
            var p = RefInCoin(md, coin);
            if (p == null || amount <= 0) return null;
            double x = p.Value * (double)amount;
            if (double.IsNaN(x) || double.IsInfinity(x) || x <= 0 || x > 1e12) return null;
            int dec = coin.StartsWith("USDT") ? 6 : 8;
            int digits = Math.Min(dec, Math.Max(0, 3 - (int)Math.Floor(Math.Log10(x))));
            var r = Math.Round((decimal)x, digits);
            return r > 0 ? r.ToString("0." + new string('#', dec), CultureInfo.InvariantCulture) : null;
        }

        public static string Price(double? v)
        {
            if (v == null || double.IsNaN(v.Value)) return "—";
            var x = v.Value;
            if (x <= 0) return "0";
            if (x >= 1) return x.ToString("0.00", CultureInfo.InvariantCulture);
            int digits = Math.Max(2, 2 - (int)Math.Floor(Math.Log10(x)));
            return Math.Round(x, digits).ToString("0." + new string('#', digits), CultureInfo.InvariantCulture);
        }

        public static string Usd(double v)
        {
            if (v == 0) return "$0";
            return v < 1 ? "$" + Price(v) : "$" + v.ToString("#,0.##", CultureInfo.InvariantCulture).Replace(",", " ").Ltr();
        }
    }
}

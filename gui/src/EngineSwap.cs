// Swap trades (SPEC §3.1, mode A; §6.1 proto "swap" v1): an atomic swap BCN <-> BTC/LTC run by BasicSwap.
// The app does not hold swap keys or coins: each side runs its own BasicSwap (with BCN added, ../basicswap-bcn)
// and the app drives it over BasicSwap's JSON API. Nostr only lists the offer:
//   maker: BasicSwap offer (auto-accept) -> Nostr offer, tags proto=swap, pv=1, bsx=<BasicSwap offer id>
//   taker: its BasicSwap must have received that offer over BasicSwap's network -> bid for the full amount
// From then on both BasicSwaps run the protocol; the app polls the bid and shows the steps.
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
    public class BasicSwapClient
    {
        readonly string root;
        public BasicSwapClient(string url) { root = url.TrimEnd('/'); }

        // Every call is a POST: BasicSwap allows GET only for its listed read routes.
        public object Call(string path, Dictionary<string, object> body = null)
        {
            var req = (HttpWebRequest)WebRequest.Create(root + "/json/" + path);
            req.Method = "POST"; req.ContentType = "application/json"; req.Timeout = 60000; req.ReadWriteTimeout = 60000;
            var data = Encoding.UTF8.GetBytes(Json.Write(body ?? new Dictionary<string, object>()));
            using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            string text;
            using (var resp = req.GetResponse())
            using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8)) text = r.ReadToEnd();
            var o = Json.Parse(text);
            var d = o as Dictionary<string, object>;
            if (d != null && d.ContainsKey("error")) throw new Exception("BasicSwap: " + Json.S(d, "error"));
            return o;
        }

        // Sends coins out of a BasicSwap wallet; returns the txid. BCN takes "sweepall" (the whole balance), the script
        // coins "subfee" (the fee comes out of the amount: used for "all", so the whole balance can leave).
        public string Withdraw(string coin, string address, string amount, bool all)
        {
            var body = new Dictionary<string, object> { { "address", address }, { "value", amount } };
            if (coin == "BCN") body["sweepall"] = all; else body["subfee"] = all;
            return Json.S(Json.Obj(Call("wallets/" + coin.ToLowerInvariant() + "/withdraw", body)), "txid");
        }

        // spendable balance and deposit address of one BasicSwap wallet (ticker as in the app: BCN, LTC, BTC)
        public decimal Balance(string coin, out string address)
        {
            var w = Json.Obj(Call("wallets/" + coin.ToLowerInvariant()));
            address = Json.S(w, "deposit_address") ?? "";
            decimal b; return decimal.TryParse(Json.S(w, "balance"), NumberStyles.Float, CultureInfo.InvariantCulture, out b) ? b : 0;
        }

        public int AutoAcceptStrategy()
        {
            // the default "Accept All" automation strategy of a new BasicSwap
            // rows: [id, label, type]
            foreach (var s in ((IEnumerable)Call("automationstrategies")).Cast<object>().Select(x => ((IEnumerable)x).Cast<object>().ToArray()))
                if (s.Length > 1 && Convert.ToString(s[1]).IndexOf("Accept All", StringComparison.OrdinalIgnoreCase) >= 0)
                    return Convert.ToInt32(s[0], CultureInfo.InvariantCulture);
            throw new Exception("BasicSwap has no \"Accept All\" automation strategy");
        }

        // lockBlocks > 0 (test only): lock by blocks instead of hours; BasicSwap accepts it only in debug mode
        public string NewOffer(string coinFrom, string coinTo, string amtFrom, string amtTo, int lockHrs, int validHrs, int lockBlocks = 0)
        {
            var body = new Dictionary<string, object> {
                { "coin_from", coinFrom }, { "coin_to", coinTo }, { "amt_from", amtFrom }, { "amt_to", amtTo },
                { "swap_type", "adaptor_sig" }, { "validhrs", validHrs }, { "amt_var", false }, { "rate_var", false },
                { "automation_strat_id", AutoAcceptStrategy() } };
            if (lockBlocks > 0) { body["lock_type"] = 1; body["lock_blocks"] = lockBlocks; }  // SEQUENCE_LOCK_BLOCKS
            else body["lockhrs"] = lockHrs;
            return Json.S(Json.Obj(Call("offers/new", body)), "offer_id");
        }

        public Dictionary<string, object> Offer(string id)
        {
            var l = Call("offers/" + id) as IEnumerable;
            return l == null ? null : l.Cast<object>().Select(Json.Obj).FirstOrDefault();
        }

        // debugInd > 0 (test only): a BasicSwap DebugTypes value, e.g. 1 = stop after the script coin lock,
        // 5 = make an invalid BCN lock; BasicSwap applies it only in debug mode
        public string NewBid(string offerId, string amountFrom, int debugInd = 0)
        {
            var body = new Dictionary<string, object> { { "offer_id", offerId }, { "amount_from", amountFrom } };
            if (debugInd > 0) body["debugind"] = debugInd;
            return Json.S(Json.Obj(Call("bids/new", body)), "bid_id");
        }

        public Dictionary<string, object> Bid(string id) { return Json.Obj(Call("bids/" + id)); }

        public List<Dictionary<string, object>> BidsForOffer(string offerId)
        {
            var l = Call("bids", new Dictionary<string, object> { { "offer_id", offerId } }) as IEnumerable;
            return l == null ? new List<Dictionary<string, object>>() : l.Cast<object>().Select(Json.Obj).ToList();
        }
    }

    public partial class Engine
    {
        public static readonly string[] SwapCoins = { "BTC", "LTC" };  // script coins BasicSwap swaps against BCN
        public const int SwapLockHours = 24;
        // BasicSwap refuses an offer unless the script coin amount is MORE than its chain minimum (chainparams min_amount,
        // 100 000 units = 0.001 BTC / LTC on mainnet; found in the 03.12.2026 test, it said only "below min value for chain").
        public static readonly Dictionary<string, decimal> SwapMin = new Dictionary<string, decimal> { { "BTC", 0.001m }, { "LTC", 0.001m } };
        // left in the BasicSwap wallet for the network fees of the lock transaction
        public const decimal SwapBcnFee = 0.01m;
        public static readonly Dictionary<string, decimal> SwapCoinFee = new Dictionary<string, decimal> { { "BTC", 0.0001m }, { "LTC", 0.0001m } };

        // Coins out of the swap wallets (Wallet page, "Withdraw"): to the user's BCN wallet or any address.
        // amount null = everything. Refused while a swap of this app is running: its coins may still be needed.
        public string SwapWithdraw(string coin, string address, string amount)
        {
            address = (address ?? "").Trim();
            bool all = string.IsNullOrEmpty(amount);
            if (address.Length < 20 || !System.Text.RegularExpressions.Regex.IsMatch(address, @"\A[A-Za-z0-9]+\z")) throw new Exception("withdraw: bad address");
            if (coin == "BCN" && !System.Text.RegularExpressions.Regex.IsMatch(address, @"\A(2|bcnZ)[A-Za-z0-9]{90,120}\z")) throw new Exception("withdraw: bad address");
            if (!all && Amounts.Parse(amount, coin) == null) throw new Exception("withdraw: bad amount");
            if (Trades().Any(t => G(t, "proto") == "swap" && !SwapFinished(G(t, "state")) && G(t, "state") != "SWAP_OFFER"))
                throw new Exception("withdraw: a swap is running");
            var bsx = Bsx(); string dep;
            var have = bsx.Balance(coin, out dep);
            if (have <= 0) throw new Exception("withdraw: nothing to send");
            return bsx.Withdraw(coin, address, all ? have.ToString("0.########", CultureInfo.InvariantCulture) : amount, all);
        }

        // Said before BasicSwap is asked, in words the app can translate: the minimum, and the coins this side must lock.
        // iPay: "BCN" when this side locks BCN, otherwise the coin.
        void CheckSwapAmounts(BasicSwapClient bsx, string amount, string coin, string total, bool iLockBcn)
        {
            decimal a = decimal.Parse(amount, CultureInfo.InvariantCulture), t = decimal.Parse(total, CultureInfo.InvariantCulture), min;
            if (SwapMin.TryGetValue(coin, out min) && t <= min)
                throw new Exception("swap total too small: BasicSwap needs more than " + min.ToString(CultureInfo.InvariantCulture) + " " + coin);
            string addr; var unit = iLockBcn ? "BCN" : coin;
            var need = iLockBcn ? a + SwapBcnFee : t + SwapCoinFee[coin];
            var have = bsx.Balance(unit, out addr);
            if (have < need)
                throw new Exception("not enough in BasicSwap: " + have.ToString("0.########", CultureInfo.InvariantCulture) + " " + unit + " | "
                    + need.ToString("0.########", CultureInfo.InvariantCulture) + " " + unit);
        }

        BasicSwapClient Bsx()
        {
            if (string.IsNullOrEmpty(S.BasicSwapUrl)) throw new Exception("set the BasicSwap API address in Settings to use swaps");
            return new BasicSwapClient(S.BasicSwapUrl);
        }

        static string Ticker(string coin) { return coin; }  // the app's swap coins have BasicSwap's tickers

        // Test hooks for refund paths (swap_test.ps1), testnet only; BasicSwap honours them only in debug mode:
        // BCNP2P_SWAP_LOCK_BLOCKS=<n> locks offers by n blocks; BCNP2P_SWAP_DEBUGIND=<DebugTypes> goes with the bid.
        int TestHook(string name)
        {
            int v;
            return S.Net != "main" && int.TryParse(Environment.GetEnvironmentVariable(name), out v) && v > 0 ? v : 0;
        }

        string CreateSwapOffer(string side, string amount, string coin, string total)
        {
            if (Array.IndexOf(SwapCoins, coin) < 0) throw new Exception("swaps are for " + string.Join(", ", SwapCoins) + " only");
            // Selling BCN, BasicSwap's rate is BTC (or LTC) per BCN: below 1 satoshi at market (~6.6e-10 BTC,
            // Nov 2026). Stock BasicSwap rounds it to 0 and refuses the bids; BasicSwap with BCN from
            // basicswap-bcn includes rate_precision.py, which checks bids by amounts instead (see Unpatched below).
            CheckSwapLimits(amount);
            var bsx = Bsx();
            CheckSwapAmounts(bsx, amount, coin, total, side == "sell");
            // sell BCN: BasicSwap offer BCN -> coin; buy BCN: coin -> BCN
            int lockBlocks = TestHook("BCNP2P_SWAP_LOCK_BLOCKS");
            var bsxOffer = side == "sell" ? bsx.NewOffer("BCN", Ticker(coin), amount, total, SwapLockHours, 24, lockBlocks)
                                          : bsx.NewOffer(Ticker(coin), "BCN", total, amount, SwapLockHours, 24, lockBlocks);
            var offerId = Nostr.Hex(Nostr.Random(16));
            var tags = new List<string[]> {
                new[] {"d", offerId}, new[] {"k", side}, new[] {"f", coin}, new[] {"s", "pending"}, new[] {"amt", amount}, new[] {"fa", total},
                new[] {"pm", coin}, new[] {"network", S.Net}, new[] {"layer", "onchain"}, new[] {"y", AppTag}, new[] {"z", "order"},
                new[] {"proto", "swap"}, new[] {"pv", "1"}, new[] {"bsx", bsxOffer},
                new[] {"expiration", (Nostr.Now() + 86400).ToString(CultureInfo.InvariantCulture)} };
            var t = M("nostr_sk", Nostr.NewSecret(), "key", offerId, "offer_id", offerId, "role", "maker", "side", side == "sell" ? "seller" : "buyer",
                "amount", amount, "coin", coin, "total", total, "offer_tags", tags, "state", "SWAP_OFFER", "created", Nostr.Now(),
                "proto", "swap", "pv", 1L, "bsx_offer", bsxOffer);
            if (Nostr.Publish(S.Relays, Nostr.MakeEvent(G(t, "nostr_sk"), KOffer, "", tags)) == 0) throw new Exception("no relay accepted the offer");
            LogT(t, "swap offer: BasicSwap offer " + bsxOffer.Substring(0, 12) + "… (auto-accept), published on Nostr");
            Save(t);
            return offerId;
        }

        string TakeSwap(Offer o)
        {
            if (string.IsNullOrEmpty(o.Bsx)) throw new Exception("swap offer without a BasicSwap offer id");
            CheckSwapLimits(o.Amount);
            var bsx = Bsx();
            CheckSwapAmounts(bsx, o.Amount, o.Coin, o.Total, o.Side == "buy");   // taking a buy offer: I sell, I lock BCN
            var bo = bsx.Offer(o.Bsx);
            if (bo == null) throw new Exception("your BasicSwap has not received this offer yet; try again in a minute");
            // bid for the whole offer: amount_from in the BasicSwap offer's coin_from
            string bid;
            try { bid = bsx.NewBid(o.Bsx, Json.S(bo, "amount_from"), TestHook("BCNP2P_SWAP_DEBUGIND")); }
            catch (Exception ex) { throw Unpatched(ex); }
            var t = M("key", o.Id, "offer_id", o.Id, "role", "taker", "side", o.Side == "sell" ? "buyer" : "seller", "amount", o.Amount, "coin", o.Coin,
                "total", o.Total, "peer_pk", o.Maker, "state", "SWAP_BID", "created", Nostr.Now(), "proto", "swap", "pv", 1L,
                "bsx_offer", o.Bsx, "bsx_bid", bid);
            LogT(t, "bid " + bid.Substring(0, 12) + "… sent through BasicSwap");
            Save(t);
            return o.Id;
        }

        // A BasicSwap without basicswap-bcn's rate precision patch refuses bids whose price is below
        // one unit of coin_to per coin_from (BCN sold for BTC at market): say what to do.
        static Exception Unpatched(Exception ex)
        {
            return ex.Message.Contains("Bid rate must be greater than zero")
                ? new Exception("your BasicSwap cannot handle a price below 1 satoshi per BCN: install BCN with basicswap-bcn (register_bcn.py includes rate_precision.py)")
                : ex;
        }

        // BasicSwap bid state -> app step. Seen on the test env (BCN -> BTC, taker): Request sent, Delaying, Accepted,
        // Exchanged script lock tx sigs msg, Script coin spend tx valid, Script coin locked, Scriptless coin locked,
        // Script coin lock released, Script tx redeemed, Delaying, Scriptless tx redeemed, Completed.
        // "Delaying" also comes between later steps, so stages only move forward (see SwapAdvance).
        // Refund path (basicswap_util.strBidState): "Script pre-refund tx in chain" -> the script coin's refund tx is
        // mined, its second lock runs; "Scriptless tx recovered" -> the BCN seller got its BCN back;
        // "Failed, refunded" (final). "Failed, swiped[, sending mercy|recovering]": the BTC buyer did not refund in
        // time and the BCN seller took the script coin; the BasicSwap keeps working on it until "recovered",
        // "mercy unused" or plain "Failed, swiped".
        static readonly string[] SwapOrder = { "SWAP_OFFER", "SWAP_BID", "SWAP_ALOCK", "SWAP_BLOCK", "SWAP_DONE" };
        public static string SwapStage(string bidState)
        {
            var s = (bidState ?? "").ToLowerInvariant();
            if (s.Contains("pre-refund") || s.Contains("tx recovered") || s.Contains("sending mercy") || s.Contains("recovering"))
                return "SWAP_REFUNDING";
            if (s.Contains("swiped")) return "SWAP_SWIPED";
            // BasicSwap "Error" waits for the user: it can be fixed and the swap goes on (03.12.2026: walletd path),
            // so it is not the end of the swap and the app keeps following it
            if (s == "error") return "SWAP_ERROR";
            if (s.Contains("failed") || s.Contains("timed-out") || s.Contains("abandoned") || s.Contains("error") || s.Contains("rejected") || s.Contains("expired"))
                return s.Contains("refunded") ? "SWAP_REFUNDED" : "SWAP_FAILED";
            if (s == "completed") return "SWAP_DONE";
            if (s.Contains("scriptless coin locked") || s.Contains("lock released") || s.Contains("tx redeemed")) return "SWAP_BLOCK";
            if (s.Contains("script coin locked")) return "SWAP_ALOCK";
            return "SWAP_BID";
        }

        public static int SwapRank(string st) { return Array.IndexOf(SwapOrder, st); }

        public static bool SwapFinished(string st) { return st == "SWAP_DONE" || st == "SWAP_FAILED" || st == "SWAP_REFUNDED" || st == "SWAP_SWIPED" || st == "WITHDRAWN"; }

        // off the normal path: once there, a later "Delaying" must not move the trade back to a step
        public static bool SwapRefundPath(string st) { return st == "SWAP_REFUNDING" || st == "SWAP_FAILED" || st == "SWAP_REFUNDED" || st == "SWAP_SWIPED"; }

        void SwapAdvance(Dictionary<string, object> t)
        {
            // a swiped swap is over for the user, but BasicSwap may still send or use the mercy output: keep reading it
            var st0 = G(t, "state");
            // marked failed by an earlier version only because BasicSwap said "Error": followed again
            bool errFailed = st0 == "SWAP_FAILED" && string.Equals(G(t, "bsx_state"), "Error", StringComparison.OrdinalIgnoreCase);
            if ((SwapFinished(st0) && st0 != "SWAP_SWIPED" && !errFailed) || string.IsNullOrEmpty(S.BasicSwapUrl)) return;
            var bsx = Bsx();
            if (G(t, "bsx_bid") == null)
            {
                // maker: wait for a bid on our BasicSwap offer (auto-accepted by BasicSwap)
                // follow the earliest bid that is still alive: an earlier one may have been rejected or expired
                var bids = bsx.BidsForOffer(G(t, "bsx_offer")).OrderBy(x => Json.Long(x, "created_at")).ToList();
                var b = bids.FirstOrDefault(x => !SwapRefundPath(SwapStage(Json.S(x, "bid_state"))));                if (b == null) return;
                t["bsx_bid"] = Json.S(b, "bid_id");
                t["state"] = "SWAP_BID";
                LogT(t, "bid " + G(t, "bsx_bid").Substring(0, 12) + "… received, BasicSwap accepts it");
                var tags = Json.List(t, "offer_tags").Cast<object>().Select(x => ((IEnumerable)x).Cast<object>().Select(y => (string)y).ToArray())
                    .Select(x => x[0] == "s" ? new[] { "s", "in-progress" } : x).ToList();
                Nostr.Publish(S.Relays, Nostr.MakeEvent(G(t, "nostr_sk"), KOffer, "", tags));
            }
            var bid = bsx.Bid(G(t, "bsx_bid"));
            var bs = Json.S(bid, "bid_state");
            if (bs != G(t, "bsx_state"))
            {
                t["bsx_state"] = bs;
                var st = SwapStage(bs); var cur = G(t, "state");
                bool fromError = cur == "SWAP_ERROR" || errFailed;
                // steps only move forward; refund/failure states always apply, and nothing leads back from them;
                // out of an error the swap goes back to the step BasicSwap reports
                if (st == "SWAP_ERROR") t["state"] = "SWAP_ERROR";
                else if (SwapRefundPath(st)) t["state"] = st;
                else if (fromError) t["state"] = t["swap_reached"] = SwapRank(st) >= SwapRank(G(t, "swap_reached") ?? "SWAP_BID") ? st : G(t, "swap_reached");
                else if (!SwapRefundPath(cur) && SwapRank(st) > SwapRank(cur)) t["state"] = t["swap_reached"] = st;
                LogT(t, "BasicSwap: " + bs);
            }
            foreach (var k in new[] { "state_description", "expired_at", "coin_a_lock_refund_tx_est_final", "amt_from", "amt_to", "coin_from", "coin_to", "reverse_bid" })
                if (bid.ContainsKey(k)) t["bsx_" + k] = bid[k];
        }
    }
}

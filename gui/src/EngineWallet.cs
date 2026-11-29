using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace BcnP2P
{
    public class WalletOp { public string Kind, TradeKey, Tx; public long Net, Fee, Time, Height; public bool Confirmed; }

    // What the UI shows about the connected walletd. Read only.
    public class WalletInfo
    {
        public bool Ok, Synced; public string Error;         // Error: "nowallet" | "chain" | text
        public long Spendable, Pending, Height, NodeHeight;
        public long Escrow, Claimable; public int EscrowCount, ClaimableCount;   // ours in trades, not in this wallet
        public string Address;
        public int PendingBlocks = -1;                       // blocks until all pending coins can be spent; -1 unknown
        public long StalledMin;                              // walletd stands still while the node goes on: minutes; 0 = fine
        public List<WalletOp> Ops;                           // newest first; null = not asked for
    }

    public partial class Engine
    {
        public const int MatureDepth = 6;            // walletd spends outputs with 6 confirmations
        public const long FeeReserve = Atomic / 10;  // kept back by "All": a transaction of many small outputs costs some 0.02 BCN

        long stallHeight = -1; DateTime stallSince = DateTime.UtcNow;
        public void ResetStall() { stallHeight = -1; }

        public WalletInfo Wallet(bool history)
        {
            var w = new WalletInfo();
            var trades = Trades().Where(x => ProtoOf(x) != "swap" && G(x, "role") != "arbiter").ToList();
            foreach (var t in trades)
            {
                var d = Amounts.Parse(G(t, "amount"), "BCN"); if (d == null) continue;
                long a = (long)(d.Value * Atomic); var st = State(t);
                if (st == "CLAIMABLE") { w.Claimable += a; w.ClaimableCount++; }
                else if (G(t, "side") == "seller" && (st == "LOCKED" || st == "PAID" || st == "DISPUTE" || st == "FUNDED") && t.ContainsKey("deposit_tx")) { w.Escrow += a; w.EscrowCount++; }
            }
            Dictionary<string, object> status;
            try { status = Json.Obj(Rpc(S.Walletd, "get_status")); } catch { w.Error = "nowallet"; return w; }
            w.Height = Json.Long(status, "top_block_height");
            try { w.NodeHeight = NodeHeight(); } catch { w.NodeHeight = 0; }
            // walletd can stop syncing for good after a connection that hung (no error ever came, seen in net_test): its
            // height stands while the node's goes on. Noticed after 10 minutes and 3 blocks; the UI says so (and restarts
            // the app's own test wallet).
            if (w.Height != stallHeight) { stallHeight = w.Height; stallSince = DateTime.UtcNow; }
            else if (w.NodeHeight - w.Height >= 3 && (DateTime.UtcNow - stallSince).TotalMinutes >= 10) w.StalledMin = (long)(DateTime.UtcNow - stallSince).TotalMinutes;
            // a walletd of the main network in test mode: no balance and no address to send test coins to (or real ones from)
            if (S.Net == "test" && Math.Max(w.Height, w.NodeHeight) > 1000000) { w.Error = "chain"; return w; }
            if (S.Net == "main" && w.NodeHeight > 0 && Math.Min(w.Height, w.NodeHeight) < 1000000) { w.Error = "chain"; return w; }
            if (w.NodeHeight > 0 && Math.Abs(w.NodeHeight - w.Height) > 100) { w.Error = "chain"; return w; }
            try
            {
                w.Synced = w.NodeHeight > 0 && w.NodeHeight - w.Height <= 1;
                var b = Json.Obj(Rpc(S.Walletd, "get_balance"));
                w.Spendable = Json.Long(b, "spendable"); w.Pending = Json.Long(b, "locked_or_unconfirmed");
                w.Address = Json.List(Json.Obj(Rpc(S.Walletd, "get_addresses")), "addresses").Cast<object>().First() as string;
                w.Ok = true;      // the rest is extra: without it the balance is still shown
                if (w.Pending > 0) try
                {
                    int need = 0;
                    foreach (var o in Json.List(Json.Obj(Rpc(S.Walletd, "get_unspents")), "locked_or_unconfirmed").Cast<object>().Select(Json.Obj))
                    {
                        long h = Json.Long(o, "height");
                        if (Json.Long(o, "unlock_block_or_timestamp") > 0) { need = -1; break; }     // time-locked: no estimate
                        need = Math.Max(need, h <= 0 || h > w.Height ? MatureDepth : (int)Math.Max(1, h + MatureDepth - 1 - w.Height));
                    }
                    w.PendingBlocks = need > 0 ? need : -1;
                }
                catch { }
                if (history) try { w.Ops = Ops(w.Height, trades); } catch { }
            }
            catch (Exception ex) { w.Error = ex.Message; }
            return w;
        }

        List<WalletOp> Ops(long top, List<Dictionary<string, object>> trades)
        {
            var r = Json.Obj(Rpc(S.Walletd, "get_transfers", M("desired_transactions_count", 30)));
            var list = new List<WalletOp>();
            foreach (var bl in Json.List(r, "blocks").Cast<object>().Select(Json.Obj))
                foreach (var tx in Json.List(bl, "transactions").Cast<object>().Select(Json.Obj))
                {
                    var o = new WalletOp { Tx = Json.S(tx, "hash"), Height = Json.Long(tx, "block_height") };
                    bool spends = false;
                    foreach (var tr in Json.List(tx, "transfers").Cast<object>().Select(Json.Obj))
                        if (Json.Bool(tr, "ours")) { long a = Json.Long(tr, "amount"); o.Net += a; if (a < 0) spends = true; }
                    if (spends) o.Fee = Json.Long(tx, "fee");
                    o.Confirmed = (Json.S(tx, "block_hash") ?? "").Trim('0') != "";
                    o.Time = o.Confirmed ? Json.Long(tx, "timestamp") : Nostr.Now();
                    var dep = trades.FirstOrDefault(t => G(t, "deposit_tx") == o.Tx && G(t, "side") == "seller");
                    var cl = trades.FirstOrDefault(t => G(t, "claim_tx") == o.Tx);
                    o.TradeKey = dep != null ? G(dep, "key") : cl != null ? G(cl, "key") : null;
                    o.Kind = dep != null ? "deposit" : cl != null ? (G(cl, "side") == "seller" ? "refund" : "claim") : o.Net >= 0 ? "in" : "out";
                    list.Add(o);
                }
            return list.OrderByDescending(x => x.Confirmed ? x.Height : long.MaxValue).ToList();
        }

        // Sending is for the app's own test wallet only; a user's walletd is never spent from here except for a deposit.
        public string SendTest(string address, decimal amount)
        {
            using (Gate())
            {
                if (!TestWallet.Wanted(S)) throw new Exception("sending works only with the app's test wallet");
                if (!System.Text.RegularExpressions.Regex.IsMatch(address ?? "", @"\A[A-Za-z0-9]{90,120}\z")) throw new Exception("bad address");
                if (Amounts.Parse(Amounts.Text(amount), "BCN") == null) throw new Exception("bad amount");
                var src = MyAddress();
                var tx = Json.Obj(Rpc(S.Walletd, "create_transaction", M(
                    "transaction", M("transfers", new object[] { M("address", address, "amount", (long)(amount * Atomic)) }, "anonymity", Anonymity),
                    "spend_addresses", new object[] { src }, "change_address", src)));
                Rpc(S.Walletd, "send_transaction", M("binary_transaction", Json.S(tx, "binary_transaction")));
                return Json.S(Json.Obj(tx, "transaction"), "hash");
            }
        }
    }
}

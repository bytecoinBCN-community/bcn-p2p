using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BcnP2P
{
    // The wallet card in the side panel, the Wallet page, and "available" hints where an amount is entered.
    public partial class MainWindow
    {
        WalletInfo wi;                       // last state, set by the background loop
        StackPanel navCard, walBal, walOps; TextBox walAddr; Image walQr; TextBlock walState; Border walSendCard; FrameworkElement walAddrCard;
        string walQrFor;

        string BcnT(long atomic) { return Fmt(Engine.Bcn(atomic)); }
        double? UsdtOf(long atomic) { return S.ShowMarket && market != null && market.Ref != null ? market.Ref * (double)atomic / Engine.Atomic : (double?)null; }
        static TextBlock Wrap(TextBlock t) { t.TextWrapping = TextWrapping.Wrap; return t; }

        string WalletProblem() { return wi == null ? L.T("wal.loading") : wi.Error == "nowallet" ? L.T("nav.nowallet") : wi.Error == "chain" ? L.T("wal.chain") : wi.Error; }
        string PendingText()
        {
            var t = L.F("bal.pending", BcnT(wi.Pending));
            return wi.PendingBlocks > 0 ? t + " " + L.F("wal.ready", wi.PendingBlocks, wi.PendingBlocks * 2) : t;
        }

        UIElement BuildNavCard()
        {
            navCard = new StackPanel();
            var b = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 14), Child = navCard, Cursor = Cursors.Hand };
            b.SetResourceReference(Border.BackgroundProperty, "Bg"); b.SetResourceReference(Border.BorderBrushProperty, "Line");
            b.MouseLeftButtonUp += (a, c) => navs[5].IsChecked = true;
            b.ToolTip = L.T("wal.open");
            return b;
        }

        void FillNavCard()
        {
            navCard.Children.Clear();
            navCard.Children.Add(U.T(L.T("nav.wallet2").ToUpper() + " · " + (S.Net == "main" ? L.T("net.main") : L.T("net.test")), 10, "Muted", true));
            // no wallet is a problem to see at once (red), not a grey note; while it is still loading it stays grey
            if (wi == null || !wi.Ok) { navCard.Children.Add(Wrap(U.T((wi != null ? "⚠ " : "") + WalletProblem(), 12, wi != null ? "Bad" : "Muted", wi != null))); }
            else
            {
                U.Add(navCard, Wrap(U.T(BcnT(wi.Spendable) + " BCN", 17, "Text", true)), 4);
                var usd = UsdtOf(wi.Spendable);
                if (usd != null && usd > 0) navCard.Children.Add(U.T("≈ " + Market.Price(usd) + " USDT", 11, "Muted"));
                if (wi.Pending > 0) U.Add(navCard, Wrap(U.T(PendingText(), 11, "Warn")), 4);
            }
            if (wi != null && wi.Escrow > 0) U.Add(navCard, Wrap(U.T(L.F("wal.escrow", BcnT(wi.Escrow), wi.EscrowCount), 11, "Muted")), 4);
            if (wi != null && wi.Claimable > 0) U.Add(navCard, Wrap(U.T(L.F("wal.claimable", BcnT(wi.Claimable)), 11, "Good")), 4);
            if (wi != null && wi.Ok && wi.StalledMin > 0) U.Add(navCard, Wrap(U.T("⚠ " + L.F("wal.stalled", wi.StalledMin, wi.Height, wi.NodeHeight), 11, "Bad", true)), 4);
            // node height 0 = the node did not answer (no internet): "Syncing 3674031 / 0" said nothing
            else if (wi != null && wi.Ok && !wi.Synced && wi.NodeHeight <= 0) U.Add(navCard, Wrap(U.T("⚠ " + L.T("wal.nonode"), 11, "Warn")), 4);
            else if (wi != null && wi.Ok && !wi.Synced) U.Add(navCard, Wrap(U.T(L.F("wal.syncing", wi.Height, wi.NodeHeight), 11, "Muted")), 4);
        }

        FrameworkElement BuildWallet()
        {
            Grid content;
            var g = PageGrid(out content, U.H1(L.T("nav.wallet2")));
            walBal = new StackPanel(); walOps = new StackPanel();
            walQrFor = null;
            walState = Wrap(U.T("", 12, "Muted"));
            walAddr = new TextBox { IsReadOnly = true, Style = U.St("Field"), FontFamily = U.Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            walQr = new Image { Width = 132, Height = 132, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 8, 0, 0) };
            var copy = U.Btn(L.T("btn.copy"), "Small", (a, b) => { try { if (walAddr.Text != "") { Clipboard.SetText(walAddr.Text); Toast(L.T("toast.copied"), 3); } } catch { } }, U.IcCopy);
            copy.HorizontalAlignment = HorizontalAlignment.Left;
            walAddrCard = U.Card(U.V(8, U.H2(L.T("wal.address")), Wrap(U.T(L.T("wal.address.hint"), 12, "Muted")), walAddr, copy, walQr));

            var to = U.Field("", L.T("wal.send.to")); to.FontFamily = U.Mono; to.FontSize = 12;
            var am = U.Field("", L.T("create.amount"));
            var send = U.Btn(L.T("wal.send"), "Secondary", (a, b) =>
            {
                bool amb; var d = Amounts.Typed(am.Text, "BCN", out amb);
                if (amb) { Toast(L.T("create.ambiguous"), 8); return; }
                var adr = to.Text.Trim();
                if (d == null || !System.Text.RegularExpressions.Regex.IsMatch(adr, @"\A[A-Za-z0-9]{90,120}\z")) { Toast(L.T("wal.send.bad"), 8); return; }
                if (wi != null && wi.Ok && d.Value * Engine.Atomic >= wi.Spendable) { Toast(ShortText((long)(d.Value * Engine.Atomic)), 10); return; }
                Confirm(L.T("wal.send"), L.F("wal.send.q", Fmt(Amounts.Text(d.Value)), adr), () => Bg(L.T("toast.sending"), () => E.SendTest(adr, d.Value), () => { am.Text = ""; Toast(L.T("wal.sent"), 8); }));
            });
            send.HorizontalAlignment = HorizontalAlignment.Left;
            var faucet = U.Btn(L.T("tw.faucet"), "Secondary", (a, b) => AskFaucet()); faucet.HorizontalAlignment = HorizontalAlignment.Left;
            walSendCard = U.Card(U.V(8, U.H2(L.T("tw.title")), Wrap(U.T(L.T("tw.hint"), 12, "Muted")), faucet, U.T(L.T("wal.send.to"), 12, "Muted"), to, U.T(L.T("create.amount"), 12, "Muted"), am, send));
            // swaps pay from BasicSwap's own wallets: their balances and where to send coins for a swap
            bsxRows = new StackPanel();
            var bsxCard = BsxLocal.Available || Protocols.SwapEnabled
                ? U.Card(U.V(8, U.H2(L.T("bsx.wal.t")), Wrap(U.T(L.T("bsx.wal.hint"), 12, "Muted")), bsxRows,
                    U.ActionLink(L.T("bsx.open"), () => U.OpenUrl(string.IsNullOrEmpty(S.BasicSwapUrl) ? BsxLocal.Url : S.BasicSwapUrl), 13)))
                : null;
            var left = U.V(12, U.Card(U.V(10, walBal, walState)), walAddrCard, bsxCard, walSendCard);
            var right = U.Card(U.V(8, U.H2(L.T("wal.ops")), walOps));
            right.VerticalAlignment = VerticalAlignment.Top;
            content.Children.Add(U.Scroll(U.Columns("1*", left, 16, null, "1*", right)));
            return g;
        }

        void AskFaucet()
        {
            Toast(L.T("tw.asking"), 30);
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string msg;
                try { msg = L.F("tw.sent", TestWallet.Faucet(E.MyAddress())); } catch (Exception ex) { msg = Explain(ex.Message); }
                Dispatcher.BeginInvoke(new Action(() => Toast(msg, 12)));
            });
        }

        static FrameworkElement Line2(string label, string value, string brush, bool big = false)
        {
            var v = U.T(value, big ? 22 : 14, brush, true); var l = U.T(label, 12, "Muted"); l.VerticalAlignment = VerticalAlignment.Center;
            var d = new DockPanel { Margin = new Thickness(0, 0, 0, 6) }; DockPanel.SetDock(v, Dock.Right); d.Children.Add(v); d.Children.Add(l);
            return d;
        }

        StackPanel bsxRows; string bsxRowsSig;
        void FillBsxRows()
        {
            if (bsxRows == null) return;
            if (Protocols.SwapEnabled && (DateTime.UtcNow - bsxBalAt).TotalSeconds > 30) LoadBsxBal(FillBsxRows);
            var sig = !Protocols.SwapEnabled ? "off" : bsxBal == null ? "none" : string.Join("|", bsxBal.Select(k => k.Key + k.Value + (bsxAddr != null && bsxAddr.ContainsKey(k.Key) ? bsxAddr[k.Key] : "")));
            if (sig == bsxRowsSig) return;   // redrawn only when something changed: a selection in an address box survives
            bsxRowsSig = sig; bsxRows.Children.Clear();
            if (!Protocols.SwapEnabled) { bsxRows.Children.Add(Wrap(U.T(L.T("bsx.wal.off"), 12, "Muted"))); return; }
            if (bsxBal == null) { bsxRows.Children.Add(Wrap(U.T(L.T("bsx.wal.none"), 12, "Warn"))); return; }
            foreach (var k in new[] { "BCN", "LTC", "BTC" })
            {
                if (!bsxBal.ContainsKey(k)) continue;
                bsxRows.Children.Add(Line2(k, (k == "BCN" ? Fmt(Amounts.Text(bsxBal[k])) : Amounts.Text(bsxBal[k])) + " " + k, "Text"));
                string ad; if (bsxAddr == null || !bsxAddr.TryGetValue(k, out ad) || ad == "") continue;
                var box = new TextBox { Text = ad, IsReadOnly = true, Style = U.St("Field"), FontFamily = U.Mono, FontSize = 11, TextWrapping = TextWrapping.Wrap };
                var cp = U.Btn(L.T("btn.copy"), "Small", (a, b) => { try { Clipboard.SetText(ad); Toast(L.T("toast.copied"), 3); } catch { } }, U.IcCopy);
                var kk = k; var have = bsxBal[k];
                var wd = U.Btn(L.T("wd.btn"), "Small", (a, b) => ShowWithdraw(kk, have));
                wd.IsEnabled = have > 0; wd.ToolTip = L.F("wd.tip", kk); ToolTipService.SetShowOnDisabled(wd, true);
                var btns = U.H(8, cp, wd); btns.HorizontalAlignment = HorizontalAlignment.Left;
                var row = U.V(4, box, btns); row.Margin = new Thickness(0, 0, 0, 10);
                bsxRows.Children.Add(row);
            }
        }

        // "Withdraw" from a swap wallet: BCN goes to the BCN wallet of this app by default (its address filled in)
        void ShowWithdraw(string coin, decimal have)
        {
            var sp = new StackPanel();
            sp.Children.Add(U.H2(L.F("wd.t", coin)));
            sp.Children.Add(Wrap(U.T(L.F("wd.avail", coin == "BCN" ? Fmt(Amounts.Text(have)) : Amounts.Text(have), coin), 13, "Muted")));
            var addr = U.Field(coin == "BCN" && wi != null && wi.Ok && !string.IsNullOrEmpty(wi.Address) ? wi.Address : "", L.T("wd.addr"));
            addr.FontFamily = U.Mono; addr.FontSize = 12; addr.TextWrapping = TextWrapping.Wrap;
            var amt = U.Field("", L.T("create.amount")); amt.Width = 260;
            var all = new CheckBox { Content = L.F("wd.all", coin == "BCN" ? Fmt(Amounts.Text(have)) : Amounts.Text(have), coin), IsChecked = true, Margin = new Thickness(0, 6, 0, 0) };
            all.SetResourceReference(Control.ForegroundProperty, "Text");
            Action sync = () => { amt.IsEnabled = all.IsChecked != true; if (all.IsChecked == true) amt.Text = ""; };
            all.Checked += (a, b) => sync(); all.Unchecked += (a, b) => sync(); sync();
            var la = U.Labeled(L.T("wd.addr"), addr, coin == "BCN" ? L.T("wd.addr.bcn") : L.F("wd.addr.coin", coin)); la.Margin = new Thickness(0, 14, 0, 0);
            var lm = U.Labeled(L.T("create.amount"), U.V(4, amt, all)); lm.Margin = new Thickness(0, 12, 0, 0);
            sp.Children.Add(la); sp.Children.Add(lm);
            // coins of offers that are still open are not set aside by BasicSwap: said, so an offer is not left unfunded
            int open = Trades().Count(t => Json.S(t, "proto") == "swap" && Json.S(t, "state") == "SWAP_OFFER");
            if (open > 0) { var w = Wrap(U.T("⚠ " + L.F("wd.open", open), 12, "Warn")); w.Margin = new Thickness(0, 12, 0, 0); sp.Children.Add(w); }
            var go = U.Btn(L.T("wd.go"), "Primary", (a, b) =>
            {
                var ad = addr.Text.Trim(); bool amb; var v = all.IsChecked == true ? null : Amounts.Typed(amt.Text, coin, out amb);
                if (ad.Length < 20 || (all.IsChecked != true && (v == null || v.Value <= 0 || v.Value > have))) { Toast(L.T("wd.bad"), 8); return; }
                var amount = v == null ? null : Amounts.Text(v.Value);
                CloseModal();
                string txid = null;
                Bg(L.T("toast.sending"), () => { txid = E.SwapWithdraw(coin, ad, amount); },
                   () => { bsxBalAt = DateTime.MinValue; bsxRowsSig = null; Inform(L.T("wd.done.t"), L.F("wd.done", amount ?? L.T("wd.everything"), coin, txid ?? "—")); FillBsxRows(); }, true);
            });
            var cancel = U.Btn(L.T("btn.cancel"), "Secondary", (a, b) => CloseModal());
            var bt = U.H(10, cancel, go); bt.HorizontalAlignment = HorizontalAlignment.Right; bt.Margin = new Thickness(0, 22, 0, 0);
            sp.Children.Add(bt);
            modalCard.Child = sp; overlay.Visibility = Visibility.Visible;
        }

        List<Dictionary<string, object>> Trades() { try { return E.Trades(); } catch { return new List<Dictionary<string, object>>(); } }

        void FillWallet()
        {
            FillBsxRows();
            walBal.Children.Clear();
            bool ok = wi != null && wi.Ok;
            if (!ok && wi == null) walBal.Children.Add(Wrap(U.T(WalletProblem(), 13, "Muted")));
            else if (!ok)
            {
                // what is wrong and what to do, with the way to the setting
                var box = U.V(6, U.T("⚠ " + L.T("wal.err.title"), 15, "Bad", true));
                if (wi.Error != "nowallet") box.Children.Add(Wrap(U.T(WalletProblem(), 12, "Text")));
                box.Children.Add(Wrap(U.T(wi.Error == "chain" ? L.T("wal.err.chain") : S.Walletd == BcnWalletLink.Name ? L.T("wal.err.bcnw") : L.F("wal.err.do", S.Walletd), 12, "Muted")));
                var go = U.Btn(L.T("wal.err.settings"), "Secondary", (a, b) => navs[4].IsChecked = true, U.IcSettings); go.HorizontalAlignment = HorizontalAlignment.Left; go.Margin = new Thickness(0, 4, 0, 0);
                box.Children.Add(go);
                var bb = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 14, 12), Child = box, Margin = new Thickness(0, 0, 0, 10) };
                bb.SetResourceReference(Border.BackgroundProperty, "BadBg");
                walBal.Children.Add(bb);
            }
            else
            {
                walBal.Children.Add(Line2(L.T("wal.available"), BcnT(wi.Spendable) + " BCN", "Text", true));
                var usd = UsdtOf(wi.Spendable);
                if (usd != null && usd > 0) { var u = U.T("≈ " + Market.Price(usd) + " USDT", 12, "Muted"); u.HorizontalAlignment = HorizontalAlignment.Right; walBal.Children.Add(u); }
                walBal.Children.Add(Line2(L.T("wal.pending"), BcnT(wi.Pending) + " BCN", wi.Pending > 0 ? "Warn" : "Muted"));
                if (wi.PendingBlocks > 0) { var p = U.T(L.F("wal.ready", wi.PendingBlocks, wi.PendingBlocks * 2), 12, "Muted"); p.HorizontalAlignment = HorizontalAlignment.Right; p.Margin = new Thickness(0, -4, 0, 6); walBal.Children.Add(p); }
            }
            if (wi != null)
            {
                walBal.Children.Add(Line2(L.F("wal.inescrow", wi.EscrowCount), BcnT(wi.Escrow) + " BCN", "Muted"));
                if (wi.Claimable > 0) walBal.Children.Add(Line2(L.T("wal.toclaim"), BcnT(wi.Claimable) + " BCN", "Good"));
                if (ok) walBal.Children.Add(Line2(L.T("wal.total"), BcnT(wi.Spendable + wi.Pending + wi.Escrow + wi.Claimable) + " BCN", "Text"));
            }
            walState.Text = wi == null || wi.Error == "nowallet" ? S.Walletd : (wi.StalledMin > 0 ? "⚠ " + L.F("wal.stalled", wi.StalledMin, wi.Height, wi.NodeHeight) : !wi.Synced && wi.NodeHeight <= 0 ? "⚠ " + L.T("wal.nonode") : L.F(wi.Synced ? "wal.synced" : "wal.syncing", wi.Height, wi.NodeHeight)) + "\n" + S.Walletd;
            walState.SetResourceReference(TextBlock.ForegroundProperty, wi != null && wi.StalledMin > 0 ? "Bad" : "Muted");
            walAddrCard.Visibility = ok ? Visibility.Visible : Visibility.Collapsed;
            walSendCard.Visibility = ok && TestWallet.Wanted(S) ? Visibility.Visible : Visibility.Collapsed;
            if (ok && walAddr.Text != wi.Address) walAddr.Text = wi.Address;
            if (ok && walQrFor != wi.Address) { walQrFor = wi.Address; try { walQr.Source = Qr.Image(wi.Address); } catch { walQr.Source = null; } }
            walOps.Children.Clear();
            if (!ok && wi != null) { walOps.Children.Add(Wrap(U.T(L.T("wal.err.ops"), 12, "Muted"))); return; }
            if (!ok || wi.Ops == null) { walOps.Children.Add(U.T(L.T("wal.loading"), 12, "Muted")); return; }
            if (wi.Ops.Count == 0) { walOps.Children.Add(U.T(L.T("wal.ops.none"), 12, "Muted")); return; }
            foreach (var o in wi.Ops.Take(30))
            {
                var what = L.T("wal.op." + o.Kind) + (o.TradeKey != null ? " #" + o.TradeKey.Substring(0, 6) : "");
                var when = o.Confirmed ? DateTimeOffset.FromUnixTimeSeconds(o.Time).LocalDateTime.ToString("g") + " · " + L.F("wal.block", o.Height) : L.T("wal.unconfirmed");
                if (o.Fee > 0) when += " · " + L.F("wal.fee", BcnT(o.Fee));
                var amt = U.T((o.Net >= 0 ? "+" : "−") + BcnT(Math.Abs(o.Net)), 14, o.Net >= 0 ? "Good" : "Text", true); amt.VerticalAlignment = VerticalAlignment.Center;
                var tx = o.Tx;
                var link = U.ActionLink(tx.Substring(0, 12) + "… " + L.T("btn.copy").ToLower(), () => { try { Clipboard.SetText(tx); Toast(L.T("toast.copied"), 3); } catch { } }, 11);
                var d = new DockPanel { Margin = new Thickness(0, 0, 0, 10) }; DockPanel.SetDock(amt, Dock.Right); d.Children.Add(amt);
                d.Children.Add(U.V(2, Wrap(U.T(what, 13, "Text")), Wrap(U.T(when, 11, "Muted")), link));
                walOps.Children.Add(d);
            }
        }

        // null = enough or unknown; otherwise why `need` cannot be sent now
        string ShortText(long need)
        {
            if (wi == null || !wi.Ok || need < wi.Spendable) return null;
            return need < wi.Spendable + wi.Pending ? L.F("bal.wait", BcnT(wi.Spendable), BcnT(wi.Pending)) : L.F("bal.short", BcnT(wi.Spendable));
        }
    }
}

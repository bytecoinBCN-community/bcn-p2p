using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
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

        // "Connected wallet" block under the logo, on every page (design 03.12.2026): state dot, wallet name, short address,
        // balance; syncing / not connected / test network said in the block itself; a click opens the details.
        Border navCardBorder;
        UIElement BuildNavCard()
        {
            navCard = new StackPanel();
            navCardBorder = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 12, 11), Margin = new Thickness(0, 0, 0, 14), Child = navCard, Cursor = Cursors.Hand };
            navCardBorder.SetResourceReference(Border.BackgroundProperty, "Bg"); navCardBorder.SetResourceReference(Border.BorderBrushProperty, "Line");
            navCardBorder.MouseLeftButtonUp += (a, c) => ShowWalletDetails();
            AutomationProperties.SetName(navCardBorder, L.T("wd2.title"));
            return navCardBorder;
        }

        string WalletName() { return S.Walletd == BcnWalletLink.Name ? BcnWalletLink.Name : (S.Walletd ?? "").Replace("http://", "").Replace("https://", ""); }
        static string ShortAddr(string a, int head = 8, int tail = 6) { return string.IsNullOrEmpty(a) || a.Length <= head + tail + 1 ? a ?? "" : (a.Substring(0, head) + "…" + a.Substring(a.Length - tail)).Ltr(); }
        bool WalletSyncing() { return wi != null && wi.Ok && !wi.Synced && wi.NodeHeight > 0; }

        void FillNavCard()
        {
            navCard.Children.Clear();
            bool ok = wi != null && wi.Ok, loading = wi == null;
            string dot = loading ? "Muted" : !ok ? "Bad" : wi.StalledMin > 0 || !wi.Synced ? "Warn" : "Good";
            navCardBorder.SetResourceReference(Border.BorderBrushProperty, !loading && !ok ? "Bad" : "Line");
            // first line: state dot, the wallet's name, the test network marked; ">" says it opens
            var name = U.T(ok || loading ? WalletName() : L.T("wd2.notconn"), 13, ok || loading ? "Text" : "Bad", true); name.VerticalAlignment = VerticalAlignment.Center; name.TextTrimming = TextTrimming.CharacterEllipsis;
            var head = new DockPanel();
            var chev = U.T("›", 15, "Muted"); chev.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(chev, Dock.Right); head.Children.Add(chev);
            if (S.Net != "main") { var tb = TagSmall(L.T("wd2.test"), "Accent"); DockPanel.SetDock(tb, Dock.Right); tb.Margin = new Thickness(6, 0, 6, 0); head.Children.Add(tb); }
            var d = U.Dot(dot); d.VerticalAlignment = VerticalAlignment.Center; d.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(d, Dock.Left); head.Children.Add(d);
            head.Children.Add(name);
            navCard.Children.Add(head);
            if (loading) { U.Add(navCard, Wrap(U.T(L.T("wal.loading"), 11, "Muted")), 4); return; }
            if (!ok)
            {
                // not connected: what it means and the way to fix it, in the block itself
                U.Add(navCard, Wrap(U.T(L.F("wd2.noanswer", WalletName()), 11, "Muted")), 4);
                var con = U.Btn(L.T("wd2.connect"), "Primary", (a, b) => navs[4].IsChecked = true); con.Height = 30; con.FontSize = 12; con.Margin = new Thickness(0, 8, 0, 0); con.HorizontalAlignment = HorizontalAlignment.Stretch;
                navCard.Children.Add(con);
                return;
            }
            var adr = U.T(ShortAddr(wi.Address), 11, "Muted"); adr.FontFamily = U.Mono; adr.Margin = new Thickness(0, 3, 0, 0); navCard.Children.Add(adr);
            if (WalletSyncing())
            {
                var st = Wrap(U.T(L.F("wal.syncing", wi.Height, wi.NodeHeight), 11, "Warn")); st.Margin = new Thickness(0, 4, 0, 0); navCard.Children.Add(st);
                var pb = new ProgressBar { Height = 3, Minimum = 0, Maximum = Math.Max(1, wi.NodeHeight), Value = Math.Min(wi.Height, wi.NodeHeight), Margin = new Thickness(0, 4, 0, 0), BorderThickness = new Thickness(0) };
                pb.SetResourceReference(Control.ForegroundProperty, "Warn"); pb.SetResourceReference(Control.BackgroundProperty, "Line");
                navCard.Children.Add(pb);
            }
            var bal = U.T(BcnT(wi.Spendable) + " BCN", 17, WalletSyncing() ? "Muted" : "Text", true); bal.TextWrapping = TextWrapping.Wrap;
            var usd = UsdtOf(wi.Spendable);
            var balRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) }; balRow.Children.Add(bal);
            if (usd != null && usd > 0) { var u = U.T(("≈ " + Market.Price(usd) + " USDT").Ltr(), 11, "Muted"); u.VerticalAlignment = VerticalAlignment.Bottom; u.Margin = new Thickness(6, 0, 0, 3); balRow.Children.Add(u); }
            navCard.Children.Add(balRow);
            if (WalletSyncing()) navCard.Children.Add(U.T(L.T("wd2.partial"), 11, "Muted"));
            // at most one short state line (the rest is on the Wallet page and in the details on click), by importance:
            // a stalled node, no node, BCN to take back, BCN still confirming
            if (wi.StalledMin > 0) U.Add(navCard, Wrap(U.T("⚠ " + L.F("wal.stalled", wi.StalledMin, wi.Height, wi.NodeHeight), 11, "Bad", true)), 4);
            // node height 0 = the node did not answer (no internet): "Syncing 3674031 / 0" said nothing
            else if (!wi.Synced && wi.NodeHeight <= 0) U.Add(navCard, Wrap(U.T("⚠ " + L.T("wal.nonode"), 11, "Warn")), 4);
            else if (wi.Claimable > 0) U.Add(navCard, Wrap(U.T(L.F("wal.claimable", BcnT(wi.Claimable)), 11, "Good")), 4);
            else if (wi.Pending > 0) U.Add(navCard, Wrap(U.T(L.F("wd2.pending.short", BcnT(wi.Pending)), 11, "Warn")), 4);
        }

        static Border TagSmall(string text, string brush)
        {
            var t = U.T(text, 10, brush, true);
            var b = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2), BorderThickness = new Thickness(1), Child = t, VerticalAlignment = VerticalAlignment.Center };
            b.SetResourceReference(Border.BorderBrushProperty, brush);
            return b;
        }

        // the block's details: full address, where the wallet is, network, block, balance; open or change it
        void ShowWalletDetails()
        {
            var sp = new StackPanel();
            bool ok = wi != null && wi.Ok;
            var head = new DockPanel();
            var stt = U.T(ok ? (WalletSyncing() ? L.T("wd2.syncing") : L.T("wd2.connected")) : L.T("wd2.notconn"), 12, ok ? (WalletSyncing() ? "Warn" : "Good") : "Bad", true);
            stt.VerticalAlignment = VerticalAlignment.Center; DockPanel.SetDock(stt, Dock.Right); head.Children.Add(stt);
            var hd = U.Dot(ok ? (WalletSyncing() ? "Warn" : "Good") : "Bad"); hd.VerticalAlignment = VerticalAlignment.Center; hd.Margin = new Thickness(0, 0, 8, 0); DockPanel.SetDock(hd, Dock.Left); head.Children.Add(hd);
            head.Children.Add(U.H2(WalletName()));
            sp.Children.Add(head);
            if (ok && !string.IsNullOrEmpty(wi.Address))
            {
                U.Add(sp, U.T(L.T("wd2.address"), 12, "Muted"), 14);
                var box = new TextBox { Text = wi.Address, IsReadOnly = true, Style = U.St("Field"), FontFamily = U.Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
                var cp = U.Btn(L.T("btn.copy"), "Small", (a, b) => { try { Clipboard.SetText(wi.Address); Toast(L.T("toast.copied"), 3); } catch { } }, U.IcCopy);
                cp.HorizontalAlignment = HorizontalAlignment.Left; cp.Margin = new Thickness(0, 6, 0, 0);
                sp.Children.Add(box); sp.Children.Add(cp);
            }
            var grid = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            grid.Children.Add(Line2(L.T("wd2.source"), "walletd (RPC) · " + (S.Walletd == BcnWalletLink.Name ? "BCN Wallet" : WalletName()), "Text"));
            grid.Children.Add(Line2(L.T("wd2.net"), S.Net == "main" ? L.T("net.main") : L.T("net.test"), "Text"));
            if (ok) grid.Children.Add(Line2(L.T("wd2.block"), wi.NodeHeight > 0 ? wi.Height.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr() + (wi.Synced ? "" : " / " + wi.NodeHeight.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr()) : "—", "Text"));
            if (ok) grid.Children.Add(Line2(L.T("wd2.avail"), BcnT(wi.Spendable) + " BCN", "Text"));
            if (ok && wi.Pending > 0) grid.Children.Add(Line2(L.T("wal.pending"), BcnT(wi.Pending) + " BCN", "Warn"));
            if (ok) grid.Children.Add(Line2(L.T("wd2.escrow"), BcnT(wi.Escrow) + " BCN" + (wi.EscrowCount > 0 ? " · " + L.F("wa.trades", wi.EscrowCount) : ""), "Text"));
            if (ok && wi.Claimable > 0) grid.Children.Add(Line2(L.T("wd2.claim"), BcnT(wi.Claimable) + " BCN", "Good"));
            if (!ok) U.Add(grid, Wrap(U.T(WalletProblem(), 12, "Bad")), 4);
            sp.Children.Add(grid);
            var open = U.Btn(L.T("wd2.open"), "Primary", (a, b) => { CloseModal(); navs[5].IsChecked = true; });
            var change = U.Btn(L.T("wd2.change"), "Secondary", (a, b) => { CloseModal(); navs[4].IsChecked = true; });
            var close = U.Btn(L.T("btn.gotit"), "Secondary", (a, b) => CloseModal());
            var bt = U.H(10, close, change, open); bt.HorizontalAlignment = HorizontalAlignment.Right; bt.Margin = new Thickness(0, 22, 0, 0);
            sp.Children.Add(bt);
            modalCard.Child = sp; overlay.Visibility = Visibility.Visible;
        }

        // Wallet page, design variant A (03.12.2026): a balance strip, one table of accounts (the BCN wallet of P2P trades
        // and BasicSwap's swap wallets, actions in the row), the operations as a table; the QR code behind "Receive".
        StackPanel walStrip, walAccounts; string walSig;
        FrameworkElement BuildWallet()
        {
            Grid content;
            var head = new DockPanel();
            var recv = U.Btn("↙ " + L.T("wa.receive"), "Secondary", (a, b) => { if (wi != null && wi.Ok) ShowReceive("BCN", wi.Address, L.T("wa.main")); });
            recv.Height = 36; DockPanel.SetDock(recv, Dock.Right); head.Children.Add(recv);
            head.Children.Add(U.H1(L.T("nav.wallet2")));
            var g = PageGrid(out content, head);
            walStrip = new StackPanel(); walAccounts = new StackPanel(); walSig = null;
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
            bsxRows = new StackPanel();
            var accCard = TableCard(walAccounts);
            var opsHead = U.T(L.T("wal.ops"), 15, "Text", true); opsHead.Margin = new Thickness(18, 14, 18, 10);
            var opsCard = TableCard(U.V(0, opsHead, walOps));
            var page = U.V(14, walStrip, accCard, opsCard, walSendCard);
            content.Children.Add(U.Scroll(page));
            return g;
        }

        // a card whose rows reach its edges (tables), unlike U.Card's padding
        static Border TableCard(UIElement child)
        {
            var b = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = child };
            b.SetResourceReference(Border.BackgroundProperty, "Card"); b.SetResourceReference(Border.BorderBrushProperty, "Line");
            return b;
        }

        // one table row: cells in proportional columns, a line under it
        static Border TRow(double[] widths, UIElement[] cells, bool header = false, string bg = null)
        {
            var gr = new Grid();
            for (int i = 0; i < widths.Length; i++) gr.ColumnDefinitions.Add(new ColumnDefinition { Width = widths[i] < 0 ? GridLength.Auto : widths[i] >= 20 ? new GridLength(widths[i]) : new GridLength(widths[i], GridUnitType.Star) });   // >= 20: pixels
            for (int i = 0; i < cells.Length; i++) { if (cells[i] == null) continue; Grid.SetColumn(cells[i], i); if (cells[i] is FrameworkElement) ((FrameworkElement)cells[i]).VerticalAlignment = VerticalAlignment.Center; gr.Children.Add(cells[i]); }
            var b = new Border { Child = gr, Padding = new Thickness(18, header ? 10 : 11, 18, header ? 10 : 11), BorderThickness = new Thickness(0, 0, 0, 1) };
            b.SetResourceReference(Border.BorderBrushProperty, "Line");
            if (bg != null) b.SetResourceReference(Border.BackgroundProperty, bg);
            return b;
        }

        static TextBlock Mono(string text, double size = 12, string brush = "Muted") { var t = U.T(text, size, brush); t.FontFamily = U.Mono; return t; }
        bool bsxStopped;
        // an outlined button in a colour of meaning (theme keys for its border, text and hover background)
        Button Tinted(string text, string line, string fore, string hover, Action click)
        {
            var b = U.Btn(text, "Small", (a, e) => click()); b.Style = U.St("Tinted"); b.Margin = new Thickness(6, 0, 0, 0);
            b.SetResourceReference(Control.BorderBrushProperty, line); b.SetResourceReference(Control.ForegroundProperty, fore);
            b.SetResourceReference(FrameworkElement.TagProperty, hover);
            return b;
        }
        static FrameworkElement LeftAl(FrameworkElement e) { e.HorizontalAlignment = HorizontalAlignment.Left; return e; }
        static TextBlock Right(TextBlock t) { t.HorizontalAlignment = HorizontalAlignment.Right; t.TextAlignment = TextAlignment.Right; return t; }

        // an address cut short with a copy button
        FrameworkElement AddrCell(string address)
        {
            if (string.IsNullOrEmpty(address)) return U.T("—", 12, "Muted");
            var t = Mono(ShortAddr(address, 8, 6)); t.ToolTip = address; t.VerticalAlignment = VerticalAlignment.Center;
            var cp = U.Btn("", "Small", (a, b) => { try { Clipboard.SetText(address); Toast(L.T("toast.copied"), 3); } catch { } }, U.IcCopy);
            cp.ToolTip = L.T("btn.copy"); cp.Padding = new Thickness(6, 0, 6, 0); cp.Margin = new Thickness(8, 0, 0, 0); AutomationProperties.SetName(cp, L.T("btn.copy"));
            return U.H(0, t, cp);
        }

        // "Receive" / "Top up": the address in full, its QR code and a copy button, in a dialog
        void ShowReceive(string coin, string address, string what)
        {
            if (string.IsNullOrEmpty(address)) return;
            var sp = new StackPanel();
            sp.Children.Add(U.H2(L.F("wa.recv.t", coin)));
            sp.Children.Add(Wrap(U.T(what, 12, "Muted")));
            var img = new Image { Width = 180, Height = 180, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 10) };
            try { img.Source = Qr.Image(address); } catch { }
            sp.Children.Add(img);
            var box = new TextBox { Text = address, IsReadOnly = true, Style = U.St("Field"), FontFamily = U.Mono, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            sp.Children.Add(box);
            if (coin == "BCN") U.Add(sp, Wrap(U.T(L.T("wal.address.hint"), 12, "Muted")), 6);
            var cp = U.Btn(L.T("btn.copy"), "Primary", (a, b) => { try { Clipboard.SetText(address); Toast(L.T("toast.copied"), 3); } catch { } }, U.IcCopy);
            var close = U.Btn(L.T("btn.gotit"), "Secondary", (a, b) => CloseModal());
            var bt = U.H(10, close, cp); bt.HorizontalAlignment = HorizontalAlignment.Right; bt.Margin = new Thickness(0, 18, 0, 0);
            sp.Children.Add(bt);
            modalCard.Child = sp; overlay.Visibility = Visibility.Visible;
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
        // BasicSwap's balances are read in the background (every 30 s at most); the page is redrawn when they come
        void FillBsxRows()
        {
            if (Protocols.SwapEnabled && (DateTime.UtcNow - bsxBalAt).TotalSeconds > 30) LoadBsxBal(() => { if (currentPage == 5) FillWallet(); });
        }

        // the actions column has one width in every row: with "auto" each row's buttons moved the address column
        static readonly double[] AccCols = { 1.4, 1.7, 1.3, 250 };
        static FrameworkElement Small(string text, string brush = "Muted") { var t = U.T(text, 11, brush); t.Margin = new Thickness(6, 0, 0, 0); t.VerticalAlignment = VerticalAlignment.Center; return t; }
        Button RowBtn(string text, Action click, bool enabled = true)
        {
            var b = U.Btn(text, "Small", (a, e) => click()); b.Margin = new Thickness(6, 0, 0, 0); b.IsEnabled = enabled; return b;
        }

        // one cell of the balance strip
        static Border StripCell(string label, UIElement value, UIElement note, bool last)
        {
            var sp = U.V(4, U.T(label, 12, "Muted"), value, note);
            var b = new Border { Child = sp, Padding = new Thickness(18, 14, 18, 14), BorderThickness = new Thickness(0, 0, last ? 0 : 1, 0) };
            b.SetResourceReference(Border.BorderBrushProperty, "Line");
            return b;
        }

        // "Withdraw" from a swap wallet: BCN goes to the BCN wallet of this app by default (its address filled in)
        void ShowWithdraw(string coin, decimal have)
        {
            var sp = new StackPanel();
            sp.Children.Add(U.H2(L.F("wd.t", coin)));
            sp.Children.Add(Wrap(U.T(L.F("wd.avail", coin == "BCN" ? Fmt(Amounts.Text(have)) : Amounts.Text(have).Ltr(), coin), 13, "Muted")));
            var addr = U.Field(coin == "BCN" && wi != null && wi.Ok && !string.IsNullOrEmpty(wi.Address) ? wi.Address : "", L.T("wd.addr"));
            addr.FontFamily = U.Mono; addr.FontSize = 12; addr.TextWrapping = TextWrapping.Wrap;
            var amt = U.Field("", L.T("create.amount")); amt.Width = 260;
            var all = new CheckBox { Content = L.F("wd.all", coin == "BCN" ? Fmt(Amounts.Text(have)) : Amounts.Text(have).Ltr(), coin), IsChecked = true, Margin = new Thickness(0, 6, 0, 0) };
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
                   () => { bsxBalAt = DateTime.MinValue; walSig = null; Inform(L.T("wd.done.t"), L.F("wd.done", amount ?? L.T("wd.everything"), coin, txid ?? "—")); FillBsxRows(); }, true);
            });
            var cancel = U.Btn(L.T("btn.cancel"), "Secondary", (a, b) => CloseModal());
            var bt = U.H(10, cancel, go); bt.HorizontalAlignment = HorizontalAlignment.Right; bt.Margin = new Thickness(0, 22, 0, 0);
            sp.Children.Add(bt);
            modalCard.Child = sp; overlay.Visibility = Visibility.Visible;
        }

        // "Stop BasicSwap": refused while a swap runs or a swap offer is open (a stopped BasicSwap cannot finish a swap,
        // and after the refund time the other side could take the coins); otherwise asked once, then a clean stop
        void StopBsx()
        {
            var tr = Trades();
            int run = tr.Count(SwapRunning), open = tr.Count(t => Json.S(t, "proto") == "swap" && Json.S(t, "state") == "SWAP_OFFER");
            if (run > 0 || open > 0) { Inform(L.T("bsx.stop.t"), L.F("bsx.stop.no", run, open)); return; }
            Confirm(L.T("bsx.stop.t"), L.T("bsx.stop.q"), () => Bg(L.T("bsx.stopping"), () => { if (!BsxLocal.Stop()) throw new Exception(L.T("bsx.stop.slow")); },
                () => { bsxBal = null; bsxBalAt = DateTime.UtcNow; walSig = null; FillWallet(); Toast(L.T("bsx.stopped"), 8); }, true));
        }

        List<Dictionary<string, object>> Trades() { try { return E.Trades(); } catch { return new List<Dictionary<string, object>>(); } }

        void FillWallet()
        {
            FillBsxRows();
            bool ok = wi != null && wi.Ok;
            // redrawn only when something shown changed: a selection or an open tooltip survives the 6-second refresh
            var sig = (wi == null ? "null" : wi.Ok + "|" + wi.Error + "|" + wi.Spendable + "|" + wi.Pending + "|" + wi.PendingBlocks + "|" + wi.Escrow + "|" + wi.EscrowCount + "|" + wi.Claimable + "|" + wi.Height + "|" + wi.NodeHeight + "|" + wi.Synced + "|" + wi.StalledMin + "|" + wi.Address + "|" + (wi.Ops == null ? -1 : wi.Ops.Count) + (wi.Ops != null && wi.Ops.Count > 0 ? wi.Ops[0].Tx + wi.Ops[0].Confirmed : ""))
                + "|" + Protocols.SwapEnabled + "|" + (bsxBal == null ? "-" : string.Join(",", bsxBal.Select(k => k.Key + k.Value))) + "|" + (bsxAddr == null ? "" : string.Join(",", bsxAddr.Values)) + "|" + L.Code
                + "|" + bsxBalLoading + "|" + (bsxBalAt == DateTime.MinValue) + "|" + string.Join(",", Trades().Where(t => Json.S(t, "proto") == "swap").Select(t => Json.S(t, "state")));
            if (sig == walSig) return;
            walSig = sig;
            walSendCard.Visibility = ok && TestWallet.Wanted(S) ? Visibility.Visible : Visibility.Collapsed;

            // ---- strip: available / being confirmed / in escrow / sync
            walStrip.Children.Clear();
            if (!ok)
            {
                // what is wrong and what to do, with the way to the setting
                var box = U.V(6, U.T((wi != null ? "⚠ " + L.T("wal.err.title") : L.T("wal.loading")), 15, wi != null ? "Bad" : "Muted", true));
                if (wi != null && wi.Error != "nowallet") box.Children.Add(Wrap(U.T(WalletProblem(), 12, "Text")));
                if (wi != null) box.Children.Add(Wrap(U.T(wi.Error == "chain" ? L.T("wal.err.chain") : S.Walletd == BcnWalletLink.Name ? L.T("wal.err.bcnw") : L.F("wal.err.do", S.Walletd), 12, "Muted")));
                if (wi != null) { var go = U.Btn(L.T("wal.err.settings"), "Secondary", (a, b) => navs[4].IsChecked = true, U.IcSettings); go.HorizontalAlignment = HorizontalAlignment.Left; go.Margin = new Thickness(0, 4, 0, 0); box.Children.Add(go); }
                var bb = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 14, 16, 14), Child = box, BorderThickness = new Thickness(1) };
                bb.SetResourceReference(Border.BackgroundProperty, wi != null ? "BadBg" : "Card"); bb.SetResourceReference(Border.BorderBrushProperty, "Line");
                walStrip.Children.Add(bb);
            }
            else
            {
                var avail = U.H(6, U.T(BcnT(wi.Spendable), 24, "Text", true), U.T("BCN", 13, "Muted", true)); ((TextBlock)avail.Children[1]).VerticalAlignment = VerticalAlignment.Bottom; ((TextBlock)avail.Children[1]).Margin = new Thickness(6, 0, 0, 4);   // the gap before the unit (it was overwritten)
                var usd = UsdtOf(wi.Spendable);
                var pend = U.T(BcnT(wi.Pending) + " BCN", 17, wi.Pending > 0 ? "Warn" : "Text", true);
                var esc = U.T(BcnT(wi.Escrow) + " BCN", 17, "Text", true);
                string sDot = wi.StalledMin > 0 ? "Bad" : !wi.Synced ? "Warn" : "Good";
                var sText = wi.StalledMin > 0 ? L.T("wa.stalled") : !wi.Synced && wi.NodeHeight <= 0 ? L.T("wa.nonode") : !wi.Synced ? L.T("wd2.syncing") : L.T("wa.synced");
                var sync = U.H(6, U.Dot(sDot), U.T(sText, 14, sDot, true)); ((FrameworkElement)sync.Children[0]).VerticalAlignment = VerticalAlignment.Center;
                var blk = Mono(wi.NodeHeight > 0 ? L.F("nav.block", wi.Height.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr()) + (wi.Synced ? "" : " / " + wi.NodeHeight.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr()) : "—", 11);
                var grid = new Grid();
                for (int i = 0; i < 4; i++) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(i == 0 ? 1.4 : 1, GridUnitType.Star) });
                var cells = new[] {
                    StripCell(L.T("wal.available"), avail, usd != null && usd > 0 ? U.T(("≈ " + Market.Price(usd) + " USDT").Ltr(), 11, "Muted") : null, false),
                    StripCell(L.T("wal.pending"), pend, wi.PendingBlocks > 0 ? U.T(L.F("wal.ready", wi.PendingBlocks, wi.PendingBlocks * 2), 11, "Muted") : null, false),
                    StripCell(L.T("wd2.escrow"), esc, U.T(L.F("wa.trades", wi.EscrowCount) + (wi.Claimable > 0 ? " · " + L.F("wal.claimable", BcnT(wi.Claimable)) : ""), 11, wi.Claimable > 0 ? "Good" : "Muted"), false),
                    StripCell(L.T("wa.sync"), sync, blk, true) };
                for (int i = 0; i < 4; i++) { Grid.SetColumn(cells[i], i); grid.Children.Add(cells[i]); }
                walStrip.Children.Add(TableCard(grid));
            }

            // ---- accounts: the BCN wallet of P2P trades, then BasicSwap's swap wallets
            walAccounts.Children.Clear();
            walAccounts.Children.Add(TRow(AccCols, new UIElement[] { U.T(L.T("wa.acc"), 12, "Muted"), U.T(L.T("wd2.address"), 12, "Muted"), Right(U.T(L.T("wa.bal"), 12, "Muted")), null }, true));
            walAccounts.Children.Add(TRow(AccCols, new UIElement[] {
                U.H(0, U.T("BCN", 14, "Text", true), Small(L.T("wa.main"))),
                ok ? AddrCell(wi.Address) : (UIElement)U.T(WalletName(), 12, "Muted"),
                Right(U.T(ok ? BcnT(wi.Spendable) + " BCN" : "—", 14, "Text", true)),
                // content width, at the start of the actions column like "Top up" / "Withdraw" below
                LeftAl(ok ? RowBtn(L.T("wa.qr"), () => ShowReceive("BCN", wi.Address, L.T("wa.main"))) : RowBtn(L.T("wd2.connect"), () => navs[4].IsChecked = true)) }));
            if (BsxLocal.Available || Protocols.SwapEnabled)
            {
                var gh = new DockPanel();
                // BasicSwap's state and its buttons (design review 03.12): a dot with "running" / "swap in progress" / "stopped",
                // "Open BasicSwap" outlined like the row buttons, "Stop" outlined red (off while a swap or a swap offer is
                // open), "Start" outlined green when the BasicSwap of this archive is stopped
                bool mine = BsxLocal.InUse(S), up = bsxBal != null, known = up || (!bsxBalLoading && bsxBalAt != DateTime.MinValue);
                bsxStopped = mine && known && !up;
                var tr = Trades(); int running = tr.Count(SwapRunning), openOffers = tr.Count(t => Json.S(t, "proto") == "swap" && Json.S(t, "state") == "SWAP_OFFER");
                var btns = U.H(0);
                if (known && Protocols.SwapEnabled)
                {
                    string st = !up ? "BsxOff" : running > 0 ? "BsxBusy" : "BsxRun";
                    var dot = new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
                    dot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, st);
                    var stT = U.T(L.T(!up ? "bsx.st.off" : running > 0 ? "bsx.st.busy" : "bsx.st.run"), 12, "Muted"); stT.SetResourceReference(TextBlock.ForegroundProperty, st);
                    stT.VerticalAlignment = VerticalAlignment.Center; stT.Margin = new Thickness(0, 0, 6, 0);
                    btns.Children.Add(dot); btns.Children.Add(stT);
                }
                if (up || !mine) btns.Children.Add(RowBtn(L.T("bsx.open"), () => U.OpenUrl(string.IsNullOrEmpty(S.BasicSwapUrl) ? BsxLocal.Url : S.BasicSwapUrl)));
                if (mine && up)
                {
                    var stop = Tinted(L.T("bsx.stop.t"), "StopLine", "StopText", "StopHover", StopBsx);
                    // while a swap runs or a swap offer is open it is off, and says why
                    if (running > 0 || openOffers > 0) { stop.IsEnabled = false; stop.ToolTip = L.F("bsx.stop.no", running, openOffers); ToolTipService.SetShowOnDisabled(stop, true); }
                    btns.Children.Add(stop);
                }
                if (bsxStopped) btns.Children.Add(Tinted(L.T("bsx.restart"), "StartLine", "StartText", "StartHover", EnableSwaps));
                btns.VerticalAlignment = VerticalAlignment.Center; btns.Margin = new Thickness(10, 0, 0, 0);
                DockPanel.SetDock(btns, Dock.Right); gh.Children.Add(btns);
                var gt = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12 }; gt.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                var bold = new System.Windows.Documents.Run(L.T("bsx.wal.t") + "  ") { FontWeight = FontWeights.SemiBold }; bold.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "Text");
                gt.Inlines.Add(bold); gt.Inlines.Add(new System.Windows.Documents.Run(L.T("wa.swaps.hint")));
                gh.Children.Add(gt);
                var grow = new Border { Child = gh, Padding = new Thickness(18, 9, 18, 9), BorderThickness = new Thickness(0, 0, 0, 1) };
                grow.SetResourceReference(Border.BackgroundProperty, "Bg"); grow.SetResourceReference(Border.BorderBrushProperty, "Line");
                walAccounts.Children.Add(grow);
                if (!Protocols.SwapEnabled)
                    walAccounts.Children.Add(TRow(new double[] { 1, -1 }, new UIElement[] { Wrap(U.T(L.T("bsx.wal.off"), 12, "Muted")), RowBtn(L.T("bsx.enable"), EnableSwaps) }));
                else if (bsxBal == null)
                    walAccounts.Children.Add(TRow(new double[] { 1, -1 }, new UIElement[] { Wrap(U.T(bsxBalLoading || bsxBalAt == DateTime.MinValue ? L.T("wal.loading") : L.T(bsxStopped ? "bsx.wal.stopped" : "bsx.wal.none"), 12, bsxBalLoading ? "Muted" : "Warn")),
                        // "Start" is in the header row when it is this archive's BasicSwap
                        BsxLocal.Available && !bsxStopped ? RowBtn(L.T("bsx.restart"), EnableSwaps) : null }));
                else
                    foreach (var k in new[] { "BCN", "LTC", "BTC" })
                    {
                        if (!bsxBal.ContainsKey(k)) continue;
                        var kk = k; var have = bsxBal[k]; string ad = null; if (bsxAddr != null) bsxAddr.TryGetValue(k, out ad);
                        var acts = U.H(0, RowBtn(L.T("wa.topup"), () => ShowReceive(kk, ad, L.T("bsx.wal.t")), !string.IsNullOrEmpty(ad)), RowBtn(L.T("wd.btn"), () => ShowWithdraw(kk, have), have > 0));
                        walAccounts.Children.Add(TRow(AccCols, new UIElement[] {
                            U.H(0, U.T(k, 14, "Text", true), Small(L.T("wa.swap"))),
                            AddrCell(ad),
                            Right(U.T(((k == "BCN" ? Fmt(Amounts.Text(have)) : Amounts.Text(have)) + " " + k).Ltr(), 14, "Text", true)),
                            acts }));
                    }
            }

            // ---- operations of the BCN wallet, as a table
            walOps.Children.Clear();
            if (!ok && wi != null) { var t0 = Wrap(U.T(L.T("wal.err.ops"), 12, "Muted")); t0.Margin = new Thickness(18, 0, 18, 16); walOps.Children.Add(t0); return; }
            if (!ok || wi.Ops == null) { var t1 = U.T(L.T("wal.loading"), 12, "Muted"); t1.Margin = new Thickness(18, 0, 18, 16); walOps.Children.Add(t1); return; }
            if (wi.Ops.Count == 0) { var t2 = U.T(L.T("wal.ops.none"), 12, "Muted"); t2.Margin = new Thickness(18, 0, 18, 16); walOps.Children.Add(t2); return; }
            var oc = new double[] { 1.3, 1.3, 0.9, 1.3, 0.8, 1.2 };
            walOps.Children.Add(TRow(oc, new UIElement[] { U.T(L.T("wa.op"), 12, "Muted"), U.T(L.T("wa.date"), 12, "Muted"), U.T(L.T("wd2.block"), 12, "Muted"), U.T(L.T("wa.tx"), 12, "Muted"), Right(U.T(L.T("wa.fee"), 12, "Muted")), Right(U.T(L.T("wa.amount"), 12, "Muted")) }, true, null));
            foreach (var o in wi.Ops.Take(30))
            {
                var tx = o.Tx;
                var kind = U.T(L.T("wal.op." + o.Kind) + (o.TradeKey != null ? " #" + o.TradeKey.Substring(0, 6) : ""), 13, o.Net >= 0 ? "Good" : "Text", true);
                var txc = Mono((tx.Substring(0, 12) + "…").Ltr()); txc.Cursor = Cursors.Hand; txc.ToolTip = tx + "\n" + L.T("btn.copy");
                txc.MouseLeftButtonUp += (a, e) => { try { Clipboard.SetText(tx); Toast(L.T("toast.copied"), 3); } catch { } };
                walOps.Children.Add(TRow(oc, new UIElement[] {
                    kind,
                    U.T(o.Confirmed ? DateTimeOffset.FromUnixTimeSeconds(o.Time).LocalDateTime.ToString("dd.MM.yyyy HH:mm") : L.T("wal.unconfirmed"), 12, o.Confirmed ? "Text" : "Warn"),
                    Mono(o.Confirmed ? o.Height.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr() : "—"),
                    txc,
                    Right(U.T(o.Fee > 0 ? BcnT(o.Fee) : "—", 12, "Muted")),
                    Right(U.T(((o.Net >= 0 ? "+" : "−") + BcnT(Math.Abs(o.Net))).Ltr(), 13, o.Net >= 0 ? "Good" : "Text", true)) }));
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

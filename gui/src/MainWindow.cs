using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Ellipse = System.Windows.Shapes.Ellipse;

namespace BcnP2P
{
    public partial class MainWindow : Window
    {
        readonly Settings S;
        readonly Engine E;
        Border rootBorder; Button maxBtn; Grid overlay; Border modalCard; Border toast; TextBlock toastText;
        RadioButton[] navs; FrameworkElement[] pages; int currentPage;
        TextBlock navNet, navNet2, tradesBadgeText, clockText; Border tradesBadge, netBanner, clockBanner; Ellipse navDot;
        // offers page
        string coinFilter = "all";
        // offers shown: what the user can do (buy BCN = others' sell offers, sell BCN = others' buy offers) and how (escrow, swap)
        bool fBuy = true, fSell = true, fEscrow = true, fSwap = true;
        // swaps are not offered on the main network yet (tested on testnet only): no swap offers, filter or create mode there
        // On the main network swaps show only for a user who set up an own BasicSwap (Settings): nobody meets them by chance
        static bool SwapsShown { get { return !Settings.MainOnly || Protocols.SwapEnabled || BsxLocal.Available; } }
        StackPanel offerRows; TextBlock offersInfo;
        Border aside0, aside1; StackPanel tradeList;
        string selKey;
        List<Engine.Offer> offers = new List<Engine.Offer>();
        bool relayOk, busy;
        MarketData market; DateTime lastMarket = DateTime.MinValue;  // BCN rate (Market.cs), refreshed every 5 min
        Action updCreate;  // re-renders the create form's market line when new market data arrives
        DateTime lastOffers = DateTime.MinValue;
        readonly Dictionary<string, TextBox> chatDraft = new Dictionary<string, TextBox>();

        public MainWindow(Settings s)
        {
            S = s; E = new Engine(s); E.RateNow = RateFor;
            Title = "BCN P2P";
            var wa = SystemParameters.WorkArea;
            MinWidth = Math.Min(1080, wa.Width); MinHeight = Math.Min(660, wa.Height);
            Width = Math.Max(MinWidth, Math.Min(1280, wa.Width * 0.94)); Height = Math.Max(MinHeight, Math.Min(800, wa.Height * 0.94));
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            // Microsoft YaHei UI: Chinese glyphs (as in BCN Wallet); the window language picks zh-CN shapes
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI, Microsoft YaHei UI"); FontSize = 13;
            SetLangAttr();
            SetResourceReference(BackgroundProperty, "Bg"); SetResourceReference(ForegroundProperty, "Text");
            UseLayoutRounding = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 38, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(0, 0, 0, 1), UseAeroCaptionButtons = false });
            Content = BuildRoot();
            ThreadPool.QueueUserWorkItem(_ => { var err = TestWallet.Start(S); if (err != null) Dispatcher.BeginInvoke(new Action(() => Toast(L.T("toast.error") + " " + err, 12))); });
            Closed += (a, b) => TestWallet.Stop();
            // closing while a swap runs: said once, with what keeps working (BasicSwap) and what does not (sleep guard)
            Closing += (a, e) =>
            {
                if (closeConfirmed || swapsRunning == 0) return;
                e.Cancel = true;
                ShowModal(L.T("guard.close.t"), L.F("guard.close.q", swapsRunning), null, L.T("guard.close.ok"), _ => { closeConfirmed = true; Dispatcher.BeginInvoke(new Action(Close)); return true; });
            };
            AppDomain.CurrentDomain.ProcessExit += (a, b) => TestWallet.Stop();
            StateChanged += (a, b) => { rootBorder.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0); };
            SourceInitialized += (a, b) => { try { int round = 2; DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 33, ref round, 4); } catch { } };
            PreviewKeyDown += (a, e) => { if (e.Key == Key.Escape && overlay.Visibility == Visibility.Visible) CloseModal(); };
            E.Log += (k, msg) => Dispatcher.BeginInvoke(new Action(() => { if (k != "" && selKey == null) selKey = k; }));
            E.Chat += (k, msg) => Dispatcher.BeginInvoke(new Action(() => Toast(L.T("toast.chat") + " " + msg)));
            // swaps through the BasicSwap of this archive: started with the app once turned on (its own minimized window)
            if (BsxLocal.InUse(S) && BsxLocal.Prepared) ThreadPool.QueueUserWorkItem(_ => { try { BsxLocal.Start(); } catch { } });
            Loaded += (a, b) =>
            {
                // test/screenshot hook: BCNP2P_OPEN=<trade key> opens "My trades" with that trade selected
                var open = Environment.GetEnvironmentVariable("BCNP2P_OPEN");
                if (!string.IsNullOrEmpty(open)) { selKey = open; tradeFilter = "all"; if (tradeTabs != null) tradeTabs[0].IsChecked = true; navs[1].IsChecked = true; }
                // BCNP2P_MODE=sell shows the "Sell BCN" offers (buy offers of others)
                if (Environment.GetEnvironmentVariable("BCNP2P_MODE") == "sell") { fBuy = false; fSell = true; RenderOfferFilters(); }
                // BCNP2P_PAGE=<n> opens page n (0 offers, 1 my trades, 2 create, 3 profile, 4 settings, 5 wallet)
                int pageNo;
                if (int.TryParse(Environment.GetEnvironmentVariable("BCNP2P_PAGE"), out pageNo) && pageNo >= 0 && pageNo < navs.Length) navs[pageNo].IsChecked = true;
                Diag("window shown, " + E.Trades().Count + " trades, " + S.Relays.Count + " relays");
                Refresh(); StartLoop();
                // BCNP2P_SHOT=<png> renders the window to a file after the first sync and exits (docs screenshots)
                var shot = Environment.GetEnvironmentVariable("BCNP2P_SHOT");
                if (!string.IsNullOrEmpty(shot))
                {
                    var tm = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(14) };
                    tm.Tick += (s2, e2) =>
                    {
                        tm.Stop(); Refresh(); UpdateLayout();
                        var el = (FrameworkElement)Content;
                        var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(el.ActualWidth * 1.5), (int)(el.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
                        // the window itself is transparent (custom chrome): paint its background brush under the content
                        var dv = new DrawingVisual();
                        using (var dc = dv.RenderOpen())
                        {
                            var bg = TryFindResource("Bg") as Brush ?? Background ?? Brushes.White;
                            dc.DrawRectangle(bg, null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
                            // right-to-left (ar, fa, ur): the brush draws the content without the window's mirroring, so the
                            // picture came out mirrored (glyphs reversed); flip it back
                            if (FlowDirection == FlowDirection.RightToLeft) dc.PushTransform(new ScaleTransform(-1, 1, el.ActualWidth / 2, 0));
                            // the brush's own bounds include whatever sticks out of the window (seen with ar/fa/ur: the
                            // window came out shrunk and shifted in a bigger blank picture); take exactly the window's rect
                            var vb = new VisualBrush(el) { Viewbox = new Rect(0, 0, el.ActualWidth, el.ActualHeight), ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill };
                            dc.DrawRectangle(vb, null, new Rect(0, 0, el.ActualWidth, el.ActualHeight));
                            if (FlowDirection == FlowDirection.RightToLeft) dc.Pop();
                        }
                        rtb.Render(dv);
                        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb));
                        using (var fs = File.Create(shot)) enc.Save(fs);
                        closeConfirmed = true; Close();
                    };
                    tm.Start();
                }
            };
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        // ============================================================ swap guard
        // While a swap runs: the PC must not fall asleep (BasicSwap has to answer and claim in time) and BasicSwap must
        // be running. Asked for on 03.12.2026: a sleeping PC or a closed BasicSwap window paused the swap with nobody told.
        [DllImport("kernel32.dll")] static extern uint SetThreadExecutionState(uint flags);
        const uint ES_CONTINUOUS = 0x80000000, ES_SYSTEM_REQUIRED = 0x00000001;
        volatile int swapsRunning; bool closeConfirmed;
        static bool SwapRunning(Dictionary<string, object> t)
        {
            var st = Json.S(t, "state");
            return Json.S(t, "proto") == "swap" && st != "SWAP_OFFER" && !Engine.SwapFinished(st);
        }
        void StartSwapGuard()
        {
            var g = new Thread(() =>
            {
                bool awake = false; DateTime lastStart = DateTime.MinValue;
                while (true)
                {
                    try
                    {
                        int n = E.Trades().Count(SwapRunning);
                        swapsRunning = n;
                        // the request belongs to this thread and lasts until it is changed here
                        if (n > 0 && !awake) { SetThreadExecutionState(ES_CONTINUOUS | ES_SYSTEM_REQUIRED); awake = true; }
                        else if (n == 0 && awake) { SetThreadExecutionState(ES_CONTINUOUS); awake = false; }
                        if (n > 0 && BsxLocal.InUse(S) && BsxLocal.Prepared && !BsxLocal.Running() && (DateTime.UtcNow - lastStart).TotalMinutes > 3)
                        {
                            lastStart = DateTime.UtcNow;
                            Dispatcher.BeginInvoke(new Action(() => Toast("⚠ " + L.T("guard.bsx.restart"), 30)));
                            BsxLocal.Start();
                        }
                    }
                    catch { }
                    Thread.Sleep(30000);
                }
            }) { IsBackground = true };
            g.Start();
        }

        // ============================================================ background
        void StartLoop()
        {
            StartSwapGuard();
            var th = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        if (S.Relays.Count > 0 && File.Exists(Path.Combine(S.BinDir, "bcn-escrow.exe")))
                        {
                            EnsureEscrowKey();
                            var sw = System.Diagnostics.Stopwatch.StartNew();
                            using (Watchdog.Watch("sync", TimeSpan.FromMinutes(15), S.DataDir, m => Dispatcher.BeginInvoke(new Action(() => Toast(L.T("err.stuck"), 30)))))
                                E.Sync();
                            Diag("sync " + sw.ElapsedMilliseconds + " ms");
                        }
                    }
                    catch (Exception ex) { Diag("sync error: " + ex.Message); Dispatcher.BeginInvoke(new Action(() => Toast(ex.Message))); }
                    Dispatcher.BeginInvoke(new Action(() => { Refresh(false); if (updCreate != null) updCreate(); }));
                    Thread.Sleep(6000);
                }
            }) { IsBackground = true };
            th.Start();
            // offers on their own thread: they used to wait for the whole trade sync (escrow wallets, every message of
            // 30 days), which on some profiles took two minutes after the start with an empty list on screen
            var ot = new Thread(() =>
            {
                while (true)
                {
                    if (S.Relays.Count > 0 && (DateTime.Now - lastOffers).TotalSeconds > 20)
                    {
                        var sw = System.Diagnostics.Stopwatch.StartNew();
                        try { offers = E.Offers(); lastOffers = DateTime.Now; relayOk = Nostr.LastAnswered > 0; Diag("offers " + offers.Count + " in " + sw.ElapsedMilliseconds + " ms"); }   // green only when a relay really answered
                        catch (Exception ex) { relayOk = false; lastOffers = DateTime.Now; Diag("offers error after " + sw.ElapsedMilliseconds + " ms: " + ex.Message); }
                        Dispatcher.BeginInvoke(new Action(() => Refresh(false)));
                    }
                    Thread.Sleep(1000);
                }
            }) { IsBackground = true };
            ot.Start();
            // the wallet on its own thread: an unreachable relay must not hold up the balance
            var wt = new Thread(() =>
            {
                string lastSig = null;
                while (true)
                {
                    try { wi = E.Wallet(currentPage == 5); } catch (Exception ex) { wi = new WalletInfo { Error = ex.Message }; }
                    // the app's own test wallet that stopped syncing is restarted; a user's walletd is only reported
                    if (wi.StalledMin > 0 && TestWallet.Wanted(S))
                    {
                        TestWallet.Stop(); var err = TestWallet.Start(S); E.ResetStall();
                        Dispatcher.BeginInvoke(new Action(() => Toast(err ?? L.T("wal.restarted"), 10)));
                    }
                    // redraw only when something changed: a redraw in the middle of a click or a selection is a nuisance
                    var sig = wi.StalledMin + "|" + wi.Ok + wi.Error + wi.Synced + wi.Spendable + "|" + wi.Pending + "|" + wi.PendingBlocks + "|" + wi.Escrow + "|" + wi.Claimable + "|" + wi.Address + "|" + (wi.Ops == null ? -1 : wi.Ops.Count) + (wi.Ops != null && wi.Ops.Count > 0 ? wi.Ops[0].Tx + wi.Ops[0].Confirmed : "") + (wi.Synced ? "" : wi.Height + "/" + wi.NodeHeight);
                    if (sig != lastSig) { lastSig = sig; Dispatcher.BeginInvoke(new Action(() => { Refresh(); if (updCreate != null) updCreate(); })); }
                    Thread.Sleep(5000);
                }
            }) { IsBackground = true };
            wt.Start();
            // market data on its own thread: slow exchange APIs must not hold up the trade sync
            var mt = new Thread(() =>
            {
                while (true)
                {
                    if (S.ShowMarket && (DateTime.Now - lastMarket).TotalMinutes >= 5)
                    {
                        lastMarket = DateTime.Now;
                        try { market = Market.Fetch(); } catch { }
                        Dispatcher.BeginInvoke(new Action(() => { Refresh(); if (updCreate != null) updCreate(); }));
                    }
                    Thread.Sleep(3000);
                }
            }) { IsBackground = true };
            mt.Start();
        }

        // data\startup.log: how long the first sync and offers took (the first 10 minutes of a run only), to see where
        // a slow start goes on the user's own computer; nothing secret is written
        static readonly DateTime started = DateTime.Now;
        void Diag(string what)
        {
            if ((DateTime.Now - started).TotalMinutes > 10) return;
            try
            {
                var f = Path.Combine(S.DataDir, "startup.log");
                if (File.Exists(f) && new FileInfo(f).Length > 64 * 1024) File.Delete(f);
                File.AppendAllText(f, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " +" + (int)(DateTime.Now - started).TotalSeconds + "s " + what + "\r\n");
            }
            catch { }
        }

        void EnsureEscrowKey()
        {
            if (!string.IsNullOrEmpty(S.EscrowSk)) return;
            E.EnsureEscrowKey();
        }

        // Runs an engine operation off the UI thread; errors go to a toast.
        // errors a user can meet in an ordinary trade, in the UI language; called on a background thread
        // the main-network limits where an amount is chosen: escrow 50 000 BCN / 50 trades a day (swaps count there too),
        // swaps 20 000 BCN / 20 a day on top
        static string LimitText(bool swap)
        {
            var esc = L.F("limit.escrow", Engine.MainMaxBcn.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr(), Engine.MainMaxPerDay);
            return swap ? SwapLimitText() + " " + L.F("limit.count", Engine.MainMaxPerDay) : esc;
        }
        static string SwapLimitText() { return L.F("swap.limit", Engine.SwapMaxBcn.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr(), Engine.SwapMaxPerDay); }
        string Explain(string err)
        {
            if (err.Contains("over the swap limit:")) return SwapLimitText();
            var smn = System.Text.RegularExpressions.Regex.Match(err, @"swap total too small: BasicSwap needs more than ([0-9.]+) (\w+)");
            if (smn.Success) return L.F("swap.min", smn.Groups[1].Value, smn.Groups[2].Value);
            var snf = System.Text.RegularExpressions.Regex.Match(err, @"not enough in BasicSwap: ([0-9.]+) (\w+) \| ([0-9.]+)");
            if (snf.Success) return L.F("swap.nofunds", Fmt(snf.Groups[1].Value), snf.Groups[2].Value, Fmt(snf.Groups[3].Value));
            if (err.Contains("BasicSwap:") && err.Contains("timed out")) return L.T("bsx.busy");
            if (err.Contains("the offer has been taken already")) return L.T("err.taken");
            if (err.Contains("withdraw: a swap is running")) return L.T("wd.running");
            if (err.Contains("withdraw: bad")) return L.T("wd.bad");
            if (err.Contains("withdraw: nothing to send")) return L.T("wd.none");
            if (err.Contains("one payout per day to one address")) { var p = Pending(); return L.T("tw.err.day") + (p > 0 ? " " + L.F("bal.pending", Engine.Bcn(p)) : ""); }
            var pend = System.Text.RegularExpressions.Regex.Match(err, @"escrow has no spendable BCN yet \(pending ([0-9.]+)\)");
            if (pend.Success) return pend.Groups[1].Value == "0" ? L.T("claim.none") : L.F("claim.wait", pend.Groups[1].Value);
            if (err.Contains("faucet is empty")) return L.T("tw.err.empty");
            if (err.Contains("over the limit:")) return L.F("err.limit", Engine.MainMaxBcn.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr(), Engine.MainMaxPerDay);
            if (err.Contains("no relay accepted the offer")) return L.T("err.relay.offer");   // also a clock ahead: relays refuse events from the future
            var ck = System.Text.RegularExpressions.Regex.Match(err, @"\Aclock (-?\d+)\z");
            if (ck.Success) return ClockText(long.Parse(ck.Groups[1].Value)) + " " + L.T("clock.stop");
            if (err.Contains("\"code\":-301"))
            {
                try { var b = E.MyBalance(); return b[1] > 0 ? L.F("bal.wait", Engine.Bcn(b[0]), Engine.Bcn(b[1])) : L.F("bal.short", Engine.Bcn(b[0])); }
                catch { return L.F("bal.short", "?"); }
            }
            return L.T("toast.error") + " " + err;
        }

        long Pending() { try { return E.MyBalance()[1]; } catch { return 0; } }

        static string Dur(long s)
        {
            s = Math.Abs(s);
            return s >= 86400 ? L.F("dur.d", (s / 3600) / 24.0 >= 10 ? (s / 86400).ToString() : Math.Round(s / 86400.0, 1).ToString(CultureInfo.InvariantCulture)) : s >= 3600 ? L.F("dur.h", s / 3600, (s % 3600) / 60) : L.F("dur.m", Math.Max(1, s / 60));
        }
        static string ClockText(long skew) { return L.F(skew > 0 ? "clock.ahead" : "clock.behind", Dur(skew)); }

        // modalErr: the error is shown in a dialog in the middle (publishing: a toast in the corner was missed in tests)
        void Bg(string doing, Action work, Action done = null, bool modalErr = false)
        {
            if (busy) { Toast(L.T("toast.busy")); return; }
            busy = true; Toast(doing, 60);
            Refresh();   // the action buttons go grey at once, not at the next redraw (a claim can take minutes)
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string err = null;
                try { work(); } catch (Exception ex) { err = Explain(ex.InnerException != null ? ex.InnerException.Message : ex.Message); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false; busyAct = null;
                    if (err != null && modalErr) { HideToast(); Inform(L.T("err.t"), err); }
                    else if (err != null) Toast(err, 12); else { HideToast(); if (done != null) done(); }
                    lastOffers = DateTime.MinValue;
                    Refresh();
                }));
            });
        }

        // ============================================================ layout
        UIElement BuildRoot()
        {
            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(38) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            var title = new Grid(); title.SetResourceReference(Panel.BackgroundProperty, "Title");
            var brand = U.H(8, U.Logo(16, true), U.T("BCN P2P", 12, "Muted", true));
            ((TextBlock)brand.Children[1]).VerticalAlignment = VerticalAlignment.Center;
            brand.Margin = new Thickness(14, 0, 0, 0); brand.VerticalAlignment = VerticalAlignment.Center;
            // the main network said once and short, in the title bar; the limits are where an amount is chosen
            // (Create offer, taking an offer), not over every page (design 03.12.2026)
            if (Settings.MainOnly || S.Net == "main")
            {
                var warn = U.T("⚠ " + L.T("banner.short"), 12, "Warn", true); warn.VerticalAlignment = VerticalAlignment.Center; warn.Margin = new Thickness(18, 0, 0, 0);
                // the full text with the limits on hover
                warn.ToolTip = L.F("banner.main", Engine.MainMaxBcn.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr(), Engine.MainMaxPerDay) + (SwapsShown ? "\n" + SwapLimitText() : "");
                brand.Children.Add(warn);
            }
            title.Children.Add(brand);
            var caps = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var minBtn = new Button { Style = U.St("Cap"), Content = "" };
            maxBtn = new Button { Style = U.St("Cap"), Content = "" };
            var closeBtn = new Button { Style = U.St("CapClose"), Content = "" };
            minBtn.Click += (a, b) => WindowState = WindowState.Minimized;
            maxBtn.Click += (a, b) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
            closeBtn.Click += (a, b) => Close();
            foreach (var c in new[] { minBtn, maxBtn, closeBtn }) { WindowChrome.SetIsHitTestVisibleInChrome(c, true); caps.Children.Add(c); }
            title.Children.Add(caps);
            root.Children.Add(title);

            var body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(232) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.Children.Add(BuildNav());
            var host = new Grid();
            // the test network is said all the time, not only by a small badge: its coins are worthless, real ones must not be sent
            var bannerT = Wrap(U.T("⚠ " + (Settings.MainOnly ? L.F("banner.main", Engine.MainMaxBcn.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr(), Engine.MainMaxPerDay) + (SwapsShown ? " " + SwapLimitText() : "") : L.T("banner.test")), 12, "Warn", true));
            netBanner = new Border { Padding = new Thickness(28, 7, 24, 7), BorderThickness = new Thickness(0, 0, 0, 1), Child = bannerT, Visibility = S.Net == "main" || Settings.MainOnly ? Visibility.Collapsed : Visibility.Visible };
            netBanner.SetResourceReference(Border.BackgroundProperty, "WarnBg"); netBanner.SetResourceReference(Border.BorderBrushProperty, "Line");
            // a clock off from the network's: trading would fail in odd ways, so it is said on every page
            clockText = Wrap(U.T("", 12, "Bad", true));
            clockBanner = new Border { Padding = new Thickness(28, 7, 24, 7), BorderThickness = new Thickness(0, 0, 0, 1), Child = clockText, Visibility = Visibility.Collapsed };
            clockBanner.SetResourceReference(Border.BackgroundProperty, "BadBg"); clockBanner.SetResourceReference(Border.BorderBrushProperty, "Line");
            var hostDock = new DockPanel(); Grid.SetColumn(hostDock, 1);
            DockPanel.SetDock(clockBanner, Dock.Top); hostDock.Children.Add(clockBanner);
            DockPanel.SetDock(netBanner, Dock.Top); hostDock.Children.Add(netBanner); hostDock.Children.Add(host);
            pages = new FrameworkElement[] { BuildOffers(), BuildTrades(), BuildCreate(), BuildProfile(), BuildSettings(), BuildWallet() };
            foreach (var p in pages) { p.Visibility = Visibility.Collapsed; host.Children.Add(p); }
            pages[0].Visibility = Visibility.Visible;
            toastText = U.T("", 13, "Text");
            toast = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 10), Child = toastText,
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 24, 20), MaxWidth = 520, Visibility = Visibility.Collapsed };
            toast.SetResourceReference(Border.BackgroundProperty, "NavActive"); toast.SetResourceReference(Border.BorderBrushProperty, "Line");
            host.Children.Add(toast);
            body.Children.Add(hostDock);
            Grid.SetRow(body, 1); root.Children.Add(body);

            overlay = new Grid { Visibility = Visibility.Collapsed };
            overlay.SetResourceReference(Panel.BackgroundProperty, "Overlay");
            Grid.SetRow(overlay, 1);
            modalCard = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(26, 24, 26, 22), MaxWidth = 560, MinWidth = 420,
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(24) };
            modalCard.SetResourceReference(Border.BackgroundProperty, "Card"); modalCard.SetResourceReference(Border.BorderBrushProperty, "Line");
            overlay.Children.Add(modalCard);
            root.Children.Add(overlay);
            rootBorder = new Border { BorderThickness = new Thickness(1), Child = root };
            rootBorder.SetResourceReference(Border.BorderBrushProperty, "Line");
            return rootBorder;
        }

        UIElement BuildNav()
        {
            var nav = new DockPanel { LastChildFill = false };
            var border = new Border { BorderThickness = new Thickness(0, 0, 1, 0), Padding = new Thickness(12, 20, 12, 16), Child = nav };
            border.SetResourceReference(Border.BackgroundProperty, "Nav"); border.SetResourceReference(Border.BorderBrushProperty, "Line");
            var top = new StackPanel(); DockPanel.SetDock(top, Dock.Top);
            var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            names.Children.Add(U.T("BCN P2P", 15, "Text", true));
            names.Children.Add(U.Link("Bytecoin Community", App.SiteLang, 11));
            var brand = U.H(10, U.Logo(32), names); brand.Margin = new Thickness(10, 0, 10, 20);
            top.Children.Add(brand);
            top.Children.Add(BuildNavCard());
            // page numbers are fixed (hooks and tests use them); the wallet is page 5, shown after "create"
            string[] labels = { L.T("nav.offers"), L.T("nav.trades"), L.T("nav.create"), L.T("nav.profile"), L.T("nav.settings"), L.T("nav.wallet2") };
            string[] icons = { "M7 4L3 8l4 4M3 8h14M17 20l4-4-4-4M21 16H7", U.IcChat, U.IcPlus, "M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6z", U.IcSettings, "M4 7h14a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2zM4 7V6a2 2 0 0 1 2-2h10v3M16 13.5h.01" };
            navs = new RadioButton[labels.Length];
            foreach (int i in new[] { 0, 1, 2, 5, 3, 4 })
            {
                int idx = i;
                var tb = new TextBlock { Text = labels[i], VerticalAlignment = VerticalAlignment.Center };
                var content = new DockPanel();
                var left = U.H(12, U.Icon(icons[i]), tb);
                if (i == 1)
                {
                    tradesBadgeText = new TextBlock { FontSize = 11, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x10, 0x1B, 0x28)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    tradesBadge = new Border { MinWidth = 20, Height = 20, CornerRadius = new CornerRadius(10), Padding = new Thickness(5, 0, 5, 0), Child = tradesBadgeText, Visibility = Visibility.Collapsed, Margin = new Thickness(8, 0, 0, 0) };
                    tradesBadge.SetResourceReference(Border.BackgroundProperty, "Accent");
                    DockPanel.SetDock(tradesBadge, Dock.Right);
                    content.Children.Add(tradesBadge);
                }
                content.Children.Add(left);
                var r = new RadioButton { Style = U.St("NavItem"), GroupName = "nav", Content = content, IsChecked = i == 0, HorizontalContentAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(r, labels[i]);
                r.Checked += (a, b) => ShowPage(idx);
                navs[i] = r; top.Children.Add(r);
            }
            nav.Children.Add(top);
            var status = new StackPanel();
            var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(10, 14, 10, 0), Child = status };
            line.SetResourceReference(Border.BorderBrushProperty, "Line"); DockPanel.SetDock(line, Dock.Bottom);
            navDot = U.Dot("Muted");
            navNet = U.T("", 13, "Muted", true); navNet.VerticalAlignment = VerticalAlignment.Center;
            status.Children.Add(U.H(8, navDot, navNet));
            // network and block on a line of their own: "основна мер…" was cut off at the panel's width
            navNet2 = U.T("", 11, "Muted"); navNet2.Margin = new Thickness(0, 4, 0, 0); navNet2.TextTrimming = TextTrimming.CharacterEllipsis;
            status.Children.Add(navNet2);
            nav.Children.Add(line);
            return border;
        }

        void ShowPage(int i)
        {
            if (pages == null) return;
            for (int k = 0; k < pages.Length; k++) pages[k].Visibility = k == i ? Visibility.Visible : Visibility.Collapsed;
            currentPage = i;
            Refresh();
        }

        Grid PageGrid(out Grid content, UIElement header)
        {
            var g = new Grid { Margin = new Thickness(28, 24, 24, 24) };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.Children.Add(header);
            content = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            Grid.SetRow(content, 1); g.Children.Add(content);
            return g;
        }

        // ============================================================ offers
        RadioButton[] coinBtns;
        StackPanel offerFilters;
        static readonly Color BuyColor = Color.FromRgb(0x5B, 0x9C, 0xF6), SellColor = Color.FromRgb(0xF5, 0x9E, 0x0B);

        FrameworkElement BuildOffers()
        {
            LoadOfferFilters();
            var head = new DockPanel();
            // the network is said once, at the bottom of the menu (a badge here repeated it)
            // "Create an offer" here too (it stays in the menu as well)
            var mk = U.Btn(L.T("nav.create"), "Primary", (a, b) => navs[2].IsChecked = true, U.IcPlus);
            mk.Height = 36; DockPanel.SetDock(mk, Dock.Right);
            head.Children.Add(mk); head.Children.Add(U.H1(L.T("nav.offers")));
            var headStack = new StackPanel();
            headStack.Children.Add(head);
            // one row: direction, mode, coin
            offerFilters = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0) };
            headStack.Children.Add(offerFilters);
            RenderOfferFilters();
            Grid content;
            var g = PageGrid(out content, headStack);

            var table = new DockPanel();
            // a header wraps between words only: a narrow column never cuts a word in two (seen in Persian and Japanese)
            Func<string, TextBlock> H = k => { var t = U.T(L.T(k), 12, "Muted"); t.TextWrapping = TextWrapping.WrapWithOverflow; return t; };
            var hdr = RowGrid(H("offers.col.type"), H("offers.col.maker"), H("offers.col.price"), H("offers.col.amount"), H("offers.col.coin"), null);
            var hdrB = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(16, 12, 16, 12), Child = hdr };
            hdrB.SetResourceReference(Border.BorderBrushProperty, "Line"); DockPanel.SetDock(hdrB, Dock.Top);
            table.Children.Add(hdrB);
            offersInfo = U.T("", 12, "Muted"); offersInfo.Margin = new Thickness(16, 10, 16, 10); DockPanel.SetDock(offersInfo, Dock.Bottom);
            table.Children.Add(offersInfo);
            offerRows = new StackPanel();
            table.Children.Add(U.Scroll(offerRows));
            var tableCard = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = table };
            tableCard.SetResourceReference(Border.BackgroundProperty, "Card"); tableCard.SetResourceReference(Border.BorderBrushProperty, "Line");
            aside0 = new Border();
            content.Children.Add(U.Columns("1*", tableCard, 16, null, 300, aside0));
            return g;
        }

        static bool SwapCoin(string coin) { return Array.IndexOf(Engine.SwapCoins, coin) >= 0; }

        // A switch: a tick and a coloured dot when on, grey when off; disabled ones say why.
        Button Pill(string text, bool on, Color? dot, string icon, string tip, Action click, bool enabled = true)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = on ? "✓" : "", Width = 14, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center });
            if (dot != null) sp.Children.Add(new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(5), Margin = new Thickness(2, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center, Background = new SolidColorBrush(on ? dot.Value : Color.FromArgb(0x60, dot.Value.R, dot.Value.G, dot.Value.B)) });
            if (icon != null) { var ic = U.Icon(icon, 15); ic.Margin = new Thickness(2, 0, 7, 0); ic.VerticalAlignment = VerticalAlignment.Center; sp.Children.Add(ic); }
            sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            var b = U.Btn(text, on ? "Secondary" : "Small", (a, e) => click());
            b.Content = sp; AutomationProperties.SetName(b, text + (on ? " ✓" : ""));
            b.Height = 34; b.Padding = new Thickness(10, 0, 14, 0); b.Margin = new Thickness(0, 0, 8, 0); b.Opacity = on ? 1 : 0.75;
            b.IsEnabled = enabled; b.ToolTip = tip; ToolTipService.SetShowOnDisabled(b, true);
            return b;
        }

        void RenderOfferFilters()
        {
            if (offerFilters == null) return;
            offerFilters.Children.Clear();
            // rebuilt after the click has finished (the control that was clicked is replaced)
            Action changed = () => { SaveOfferFilters(); Dispatcher.BeginInvoke(new Action(() => { RenderOfferFilters(); Refresh(); })); };
            RadioButton[] tmp;
            var dir = U.Segmented("fdir", new[] { L.T("offers.f.both"), L.T("offers.buy"), L.T("offers.sell") }, new[] { "all", "buy", "sell" }, fBuy && fSell ? "all" : fBuy ? "buy" : "sell",
                v => { fBuy = v != "sell"; fSell = v != "buy"; changed(); }, out tmp);
            tmp[1].ToolTip = L.T("offers.f.buy.tip"); tmp[2].ToolTip = L.T("offers.f.sell.tip");
            dir.Width = 440; dir.Margin = new Thickness(0, 0, 12, 0);
            offerFilters.Children.Add(dir);
            if (SwapsShown)
            {
                var mode = U.Segmented("fmode", new[] { L.T("offers.f.anymode"), L.T("proto.escrow"), "⇄ " + L.T("proto.swap") }, new[] { "all", "escrow", "swap" }, fEscrow && fSwap ? "all" : fEscrow ? "escrow" : "swap",
                    v => { fEscrow = v != "swap"; fSwap = v != "escrow"; FixCoinForSwap(); changed(); }, out tmp);
                tmp[1].ToolTip = L.T("offers.f.escrow.tip"); tmp[2].ToolTip = L.T("offers.f.swap.tip");
                mode.Width = 400; mode.Margin = new Thickness(0, 0, 12, 0);
                offerFilters.Children.Add(mode);
            }
            // the coin as a list; with swaps only, the coins a swap cannot use are grey
            var combo = new ComboBox { Style = U.St("Combo"), Width = 160 };
            AutomationProperties.SetName(combo, L.T("offers.col.coin"));
            combo.Items.Add(new ComboBoxItem { Content = L.T("offers.f.allcoins"), Tag = "all" });
            foreach (var c in Engine.Coins)
            {
                bool ok = !SwapsShown || fEscrow || SwapCoin(c);
                var it = new ComboBoxItem { Content = c, Tag = c, IsEnabled = ok, ToolTip = ok ? null : L.T("offers.f.noswap") };
                combo.Items.Add(it);
            }
            combo.SelectedIndex = coinFilter == "all" ? 0 : Array.IndexOf(Engine.Coins, coinFilter) + 1;
            combo.SelectionChanged += (a, e) => { var it = combo.SelectedItem as ComboBoxItem; if (it == null) return; coinFilter = (string)it.Tag; changed(); };
            offerFilters.Children.Add(combo);
            bool all = fBuy && fSell && (!SwapsShown || fEscrow && fSwap) && coinFilter == "all";
            var reset = U.ActionLink(L.T("offers.f.all"), () => { fBuy = fSell = fEscrow = fSwap = true; coinFilter = "all"; changed(); }, 13);
            reset.VerticalAlignment = VerticalAlignment.Center; reset.Margin = new Thickness(14, 0, 0, 0);
            if (!all) offerFilters.Children.Add(reset);
        }

        // only swaps shown and a coin no swap uses chosen: back to all coins, and said
        void FixCoinForSwap()
        {
            if (SwapsShown && !fEscrow && coinFilter != "all" && !SwapCoin(coinFilter))
            {
                Toast(L.F("offers.f.reset", coinFilter), 6);
                coinFilter = "all";
            }
        }

        void LoadOfferFilters()
        {
            var f = (S.OfferFilter ?? "").Split('|');
            if (f.Length == 5)
            {
                fBuy = f[0] != "0"; fSell = f[1] != "0"; fEscrow = f[2] != "0"; fSwap = f[3] != "0";
                coinFilter = f[4] == "all" || Array.IndexOf(Engine.Coins, f[4]) >= 0 ? f[4] : "all";
                if (!fBuy && !fSell) fBuy = fSell = true;
                if (!fEscrow && !fSwap) fEscrow = fSwap = true;
            }
            if (!SwapsShown) { fEscrow = true; fSwap = false; }
        }

        void SaveOfferFilters()
        {
            S.OfferFilter = (fBuy ? "1" : "0") + "|" + (fSell ? "1" : "0") + "|" + (fEscrow ? "1" : "0") + "|" + (fSwap ? "1" : "0") + "|" + coinFilter;
            try { S.Save(); } catch { }
        }

        static Grid RowGrid(UIElement t, UIElement a, UIElement b, UIElement c, UIElement d, UIElement e)
        {
            return U.Columns(112, t, 10, null, "1.15*", a, 12, null, "1.35*", b, 12, null, "0.85*", c, 12, null, "0.85*", d, 12, null, 120, e);
        }

        // a small coloured label: text says it, colour helps to find it
        static Border Tag(string text, Color c, string icon = null)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            if (icon != null) { var ic = U.Icon(icon, 12); ic.Margin = new Thickness(0, 0, 4, 0); ic.VerticalAlignment = VerticalAlignment.Center; sp.Children.Add(ic); }
            sp.Children.Add(new TextBlock { Text = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center });
            return new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2, 7, 3), Child = sp, HorizontalAlignment = HorizontalAlignment.Left,
                Background = new SolidColorBrush(Color.FromArgb(0x26, c.R, c.G, c.B)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x70, c.R, c.G, c.B)), BorderThickness = new Thickness(1) };
        }

        void FillOffers()
        {
            offerRows.Children.Clear();
            // I can buy from a sell offer, sell to a buy offer
            var shown = offers.Where(o => SwapsShown || o.Proto != "swap").ToList();
            var list = shown.Where(o => (o.Side == "sell" ? fBuy : fSell) && (coinFilter == "all" || o.Coin == coinFilter)
                    && (!SwapsShown || (o.Proto == "swap" ? fSwap : fEscrow)))
                // buying first, then selling; each from the best price for me (lowest to buy, highest to sell)
                .OrderBy(o => o.Side == "sell" ? 0 : 1).ThenBy(o => o.Side == "sell" ? PricePerBcn(o) : -PricePerBcn(o)).ToList();
            // offers more than 10 times away from the market are hidden until asked for (own offers always shown);
            // without a market price nothing is hidden
            int far = list.Count(o => !o.Mine && FarOff(OfferDev(o)));
            if (!showFar) list = list.Where(o => o.Mine || !FarOff(OfferDev(o))).ToList();
            var gray = Color.FromRgb(0x94, 0xA3, 0xB8);
            foreach (var o in list)
            {
                var oo = o; bool iBuy = o.Side == "sell";
                var initials = o.Maker.Substring(0, 2).ToUpperInvariant();
                var av = new Border { Width = 32, Height = 32, CornerRadius = new CornerRadius(16), Child = new TextBlock { Text = initials, FontSize = 12, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                av.SetResourceReference(Border.BackgroundProperty, "NavActive");
                var whoT = U.T(o.Mine ? L.T("offers.you") : o.Maker.Substring(0, 6) + "…", 14, "Text", true); whoT.ToolTip = o.Maker;
                // the id laid out left to right as a whole; it is trimmed to the cell (row below: a DockPanel, not a StackPanel,
                // whose unlimited width let a narrow column cut the id's first letter in right-to-left languages)
                if (!o.Mine) whoT.FlowDirection = FlowDirection.LeftToRight;
                whoT.TextWrapping = TextWrapping.NoWrap; whoT.TextTrimming = TextTrimming.CharacterEllipsis; whoT.HorizontalAlignment = HorizontalAlignment.Left;
                var who = !o.Supported && o.Proto != "swap" ? U.V(0, whoT, U.T(ProtoLabel(o), 12, "Muted")) : (FrameworkElement)whoT;
                who.VerticalAlignment = VerticalAlignment.Center;
                var type = U.V(4, Tag(iBuy ? L.T("offers.t.buy") : L.T("offers.t.sell"), iBuy ? BuyColor : SellColor),
                    o.Proto == "swap" ? Tag("⇄ " + L.T("offers.t.swap"), gray) : Tag(L.T("offers.t.escrow"), gray, U.IcShield));
                UIElement price = U.T((Sig6(PricePerBcn(o)) + " " + o.Coin).Ltr(), 14, "Text", true);
                var ou = Market.OfferUsdt(market, o.Amount, o.Total, o.Coin);
                if (ou != null)
                {
                    var dev = Market.Dev(market, ou);
                    var ul = U.T(("≈ " + Market.Price(ou) + " USDT").Ltr(), 11, "Muted");
                    if (dev != null)
                    {
                        var dl = U.T(L.F("mk.offer.dev", DevText(dev.Value)), 11, "Muted", true);
                        ColorLevel(dl, Market.Level(dev));
                        dl.ToolTip = L.F("mk.offer.tip", DevText(dev.Value), Market.Price(market.Ref));
                        price = U.V(1, price, ul, dl);
                    }
                    else price = U.V(1, price, ul);
                }
                var amount = U.T(Fmt(o.Amount) + " BCN", 14, "Text");
                var coin = U.T(Fmt(o.Total) + " " + o.Coin, 13, "Muted");
                Button btn = null;
                if (!o.Mine && o.Proto == "swap" && !Protocols.SwapEnabled)
                {
                    // a swap needs the user's own BasicSwap: the button says so and leads to the setting
                    btn = U.Btn(L.T(BsxLocal.Available ? "bsx.enable" : "offers.needbsx"), "Secondary", (a, b) => EnableSwaps());
                    btn.Height = 34; btn.FontSize = 12; btn.Padding = new Thickness(6, 0, 6, 0); btn.ToolTip = L.T("proto.swap.off.tip");
                }
                else if (!o.Mine && !o.Supported)
                {
                    // a protocol this client cannot run yet: listed, not taken
                    var known = Protocols.Get(o.Proto) != null && Array.IndexOf(Protocols.Get(o.Proto).Versions, o.Pv) >= 0;
                    btn = U.Btn(known ? L.T("offers.soon") : L.T("offers.unsupported"), "Secondary", null);
                    btn.Height = 34; btn.FontSize = 12; btn.Padding = new Thickness(4, 0, 4, 0); btn.IsEnabled = false;
                    btn.ToolTip = o.Proto + " v" + o.Pv + ": " + L.T("proto.unsupported");
                    ToolTipService.SetShowOnDisabled(btn, true);
                }
                else if (!o.Mine)
                {
                    btn = U.Btn(iBuy ? L.T("offers.buybtn") : L.T("offers.sellbtn"), "Primary", (a, b) => TakeOffer(oo));
                    btn.Height = 34; btn.FontSize = 13;
                    btn.Background = new SolidColorBrush(iBuy ? BuyColor : SellColor);
                }
                var whoCell = new DockPanel { LastChildFill = true };
                av.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(av, Dock.Left); whoCell.Children.Add(av); whoCell.Children.Add(who);
                var row = RowGrid(type, whoCell, price, amount, coin, btn);
                row.VerticalAlignment = VerticalAlignment.Center;
                var rb = new Border { BorderThickness = new Thickness(4, 0, 0, 1), Padding = new Thickness(12, 12, 16, 12), Child = row };
                rb.SetResourceReference(Border.BorderBrushProperty, "Grid");
                // the side as a coloured edge too, so a mixed list reads at a glance
                rb.BorderBrush = new SolidColorBrush(Color.FromArgb(0xB0, (iBuy ? BuyColor : SellColor).R, (iBuy ? BuyColor : SellColor).G, (iBuy ? BuyColor : SellColor).B));
                var line = new Border { BorderThickness = new Thickness(0, 0, 0, 1), Child = rb }; line.SetResourceReference(Border.BorderBrushProperty, "Grid");
                rb.BorderThickness = new Thickness(4, 0, 0, 0);
                offerRows.Children.Add(line);
            }
            if (S.Relays.Count == 0) offersInfo.Text = L.T("offers.norelay");
            else if (shown.Count == 0 && lastOffers == DateTime.MinValue)
            {
                // the first answer of the relays: said in the middle, with a moving bar, not in small print at the bottom
                offersInfo.Text = "";
                var lt = Wrap(U.T(L.T("offers.loading"), 15, "Text", true)); lt.TextAlignment = TextAlignment.Center;
                var bar = new ProgressBar { IsIndeterminate = true, Height = 4, Width = 260, Margin = new Thickness(0, 14, 0, 0), BorderThickness = new Thickness(0) };
                bar.SetResourceReference(Control.ForegroundProperty, "Accent"); bar.SetResourceReference(Control.BackgroundProperty, "Line");
                var hint = Wrap(U.T(L.T("offers.loading.hint"), 12, "Muted")); hint.TextAlignment = TextAlignment.Center; hint.Margin = new Thickness(0, 12, 0, 0);
                var box = U.V(0, lt, bar, hint); box.Margin = new Thickness(24, 90, 24, 24); box.HorizontalAlignment = HorizontalAlignment.Center; box.MaxWidth = 420;
                offerRows.Children.Add(box);
            }
            else if (shown.Count == 0 && !relayOk)
            {
                // not "no offers": nobody answered. Said in the middle, large, with a retry (a line at the bottom was missed)
                offersInfo.Text = "";
                var ot = Wrap(U.T("⚠ " + L.T("offers.offline.t"), 18, "Warn", true)); ot.TextAlignment = TextAlignment.Center;
                var od = Wrap(U.T(L.T("offers.deadrelay"), 14, "Text")); od.TextAlignment = TextAlignment.Center; od.Margin = new Thickness(0, 10, 0, 0);
                var retry = U.Btn(L.T("offers.retry"), "Secondary", (a, b) => { lastOffers = DateTime.MinValue.AddTicks(1); Toast(L.T("offers.retrying"), 6); });
                retry.HorizontalAlignment = HorizontalAlignment.Center; retry.Margin = new Thickness(0, 16, 0, 0);
                var ob = U.V(0, ot, od, retry); ob.Margin = new Thickness(24, 90, 24, 24); ob.HorizontalAlignment = HorizontalAlignment.Center; ob.MaxWidth = 460;
                offerRows.Children.Add(ob);
            }
            else if (list.Count == 0 && far > 0 && !showFar)
                offersInfo.Text = L.F("offers.count2", 0, shown.Count, S.Relays.Count);   // the hidden-offers box below says why
            else if (list.Count == 0)
            {
                // an empty list says it in the middle and offers the next step, not in small print at the bottom
                offersInfo.Text = shown.Count > 0 ? L.F("offers.count2", 0, shown.Count, S.Relays.Count) : "";
                var go = U.Btn(L.T("nav.create"), "Primary", (a, b) => navs[2].IsChecked = true, U.IcPlus); go.HorizontalAlignment = HorizontalAlignment.Center; go.Margin = new Thickness(0, 14, 0, 0);
                var et = Wrap(U.T(shown.Count > 0 ? L.T("offers.empty.f") : L.T("offers.empty"), 14, "Muted")); et.TextAlignment = TextAlignment.Center;
                var empty = U.V(0, et, go); empty.Margin = new Thickness(24, 90, 24, 24); empty.HorizontalAlignment = HorizontalAlignment.Center; empty.MaxWidth = 420;
                offerRows.Children.Add(empty);
            }
            else offersInfo.Text = L.F("offers.count2", list.Count, shown.Count, S.Relays.Count);
            offersInfo.Visibility = offersInfo.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            // offers already on screen while the relays stopped answering: they may be gone, said on top
            if (shown.Count > 0 && !relayOk)
            {
                var sw = Wrap(U.T("⚠ " + L.T("offers.stale"), 14, "Warn", true));
                var sb2 = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 10, 16, 10), Margin = new Thickness(16, 14, 16, 6), BorderThickness = new Thickness(1), Child = sw };
                sb2.SetResourceReference(Border.BackgroundProperty, "WarnBg"); sb2.SetResourceReference(Border.BorderBrushProperty, "Warn");
                offerRows.Children.Insert(0, sb2);
            }
            if (far > 0)
            {
                // a box of its own, in reading size: hidden offers must not look like "no offers"
                var ft = Wrap(U.T("👁 " + L.F("offers.far", far, FarFactor), 15, "Text"));
                var fl = U.ActionLink(L.T(showFar ? "offers.far.hide" : "offers.far.show"), () => { showFar = !showFar; FillOffers(); }, 15);
                var fr = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(16, 14, 16, 6), BorderThickness = new Thickness(1),
                    Child = showFar ? (UIElement)fl : U.V(8, ft, fl) };
                fr.SetResourceReference(Border.BackgroundProperty, "NavActive"); fr.SetResourceReference(Border.BorderBrushProperty, "Line");
                // on top of the list, where it is seen without scrolling
                offerRows.Children.Insert(0, fr);
            }
        }

        // ============================================================ swap trade panel (EngineSwap.cs)
        void SwapPanel(StackPanel sp, Dictionary<string, object> t)
        {
            var st = Json.S(t, "state"); bool seller = Json.S(t, "side") == "seller"; var coin = Json.S(t, "coin");
            string bcn = Fmt(Json.S(t, "amount")) + " BCN", other = Fmt(Json.S(t, "total")) + " " + coin;
            // the BCN seller gives BCN; the buyer gives the other coin
            sp.Children.Add(GiveGet(seller ? bcn : other, seller ? other : bcn, st == "SWAP_DONE"));

            bool refundPath = Engine.SwapRefundPath(st);
            int rk = refundPath || st == "SWAP_ERROR" ? Math.Max(1, Engine.SwapRank(Json.S(t, "swap_reached") ?? "SWAP_BID")) : Engine.SwapRank(st);
            // which chain locks first: BasicSwap always locks the script coin (BTC/LTC) first, then BCN
            string[] steps; var done = StepsOf(t, out steps);
            sp.Children.Add(StepBar(steps, done, Running(st)));

            // what is happening now, in words: nothing waits for the user in a swap, BasicSwap does each step
            int cur = CurStep(t);
            if (st == "SWAP_OFFER") sp.Children.Add(NowBox(L.T("swap.waiting"), false));
            else if (cur > 0 && st != "SWAP_ERROR" && !refundPath) sp.Children.Add(NowBox(L.F("swap.now." + cur, coin), false));
            if (refundPath)
            {
                // seller = BCN seller = BasicSwap's follower (locks BCN); buyer locks the script coin first
                string key = st == "SWAP_REFUNDING" ? "swap.refunding" : st == "SWAP_REFUNDED" ? "swap.refunded" : st == "SWAP_SWIPED" ? "swap.swiped" : rk < 2 ? "swap.failed.nolock" : seller && rk < 3 ? "swap.failed.nobcn" : "swap.failed";
                if (key == "swap.refunding" || key == "swap.refunded" || key == "swap.swiped") key += seller ? ".seller" : ".buyer";
                // red only where the user may have lost coins: locked and not refunded, or taken after the timer
                bool bad = key == "swap.failed" || key == "swap.swiped.buyer";
                var head = U.T(L.T(st == "SWAP_REFUNDING" ? "swap.rf.head.on" : "swap.rf.head"), 13, bad ? "Bad" : "Warn", true);
                var body = U.T(L.F(key, coin), 12, "Text"); body.TextWrapping = TextWrapping.Wrap;
                var rb = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 14, 0, 0), BorderThickness = new Thickness(1), Child = U.V(4, head, body) };
                rb.SetResourceReference(Border.BackgroundProperty, bad ? "BadBg" : "WarnBg");
                rb.SetResourceReference(Border.BorderBrushProperty, bad ? "Bad" : "Warn");
                sp.Children.Add(rb);
            }
            Action<string, string> line = (text, brush) => { if (string.IsNullOrEmpty(text)) return; var x = U.T(text, 12, brush); x.TextWrapping = TextWrapping.Wrap; x.Margin = new Thickness(0, 10, 0, 0); sp.Children.Add(x); };
            if (st == "SWAP_DONE") line(L.T("swap.done"), "Good");
            if (Json.S(t, "bsx_error") != null) line(L.F("swap.error", Json.S(t, "bsx_error")), "Bad");
            if (st == "SWAP_ERROR") line("⚠ " + L.T("swap.errstate"), "Bad");
            // when the coins come back if it stops, then: keep the app and BasicSwap open
            long refundAt = Json.Long(t, "bsx_coin_a_lock_refund_tx_est_final");
            if (refundAt > 0 && !refundPath && !Finished(st) && rk >= 2)
                line("⏱ " + L.F("swap.timer", DateTimeOffset.FromUnixTimeSeconds(refundAt).LocalDateTime.ToString("g"), Ago2(refundAt)), "Text");
            if (SwapRunning(t))
            {
                var kw = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0), BorderThickness = new Thickness(1),
                    Child = U.V(4, Wrap(U.T("⚠ " + L.T("swap.keepopen"), 13, "Warn", true)), Wrap(U.T(L.T("guard.awake"), 12, "Text"))) };
                kw.SetResourceReference(Border.BackgroundProperty, "WarnBg"); kw.SetResourceReference(Border.BorderBrushProperty, "Warn");
                sp.Children.Add(kw);
            }
            if (Json.S(t, "role") == "maker" && st == "SWAP_OFFER") { var wa = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; ActWithdraw(wa, Json.S(t, "key")); sp.Children.Add(wa); }
        }

        // an offer nobody has taken yet goes off the list (escrow and swap)
        void ActWithdraw(StackPanel sp, string key)
        {
            Act(sp, L.T("act.withdraw"), "Secondary", () => Confirm(L.T("act.withdraw"), L.T("act.withdraw.q"), () => Bg(L.T("toast.sending"), () => E.WithdrawOffer(key), () => Toast(L.T("toast.withdrawn"), 6))));
        }

        static string Ago2(long ts)
        {
            var s = ts - Nostr.Now();
            if (s <= 0) return L.T("swap.now");
            return s < 7200 ? L.F("swap.in.m", s / 60) : L.F("swap.in.h", s / 3600);
        }

        // ============================================================ BCN market (Market.cs)
        static string DevText(double dev)
        {
            // past +999% (or −90%) a percentage says nothing: the factor does ("×40 000", "÷100")
            if (dev >= 900) { var k = 1 + dev / 100; return "×" + Math.Round(k).ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr(); }
            if (dev < -90) { var k = 100 / (100 + dev); return "÷" + (k >= 1e6 ? ">1 000 000" : Math.Round(k).ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr()); }
            return (dev >= 0 ? "+" : "−") + Math.Abs(dev).ToString(Math.Abs(dev) >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture) + "%";
        }

        static void ColorLevel(TextBlock t, string level)
        {
            if (level == "alert") t.Foreground = new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44));
            else if (level == "warn") t.Foreground = new SolidColorBrush(Color.FromRgb(0xF5, 0x9E, 0x0B));
            else if (level == "ok") t.Foreground = new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97));
        }

        static string Ago(long ts)
        {
            if (ts <= 0) return L.T("mk.never");
            var s = Nostr.Now() - ts;
            if (s < 90) return L.F("mk.ago.s", s);
            if (s < 5400) return L.F("mk.ago.m", s / 60);
            if (s < 172800) return L.F("mk.ago.h", s / 3600);
            return L.F("mk.ago.d", s / 86400);
        }

        Border MarketCard()
        {
            var sp = new StackPanel();
            var card = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(18, 14, 18, 14), Child = sp };
            card.SetResourceReference(Border.BackgroundProperty, "Card"); card.SetResourceReference(Border.BorderBrushProperty, "Line");
            var head = new DockPanel();
            var refresh = U.Btn("↻", "Small", (a, b) => { lastMarket = DateTime.MinValue; });
            refresh.ToolTip = L.T("mk.refresh"); refresh.Padding = new Thickness(8, 0, 8, 0); refresh.Height = 26;
            DockPanel.SetDock(refresh, Dock.Right); head.Children.Add(refresh);
            head.Children.Add(U.T(L.T("mk.title"), 14, "Text", true));
            sp.Children.Add(head);
            var md = market;
            if (md == null) { var w = U.T(L.T("mk.loading"), 12, "Muted"); w.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(w); return card; }

            var refT = U.T(md.Ref != null ? (Market.Price(md.Ref) + " USDT").Ltr() : "—", 20, "Text", true); refT.Margin = new Thickness(0, 8, 0, 0);
            sp.Children.Add(refT);
            var basis = md.RefMethod == null ? "" : L.F("mk.basis." + md.RefMethod, md.RefMarkets) + (md.Indicative ? " · " + L.T("mk.indicative") : "");
            var bT = U.T(basis, 11, "Muted"); bT.TextWrapping = TextWrapping.Wrap; sp.Children.Add(bT);
            // fetched a minute ago is not the same as made a minute ago
            if (md.Stale) { refT.SetResourceReference(TextBlock.ForegroundProperty, "Warn"); var so = Wrap(U.T("⚠ " + L.F("mk.stale", Ago(md.SourceTime)), 12, "Warn", true)); so.Margin = new Thickness(0, 4, 0, 0); sp.Children.Add(so); }
            // "Volume $0" said nothing: the volume only when there was one
            if (md.Vol24 > 0 || md.Vol7 > 0) { var vT = U.T(L.F("mk.vol", Market.Usd(md.Vol24), Market.Usd(md.Vol7)), 12, "Muted"); vT.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(vT); }
            if (md.Rows.Count > 0 && md.Vol24 == 0) { var n = U.T(L.T("mk.no24h"), 11, "Muted"); ColorLevel(n, "warn"); n.TextWrapping = TextWrapping.Wrap; sp.Children.Add(n); }

            // one line per market, plus CoinGecko's aggregate
            var rows = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            foreach (var r in md.Rows)
            {
                var line = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var dev = U.T(r.DevPct != null ? DevText(r.DevPct.Value) : "", 12, "Muted", true);
                if (r.DevPct == null || Math.Abs(r.DevPct.Value) >= 0.05) ColorLevel(dev, r.Level); else dev.Text = "";
                DockPanel.SetDock(dev, Dock.Right); line.Children.Add(dev);
                var info = U.V(0, U.T(r.Pair + "  " + Market.Price(r.PriceUsdt), 12, "Text"),
                    U.T(L.F("mk.row", Ago(r.LastTrade), r.SpreadPct != null ? r.SpreadPct.Value.ToString("0", CultureInfo.InvariantCulture) : "—") + (r.Active ? "" : " · " + L.T("mk.idle")), 10, "Muted"));
                line.Children.Add(info);
                line.ToolTip = r.Exchange + " " + r.Pair + "\n" + L.F("mk.row.tip", r.Last != null ? Market.Price(r.Last) + " " + r.Quote : "—",
                    Market.Price(r.BidUsdt), Market.Price(r.AskUsdt), Market.Usd(r.Vol24Usdt), Market.Usd(r.Vol7Usdt));
                rows.Children.Add(line);
            }
            if (md.CgPrice != null)
            {
                var line = new DockPanel();
                var dev = U.T(md.CgDevPct != null ? DevText(md.CgDevPct.Value) : "", 12, "Muted", true);
                if (md.CgDevPct == null || Math.Abs(md.CgDevPct.Value) >= 0.05) ColorLevel(dev, md.CgLevel); else dev.Text = "";   // no difference is not "good news"
                DockPanel.SetDock(dev, Dock.Right); line.Children.Add(dev);
                line.Children.Add(U.V(0, U.T("CoinGecko  " + Market.Price(md.CgPrice), 12, "Text"), U.T(L.F("mk.cg", Ago(md.CgUpdated)), 10, "Muted")));
                rows.Children.Add(line);
            }
            sp.Children.Add(rows);

            // 30-day sparkline (CoinGecko) with the reference as a dashed line
            if (md.Chart.Count > 2)
            {
                double w = 260, h = 46, x0 = md.Chart[0][0], x1 = md.Chart[md.Chart.Count - 1][0];
                var ys = md.Chart.Select(p => p[1]).Concat(md.Ref != null ? new[] { md.Ref.Value } : new double[0]).ToList();
                double y0 = ys.Min(), y1 = ys.Max(); if (y1 - y0 < 1e-12) y1 = y0 + 1e-12;
                Func<double, double> Y = v => h - (v - y0) / (y1 - y0) * h;
                // time runs left to right in every language: the chart does not mirror in ar/fa/ur
                var cv = new Canvas { Width = w, Height = h, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, FlowDirection = FlowDirection.LeftToRight };
                var pl = new System.Windows.Shapes.Polyline { StrokeThickness = 1.5, Stroke = new SolidColorBrush(Color.FromRgb(0x5B, 0x9C, 0xF6)) };
                foreach (var p in md.Chart) pl.Points.Add(new Point((p[0] - x0) / (x1 - x0) * w, Y(p[1])));
                cv.Children.Add(pl);
                if (md.Ref != null)
                {
                    var ln = new System.Windows.Shapes.Line { X1 = 0, X2 = w, Y1 = Y(md.Ref.Value), Y2 = Y(md.Ref.Value), StrokeThickness = 1, StrokeDashArray = new DoubleCollection { 4, 3 } };
                    ln.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Muted"); cv.Children.Add(ln);
                }
                cv.ToolTip = L.T("mk.chart");
                sp.Children.Add(cv);
                sp.Children.Add(U.T(L.T("mk.chart.short"), 10, "Muted"));
            }
            // which source did not answer, by name ("HitBTC", "CoinGecko"), not "there are errors"
            var srcs = md.Errors.Select(e => e.Split(':')[0].Split(' ')[0]).Distinct().ToList();
            var upd = U.T(L.F("mk.updated", Ago(md.Updated)) + (srcs.Count > 0 ? " · " + L.F("mk.err.src", string.Join(", ", srcs)) : ""), 10, srcs.Count > 0 ? "Warn" : "Muted");
            upd.TextWrapping = TextWrapping.Wrap;
            if (md.Errors.Count > 0) upd.ToolTip = string.Join("\n", md.Errors);
            upd.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(upd);
            return card;
        }

        static string ProtoLabel(Engine.Offer o)
        {
            var name = o.Proto == "escrow" ? L.T("proto.escrow") : o.Proto == "swap" ? L.T("proto.swap") : o.Proto;
            return o.Supported || o.Proto == "swap" ? name : name + " v" + o.Pv + " (" + L.T("proto.unsupported") + ")";
        }

        // a price with 6 significant digits: 0.0244444444 -> 0.0244444
        static string Sig6(decimal v)
        {
            if (v == 0) return "0";
            int d = 5 - (int)Math.Floor(Math.Log10((double)Math.Abs(v)));
            return Math.Round(v, Math.Max(0, Math.Min(d, 18))).ToString("0.##################", CultureInfo.InvariantCulture);
        }

        // more than 10 times above or below the market price: most likely a test or a typo (an extra zero)
        public const double FarFactor = 10;
        static bool FarOff(double? dev) { return dev != null && (dev.Value >= (FarFactor - 1) * 100 || dev.Value <= (1 / FarFactor - 1) * 100); }
        double? OfferDev(Engine.Offer o) { return market == null || !S.ShowMarket ? null : Market.Dev(market, Market.OfferUsdt(market, o.Amount, o.Total, o.Coin)); }
        bool showFar;

        static decimal PricePerBcn(Engine.Offer o)
        {
            var t = Amounts.Parse(o.Total, o.Coin); var a = Amounts.Parse(o.Amount, "BCN");
            return t == null || a == null ? 0 : t.Value / a.Value;
        }

        static string Fmt(string num)
        {
            decimal d;
            return decimal.TryParse(num, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out d) ? d.ToString("#,0.##################", CultureInfo.InvariantCulture).Replace(",", " ").Ltr() : num.Ltr();
        }

        void TakeOffer(Engine.Offer o)
        {
            bool iSell = o.Side == "buy";
            var text = L.F(iSell ? "take.sell" : "take.buy", Fmt(o.Amount), Fmt(o.Total), o.Coin);
            var dev = Market.Dev(market, Market.OfferUsdt(market, o.Amount, o.Total, o.Coin));
            if (dev != null && Math.Abs(dev.Value) >= Market.WarnPct)
                // warn, do not forbid: BCN trades thinly and the reference itself may be off
                text += "\n\n⚠ " + L.F(dev.Value > 0 ? "take.dev.high" : "take.dev.low", DevText(dev.Value), Market.Price(market.Ref));
            var tot = Amounts.Parse(o.Total, o.Coin);
            if (tot == null || Amounts.Dust(o.Coin, tot.Value)) { Toast(L.F("create.dust", Amounts.Text(Amounts.Min(o.Coin)), o.Coin), 8); return; }
            if (Amounts.Small(market, o.Coin, tot.Value)) text += "\n\n⚠ " + L.T("create.smallsum");
            var am0 = Amounts.Parse(o.Amount, "BCN");
            var lack = iSell && o.Proto != "swap" && am0 != null ? ShortText((long)(am0.Value * Engine.Atomic)) : null;
            if (lack != null) text += "\n\n⚠ " + lack;
            bool swap = o.Proto == "swap";  // BasicSwap pays and receives with its own wallets: no address to give
            if (S.Net == "main") text += "\n\n⚠ " + LimitText(swap);
            ShowModal(L.T("take.title"), text + "\n\n" + L.T(swap ? "take.note.swap" : "take.note"), iSell && !swap ? L.F("take.xaddr", o.Coin) : null, iSell ? L.T("take.sellok") : L.T("take.buyok"), x =>
            {
                Bg(L.T("toast.taking"), () => { selKey = E.Take(o, x); }, () => { navs[1].IsChecked = true; Toast(L.T("toast.taken"), 8); });
                return true;
            }, iSell && !swap ? (v, tb) => { string br; bool bl; tb.Text = AddrText(v, o.Coin, out br, out bl); tb.SetResourceReference(TextBlock.ForegroundProperty, br); var c = PayAddress.Clean(v); return bl || (c != "" && !PayAddress.Safe(c)); } : (Func<string, TextBlock, bool>)null);
        }

        // ============================================================ my trades
        FrameworkElement BuildTrades()
        {
            Grid content;
            var g = PageGrid(out content, U.H1(L.T("nav.trades")));
            tradeList = new StackPanel();
            var card = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = U.Scroll(tradeList) };
            card.SetResourceReference(Border.BackgroundProperty, "Card"); card.SetResourceReference(Border.BorderBrushProperty, "Line");
            aside1 = new Border();
            var dockT = new DockPanel(); var flt = BuildTradeFilter(); DockPanel.SetDock(flt, Dock.Top); dockT.Children.Add(flt); dockT.Children.Add(card);
            // the trade panel is the working place: wide (as wide as the list by default) and resizable with the bar between
            var cols = new Grid();
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
            cols.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.1, GridUnitType.Star), MinWidth = 380 });
            var split = new GridSplitter { Width = 16, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, Background = Brushes.Transparent, Cursor = Cursors.SizeWE, ResizeBehavior = GridResizeBehavior.PreviousAndNext, ToolTip = L.T("aside.resize") };
            var grip = new Border { Width = 4, Height = 48, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            grip.SetResourceReference(Border.BackgroundProperty, "Line");
            Grid.SetColumn(dockT, 0); Grid.SetColumn(split, 1); Grid.SetColumn(grip, 1); Grid.SetColumn(aside1, 2);
            cols.Children.Add(dockT); cols.Children.Add(split); cols.Children.Add(grip); cols.Children.Add(aside1);
            content.Children.Add(cols);
            return g;
        }

        static readonly string[] Order = { "OFFER", "TAKING", "TAKEN", "KEYS", "READY", "LOCKED", "FUNDED", "PAID", "RELEASED", "CLAIMABLE", "DONE", "CLOSED" };
        static int Rank(string st) { int i = Array.IndexOf(Order, st); return i < 0 ? -1 : Math.Min(i, 10); }
        static bool Finished(string st) { return st == "EXPIRED" || st == "WITHDRAWN" || st == "DONE" || st == "CLOSED" || st == "LOST" || st == "ABORTED" || st == "RESOLVED" || st == "CANCELLED" || Engine.SwapFinished(st); }

        void FillTrades(List<Dictionary<string, object>> trades)
        {
            tradeList.Children.Clear();
            CountTabs(trades);
            if (trades.Count == 0) { var t0 = U.T(L.T("trades.empty"), 13, "Muted"); t0.Margin = new Thickness(16); tradeList.Children.Add(t0); return; }
            // newest first: a finished trade by when it ended, others by when they began
            var shown = trades.Where(InFilter).OrderByDescending(x => { var s = Json.S(x, "state"); long end = Finished(s) ? TimeOf(x, s) : 0; return end > 0 ? end : Json.Long(x, "created"); }).ToList();
            if (shown.Count == 0) { selKey = null; var t1 = U.T(L.T("tr.none"), 13, "Muted"); t1.Margin = new Thickness(16); tradeList.Children.Add(t1); return; }
            // the panel on the right always shows a trade of this list (a trade hidden by the tab was shown beside another one marked)
            if (!shown.Take(tradeLimit).Any(x => Json.S(x, "key") == selKey)) selKey = Json.S(shown[0], "key");
            // a long history is shown in parts: thousands of rows made the window slow to open and to redraw
            int more = shown.Count - tradeLimit;
            foreach (var t in shown.Take(tradeLimit))
            {
                var key = Json.S(t, "key");
                var role = Json.S(t, "role");
                string what = role == "arbiter" ? L.F("trades.arb", Fmt(Json.S(t, "amount")), Json.S(t, "coin"))
                    : L.F(Json.S(t, "side") == "seller" ? "trades.sell" : "trades.buy", Fmt(Json.S(t, "amount")), Fmt(Json.S(t, "total")), Json.S(t, "coin"));
                var st = Json.S(t, "state");
                var stT = Pill(Outcome(t), OutcomeBrush(t));
                var row = new DockPanel();
                bool mine = NeedsMe(t);
                // a trade that waits for you: an orange bar on the left and "your move: ..." under the state
                FrameworkElement right = stT;
                if (mine)
                {
                    var bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Margin = new Thickness(-6, 0, 10, 0) };
                    bar.SetResourceReference(Border.BackgroundProperty, "Accent"); DockPanel.SetDock(bar, Dock.Left); row.Children.Add(bar);
                    var turn = U.T(L.T("turn.you") + ": " + TurnText(t), 11, "Warn", true); turn.HorizontalAlignment = HorizontalAlignment.Right;
                    // long translations (de, fr) wrap instead of taking the row's width
                    turn.TextWrapping = TextWrapping.Wrap; turn.TextAlignment = TextAlignment.Right; turn.MaxWidth = 220;
                    right = U.V(2, stT, turn);
                }
                DockPanel.SetDock(right, Dock.Right); right.VerticalAlignment = VerticalAlignment.Center;
                row.Children.Add(right);
                // the hash grey and monospace (coral read as an error), then role and mode
                // a WrapPanel, not a horizontal StackPanel: that one let a long role/mode run under the state on the right
                var idLine = new WrapPanel();
                idLine.Children.Add(Mono("#" + key.Substring(0, 6)));
                var roleT = U.T(" · " + (role == "maker" ? L.T("trades.maker") : role == "taker" ? L.T("trades.taker") : L.T("trades.arbiter"))
                    + (role != "arbiter" ? " · " + (Json.S(t, "proto") == "swap" ? L.T("proto.swap") : L.T("proto.escrow")) : ""), 12, "Muted");
                roleT.TextWrapping = TextWrapping.Wrap; idLine.Children.Add(roleT);
                var whatT = U.T(what, 14, "Text", true); whatT.TextWrapping = TextWrapping.Wrap;
                var dateT = U.T(DateLine(t) + (Json.S(t, "note") is string && Json.S(t, "note") != "" ? " · ✎" : ""), 12, "Muted"); dateT.TextWrapping = TextWrapping.Wrap;
                var left = U.V(2, whatT, idLine, dateT); left.Margin = new Thickness(0, 0, 10, 0);
                row.Children.Add(left);
                var b = new Button { Style = U.St("Row"), Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(6, 3, 6, 0) };
                if (key == selKey) b.SetResourceReference(Control.BackgroundProperty, "Sel");
                b.Click += (a, e) => { selKey = key; Refresh(); };
                tradeList.Children.Add(b);
            }
            if (more > 0)
            {
                var mb = U.Btn(L.F("tr.more", Math.Min(more, 300), more), "Secondary", (a, e) => { tradeLimit += 300; Refresh(); });
                mb.HorizontalAlignment = HorizontalAlignment.Center; mb.Margin = new Thickness(0, 12, 0, 16);
                tradeList.Children.Add(mb);
            }
        }

        // ============================================================ the active trade panel (design: aside)
        ScrollViewer asideScroll; string asideScrollKey;
        FrameworkElement BuildAside(Dictionary<string, object> t)
        {
            var sp = new StackPanel();
            // the actions sit under the scrolled part, always in sight however long the trade panel is
            var frame = new Grid();
            frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            // rebuilt at every refresh: the same trade keeps where it was scrolled to (it jumped to the top every few seconds)
            var sv = U.Scroll(sp);
            string sk = t == null ? "" : Json.S(t, "key");
            double keep = asideScroll != null && asideScrollKey == sk ? asideScroll.VerticalOffset : 0;
            asideScroll = sv; asideScrollKey = sk;
            if (keep > 0) sv.Loaded += (a, e) => sv.ScrollToVerticalOffset(keep);
            frame.Children.Add(sv);
            var card = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(18), Child = frame };
            card.SetResourceReference(Border.BackgroundProperty, "Card"); card.SetResourceReference(Border.BorderBrushProperty, "Line");
            if (t == null)
            {
                sp.Children.Add(U.H2(L.T("aside.none")));
                var hint = U.T(L.T("aside.hint"), 13, "Muted"); hint.Margin = new Thickness(0, 8, 0, 0);
                sp.Children.Add(hint);
                return card;
            }
            var key = Json.S(t, "key"); var st = Json.S(t, "state"); var role = Json.S(t, "role");
            bool seller = Json.S(t, "side") == "seller";
            // "Trade #… / mode · created …" with the status on the right
            var head = new DockPanel();
            var pill = StatusPill(t); DockPanel.SetDock(pill, Dock.Right); pill.Margin = new Thickness(10, 0, 0, 0);
            head.Children.Add(pill);
            var dl = DateLine(t);
            var mode = role == "arbiter" ? L.T("trades.arbiter") : Json.S(t, "proto") == "swap" ? L.T("proto.swap") : L.T("proto.escrow");
            head.Children.Add(U.V(2, U.T(L.F("aside.title", key.Substring(0, 6)), 17, "Text", true), Wrap(U.T(mode + (dl != "" ? " · " + dl : ""), 12, "Muted"))));
            sp.Children.Add(head);
            if (role == "arbiter") { ArbiterPanel(sp, t); sp.Children.Add(Details(t)); return card; }
            if (Json.S(t, "proto") == "swap") { SwapPanel(sp, t); sp.Children.Add(Details(t)); return card; }

            // what is happening now and what to do: first, large, in a box (it was a small grey line under the steps)
            string info = StatusText(t);
            if (info != null && !Finished(Json.S(t, "state")))
            {
                bool act = NeedsMe(t);
                var nowT = Wrap(U.T(info, 15, "Text", true));
                var nowB = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(4, 0, 0, 0), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 12, 0, 0),
                    Child = U.V(4, U.T((act ? L.T("aside.now.you") : L.T("aside.now")).ToUpper(), 11, act ? "Accent" : "Muted", true), nowT) };
                nowB.SetResourceReference(Border.BackgroundProperty, "Bg"); nowB.SetResourceReference(Border.BorderBrushProperty, act ? "Accent" : "Line");
                sp.Children.Add(nowB);
            }

            // the sum to pay is what a mistake costs most: large, and copied as a plain number
            var totalRaw = Json.S(t, "total");
            var payT = U.T(Fmt(totalRaw) + " " + Json.S(t, "coin"), 18, "Text", true);
            var copyAmt = U.Btn(L.T("aside.copyamt"), "Small", (a, b) => { try { Clipboard.SetText(totalRaw); Toast(L.T("toast.copied"), 3); } catch { } }, U.IcCopy);
            copyAmt.HorizontalAlignment = HorizontalAlignment.Left; copyAmt.Margin = new Thickness(0, 4, 0, 0);
            // a confirmed deposit that vanished from the chain (reorganisation, double spend): said before anything else
            string vanished = Json.Bool(t, "escrow_lost") && st == "PAID" ? L.T("esc.lost.paid") : t.ContainsKey("deposit_vanished") && st == "LOCKED" && !seller ? L.T("esc.lost") : null;
            if (vanished != null)
            {
                var vb = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 12, 0, 0), Child = Wrap(U.T("⚠ " + vanished, 13, "Bad", true)) };
                vb.SetResourceReference(Border.BackgroundProperty, "BadBg"); sp.Children.Add(vb);
            }
            // the words follow how the trade ended: "you bought / paid" when it went through, neutral when it did not
            bool okEnd = seller ? st == "CLOSED" : st == "DONE";   // buyer DONE: the BCN came; seller CLOSED: the buyer took them (seller DONE = got them back)
            string head1 = !Finished(st) ? (seller ? "aside.yousell" : "aside.youbuy") : okEnd ? (seller ? "aside.sold" : "aside.bought") : "aside.dealof";
            string head2 = !Finished(st) ? (seller ? "aside.youget" : "aside.youpay") : okEnd ? (seller ? "aside.got" : "aside.paid") : "aside.forprice";
            var sum = U.V(4, U.T(L.T(head1), 12, "Muted"), U.T(Fmt(Json.S(t, "amount")) + " BCN", 22, "Text", true), U.T(L.T(head2), 12, "Muted"), payT);
            int rk = Rank(st);
            if (!seller && !Finished(st)) sum.Children.Add(copyAmt);
            // where to pay, right under how much: the buyer needs both together, without scrolling
            if (!seller && !string.IsNullOrEmpty(Json.S(t, "xaddr")) && rk >= 6 && rk < 8)
            {
                var xa = Json.S(t, "xaddr");   // groups of 4 to compare by eye; the copy has no spaces
                sum.Children.Add(CopyBox(L.F("aside.payto", Json.S(t, "coin")), Group4(xa), xa));
                // the buyer sees before paying that the seller's address is not one
                var xc = PayAddress.Test(xa, Json.S(t, "coin"));
                TextBlock verdict;
                if (xc.R == PayAddress.Res.Ok) verdict = Wrap(U.T(S.Net == "main" ? L.T("pa.peer.ok") : L.T("pa.peer.real"), 11, S.Net == "main" ? "Good" : "Warn"));
                else verdict = Wrap(U.T(L.F(S.Net == "main" ? "pa.peer.bad" : "pa.peer.test", Json.S(t, "coin")), 11, S.Net == "main" ? "Bad" : "Muted"));
                verdict.Margin = new Thickness(0, 6, 0, 0); sum.Children.Add(verdict);
            }
            else if (!seller && !Finished(st) && rk < 6)
            {
                // before the deposit is confirmed the address is held back on purpose: said, so nobody looks for it or pays early
                var later = Wrap(U.T(L.F("aside.payto.later", Json.S(t, "coin")), 12, "Muted")); later.Margin = new Thickness(0, 8, 0, 0); sum.Children.Add(later);
            }
            var sumB = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(14, 12, 14, 12), Child = sum, Margin = new Thickness(0, 14, 0, 0) };
            sumB.SetResourceReference(Border.BackgroundProperty, "Bg");
            sp.Children.Add(sumB);

            string[] steps; var done = StepsOf(t, out steps);
            sp.Children.Add(StepBar(steps, done, Running(st)));

            // a finished trade: how it ended, under the steps (an open one has it in the box at the top)
            if (info != null && Finished(st)) { var it = Wrap(U.T(info, 14, "Text")); it.Margin = new Thickness(0, 12, 0, 0); sp.Children.Add(it); }
            // the seller checks the buyer's payment by its transaction: its own field, not inside a sentence
            if (seller && st == "PAID" && !string.IsNullOrEmpty(Json.S(t, "xtxid")))
                sp.Children.Add(CopyBox(L.F("det.paytx", Json.S(t, "coin")), Json.S(t, "xtxid"), Json.S(t, "xtxid")));

            // chat: below the actions, so the next step is never pushed out of sight
            var chatBox = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            var chatBorder = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Child = U.V(0, U.T(L.T("chat.title"), 12, "Muted", true), chatBox), Margin = new Thickness(0, 16, 0, 0) };
            chatBorder.SetResourceReference(Border.BorderBrushProperty, "Line");
            foreach (var m in Json.List(t, "chat").Cast<object>().Select(Json.Obj))
            {
                bool inc = Json.Bool(m, "in");
                var txt = U.T(Json.S(m, "text"), 13, "Text"); txt.TextWrapping = TextWrapping.Wrap;
                // the arbitrator's messages are labelled, so they are not taken for the counterparty's
                FrameworkElement body = Json.Bool(m, "arb") ? (FrameworkElement)U.V(2, U.T(L.T("chat.arb"), 11, "Accent", true), txt) : txt;
                var bub = new Border { CornerRadius = inc ? new CornerRadius(8, 8, 8, 2) : new CornerRadius(8, 8, 2, 8), Padding = new Thickness(10, 8, 10, 8), MaxWidth = 220,
                    HorizontalAlignment = inc ? HorizontalAlignment.Left : HorizontalAlignment.Right, Margin = new Thickness(0, 0, 0, 8), Child = body };
                bub.SetResourceReference(Border.BackgroundProperty, inc ? "Bubble" : "Line");
                chatBox.Children.Add(bub);
            }
            if (rk >= 1 && !Finished(st) && Json.S(t, "peer_pk") != null)
            {
                TextBox draft;
                if (!chatDraft.TryGetValue(key, out draft)) { draft = U.Field("", L.T("aside.chat")); chatDraft[key] = draft; }
                var p = draft.Parent as Panel; if (p != null) p.Children.Remove(draft);
                var sendB = U.Btn(L.T("aside.send"), "Small", (a, b) =>
                {
                    var text = draft.Text.Trim(); if (text.Length == 0) return;
                    draft.Text = "";
                    Bg(L.T("toast.sending"), () => E.SendChat(key, text));
                });
                var dp = new DockPanel(); DockPanel.SetDock(sendB, Dock.Right); sendB.Margin = new Thickness(6, 0, 0, 0);
                dp.Children.Add(sendB); dp.Children.Add(Hinted(draft, L.T(seller ? "aside.chat.s" : "aside.chat.b")));
                chatBox.Children.Add(dp);
            }
            bool chatShown = chatBox.Children.Count > 0;

            // actions
            var acts = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            if (Json.S(t, "role") == "maker" && st == "OFFER") ActWithdraw(acts, key);
            if (seller && st == "READY")
            {
                Act(acts, L.F("act.deposit", Fmt(Json.S(t, "amount"))), "Primary", () => Confirm(L.T("act.deposit.t"), L.F("act.deposit.q", Fmt(Json.S(t, "amount"))), () => Bg(L.T("toast.deposit"), () => E.Deposit(key))));
                var dAmt = Amounts.Parse(Json.S(t, "amount"), "BCN");
                var why = dAmt == null ? null : ShortText((long)(dAmt.Value * Engine.Atomic));
                if (why != null)
                {
                    ((Button)acts.Children[acts.Children.Count - 1]).IsEnabled = false;
                    acts.Children.Add(Wrap(U.T(why + (wi.Pending > 0 && wi.PendingBlocks > 0 ? " " + L.F("wal.ready", wi.PendingBlocks, wi.PendingBlocks * 2) : ""), 12, "Warn")));
                }
            }
            if (!seller && st == "FUNDED") Act(acts, L.T("act.paid"), "Primary", () => ShowModal(L.T("act.paid"), L.F("act.paid.q", Fmt(Json.S(t, "total")), Json.S(t, "coin")), L.T("act.paid.tx"), L.T("act.paid.ok"), x => { Bg(L.T("toast.sending"), () => E.Paid(key, PayAddress.Clean(x))); return true; },
                (v, tb) => { var c = PayAddress.Clean(v); tb.Text = c == "" ? L.T("pa.tx.hint") : PayAddress.TxLooksRight(c, Json.S(t, "coin")) ? L.T("pa.tx.ok") : L.F("pa.tx.odd", Json.S(t, "coin")); tb.SetResourceReference(TextBlock.ForegroundProperty, c == "" ? "Muted" : PayAddress.TxLooksRight(c, Json.S(t, "coin")) ? "Good" : "Warn"); return c.Length > 128; }));
            if (seller && (st == "PAID" || st == "FUNDED" || st == "LOCKED")) Act(acts, L.T("act.release"), st == "PAID" ? "Primary" : "Secondary", () => Confirm(L.T("act.release"), (st == "PAID" ? "" : "⚠ " + L.F("act.release.nopay", Fmt(Json.S(t, "amount"))) + "\n\n") + L.F("act.release.q", Fmt(Json.S(t, "total")), Json.S(t, "coin"), Json.S(t, "xtxid") ?? "—"), () => Bg(L.T("toast.sending"), () => E.Release(key))));
            if (st == "CLAIMABLE") Act(acts, seller ? L.T("act.refund") : L.T("act.claim"), "Primary", () => Bg(L.T("toast.claim"), () => E.Claim(key)));
            if (!seller && (st == "READY" || st == "LOCKED" || st == "FUNDED")) Act(acts, L.T("act.cancel"), "Secondary", () => Confirm(L.T("act.cancel"), L.T("act.cancel.q"), () => Bg(L.T("toast.sending"), () => E.Cancel(key))));
            if (st == "LOCKED" || st == "FUNDED" || st == "PAID" || st == "RELEASED")
                Act(acts, L.T("act.dispute"), "Secondary", () => ShowModal(L.T("act.dispute"), L.T("act.dispute.q"), L.T("act.dispute.reason"), L.T("act.dispute.ok"), x => { Bg(L.T("toast.sending"), () => E.Dispute(key, x)); return true; }));
            if (acts.Children.Count > 0)
            {
                var actBar = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 12, 0, 0), Margin = new Thickness(0, 10, 0, 0), Child = acts };
                acts.Margin = new Thickness(0);
                actBar.SetResourceReference(Border.BorderBrushProperty, "Line");
                Grid.SetRow(actBar, 1); frame.Children.Add(actBar);
            }
            var last = Json.List(t, "log").Cast<object>().LastOrDefault() as string;
            if (Json.List(t, "outbox").Cast<object>().Any()) { var ob = Wrap(U.T(L.T("det.outbox"), 12, "Warn")); ob.Margin = new Thickness(0, 10, 0, 0); sp.Children.Add(ob); }
            if (chatShown) sp.Children.Add(chatBorder);
            sp.Children.Add(Details(t));
            if (last != null) { var lt = U.T(last, 11, "Muted"); lt.Margin = new Thickness(0, 12, 0, 0); lt.FontFamily = U.Mono; sp.Children.Add(lt); }
            return card;
        }

        string StatusText(Dictionary<string, object> t)
        {
            var st = Json.S(t, "state"); bool seller = Json.S(t, "side") == "seller";
            switch (st)
            {
                case "OFFER": return L.T("info.offer");
                case "TAKING": case "TAKEN": case "KEYS": return L.T("info.keys");
                case "READY": return seller ? L.T("info.ready.s") : L.T("info.ready.b");
                case "LOCKED": return seller ? L.F("info.locked.s", Fmt(Json.S(t, "total")), Json.S(t, "coin")) : L.T("info.locked.b");
                case "FUNDED": return seller ? L.F("info.locked.s", Fmt(Json.S(t, "total")), Json.S(t, "coin")) : L.F("info.funded.b", Fmt(Json.S(t, "total")), Json.S(t, "coin"));
                case "PAID": return seller ? L.F("info.paid.s2", Json.S(t, "coin"), Engine.Conf(Json.S(t, "coin"))) : L.T("info.paid.b");
                case "DISPUTE": return L.T("info.dispute");
                case "CLAIMABLE": return seller ? L.T("info.claim.s") : L.T("info.claim.b");
                case "DONE": return L.F("info.done", Json.S(t, "claim_tx") ?? "");
                case "ABORTED": return L.T("info.aborted");
                default: return null;
            }
        }

        void ArbiterPanel(StackPanel sp, Dictionary<string, object> t)
        {
            var key = Json.S(t, "key"); var st = Json.S(t, "state");
            var it = U.T(L.F("arb.info", Fmt(Json.S(t, "amount")), Json.S(t, "coin"), Json.List(t, "parties").Cast<object>().Count()), 13, "Muted");
            it.Margin = new Thickness(0, 12, 0, 0); sp.Children.Add(it);
            foreach (var d in Json.List(t, "disputes").Cast<object>().Select(Json.Obj))
            {
                var dt = U.T(L.F("arb.claim", L.T("side." + Json.S(d, "side")), Json.S(d, "reason"), Json.S(d, "xtxid") ?? "—"), 13, "Text");
                dt.Margin = new Thickness(0, 10, 0, 0); sp.Children.Add(dt);
            }
            if (st == "DISPUTE")
            {
                var acts = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
                foreach (var w in new[] { "buyer", "seller" })
                {
                    var win = w;
                    Act(acts, L.T("arb.for." + win), "Secondary", () => ShowModal(L.T("arb.for." + win), L.T("arb.q"), L.T("arb.note"), L.T("arb.ok"), x => { Bg(L.T("toast.sending"), () => E.Resolve(key, win, x)); return true; }));
                }
                sp.Children.Add(acts);
            }
        }

        string busyAct;   // the label of the action now running: its button says so while all are grey
        void Act(StackPanel sp, string text, string style, Action click)
        {
            Button b = null;
            b = U.Btn(text, style, (a, e) => { if (busy) return; busyAct = text; click(); if (!busy) busyAct = null; });   // an action that asks first (a dialog) leaves it enabled until the work starts
            // a long label wraps instead of being cut ("Payment received — release BCN")
            b.Content = new TextBlock { Text = busy && busyAct == text ? "⏳ " + text + "…" : text, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
            AutomationProperties.SetName(b, text);
            b.Height = double.NaN; b.MinHeight = 44; b.Padding = new Thickness(12, 8, 12, 8);
            b.Margin = new Thickness(0, sp.Children.Count > 0 ? 8 : 0, 0, 0);
            b.IsEnabled = !busy;
            sp.Children.Add(b);
        }

        // ============================================================ create offer
        FrameworkElement BuildCreate()
        {
            Grid content;
            var g = PageGrid(out content, U.H1(L.T("nav.create")));
            string side = "sell", coin = "BTC", proto = "escrow";
            var amount = U.Field("1000", L.T("create.amount")); var total = U.Field("", L.T("create.total")); var xaddr = U.Field("", L.T("create.xaddr"));
            var preview = U.T("", 12, "Muted");
            var mkLine = U.T("", 12, "Muted"); mkLine.TextWrapping = TextWrapping.Wrap;
            var sumNote = U.T("", 12, "Bad"); sumNote.TextWrapping = TextWrapping.Wrap;
            var availT = Wrap(U.T("", 12, "Muted"));
            var allBtn = U.Btn(L.T("wal.all"), "Small", (x, y) => { if (wi != null && wi.Ok && wi.Spendable > Engine.FeeReserve) amount.Text = Engine.Bcn(wi.Spendable - Engine.FeeReserve); });
            allBtn.ToolTip = L.F("wal.all.tip", Engine.Bcn(Engine.FeeReserve));
            var availRow = U.H(10, availT, allBtn); availRow.HorizontalAlignment = HorizontalAlignment.Left; availT.VerticalAlignment = VerticalAlignment.Center;
            var xaState = Wrap(U.T("", 12, "Muted"));
            var xaddrBox = U.V(5, U.T(L.T("create.xaddr"), 12, "Muted"), xaddr, xaState, Wrap(U.T(L.T("create.xaddr.hint"), 11, "Muted")));
            xaddr.HorizontalAlignment = HorizontalAlignment.Left; xaddr.FontFamily = U.Mono; xaddr.MaxLength = 512;
            var noteT = U.T(L.T("create.note"), 12, "Muted"); noteT.TextWrapping = TextWrapping.Wrap;
            // under the centred publish button: what the user must not do until the trade ends
            // under the publish button: what the user must not do until the trade ends (small, left, with its sign)
            var keepT = Wrap(U.T("", 12, "Warn")); keepT.HorizontalAlignment = HorizontalAlignment.Left;
            // why the button is off: no wallet answers (an escrow offer needs it for the deposit and the payout)
            var pubWhy = Wrap(U.T("", 12, "Bad")); pubWhy.Visibility = Visibility.Collapsed;
            Button publish = null;
            RadioButton[] sb, cb = null;
            Action followMarket = null;
            var totalLbl = Wrap(U.T("", 12, "Muted"));
            // the "Summary" card on the right: what will be published, from where, and the publish button
            var sumRows = new StackPanel();
            Action<string, string, string> sumRow = (label, value, brush) =>
            {
                var v = Wrap(U.T(value, 13, brush ?? "Text", brush == null)); v.TextAlignment = TextAlignment.Right; v.MaxWidth = 210;
                var dp = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(v, Dock.Right); dp.Children.Add(v);
                var l = U.T(label, 13, "Muted"); l.Margin = new Thickness(0, 0, 10, 0); dp.Children.Add(l);
                sumRows.Children.Add(dp);
            };
            Action upd = () =>
            {
                // a swap needs no receive address (BasicSwap uses its own wallets) and only BTC/LTC
                xaddrBox.Visibility = side == "sell" && proto == "escrow" ? Visibility.Visible : Visibility.Collapsed;
                noteT.Text = L.T(proto == "swap" ? "create.note.swap" : "create.note") + (proto == "swap" && S.Net == "main" ? "\n\n⚠ " + L.T("swap.main.warn") : "");
                keepT.Text = "⚠ " + L.T(proto == "swap" ? "create.keep.swap" : "create.keep.escrow");
                if (cb != null)
                {
                    for (int i = 0; i < cb.Length; i++)
                    {
                        cb[i].IsEnabled = proto == "escrow" || Array.IndexOf(Engine.SwapCoins, Engine.Coins[i]) >= 0;
                        cb[i].ToolTip = cb[i].IsEnabled ? null : L.T("offers.f.noswap"); ToolTipService.SetShowOnDisabled(cb[i], true);
                    }
                    if (proto == "swap" && Array.IndexOf(Engine.SwapCoins, coin) < 0) { coin = Engine.SwapCoins[0]; cb[Array.IndexOf(Engine.Coins, coin)].IsChecked = true; }
                }
                string xb; bool xblock; xaState.Text = AddrText(xaddr.Text, coin, out xb, out xblock); xaState.SetResourceReference(TextBlock.ForegroundProperty, xb);
                // the market price in the field's label, where the price is typed
                var mkIn = S.ShowMarket ? Market.RefInCoin(market, coin) : null;
                totalLbl.Text = L.F(side == "sell" ? "create.total.sell" : "create.total.buy", coin) + (mkIn != null ? " · " + L.F("create.mkprice", Market.Price(mkIn), coin) : "");
                bool amb1, amb2;
                decimal a = Amounts.Typed(amount.Text, "BCN", out amb1) ?? 0, tt = Amounts.Typed(total.Text, coin, out amb2) ?? 0;
                // spendable BCN: a swap uses BasicSwap's own wallet
                bool showAvail = side == "sell" && proto == "escrow" && wi != null && wi.Ok;
                bool swapMode = proto == "swap" && Protocols.SwapEnabled;
                // a swap pays from BasicSwap's wallets: their balances, read in the background (at most every 20 s)
                if (swapMode && (DateTime.UtcNow - bsxBalAt).TotalSeconds > 20) LoadBsxBal(() => { if (updCreate != null) updCreate(); });
                availRow.Visibility = showAvail || (swapMode && bsxBal != null) ? Visibility.Visible : Visibility.Collapsed;
                allBtn.Visibility = swapMode ? Visibility.Collapsed : Visibility.Visible;
                if (showAvail)
                {
                    var need = (long)(Math.Min(a, Amounts.MaxBcn / 10) * Engine.Atomic); var why = a > 0 ? ShortText(need) : null;
                    availT.Text = L.F("wal.avail", BcnT(wi.Spendable)) + (wi.Pending > 0 ? " " + PendingText() : "") + (why != null ? "\n" + L.T(need < wi.Spendable + wi.Pending ? "wal.offer.wait" : "wal.offer.short") : "");
                    availT.SetResourceReference(TextBlock.ForegroundProperty, why != null ? "Warn" : "Muted");
                }
                else if (swapMode && bsxBal != null)
                {
                    decimal hb = BsxB("BCN"), hc = BsxB(coin), fee = Engine.SwapCoinFee.ContainsKey(coin) ? Engine.SwapCoinFee[coin] : 0;
                    string warn = null;
                    if (side == "sell" && a > 0 && a + Engine.SwapBcnFee > hb) warn = L.F("swap.short", Fmt(Amounts.Text(Math.Max(0, hb - Engine.SwapBcnFee))), "BCN");
                    if (side == "buy" && tt > 0 && tt + fee > hc) warn = L.F("swap.short", Amounts.Text(Math.Max(0, hc - fee)), coin);
                    availT.Text = L.F("swap.avail", Fmt(Amounts.Text(hb)), Amounts.Text(hc), coin) + (warn != null ? "\n" + warn : "");
                    availT.SetResourceReference(TextBlock.ForegroundProperty, warn != null ? "Warn" : "Muted");
                }
                // what was understood, when it is not what was typed word for word
                sumNote.Text = ""; sumNote.SetResourceReference(TextBlock.ForegroundProperty, "Bad");
                if (amb1 || amb2) sumNote.Text = L.T("create.ambiguous");
                else if (tt > 0 && Amounts.Dust(coin, tt)) sumNote.Text = L.F("create.dust", Amounts.Text(Amounts.Min(coin)), coin);
                else if (tt > 0 && Amounts.Small(market, coin, tt)) { sumNote.Text = L.T("create.smallsum"); sumNote.SetResourceReference(TextBlock.ForegroundProperty, "Warn"); }
                // a swap: BasicSwap's minimum for the coin, and what it means in BCN at the market price
                decimal smin;
                if (swapMode && Engine.SwapMin.TryGetValue(coin, out smin))
                {
                    bool below = tt > 0 && tt <= smin;
                    var hint = L.F(below ? "swap.min" : "swap.min.hint", smin.ToString(CultureInfo.InvariantCulture), coin);
                    var rc = Market.RefInCoin(market, coin); bool over = false;
                    if (rc != null && rc.Value > 0)
                    {
                        var bcnAtMin = (decimal)((double)smin / rc.Value);
                        hint += " " + L.F("swap.min.bcn", Fmt(Math.Ceiling(bcnAtMin).ToString("0", CultureInfo.InvariantCulture)));
                        if (bcnAtMin > Engine.SwapMaxBcn) { over = true; hint += " " + L.F("swap.min.over", coin, Engine.SwapMaxBcn.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr()); }
                    }
                    sumNote.Text = (sumNote.Text == "" ? "" : sumNote.Text + "\n") + hint;
                    sumNote.SetResourceReference(TextBlock.ForegroundProperty, below || over ? "Bad" : "Muted");
                }
                sumNote.Visibility = sumNote.Text == "" ? Visibility.Collapsed : Visibility.Visible;
                preview.Text = a > 0 && tt > 0
                    ? L.F("create.sum", Fmt(Amounts.Text(a)), Fmt(Amounts.Text(tt)), coin) + "\n" + L.F("create.price", Market.Price((double)(tt / a)), coin, (a / tt).ToString("0.##", CultureInfo.InvariantCulture)) : "";
                preview.Visibility = preview.Text == "" ? Visibility.Collapsed : Visibility.Visible;
                // market comparison: never blocks publishing, only warns
                mkLine.Text = ""; mkLine.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                var inCoin = Market.RefInCoin(market, coin);
                if (S.ShowMarket && inCoin != null)
                {
                    // the market price itself is in the total's label; here only how far the price is from it
                    var dev = a > 0 && tt > 0 ? Market.Dev(market, Market.OfferUsdt(market, a.ToString(CultureInfo.InvariantCulture), tt.ToString(CultureInfo.InvariantCulture), coin)) : null;
                    if (dev != null)
                    {
                        mkLine.Text += " " + L.F("create.dev", DevText(dev.Value));
                        // more than 10 times off: one warning (the far one), not two that say the same
                        if (FarOff(dev)) { mkLine.Text = "⚠ " + mkLine.Text.Trim() + " " + L.F("create.far", FarFactor); ColorLevel(mkLine, Market.Level(dev)); }
                        else if (Math.Abs(dev.Value) >= Market.WarnPct) { mkLine.Text += " " + L.T(side == "sell" && dev.Value < 0 ? "create.devwarn.cheap" : side == "buy" && dev.Value > 0 ? "create.devwarn.dear" : "create.devwarn"); ColorLevel(mkLine, Market.Level(dev)); }
                    }
                    if (market.Stale) { mkLine.Text += "\n⚠ " + L.F("mk.stale", Ago(market.SourceTime)); mkLine.SetResourceReference(TextBlock.ForegroundProperty, "Warn"); }
                    mkLine.Text = mkLine.Text.Trim();
                }
                // nothing to say = no empty gap in the form
                mkLine.Visibility = mkLine.Text == "" ? Visibility.Collapsed : Visibility.Visible;

                sumRows.Children.Clear();
                bool sell = side == "sell", ok = a > 0 && tt > 0;
                sumRow(L.T(sell ? "sum.sell" : "sum.buy"), a > 0 ? Fmt(Amounts.Text(a)) + " BCN" : "—", null);
                sumRow(L.T(sell ? "sum.get" : "sum.pay"), tt > 0 ? Fmt(Amounts.Text(tt)) + " " + coin : "—", null);
                if (ok) sumRow(L.T("sum.price"), (Market.Price((double)(tt / a)) + " " + coin).Ltr(), "Muted");
                sumRow(L.T("create.mode"), proto == "swap" ? L.T("proto.swap") : L.T("proto.escrow"), "Muted");
                if (proto == "escrow") sumRow(L.T("sum.arb"), L.T("sum.arb.v"), "Muted");
                sumRow(L.T("sum.fee"), proto == "swap" ? L.F("sum.fee.swap", Amounts.Text(Engine.SwapBcnFee)) : L.T("sum.fee.escrow"), "Muted");
                if (proto == "escrow") sumRow(L.T("sum.valid"), L.T("sum.valid.v"), "Muted");
                // where the BCN come from when this side pays them
                string from = proto == "swap" ? L.T("sum.from.bsx") : sell ? L.F("sum.from.w", WalletName(), wi != null && wi.Ok ? ShortAddr(wi.Address) : "—") : null;
                if (from != null) { var ft = Wrap(U.T(L.T("sum.from") + " " + from, 12, "Text")); ft.Margin = new Thickness(0, 12, 0, 0); sumRows.Children.Add(ft); }
                if (S.Net == "main") { var lt = Wrap(U.T("⚠ " + LimitText(proto == "swap"), 12, "Warn")); lt.Margin = new Thickness(0, 8, 0, 0); sumRows.Children.Add(lt); }
                // no wallet answering: an escrow offer cannot be published (a swap pays through BasicSwap)
                bool noWallet = proto == "escrow" && wi != null && !wi.Ok;   // not while the first answer is awaited
                if (publish != null) publish.IsEnabled = !noWallet;
                pubWhy.Text = noWallet ? L.T("create.nowallet") : ""; pubWhy.Visibility = noWallet ? Visibility.Visible : Visibility.Collapsed;
            };
            var sideSeg = U.Segmented("cside", new[] { L.T("create.sell"), L.T("create.buy") }, new[] { "sell", "buy" }, side, v => { side = v; upd(); }, out sb);
            // two rows: the long names (USDT-TRC20) fit beside the summary card
            var coinSeg = U.Segmented("ccoin", Engine.Coins, Engine.Coins, coin, v => { coin = v; upd(); if (followMarket != null) followMarket(); }, out cb, 4);
            coinSeg.HorizontalAlignment = HorizontalAlignment.Left;
            RadioButton[] pb;
            var protoSeg = U.Segmented("cproto", new[] { L.T("proto.escrow"), Protocols.SwapEnabled ? L.T("proto.swap") : L.T("proto.swap.nobsx") },
                new[] { "escrow", "swap" }, "escrow", v => { proto = v; upd(); }, out pb);
            pb[1].IsEnabled = Protocols.SwapEnabled; pb[1].ToolTip = L.T(Protocols.SwapEnabled ? "proto.swap.on.tip" : "proto.swap.off.tip");
            ToolTipService.SetShowOnDisabled(pb[1], true);
            var enableSw = !Protocols.SwapEnabled && BsxLocal.Available ? U.ActionLink("⇄ " + L.T("bsx.enable"), EnableSwaps, 13) : null;
            // "Market price": fills the total from the amount and the reference price. After that it follows the amount and the
            // coin until the user types a total. A rate refresh never changes it, so it cannot jump before publishing.
            xaddr.TextChanged += (a, b) => upd();
            // leaving the field shows what will really be published: without spaces and a "bitcoin:" prefix
            xaddr.LostFocus += (a, b) => { var c = PayAddress.Clean(xaddr.Text); if (c != xaddr.Text) xaddr.Text = c; };
            var fillNote = U.T("", 12, "Muted"); fillNote.TextWrapping = TextWrapping.Wrap; fillNote.Visibility = Visibility.Collapsed;
            bool filling = false; decimal mkFactor = 1m;
            Action<string> say = s => { fillNote.Text = s; fillNote.Visibility = s == "" ? Visibility.Collapsed : Visibility.Visible; };
            Action fillMarket = () =>
            {
                bool amb; var a = Amounts.Typed(amount.Text, "BCN", out amb) ?? 0; string why = null, v = null;
                if (!S.ShowMarket) why = L.T("create.fill.off");
                else if (market == null || Market.RefInCoin(market, coin) == null) why = L.T("create.fill.none");
                else if (Nostr.Now() - market.Updated > 1800) { why = L.T("create.fill.old"); lastMarket = DateTime.MinValue; }
                else if (a <= 0) why = L.T("create.fill.amount");
                else { v = Market.TotalAtMarket(market, coin, a); if (v == null) why = L.T("create.fill.small"); }
                // −5% / +5%: the market total moved by the factor, rounded to the coin's units
                decimal mv;
                if (v != null && mkFactor != 1m && decimal.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out mv))
                    v = Amounts.Text(Math.Round(mv * mkFactor, Amounts.Decimals(coin)));
                filling = true; total.Text = v ?? ""; filling = false;
                say(why ?? L.F("create.fill.done", Ago(market.Updated) + (market.Indicative ? " (" + L.T("mk.indicative") + ")" : "")) + (mkFactor > 1m ? " " + "+5%".Ltr() : mkFactor < 1m ? " " + "−5%".Ltr() : "")
                    + (why == null && market.Stale ? "\n⚠ " + L.F("create.fill.stale", Ago(market.SourceTime)) : ""));
                fillNote.SetResourceReference(TextBlock.ForegroundProperty, why == null && market.Stale ? "Warn" : "Muted");
                upd();
            };
            bool follow = false;
            followMarket = () => { if (follow) fillMarket(); };
            Func<string, decimal, Button> mkBtn = (text, f) => { var bt = U.Btn(text, "Secondary", (a, b) => { mkFactor = f; follow = true; fillMarket(); }); bt.ToolTip = L.T("create.fill.tip"); bt.Padding = new Thickness(10, 0, 10, 0); return bt; };
            var fillBtn = mkBtn(L.T("create.fill.m"), 1m);
            amount.TextChanged += (a, b) => { upd(); if (follow) fillMarket(); };
            total.TextChanged += (a, b) => { if (!filling) { follow = false; say(""); } upd(); };
            var totalRow = U.H(8, total, mkBtn("−5%".Ltr(), 0.95m), fillBtn, mkBtn("+5%".Ltr(), 1.05m)); totalRow.HorizontalAlignment = HorizontalAlignment.Left;
            var totalBox = U.V(5, totalLbl, totalRow, fillNote);
            publish = U.Btn(L.T("create.publish"), "Primary", (a, b) =>
            {
                bool amb1, amb2;
                var amN = Amounts.Typed(amount.Text, "BCN", out amb1); var ttN = Amounts.Typed(total.Text, coin, out amb2);
                if (amb1 || amb2) { Toast(L.T("create.ambiguous"), 8); return; }
                if (amN == null || ttN == null) { Toast(L.T("create.bad"), 6); return; }
                decimal am = amN.Value, tt = ttN.Value;
                if (Amounts.Dust(coin, tt)) { Toast(L.F("create.dust", Amounts.Text(Amounts.Min(coin)), coin), 8); return; }
                var x = PayAddress.Clean(xaddr.Text);
                if (proto == "escrow" && side == "sell")
                {
                    if (x.Length < 8) { Toast(L.F("create.needx", coin), 6); return; }
                    string xb; bool xblock; var xt = AddrText(x, coin, out xb, out xblock);
                    if (xblock || !PayAddress.Safe(x)) { Toast(xt, 10); return; }
                }
                var sd = side; var cn = coin; var pr = proto;
                decimal smin2;
                if (pr == "swap" && Engine.SwapMin.TryGetValue(cn, out smin2) && tt <= smin2) { Inform(L.T("err.t"), L.F("swap.min", smin2.ToString(CultureInfo.InvariantCulture), cn)); return; }
                // what is about to be published, once more in words: amounts and the address cannot be changed later
                var q = pr == "swap"
                    ? L.F(sd == "sell" ? "create.confirm.swap.sell" : "create.confirm.swap.buy", Fmt(Amounts.Text(am)), Fmt(Amounts.Text(tt)), cn)
                    : sd == "sell"
                    ? L.F("create.confirm.sell", Fmt(Amounts.Text(am)), Fmt(Amounts.Text(tt)), cn, Group4(x))
                    : L.F("create.confirm.buy", Fmt(Amounts.Text(am)), Fmt(Amounts.Text(tt)), cn);
                q += "\n" + L.F("create.price", Market.Price((double)(tt / am)), cn, (am / tt).ToString("0.##", CultureInfo.InvariantCulture));
                if (mkLine.Text != "") q += "\n\n" + mkLine.Text;
                Confirm(L.T("create.confirm.t"), q, () =>
                    Bg(L.T("toast.publish"), () => { selKey = E.CreateOffer(sd, Amounts.Text(am), cn, Amounts.Text(tt), sd == "sell" && pr == "escrow" ? x : null, pr); },
                       () =>
                       {
                           // the form is emptied: the same offer published twice by a second click was easy before
                           amount.Text = ""; total.Text = ""; bsxBalAt = DateTime.MinValue;
                           navs[1].IsChecked = true; Inform(L.T("pub.done.t"), L.T(pr == "swap" ? "create.keep.swap" : "create.keep.escrow"));
                       }, true));
            });
            publish.HorizontalAlignment = HorizontalAlignment.Stretch; publish.Height = 46; publish.FontSize = 15;
            var publishBox = U.V(10, publish, pubWhy, keepT); publishBox.HorizontalAlignment = HorizontalAlignment.Stretch; publishBox.Margin = new Thickness(0, 16, 0, 0);
            // the amount with its unit, so it is never read as the other coin
            var unit = U.T("BCN", 14, "Muted", true); unit.VerticalAlignment = VerticalAlignment.Center;
            var amountRow = U.H(10, amount, unit); amountRow.HorizontalAlignment = HorizontalAlignment.Left;
            // what and how in one row; the mode only where swaps can be shown
            var sideBox = U.Labeled(L.T("create.side"), sideSeg);
            var modeBox = SwapsShown ? U.Labeled(L.T("create.mode"), enableSw == null ? (FrameworkElement)protoSeg : U.V(6, protoSeg, enableSw)) : null;
            FrameworkElement topRow = modeBox == null ? (FrameworkElement)sideBox : U.Columns("1*", sideBox, 20, null, "1.2*", modeBox);
            var form = U.V(16, topRow, U.Labeled(L.T("create.amount"), amountRow), availRow, U.Labeled(L.T("create.coin"), coinSeg), totalBox, sumNote, xaddrBox, noteT);
            sideSeg.HorizontalAlignment = HorizontalAlignment.Stretch; protoSeg.HorizontalAlignment = HorizontalAlignment.Stretch;
            amount.Width = 300; total.Width = 220; xaddr.Width = 520; xaddr.HorizontalAlignment = HorizontalAlignment.Left;
            coinSeg.HorizontalAlignment = HorizontalAlignment.Stretch;
            // the summary: what will be published, and the button with its warning under it
            var sumCard = U.Card(U.V(0, U.T(L.T("sum.title"), 15, "Text", true), sumRows, mkLine, publishBox));
            mkLine.Margin = new Thickness(0, 10, 0, 0);
            sumCard.VerticalAlignment = VerticalAlignment.Top;
            // screenshot hook: BCNP2P_FILL=<amount>|<total>[|swap] pre-fills the form
            var fill = (Environment.GetEnvironmentVariable("BCNP2P_FILL") ?? "").Split('|');
            if (fill.Length >= 2) { amount.Text = fill[0]; total.Text = fill[1]; }
            if (fill.Length >= 3 && fill[2] == "swap" && pb[1].IsEnabled) pb[1].IsChecked = true;
            if (fill.Length >= 4 && fill[3] == "buy") sb[1].IsChecked = true;
            upd(); updCreate = upd;
            var formCard = U.Card(form); formCard.VerticalAlignment = VerticalAlignment.Top;
            content.Children.Add(U.Scroll(U.Columns("1.5*", formCard, 16, null, "1*", sumCard)));
            ((FrameworkElement)content.Children[0]).VerticalAlignment = VerticalAlignment.Top;
            return g;
        }

        // ============================================================ profile
        StackPanel profileBody;
        FrameworkElement BuildProfile()
        {
            Grid content;
            var g = PageGrid(out content, U.H1(L.T("nav.profile")));
            profileBody = new StackPanel();
            content.Children.Add(U.Scroll(profileBody));
            return g;
        }

        void FillProfile(List<Dictionary<string, object>> trades)
        {
            profileBody.Children.Clear();
            // disputes apart: won (ended DONE after a dispute), lost, still open
            var mineT = trades.Where(t => Json.S(t, "role") != "arbiter").ToList();
            Func<Dictionary<string, object>, bool> disputed = t => Times(t).ContainsKey("DISPUTE") || Json.S(t, "state") == "DISPUTE" || Json.S(t, "state") == "LOST";
            // completed swaps count too (they were left out: 0 completed after finished swaps)
            int done = mineT.Count(t => (Json.S(t, "state") == "DONE" || Json.S(t, "state") == "CLOSED" || Json.S(t, "state") == "SWAP_DONE") && !disputed(t));
            int won = mineT.Count(t => disputed(t) && Json.S(t, "state") == "DONE");
            int lost = mineT.Count(t => Json.S(t, "state") == "LOST" || (disputed(t) && Json.S(t, "state") == "CLOSED"));
            int open = mineT.Count(t => Json.S(t, "state") == "DISPUTE");
            int arb = trades.Count(t => Json.S(t, "role") == "arbiter");
            var npub = Nostr.PubKey(S.NostrSk); var esc = S.EscrowPub ?? "";

            // how others see you: the short key (as in the offers list), a "new member" badge, the way to the offers
            var av = new Border { Width = 52, Height = 52, CornerRadius = new CornerRadius(26), Child = new TextBlock { Text = npub.Substring(0, 2).ToUpperInvariant(), FontSize = 18, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            av.SetResourceReference(Border.BackgroundProperty, "NavActive");
            var nameRow = U.H(10, U.T(string.IsNullOrEmpty(S.Name) ? (npub.Substring(0, 6) + "…").Ltr() : S.Name, 18, "Text", true));
            if (done < 3) { var np = Pill(L.T("prof.new"), "Warn"); np.Margin = new Thickness(10, 0, 0, 0); nameRow.Children.Add(np); }   // added after U.H: its spacing is not applied
            var who = U.V(4, nameRow, U.T(L.T("prof.seen"), 12, "Muted"), Mono(ShortAddr(npub, 12, 8), 12));
            who.VerticalAlignment = VerticalAlignment.Center; who.Margin = new Thickness(14, 0, 0, 0);
            var toOffers = U.Btn(L.T("prof.tooffers"), "Secondary", (a, b) => navs[0].IsChecked = true); toOffers.VerticalAlignment = VerticalAlignment.Center;
            var hdr = new DockPanel(); DockPanel.SetDock(av, Dock.Left); DockPanel.SetDock(toOffers, Dock.Right);
            hdr.Children.Add(av); hdr.Children.Add(toOffers); hdr.Children.Add(who);
            profileBody.Children.Add(U.Card(hdr));

            // the numbers in one row
            var stats = new System.Windows.Controls.Primitives.UniformGrid { Columns = 5 };
            foreach (var s in new[] { Stat(L.T("prof.done"), done.ToString()), Stat(L.T("prof.d.won"), won.ToString()), Stat(L.T("prof.d.lost"), lost.ToString()), Stat(L.T("prof.d.open"), open.ToString()), Stat(L.T("prof.arb"), arb.ToString()) })
                stats.Children.Add(s);
            var sc = U.Card(U.V(12, U.H2(L.T("prof.stats")), stats)); sc.Margin = new Thickness(0, 16, 0, 0);
            profileBody.Children.Add(sc);

            // reviews: none yet, said as an empty state
            var rv = U.V(8, U.H2(L.T("prof.reviews")), U.T(L.T("prof.noreviews"), 14, "Text", true), Wrap(U.T(L.T("prof.rating"), 12, "Muted")));
            var rc = U.Card(rv); rc.Margin = new Thickness(0, 16, 0, 0);

            // keys short, each with copy, and both at once for an arbiter
            var both = U.Btn(L.T("prof.copyboth"), "Secondary", (a, b) => { try { Clipboard.SetText("Nostr: " + npub + "\n" + L.T("prof.escrow") + ": " + esc); Toast(L.T("toast.copied"), 3); } catch { } }, U.IcCopy);
            both.HorizontalAlignment = HorizontalAlignment.Left; both.Margin = new Thickness(0, 6, 0, 0);
            var keys = U.V(10, U.H2(L.T("prof.keys")), Wrap(U.T(L.T("prof.keys.hint"), 12, "Muted")), KeyRow("Nostr", npub), KeyRow(L.T("prof.escrow"), esc == "" ? "—" : esc), both);
            var kc = U.Card(keys); kc.Margin = new Thickness(0, 16, 0, 0);
            profileBody.Children.Add(U.Columns("1*", rc, 16, null, "1.2*", kc));
        }

        static FrameworkElement Stat(string label, string value) { return U.V(2, U.T(value, 22, "Text", true), U.T(label, 12, "Muted")); }

        FrameworkElement KeyRow(string label, string value)
        {
            // the key cut short (grey, monospace); the whole key in the tooltip and in the copy
            var f = Mono(ShortAddr(value, 16, 10), 13, "Text"); f.ToolTip = value; f.VerticalAlignment = VerticalAlignment.Center;
            var copy = U.Btn(L.T("btn.copy"), "Small", (a, b) => { try { Clipboard.SetText(value); Toast(L.T("toast.copied"), 3); } catch { } }, U.IcCopy);
            var dp = new DockPanel(); DockPanel.SetDock(copy, Dock.Right); copy.Margin = new Thickness(8, 0, 0, 0);
            dp.Children.Add(copy); dp.Children.Add(f);
            return U.Labeled(label, dp);
        }

        // ============================================================ settings
        void SetLangAttr()
        {
            // ar/fa/ur: with an Arabic window language WPF treats the digits as Arabic numbers, and a number grouped with
            // spaces ("8 401.09", "3 677 779") or an address in groups of 4 falls apart into reversed pieces whatever
            // marks are added; with en-US the left-to-right mark of L.Ltr() keeps them whole (checked 08.12.2026).
            // Segoe UI draws the Arabic script itself, so the fonts do not change.
            try { Language = System.Windows.Markup.XmlLanguage.GetLanguage(L.Code == "zh" ? "zh-CN" : L.Rtl ? "en-US" : L.Code); } catch { }
            // Arabic, Persian, Urdu: the whole window mirrors (menu on the right, text from the right)
            FlowDirection = L.Rtl ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        }

        FrameworkElement BuildSettings()
        {
            Grid content;
            var g = PageGrid(out content, U.H1(L.T("nav.settings")));
            RadioButton[] tb, nb;
            var theme = U.Segmented("theme", new[] { L.T("set.system"), L.T("set.dark"), L.T("set.light") }, new[] { "system", "dark", "light" }, S.Theme, v => { S.Theme = v; S.Save(); Theme.Apply(v); }, out tb);
            Action<string> applyLang = v =>
            {
                // the window is rebuilt in the new language and stays on this page: the new navigation starts on
                // "Offers" while currentPage still said Settings, so the offers table and the market stayed empty
                if (v != S.Language) Dispatcher.BeginInvoke(new Action(() =>
                {
                    var pg = currentPage;
                    S.Language = v; S.Save(); L.Set(v); SetLangAttr(); Content = BuildRoot();
                    if (navs[pg].IsChecked == true) ShowPage(pg); else navs[pg].IsChecked = true;
                }));
            };
            var net = U.Segmented("net", new[] { L.T("net.test"), L.T("net.main") }, new[] { "test", "main" }, S.Net, v => { S.Net = v; S.Save(); lastOffers = DateTime.MinValue; Toast(v == "main" ? L.T("set.mainwarn") : L.T("set.saved"), 8); }, out nb);
            theme.Width = 360; net.Width = 340;   // "основна мережа" fits
            foreach (var c in new FrameworkElement[] { theme, net }) c.HorizontalAlignment = HorizontalAlignment.Left;   // under the label, not centred
            var relays = new TextBox { Style = U.St("Area"), Text = string.Join("\n", S.Relays), AcceptsReturn = true, Height = 72, FontFamily = U.Mono, FontSize = 12 };
            var walletd = U.Field(S.Walletd, "walletd"); var node = U.Field(S.Node, "node"); var bin = U.Field(S.BinDir, "bin"); var arbs = U.Field(S.ArbitersFile, "arbiters");
            var bsxF = U.Field(S.BasicSwapUrl, "http://127.0.0.1:12700");
            foreach (var f in new[] { walletd, node, bin, arbs, bsxF }) { f.FontFamily = U.Mono; f.FontSize = 12; }
            var check = U.T("", 12, "Muted");
            var save = U.Btn(L.T("set.save"), "Primary", (a, b) =>
            {
                S.Relays = relays.Text.Split('\n').Select(x => x.Trim()).Where(x => x.StartsWith("ws://") || x.StartsWith("wss://")).ToList();
                S.Walletd = walletd.Text.Trim(); S.Node = node.Text.Trim(); S.BinDir = bin.Text.Trim(); S.ArbitersFile = arbs.Text.Trim();
                S.BasicSwapUrl = bsxF.Text.Trim(); Protocols.SwapEnabled = S.BasicSwapUrl != "";
                S.Save(); lastOffers = DateTime.MinValue; Toast(L.T("set.saved"), 4);
                RebuildCreate();
            });
            var test = U.Btn(L.T("set.check"), "Secondary", (a, b) =>
            {
                check.Text = L.T("set.checking");
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    var lines = new List<string>();
                    lines.Add((File.Exists(Path.Combine(S.BinDir, "bcn-escrow.exe")) && File.Exists(Path.Combine(S.BinDir, "walletd.exe")) ? "✓ " : "✗ ") + L.T("set.c.bin"));
                    try { lines.Add("✓ " + L.F("set.c.node", E.NodeHeight())); } catch (Exception ex) { lines.Add("✗ " + L.T("set.c.nonode") + " " + ex.Message); }
                    try { lines.Add("✓ " + L.F("set.c.wallet", Engine.Bcn(E.MyBalance()[0]))); } catch (Exception ex) { lines.Add("✗ " + L.T("set.c.nowallet") + " " + ex.Message); }
                    foreach (var r in S.Relays) { var ok = Nostr.Query(new[] { r }, new Dictionary<string, object> { { "kinds", new object[] { 0 } }, { "limit", 1 } }); lines.Add("• " + r); }
                    lines.Add((E.Arbiters().Count > 0 ? "✓ " : "✗ ") + L.F("set.c.arbs", E.Arbiters().Count));
                    if (S.BasicSwapUrl != "")
                        try { var w = Json.Obj(new BasicSwapClient(S.BasicSwapUrl).Call("wallets/bcn")); lines.Add("✓ " + L.F("set.c.bsx", Json.S(w, "balance"))); }
                        catch (Exception ex) { lines.Add("✗ " + L.T("set.c.nobsx") + " " + ex.Message); }
                    try { lines.Add(Nostr.SelfTest() == null ? "✓ " + L.T("set.c.crypto") : "✗ " + L.T("set.c.crypto")); } catch { lines.Add("✗ " + L.T("set.c.crypto")); }
                    Dispatcher.BeginInvoke(new Action(() => check.Text = string.Join("\n", lines)));
                });
            });
            // test stand: own test wallet and the faucet
            var tw = U.V(6, U.H(10, U.Btn(L.T("tw.faucet"), "Secondary", (a, b) => AskFaucet())));
            RadioButton[] mb;
            var mk = U.Segmented("mk", new[] { L.T("set.market.on"), L.T("set.market.off") }, new[] { "on", "off" }, S.ShowMarket ? "on" : "off",
                v => { S.ShowMarket = v == "on"; S.Save(); if (S.ShowMarket) lastMarket = DateTime.MinValue; else market = null; }, out mb);
            mk.Width = 240; mk.HorizontalAlignment = HorizontalAlignment.Left;
            // the language as a list (9 buttons took a third of the page)
            var langBox = new ComboBox { Style = U.St("Combo"), Width = 260, HorizontalAlignment = HorizontalAlignment.Left };
            AutomationProperties.SetName(langBox, L.T("set.lang"));
            var lcodes = new[] { "system" }.Concat(L.Codes).ToArray(); var lnames = new[] { L.T("set.system") }.Concat(L.Names).ToArray();
            for (int i = 0; i < lcodes.Length; i++) langBox.Items.Add(new ComboBoxItem { Content = lnames[i], Tag = lcodes[i] });
            langBox.SelectedIndex = Math.Max(0, Array.IndexOf(lcodes, S.Language));
            langBox.SelectionChanged += (a, e) => { var it = langBox.SelectedItem as ComboBoxItem; if (it != null) applyLang((string)it.Tag); };
            // "Browse…" beside a path
            Func<TextBox, Action, FrameworkElement> withBrowse = (f, pick) => { var bb = U.Btn(L.T("set.browse"), "Secondary", (a, b) => pick()); bb.Margin = new Thickness(8, 0, 0, 0); bb.Padding = new Thickness(12, 0, 12, 0); var dp = new DockPanel(); DockPanel.SetDock(bb, Dock.Right); dp.Children.Add(bb); dp.Children.Add(f); return dp; };
            var arbsRow = withBrowse(arbs, () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "JSON|*.json|*.*|*.*" }; try { d.InitialDirectory = Path.GetDirectoryName(arbs.Text); } catch { } if (d.ShowDialog(this) == true) arbs.Text = d.FileName; });
            var binRow = withBrowse(bin, () => { var d = new Microsoft.Win32.OpenFileDialog { Filter = "walletd.exe|walletd.exe|*.exe|*.exe", Title = L.T("set.bin") }; try { d.InitialDirectory = bin.Text; } catch { } if (d.ShowDialog(this) == true) bin.Text = Path.GetDirectoryName(d.FileName); });
            setRelSt = U.T("", 12, "Muted"); setNodeSt = U.T("", 12, "Muted"); setWalSt = U.T("", 12, "Muted");
            Func<string, FrameworkElement[], Border> card = (title, items) => { var c = U.Card(U.V(16, new FrameworkElement[] { U.H2(title) }.Concat(items.Where(x => x != null)).ToArray())); c.VerticalAlignment = VerticalAlignment.Top; c.Margin = new Thickness(0, 0, 0, 16); return c; };
            var cView = card(L.T("set.card.view"), new FrameworkElement[] { U.Labeled(L.T("set.lang"), langBox), U.Labeled(L.T("set.theme"), theme), U.Labeled(L.T("set.market"), mk, L.T("set.market.hint")) });
            var cArb = card(L.T("set.card.arbs"), new FrameworkElement[] { U.Labeled(L.T("set.arbs"), arbsRow, L.T("set.arbs.hint")) });
            var cNet = card(L.T("set.card.net"), new FrameworkElement[] { Settings.MainOnly ? null : U.Labeled(L.T("set.net"), net, L.T("set.net.hint")),
                U.Labeled(L.T("set.relays"), U.V(6, relays, setRelSt), L.T("set.relays.hint")), U.Labeled(L.T("set.node"), U.V(6, node, setNodeSt)) });
            var cWal = card(L.T("set.card.wallet"), new FrameworkElement[] { U.Labeled(L.T("set.walletd"), U.V(6, walletd, setWalSt), L.T("set.walletd.hint")), U.Labeled(L.T("set.bin"), binRow, L.T("set.bin.hint")),
                U.Labeled(L.T("set.bsx"), BsxLocal.Available ? (FrameworkElement)U.V(6, bsxF, U.H(14,
                    U.ActionLink(L.T(BsxLocal.InUse(S) ? "bsx.restart" : "bsx.enable"), EnableSwaps, 13),
                    U.ActionLink(L.T("bsx.open"), () => U.OpenUrl(BsxLocal.Url), 13))) : bsxF, L.T(BsxLocal.Available ? "bsx.set.hint" : "set.bsx.hint")) });
            var cols = U.Columns("1*", U.V(0, cView, cArb), 16, null, "1*", U.V(0, cNet, cWal));
            var form = U.V(0, cols, U.H(10, save, test), check, U.T(L.F("set.version", App.Version, S.DataDir), 11, "Muted"));
            check.Margin = new Thickness(0, 10, 0, 0); check.TextWrapping = TextWrapping.Wrap;
            if (TestWallet.Wanted(S)) { var twc = U.Card(U.Labeled(L.T("tw.title"), tw, L.T("tw.hint"))); twc.Margin = new Thickness(0, 0, 0, 16); form.Children.Insert(0, twc); }
            FillSettingsState();
            content.Children.Add(U.Scroll(form));
            return g;
        }

        // the state beside each connection: a dot and a word, refreshed with the window
        TextBlock setRelSt, setNodeSt, setWalSt;
        void FillSettingsState()
        {
            if (setRelSt == null) return;
            Action<TextBlock, bool?, string> put = (tb, ok, text) => { tb.Text = (ok == null ? "○ " : "● ") + text; tb.SetResourceReference(TextBlock.ForegroundProperty, ok == true ? "Good" : ok == false ? "Bad" : "Muted"); };
            put(setRelSt, S.Relays.Count == 0 ? (bool?)null : relayOk, S.Relays.Count == 0 ? L.T("offers.norelay") : relayOk ? L.F("set.st.relays", S.Relays.Count) : L.T("offers.offline.t"));
            bool nodeOk = wi != null && wi.NodeHeight > 0;
            put(setNodeSt, wi == null ? (bool?)null : nodeOk, nodeOk ? L.F("set.st.node", wi.NodeHeight) : L.T("wa.nonode"));
            bool walOk = wi != null && wi.Ok;
            put(setWalSt, wi == null ? (bool?)null : walOk, walOk ? L.F("set.st.wallet", BcnT(wi.Spendable)) : L.T("set.st.nowallet"));
        }

        // ============================================================ refresh
        string lastView;   // what the last full redraw showed
        int tradeLimit = 300;   // rows of "My trades" shown; "Show more" adds 300

        // force = false (the 6-second loop): redraw only when something shown changed. With 2000 trades a full redraw
        // every 6 s took a fifth of the machine.
        void Refresh(bool force = true)
        {
            if (pages == null) return;
            var view = E.TradesSig() + "|" + currentPage + "|" + selKey + "|" + tradeFilter + "|" + relayOk + "|" + Nostr.ClockSkew / 60 + "|" + lastOffers.Ticks + "|" + busy;
            if (!force && view == lastView) return;
            lastView = view;
            var trades = E.Trades();
            // the badge counts the trades that wait for you, not all open ones
            int mine = trades.Count(NeedsMe);
            int active = trades.Count(t => !Finished(Json.S(t, "state")) && Json.S(t, "state") != "OFFER" && Json.S(t, "state") != "WATCHING");
            // the count of active trades on "My trades"; coral when one waits for you, grey when the other side moves
            tradesBadge.Visibility = active > 0 ? Visibility.Visible : Visibility.Collapsed;
            tradesBadgeText.Text = active.ToString();
            tradesBadge.SetResourceReference(Border.BackgroundProperty, mine > 0 ? "Accent" : "Line");
            if (mine > 0) tradesBadgeText.Foreground = new SolidColorBrush(Color.FromRgb(0x10, 0x1B, 0x28)); else tradesBadgeText.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            tradesBadge.ToolTip = L.F("needs.badge", mine, active);
            if (navNet2 != null) navNet2.Text = (S.Net == "main" ? L.T("net.main") : L.T("net.test")) + (wi != null && wi.NodeHeight > 0 ? " · " + L.F("nav.block", wi.NodeHeight.ToString("#,0", CultureInfo.InvariantCulture).Replace(",", " ").Ltr()) : "");
            // the long banner only for the test network (its coins are worthless); the main network is said in the title bar
            if (netBanner != null) netBanner.Visibility = S.Net == "main" || Settings.MainOnly ? Visibility.Collapsed : Visibility.Visible;
            if (clockBanner != null)
            {
                var sk = Nostr.ClockSkew;
                clockBanner.Visibility = Math.Abs(sk) > 900 ? Visibility.Visible : Visibility.Collapsed;
                if (Math.Abs(sk) > 900) clockText.Text = "⚠ " + ClockText(sk) + " " + L.T("clock.fix");
            }
            navDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, relayOk ? "GoodDot" : "Muted");
            navNet.Text = L.F("nav.relays", S.Relays.Count);
            navNet.SetResourceReference(TextBlock.ForegroundProperty, relayOk ? "Good" : "Muted");
            FillNavCard();
            if (selKey == null || !trades.Any(t => Json.S(t, "key") == selKey))
            {
                var act = trades.Where(t => !Finished(Json.S(t, "state"))).OrderByDescending(t => Json.Long(t, "created")).FirstOrDefault();
                selKey = act != null ? Json.S(act, "key") : null;
            }
            var sel = trades.FirstOrDefault(t => Json.S(t, "key") == selKey);
            if (currentPage == 0)
            {
                FillOffers();
                var dock = new DockPanel();
                if (S.ShowMarket) { var mc = MarketCard(); mc.Margin = new Thickness(0, 0, 0, 12); DockPanel.SetDock(mc, Dock.Top); dock.Children.Add(mc); }
                var nc = NeedsCard(trades); nc.VerticalAlignment = VerticalAlignment.Top; dock.Children.Add(nc);
                aside0.Child = dock;
            }
            if (currentPage == 1) { FillTrades(trades); sel = trades.FirstOrDefault(t => Json.S(t, "key") == selKey); aside1.Child = BuildAside(sel); }
            if (currentPage == 3) FillProfile(trades);
            if (currentPage == 4) FillSettingsState();
            if (currentPage == 5) FillWallet();
        }

        // ============================================================ modal + toast
        DispatcherTimer toastTimer;
        void Toast(string text, int seconds = 6)
        {
            toastText.Text = text; toast.Visibility = Visibility.Visible;
            if (toastTimer != null) toastTimer.Stop();
            toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            toastTimer.Tick += (a, b) => { toastTimer.Stop(); HideToast(); };
            toastTimer.Start();
        }
        void HideToast() { toast.Visibility = Visibility.Collapsed; }

        // the create form's swap switch depends on the BasicSwap address: rebuild that page
        void RebuildCreate() { RebuildPage(2, BuildCreate); }
        void RebuildPage(int i, Func<FrameworkElement> build)
        {
            var host = (Panel)pages[i].Parent; int idx = host.Children.IndexOf(pages[i]);
            var fresh = build(); fresh.Visibility = pages[i].Visibility;
            host.Children.RemoveAt(idx); host.Children.Insert(idx, fresh); pages[i] = fresh;
        }

        // "Enable atomic swaps": the BasicSwap of this archive. First time: its setup in its own console window (downloads,
        // recovery phrase), then it starts in a minimized window and the app points at it. Not through Bg: the setup can
        // take many minutes and must not block trades.
        bool bsxBusy;
        void EnableSwaps()
        {
            if (!BsxLocal.Available) { navs[4].IsChecked = true; return; }
            if (bsxBusy) { Toast(L.T("bsx.wait"), 8); return; }
            Action go = () =>
            {
                bsxBusy = true; Toast(L.T(BsxLocal.Prepared ? "bsx.starting" : "bsx.setup"), 60);
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    string err = null;
                    try { if (!BsxLocal.Setup()) err = L.T("bsx.setup.fail"); else if (!BsxLocal.Start()) err = L.T("bsx.start.fail"); }
                    catch (Exception ex) { err = L.T("bsx.start.fail") + " " + ex.Message; }
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        bsxBusy = false;
                        if (err != null) { Toast(err, 15); return; }
                        S.BasicSwapUrl = BsxLocal.Url; Protocols.SwapEnabled = true;
                        try { S.Save(); } catch { }
                        // the settings page shows the address now (an empty field saved later would turn swaps off again)
                        fSwap = true; SaveOfferFilters(); RebuildCreate(); RebuildPage(4, BuildSettings); RenderOfferFilters(); lastOffers = DateTime.MinValue; Refresh();
                        Toast(L.T("bsx.ready"), 12);
                    }));
                });
            };
            if (BsxLocal.Prepared) go(); else Confirm(L.T("bsx.enable"), L.T("bsx.enable.q"), go);
        }

        void Confirm(string title, string text, Action ok) { ShowModal(title, text, null, L.T("btn.ok"), x => { ok(); return true; }); }

        void ShowModal(string title, string text, string inputLabel, string okText, Func<string, bool> ok, Func<string, TextBlock, bool> live = null)
        {
            var sp = new StackPanel();
            sp.Children.Add(U.H2(title));
            var tx = U.T(text, 13, "Muted"); tx.Margin = new Thickness(0, 10, 0, 0); sp.Children.Add(tx);
            TextBox input = null;
            if (inputLabel != null)
            {
                input = U.Field("", inputLabel); input.FontFamily = U.Mono;
                var lab = U.Labeled(inputLabel, input); lab.Margin = new Thickness(0, 16, 0, 0); sp.Children.Add(lab);
                if (live != null)
                {
                    var lt = Wrap(U.T("", 12, "Muted")); lt.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(lt);
                    live("", lt); input.TextChanged += (a, b) => live(input.Text, lt);
                }
            }
            var okB = U.Btn(okText, "Primary", (a, b) =>
            {
                var v = input != null ? input.Text.Trim() : "";
                if (input != null && v.Length == 0) { input.Focus(); return; }
                if (live != null && live(v, new TextBlock())) { Toast(L.T("pa.fix"), 6); return; }
                if (ok(v)) CloseModal();
            });
            var cancel = U.Btn(L.T("btn.cancel"), "Secondary", (a, b) => CloseModal());
            var btns = U.H(10, cancel, okB); btns.HorizontalAlignment = HorizontalAlignment.Right; btns.Margin = new Thickness(0, 22, 0, 0);
            sp.Children.Add(btns);
            modalCard.Child = sp; overlay.Visibility = Visibility.Visible;
            if (input != null) Dispatcher.BeginInvoke(new Action(() => input.Focus()), DispatcherPriority.Input);
        }

        // a message with one button: nothing to confirm or cancel
        void Inform(string title, string text)
        {
            var sp = new StackPanel();
            sp.Children.Add(U.H2(title));
            var tx = Wrap(U.T(text, 13, "Text")); tx.Margin = new Thickness(0, 10, 0, 0); sp.Children.Add(tx);
            var ok = U.Btn(L.T("btn.gotit"), "Primary", (a, b) => CloseModal()); ok.HorizontalAlignment = HorizontalAlignment.Right; ok.Margin = new Thickness(0, 22, 0, 0); ok.MinWidth = 120;
            sp.Children.Add(ok);
            modalCard.Child = sp; overlay.Visibility = Visibility.Visible;
            Dispatcher.BeginInvoke(new Action(() => ok.Focus()), DispatcherPriority.Input);
        }

        // ============================================================ BasicSwap wallets (swaps): balances and deposit addresses
        Dictionary<string, decimal> bsxBal; Dictionary<string, string> bsxAddr; DateTime bsxBalAt = DateTime.MinValue; bool bsxBalLoading;
        decimal BsxB(string c) { decimal v; return bsxBal != null && bsxBal.TryGetValue(c, out v) ? v : 0; }
        void LoadBsxBal(Action after)
        {
            if (bsxBalLoading || string.IsNullOrEmpty(S.BasicSwapUrl)) return;
            bsxBalLoading = true; var url = S.BasicSwapUrl;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                Dictionary<string, decimal> b = new Dictionary<string, decimal>(); var ad = new Dictionary<string, string>();
                var c = new BasicSwapClient(url);
                foreach (var k in new[] { "BCN", "LTC", "BTC" }) { try { string a; b[k] = c.Balance(k, out a); ad[k] = a; } catch { } }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    bsxBalLoading = false; bsxBalAt = DateTime.UtcNow;
                    bsxBal = b.Count > 0 ? b : null; bsxAddr = ad;
                    if (after != null) after();
                }));
            });
        }

        void CloseModal() { overlay.Visibility = Visibility.Collapsed; modalCard.Child = null; }
    }
}

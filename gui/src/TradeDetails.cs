using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace BcnP2P
{
    // "My trades": dates, the active/finished filter, the result in words, the details block and the private note.
    public partial class MainWindow
    {
        string tradeFilter = "active";
        readonly HashSet<string> openDetails = new HashSet<string>();
        readonly Dictionary<string, TextBox> noteDraft = new Dictionary<string, TextBox>();

        // what the engine stores with a trade when it starts and when it ends; null when the rate is off or old
        Dictionary<string, object> RateFor(string coin)
        {
            var m = market;
            if (!S.ShowMarket || m == null || m.Ref == null || Nostr.Now() - m.Updated > 1800) return null;
            double k; m.CoinUsd.TryGetValue(coin ?? "", out k);
            return new Dictionary<string, object> { { "at", m.Updated }, { "bcn_usdt", m.Ref.Value.ToString("R", CultureInfo.InvariantCulture) },
                { "coin_usd", k > 0 ? k.ToString("R", CultureInfo.InvariantCulture) : null }, { "indicative", m.Indicative } };
        }

        static Dictionary<string, object> Times(Dictionary<string, object> t) { return Json.Obj(t, "times") ?? new Dictionary<string, object>(); }
        static long TimeOf(Dictionary<string, object> t, params string[] st) { var d = Times(t); foreach (var s in st) { var x = Json.Long(d, s); if (x > 0) return x; } return 0; }
        static string When(long ts) { return DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime.ToString("g"); }

        // the state, or for a finished trade how it ended for this side
        static string Outcome(Dictionary<string, object> t)
        {
            var st = Json.S(t, "state"); bool seller = Json.S(t, "side") == "seller"; bool disp = Times(t).ContainsKey("DISPUTE");
            if (Json.S(t, "role") == "arbiter" || Json.S(t, "proto") == "swap") return L.T("st." + st);
            if (st == "DONE") return L.T(disp ? "out.won" : seller ? "out.refunded" : "st.DONE");
            return L.T("st." + st);
        }

        // colour by meaning: green = ended well, orange = your move, red = a problem, grey = waiting for the other side
        static string OutcomeBrush(Dictionary<string, object> t)
        {
            var st = Json.S(t, "state");
            if (st == "SWAP_FAILED" || st == "SWAP_SWIPED" || st == "LOST" || st == "ABORTED" || st == "DISPUTE") return NeedsMe(t) ? "Warn" : "Bad";
            if (NeedsMe(t)) return "Warn";
            if (st == "DONE" && Json.S(t, "side") == "seller" && !Times(t).ContainsKey("DISPUTE")) return "Muted";   // BCN came back: no sale
            if (st == "DONE" || st == "CLOSED" || st == "SWAP_DONE" || st == "RESOLVED") return "Good";
            return st == "SWAP_REFUNDING" || st == "SWAP_REFUNDED" ? "Warn" : "Muted";
        }

        // the trade waits for this side to act (a swap is run by BasicSwap by itself)
        static bool NeedsMe(Dictionary<string, object> t)
        {
            var st = Json.S(t, "state"); var role = Json.S(t, "role");
            if (role == "arbiter") return st == "DISPUTE";
            if (Json.S(t, "proto") == "swap") return false;
            return Json.S(t, "side") == "seller" ? st == "READY" || st == "PAID" || st == "CLAIMABLE" : st == "FUNDED" || st == "CLAIMABLE";
        }

        static string TurnText(Dictionary<string, object> t)
        {
            var st = Json.S(t, "state"); bool seller = Json.S(t, "side") == "seller";
            if (Json.S(t, "role") == "arbiter") return L.T("turn.resolve");
            if (st == "READY") return L.T("turn.deposit");
            if (st == "FUNDED") return L.T("turn.pay");
            if (st == "PAID") return L.T("turn.release");
            return L.T(seller ? "turn.refund" : "turn.claim");
        }

        // an address in groups of 4 characters, to compare by eye; copying always takes it without spaces
        static string Group4(string a)
        {
            if (string.IsNullOrEmpty(a)) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < a.Length; i += 4) { if (i > 0) sb.Append(' '); sb.Append(a.Substring(i, Math.Min(4, a.Length - i))); }
            return sb.ToString().Ltr();
        }

        // a value to compare and copy: monospace text and a copy button
        FrameworkElement CopyBox(string label, string shown, string copy)
        {
            var v = Wrap(U.T(shown, 12, "Text")); v.FontFamily = U.Mono;
            var box = new Border { CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), Padding = new Thickness(10, 8, 10, 8), Child = v, Margin = new Thickness(0, 4, 0, 0) };
            box.SetResourceReference(Border.BackgroundProperty, "Bg"); box.SetResourceReference(Border.BorderBrushProperty, "Line");
            var btn = U.Btn(L.T("btn.copy"), "Small", (a, b) => { try { Clipboard.SetText(copy.Replace("\u200E", "")); Toast(L.T("toast.copied"), 3); } catch { } }, U.IcCopy);
            btn.HorizontalAlignment = HorizontalAlignment.Left; btn.Margin = new Thickness(0, 6, 0, 0);
            var sp = U.V(0, Wrap(U.T(label, 12, "Muted")), box, btn); sp.Margin = new Thickness(0, 10, 0, 0);
            return sp;
        }

        // "Offers" page: one short line per trade that waits for you, instead of a whole trade panel cut in half
        Border NeedsCard(List<Dictionary<string, object>> trades)
        {
            var sp = new StackPanel();
            var card = U.Card(sp);
            var mine = trades.Where(NeedsMe).OrderBy(x => Json.Long(x, "created")).ToList();
            int active = trades.Count(x => !Finished(Json.S(x, "state")) && Json.S(x, "state") != "OFFER" && Json.S(x, "state") != "WATCHING");
            sp.Children.Add(U.T(L.T("needs.title"), 14, "Text", true));
            if (mine.Count == 0)
            {
                var n = Wrap(U.T(active > 0 ? L.F("needs.none", active) : L.T("needs.empty"), 12, "Muted")); n.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(n);
                // the active trades one click away
                if (active > 0) { var go = U.ActionLink(L.F("needs.active", active) + " →", () => { tradeFilter = "active"; if (tradeTabs != null) tradeTabs[1].IsChecked = true; navs[1].IsChecked = true; }, 13); go.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(go); }
                return card;
            }
            foreach (var t in mine.Take(5))
            {
                var key = Json.S(t, "key");
                var what = U.T(L.F("aside.title", key.Substring(0, 6)) + " · " + Fmt(Json.S(t, "amount")) + " BCN", 13, "Text", true);
                var turn = Wrap(U.T(TurnText(t), 12, "Warn", true));
                var open = U.ActionLink(L.T("needs.open") + " →", () => { selKey = key; navs[1].IsChecked = true; }, 12);
                var row = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
                DockPanel.SetDock(open, Dock.Right); row.Children.Add(open); row.Children.Add(U.V(2, what, turn));
                sp.Children.Add(row);
            }
            if (mine.Count > 5) { var more = U.T("+" + (mine.Count - 5), 12, "Muted"); more.Margin = new Thickness(0, 8, 0, 0); sp.Children.Add(more); }
            return card;
        }

        // a text field with a grey hint while it is empty
        static FrameworkElement Hinted(TextBox tb, string hint)
        {
            var h = tb.Tag as TextBlock;
            if (h == null)
            {
                h = U.T(hint, 13, "Muted"); h.IsHitTestVisible = false; h.VerticalAlignment = VerticalAlignment.Center; h.Margin = new Thickness(12, 0, 8, 0);
                tb.Tag = h; tb.TextChanged += (a, b) => h.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            }
            h.Visibility = tb.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            foreach (var x in new FrameworkElement[] { tb, h }) { var p = x.Parent as Panel; if (p != null) p.Children.Remove(x); }
            var g = new Grid(); g.Children.Add(tb); g.Children.Add(h);
            return g;
        }

        RadioButton[] tradeTabs;
        UIElement BuildTradeFilter()
        {
            var seg = U.Segmented("tfilter", new[] { L.T("tr.all"), L.T("tr.active"), L.T("tr.finished") }, new[] { "all", "active", "finished" }, tradeFilter, v => { tradeFilter = v; Refresh(); }, out tradeTabs);
            seg.Width = 420; seg.HorizontalAlignment = HorizontalAlignment.Left; seg.Margin = new Thickness(0, 0, 0, 12);
            return seg;
        }

        // the tabs say how many trades each holds
        void CountTabs(List<Dictionary<string, object>> trades)
        {
            if (tradeTabs == null || tradeTabs.Length < 3) return;
            int fin = trades.Count(x => Finished(Json.S(x, "state")));
            tradeTabs[0].Content = L.T("tr.all") + " · " + trades.Count;
            tradeTabs[1].Content = L.T("tr.active") + " · " + (trades.Count - fin);
            tradeTabs[2].Content = L.T("tr.finished") + " · " + fin;
        }

        // a status in a rounded frame, coloured by meaning
        static Border Pill(string text, string brush)
        {
            var t = U.T(text, 11, brush, true);
            var b = new Border { CornerRadius = new CornerRadius(10), Padding = new Thickness(9, 2, 9, 3), BorderThickness = new Thickness(1), Child = t, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            b.SetResourceReference(Border.BorderBrushProperty, brush);
            b.SetResourceReference(Border.BackgroundProperty, brush == "Good" ? "GoodBg" : brush == "Warn" ? "WarnBg" : brush == "Bad" ? "BadBg" : "Bg");
            return b;
        }

        // the 4 steps of a trade and which are done (escrow by side, swap by BasicSwap's progress)
        static bool[] StepsOf(Dictionary<string, object> t, out string[] labels)
        {
            var st = Json.S(t, "state"); bool seller = Json.S(t, "side") == "seller";
            if (Json.S(t, "proto") == "swap")
            {
                var coin = Json.S(t, "coin");
                labels = new[] { L.T("swap.s1"), L.F("swap.s2", coin), L.T("swap.s3"), L.T("swap.s4") };
                // off the normal path the steps show how far the swap got before it stopped
                int rk = Engine.SwapRefundPath(st) || st == "SWAP_ERROR" ? Math.Max(1, Engine.SwapRank(Json.S(t, "swap_reached") ?? "SWAP_BID")) : Engine.SwapRank(st);
                return new[] { rk >= 1 && st != "SWAP_OFFER", rk >= 2, rk >= 3, st == "SWAP_DONE" };
            }
            int r = Rank(st);
            labels = seller ? new[] { L.T("step.s1"), L.T("step.s2"), L.T("step.s3"), L.T("step.s4") } : new[] { L.T("step.b1"), L.T("step.b2"), L.T("step.b3"), L.T("step.b4") };
            return seller ? new[] { r >= 5, r >= 7, r >= 8, st == "CLOSED" } : new[] { r >= 6, r >= 7, r >= 9, st == "DONE" };
        }

        static bool Running(string st) { return !Finished(st) && st != "OFFER" && st != "SWAP_OFFER"; }

        // the step now under way, 1..4; 0 when none is (an offer, a finished trade)
        static int CurStep(Dictionary<string, object> t)
        {
            if (!Running(Json.S(t, "state"))) return 0;
            string[] l; var d = StepsOf(t, out l);
            for (int i = 0; i < 4; i++) if (!d[i]) return i + 1;
            return 0;
        }

        // the status for the trade panel header: "In progress · step N of 4" while it runs normally
        static Border StatusPill(Dictionary<string, object> t)
        {
            var st = Json.S(t, "state"); int n = CurStep(t);
            if (n > 0 && !NeedsMe(t) && st != "SWAP_ERROR" && st != "SWAP_REFUNDING" && st != "DISPUTE") return Pill(L.F("tr.going", n), "Warn");
            return Pill(Outcome(t), OutcomeBrush(t));
        }

        // the steps in one row: circles joined by a line, green up to where the trade got
        static FrameworkElement StepBar(string[] steps, bool[] done, bool active)
        {
            var g = new Grid { Margin = new Thickness(0, 16, 0, 0) };
            bool currentSet = false;
            for (int i = 0; i < 4; i++)
            {
                g.ColumnDefinitions.Add(new ColumnDefinition());
                bool cur = !done[i] && !currentSet && active; if (cur) currentSet = true;
                var circle = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(done[i] ? 0 : 2) };
                if (done[i]) { circle.SetResourceReference(Border.BackgroundProperty, "GoodDot"); circle.Child = new TextBlock { Text = "✓", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x10, 0x1B, 0x28)), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }; }
                else
                {
                    circle.SetResourceReference(Border.BackgroundProperty, "Card");
                    circle.SetResourceReference(Border.BorderBrushProperty, cur ? "Accent" : "Line");
                    var n = U.T((i + 1).ToString(), 11, cur ? "Accent" : "Muted", true); n.HorizontalAlignment = HorizontalAlignment.Center; n.VerticalAlignment = VerticalAlignment.Center; circle.Child = n;
                }
                var top = new Grid();
                top.ColumnDefinitions.Add(new ColumnDefinition()); top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); top.ColumnDefinitions.Add(new ColumnDefinition());
                for (int side = 0; side < 2; side++)
                {
                    if ((side == 0 && i == 0) || (side == 1 && i == 3)) continue;
                    var ln = new Border { Height = 2, VerticalAlignment = VerticalAlignment.Center };
                    ln.SetResourceReference(Border.BackgroundProperty, (side == 0 ? done[i - 1] : done[i]) ? "GoodDot" : "Line");
                    Grid.SetColumn(ln, side == 0 ? 0 : 2); top.Children.Add(ln);
                }
                Grid.SetColumn(circle, 1); top.Children.Add(circle);
                var lbl = U.T(steps[i], 11, done[i] || cur ? "Text" : "Muted", cur); lbl.TextWrapping = TextWrapping.Wrap; lbl.TextAlignment = TextAlignment.Center;
                lbl.Margin = new Thickness(4, 6, 4, 0); lbl.HorizontalAlignment = HorizontalAlignment.Center;
                var col = U.V(0, top, lbl); Grid.SetColumn(col, i); g.Children.Add(col);
            }
            return g;
        }

        // "you give -> you get": the two sums of the trade side by side
        static FrameworkElement GiveGet(string give, string get, bool ended)
        {
            Func<string, string, FrameworkElement> half = (label, sum) => U.V(4, U.T(L.T(label), 12, "Muted"), Wrap(U.T(sum, 18, "Text", true)));
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); g.ColumnDefinitions.Add(new ColumnDefinition());
            var a = half(ended ? "gg.gave" : "gg.give", give); var b = half(ended ? "gg.got" : "gg.get", get);
            var arrow = U.T("→", 20, "Muted"); arrow.VerticalAlignment = VerticalAlignment.Bottom; arrow.Margin = new Thickness(12, 0, 12, 0);
            Grid.SetColumn(arrow, 1); Grid.SetColumn(b, 2);
            g.Children.Add(a); g.Children.Add(arrow); g.Children.Add(b);
            var box = new Border { CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 14, 12), Child = g, Margin = new Thickness(0, 14, 0, 0) };
            box.SetResourceReference(Border.BackgroundProperty, "Bg");
            return box;
        }

        // the "now" box: what is happening and whether it waits for you
        static Border NowBox(string text, bool you)
        {
            var nowT = Wrap(U.T(text, 14, "Text", true));
            var b = new Border { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(4, 0, 0, 0), Padding = new Thickness(14, 10, 14, 12), Margin = new Thickness(0, 14, 0, 0),
                Child = U.V(4, U.T((you ? L.T("aside.now.you") : L.T("aside.now")).ToUpper(), 11, you ? "Accent" : "Muted", true), nowT) };
            b.SetResourceReference(Border.BackgroundProperty, "Bg"); b.SetResourceReference(Border.BorderBrushProperty, you ? "Accent" : "Line");
            return b;
        }

        bool InFilter(Dictionary<string, object> t)
        {
            return tradeFilter == "all" || (tradeFilter == "finished") == Finished(Json.S(t, "state"));
        }

        static string DateLine(Dictionary<string, object> t)
        {
            var st = Json.S(t, "state"); long end = Finished(st) ? TimeOf(t, st) : 0, made = Json.Long(t, "created");
            return end > 0 ? L.F("tr.ended", When(end)) : made > 0 ? L.F("tr.created", When(made)) : "";
        }

        FrameworkElement Details(Dictionary<string, object> t)
        {
            var key = Json.S(t, "key");
            var box = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            bool open = openDetails.Contains(key);
            box.Children.Add(U.ActionLink((open ? "▾ " : "▸ ") + L.T(Json.S(t, "proto") == "swap" ? "det.title.swap" : "det.title"), () => { if (!openDetails.Remove(key)) openDetails.Add(key); Refresh(); }, 14));
            if (!open) return box;
            Action<string> head = s => U.Add(box, U.T(s, 13, "Muted", true), 14);
            Action<string, string, bool> row = (label, val, copy) =>
            {
                var none = string.IsNullOrEmpty(val);
                var v = Wrap(U.T(none ? L.T("det.none") : val, 14, none ? "Muted" : "Text"));
                if (copy && !none) v.FontFamily = U.Mono;
                var sp = U.V(2, U.T(label, 12, "Muted"), v);
                if (copy && !none) sp.Children.Add(U.ActionLink(L.T("btn.copy"), () => { try { Clipboard.SetText(val.Replace("\u200E", "")); Toast(L.T("toast.copied"), 3); } catch { } }, 13));
                U.Add(box, sp, 8);
            };
            bool seller = Json.S(t, "side") == "seller", arb = Json.S(t, "role") == "arbiter", swap = Json.S(t, "proto") == "swap";
            var coin = Json.S(t, "coin");
            var a = Amounts.Parse(Json.S(t, "amount"), "BCN"); var tot = Amounts.Parse(Json.S(t, "total"), coin);

            head(L.T("det.money"));
            if (a != null && tot != null) row(L.T("det.price"), (Market.Price((double)(tot.Value / a.Value)) + " " + coin).Ltr(), false);
            var rate = Json.Obj(t, "rate");
            double bu = 0; string usdt = null;
            if (rate != null && a != null && double.TryParse(Json.S(rate, "bcn_usdt"), NumberStyles.Float, CultureInfo.InvariantCulture, out bu))
                usdt = L.F("det.rate.v", Market.Price(bu), Market.Price((double)a.Value * bu), When(Json.Long(rate, "at"))) + (Json.Bool(rate, "indicative") ? " (" + L.T("mk.indicative") + ")" : "");
            row(L.T("det.rate"), usdt, false);
            if (!arb && !swap)
            {
                if (seller && t.ContainsKey("deposit_tx")) row(L.T("det.depfee"), t.ContainsKey("deposit_fee") ? BcnT(Json.Long(t, "deposit_fee")) + " BCN" : null, false);
                if (t.ContainsKey("claim_tx")) row(L.T("det.got"), t.ContainsKey("claim_amount") ? L.F("det.got.v", BcnT(Json.Long(t, "claim_amount") - Json.Long(t, "claim_fee")), BcnT(Json.Long(t, "claim_fee"))) : null, false);
            }

            head(L.T("det.dates"));
            row(L.T("det.created"), Json.Long(t, "created") > 0 ? When(Json.Long(t, "created")) : null, false);
            var times = Times(t);
            foreach (var kv in times.OrderBy(x => Convert.ToInt64(x.Value)).Where(x => x.Key != "OFFER" && x.Key != "TAKING"))
                row(L.T("st." + kv.Key), When(Convert.ToInt64(kv.Value)), false);
            if (times.Count == 0) row(L.T("det.steps"), null, false);

            if (!arb)
            {
                head(L.T("det.chain"));
                if (swap)
                {
                    // BasicSwap's own words for the state: for support, not for reading every day
                    var bs = Json.S(t, "bsx_state");
                    row(L.T("det.bsxstate"), bs == null ? null : bs + (Json.S(t, "bsx_state_description") != null ? " — " + Json.S(t, "bsx_state_description") : ""), false);
                    row(L.T("det.bsx"), Json.S(t, "bsx_offer"), true); row(L.T("det.bsxbid"), Json.S(t, "bsx_bid"), true);
                    var nt = Wrap(U.T(L.T("swap.note"), 12, "Muted")); U.Add(box, nt, 8);
                }
                else
                {
                    row(L.T("det.escrow"), Json.S(t, "address"), true);
                    row(L.T("det.deptx"), Json.S(t, "deposit_tx"), true);
                    row(L.F("det.payaddr", coin), Json.S(t, "xaddr"), true);
                    row(L.F("det.paytx", coin), Json.S(t, "xtxid"), true);
                    row(L.T("det.claimtx"), Json.S(t, "claim_tx"), true);
                    row(L.T("det.claimto"), Json.S(t, "claim_to"), true);
                }
            }

            head(L.T("det.who"));
            row(L.T("det.peer"), Json.S(t, "peer_pk"), true);
            if (!swap && !arb) row(L.T("det.arb"), Json.S(Json.Obj(t, "arb"), "name"), false);
            row(L.T("det.mode"), (swap ? L.T("proto.swap") : L.T("proto.escrow")) + " v" + Json.Long(t, "pv"), false);
            row(L.T("det.trade"), Json.S(t, "trade_id"), true);
            row(L.T("det.offer"), Json.S(t, "offer_id"), true);

            head(L.T("det.note"));
            TextBox n;
            if (!noteDraft.TryGetValue(key, out n))
            {
                n = new TextBox { Style = U.St("Area"), Text = Json.S(t, "note") ?? "", AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 64, FontSize = 12, MaxLength = 2000 };
                noteDraft[key] = n;
            }
            var old = n.Parent as Panel; if (old != null) old.Children.Remove(n);
            U.Add(box, n, 4);
            var save = U.Btn(L.T("set.save"), "Small", (x, y) => { try { E.SetNote(key, n.Text); Toast(L.T("set.saved"), 3); } catch (Exception ex) { Toast(ex.Message); } });
            save.HorizontalAlignment = HorizontalAlignment.Left;
            U.Add(box, save, 4);
            U.Add(box, Wrap(U.T(L.T("det.note.hint"), 11, "Muted")), 4);
            return box;
        }

        // ------------------------------------------------------------ payment address
        // Explains the state of a typed address; brush is for the text. Null text = nothing to say.
        string AddrText(string typed, string coin, out string brush, out bool block)
        {
            var a = PayAddress.Clean(typed); var c = PayAddress.Test(a, coin); bool test = S.Net != "main";
            block = false; brush = "Muted";
            if (c.R == PayAddress.Res.Empty) return L.T("pa.hint." + coin);
            var end = a.Length > 16 ? (a.Substring(0, 8) + "…" + a.Substring(a.Length - 8)).Ltr() : a.Ltr();
            if (c.R == PayAddress.Res.Ok)
            {
                brush = test ? "Warn" : "Good";
                return L.F("pa.ok", coin, end) + (test ? " " + L.T("pa.real") : "") + (Reused(a) ? " " + L.T("pa.reused") : "");
            }
            if (c.R == PayAddress.Res.Testnet) { brush = test ? "Good" : "Bad"; block = !test; return L.F(test ? "pa.testok" : "pa.testbad", coin, end); }
            brush = test ? "Warn" : "Bad"; block = !test;
            var why = c.R == PayAddress.Res.Other ? L.F("pa.other", c.Other, coin) : c.R == PayAddress.Res.Letters ? L.T("pa.letters") : c.R == PayAddress.Res.TooLong ? L.T("pa.long") : L.F("pa.bad", coin);
            return why + (test ? " " + L.T("pa.testany") : "");
        }

        bool Reused(string a) { try { return E.Trades().Any(t => Json.S(t, "side") == "seller" && Json.S(t, "xaddr") == a); } catch { return false; } }
    }
}

// Finds the old BCN P2P coin logo (B with a separate bar) in screenshots and draws the new B (logo-coin.svg) in its place.
// Usage: LogoFix.exe backupDir file1.png file2.png ...   (prints what it did; writes only files where the old logo was found)
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class LogoFix
{
    const string OldB = "F0 M34 25H59C69 25 74 31 74 38C74 43 71.5 46.5 67.5 48.5C73.5 50.5 77 55.5 77 62C77 71 70.5 76 60.5 76H34ZM44.5 34V44H57C60.5 44 62.5 42 62.5 39C62.5 36 60.5 34 57 34ZM44.5 54.5V67H59C63 67 65.5 64.5 65.5 60.75C65.5 57 63 54.5 59 54.5Z";
    const string NewB = "F0 M330 245H612C668 250 716 280 742 330C752 350 756 365 756 385C756 430 728 472 676 494C730 515 770 565 770 622C770 705 705 765 620 772H330V622H438V686H592C630 686 655 660 655 620C655 580 630 553 592 553H190V467H330ZM438 332H578C615 332 641 360 641 398C641 438 612 467 572 467H438Z";
    static readonly Color[][] Schemes = {
        new[] { Color.FromRgb(0xFF, 0x6A, 0x55), Color.FromRgb(0x10, 0x1B, 0x28) },   // dark theme and title bar
        new[] { Color.FromRgb(0x10, 0x1B, 0x28), Color.FromRgb(0xF5, 0xF3, 0xED) } }; // light theme menu

    // logo of 'size' px whose top-left corner is at (ox, oy) inside a w x h canvas; returns premultiplied BGRA
    static byte[] Render(bool isNew, Color fill, Color ink, double size, double ox, double oy, int w, int h)
    {
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            var f = new SolidColorBrush(fill); var k = new SolidColorBrush(ink);
            dc.PushTransform(new TranslateTransform(ox, oy));
            dc.PushTransform(new ScaleTransform(size / 100, size / 100));
            dc.DrawEllipse(f, null, new Point(50, 50), 48, 48);
            dc.DrawEllipse(null, new Pen(k, 3.5), new Point(50, 50), 40.5, 40.5);
            if (isNew)
            {
                dc.PushTransform(new ScaleTransform(100.0 / 1024, 100.0 / 1024));
                dc.DrawGeometry(k, new Pen(k, 10) { LineJoin = PenLineJoin.Round }, Geometry.Parse(NewB));
                dc.Pop();
            }
            else
            {
                dc.DrawGeometry(k, null, Geometry.Parse(OldB));
                dc.DrawRectangle(k, null, new Rect(20, 46.5, 20, 7.5));
            }
            dc.Pop(); dc.Pop();
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var px = new byte[w * h * 4]; bmp.CopyPixels(px, w * 4, 0); return px;
    }

    static int Dist(byte[] p, int i, Color c) { return Math.Abs(p[i + 2] - c.R) + Math.Abs(p[i + 1] - c.G) + Math.Abs(p[i] - c.B); }

    // mean colour difference inside 0.93 r, comparing the render with the image at (x0, y0). A dialog's dimming layer
    // changes every colour channel the same affine way (image = A*render + B), so A and B are fitted per channel
    // (A held to 0.35..1.1) and returned for drawing the new logo in the same dimmed colours.
    static double Cost(byte[] img, int W, int x0, int y0, byte[] r, int w, int h, double cx, double cy, double rad, double[] fit = null)
    {
        double lim = rad * 0.93; var idx = new List<int[]>();
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
        {
            double dx = x + 0.5 - cx, dy = y + 0.5 - cy; if (dx * dx + dy * dy > lim * lim) continue;
            idx.Add(new[] { (y * w + x) * 4, ((y0 + y) * W + x0 + x) * 4 });
        }
        if (idx.Count == 0) return 1e9;
        double sum = 0;
        for (int k = 0; k < 3; k++)
        {
            double sx = 0, sy = 0, sxx = 0, sxy = 0, n = idx.Count;
            foreach (var p in idx) { double xv = r[p[0] + k], yv = img[p[1] + k]; sx += xv; sy += yv; sxx += xv * xv; sxy += xv * yv; }
            double den = n * sxx - sx * sx, A = den < 1e-6 ? 1 : (n * sxy - sx * sy) / den;
            A = Math.Max(0.35, Math.Min(1.1, A)); double B = (sy - A * sx) / n;
            foreach (var p in idx) sum += Math.Abs(A * r[p[0] + k] + B - img[p[1] + k]);
            if (fit != null) { fit[2 * k] = A; fit[2 * k + 1] = B; }
        }
        return sum / idx.Count;
    }

    static Color Apply(Color c, double[] f)
    {
        Func<double, byte> cl = v => (byte)Math.Max(0, Math.Min(255, Math.Round(v)));
        // fit[] is in B,G,R order (pixel bytes)
        return Color.FromRgb(cl(f[4] * c.R + f[5]), cl(f[2] * c.G + f[3]), cl(f[0] * c.B + f[1]));
    }

    [STAThread]
    static int Main(string[] args)
    {
        string backup = args[0]; Directory.CreateDirectory(backup);
        for (int fi = 1; fi < args.Length; fi++)
        {
            string file = args[fi];
            BitmapSource src;
            using (var fs = File.OpenRead(file)) { var d = BitmapDecoder.Create(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad); src = d.Frames[0]; }
            if (src.Format != PixelFormats.Bgra32) src = new FormatConvertedBitmap(src, PixelFormats.Bgra32, null, 0);
            int W = src.PixelWidth, H = src.PixelHeight; var img = new byte[W * H * 4]; src.CopyPixels(img, W * 4, 0);
            int RW = Math.Min(W, (int)(W * 0.16)), RH = Math.Min(H, (int)(H * 0.22));
            int done = 0; var log = new List<string>();
            foreach (var sc in Schemes)
            {
                // connected components of the coin colour in the top-left corner
                var seen = new bool[RW * RH];
                for (int sy = 0; sy < RH; sy++) for (int sx = 0; sx < RW; sx++)
                {
                    if (seen[sy * RW + sx] || Dist(img, (sy * W + sx) * 4, sc[0]) > 45) continue;
                    int minx = sx, maxx = sx, miny = sy, maxy = sy, cnt = 0; var st = new Stack<int>(); st.Push(sy * RW + sx); seen[sy * RW + sx] = true;
                    while (st.Count > 0)
                    {
                        int q = st.Pop(), qx = q % RW, qy = q / RW; cnt++;
                        if (qx < minx) minx = qx; if (qx > maxx) maxx = qx; if (qy < miny) miny = qy; if (qy > maxy) maxy = qy;
                        foreach (var nb in new[] { q - 1, q + 1, q - RW, q + RW })
                        {
                            if (nb < 0 || nb >= RW * RH) continue; int nx = nb % RW; if (Math.Abs(nx - qx) > 1) continue;
                            if (!seen[nb] && Dist(img, ((nb / RW) * W + nx) * 4, sc[0]) <= 45) { seen[nb] = true; st.Push(nb); }
                        }
                    }
                    int bw = maxx - minx + 1, bh = maxy - miny + 1;
                    if (bw < 9 || bw > 110 || Math.Abs(bw - bh) > 3 || cnt < bw * bh * 0.2) continue;
                    // refine size and position against the old logo
                    // the component is either the whole coin (0.96 of the logo box) or the disk inside the ring (0.775)
                    double d0 = (bw + bh) / 2.0, best = 1e9, bs = 0, bx = 0, by = 0;
                    double ccx = minx + bw / 2.0, ccy = miny + bh / 2.0;
                    int half = (int)Math.Ceiling(d0 / 0.775 * 0.55) + 4, cw = 2 * half, ch = 2 * half;
                    int x0 = (int)Math.Floor(ccx) - half, y0 = (int)Math.Floor(ccy) - half;
                    if (x0 < 0 || y0 < 0 || x0 + cw > W || y0 + ch > H) continue;
                    foreach (double kf in new[] { 0.96, 0.775 })
                    for (double ds = -2; ds <= 2.01; ds += 0.5)
                        for (double ox = -1.5; ox <= 1.51; ox += 0.5)
                            for (double oy = -1.5; oy <= 1.51; oy += 0.5)
                            {
                                double size = (d0 + ds) / kf, lx = ccx - x0 - size / 2 + ox, ly = ccy - y0 - size / 2 + oy;
                                var r = Render(false, sc[0], sc[1], size, lx, ly, cw, ch);
                                double c = Cost(img, W, x0, y0, r, cw, ch, lx + size / 2, ly + size / 2, size * 0.48);
                                if (c < best) { best = c; bs = size; bx = lx; by = ly; }
                            }
                    var fit = new double[6];
                    Cost(img, W, x0, y0, Render(false, sc[0], sc[1], bs, bx, by, cw, ch), cw, ch, bx + bs / 2, by + bs / 2, bs * 0.48, fit);
                    var rn = Render(true, Apply(sc[0], fit), Apply(sc[1], fit), bs, bx, by, cw, ch);
                    if (Environment.GetEnvironmentVariable("LOGOFIX_DEBUG") != null) { var ro = Render(false, sc[0], sc[1], bs, bx, by, cw, ch); var crop = new byte[cw * ch * 4]; for (int y = 0; y < ch; y++) Array.Copy(img, ((y0 + y) * W + x0) * 4, crop, y * cw * 4, cw * 4); foreach (var pr in new[] { Tuple.Create("r", ro), Tuple.Create("c", crop) }) { var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(cw, ch, 96, 96, PixelFormats.Bgra32, null, pr.Item2, cw * 4))); using (var o = File.Create(Path.Combine(backup, "dbg-" + minx + "-" + miny + "-" + pr.Item1 + ".png"))) e.Save(o); } }
                    double cNew = Cost(img, W, x0, y0, rn, cw, ch, bx + bs / 2, by + bs / 2, bs * 0.48);
                    string where = string.Format("{0}x{1} at {2},{3} size {4:F1}", bw, bh, minx, miny, bs);
                    if (best > 40 || cNew <= best) { log.Add("  skip " + where + string.Format(" old {0:F1} new {1:F1}", best, cNew)); continue; }
                    // paste: new logo composited over the image, inside the coin only
                    double cx = bx + bs / 2, cy = by + bs / 2, rr = bs * 0.48 + 1;
                    for (int y = 0; y < ch; y++) for (int x = 0; x < cw; x++)
                    {
                        double dx = x + 0.5 - cx, dy = y + 0.5 - cy; if (dx * dx + dy * dy > rr * rr) continue;
                        int a = (y * cw + x) * 4, b = ((y0 + y) * W + x0 + x) * 4; int al = rn[a + 3];
                        for (int k = 0; k < 3; k++) img[b + k] = (byte)Math.Min(255, rn[a + k] + img[b + k] * (255 - al) / 255);
                    }
                    log.Add("  fixed " + where + string.Format(" old {0:F1} new-before {1:F1}", best, cNew)); done++;
                }
            }
            Console.WriteLine((done > 0 ? "FIXED " + done + " " : "none  ") + file);
            foreach (var l in log) Console.WriteLine(l);
            if (done > 0)
            {
                var parts = Path.GetFullPath(file).Split('\\');
                string bk = Path.Combine(backup, string.Join("_", parts, Math.Max(0, parts.Length - 3), Math.Min(3, parts.Length)));
                if (!File.Exists(bk)) File.Copy(file, bk);
                var outBmp = BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, img, W * 4);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(outBmp));
                using (var fs = File.Create(file)) enc.Save(fs);
            }
        }
        return 0;
    }
}

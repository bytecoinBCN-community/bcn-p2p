// Renders the Bytecoin coin logo (design canvas vector) with the wallet role badge (a lock) into a multi-size .ico.
// Usage: MakeIcon.exe out.ico
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

static class MakeIcon
{
    // Letter B with the bar on the left, 1024x1024 view box (design-handoff/web-wallet/logo/logo-coin.svg; same as Ui.LogoB).
    const string B = "F0 M330 245H612C668 250 716 280 742 330C752 350 756 365 756 385C756 430 728 472 676 494C730 515 770 565 770 622C770 705 705 765 620 772H330V622H438V686H592C630 686 655 660 655 620C655 580 630 553 592 553H190V467H330ZM438 332H578C615 332 641 360 641 398C641 438 612 467 572 467H438Z";

    static byte[] Render(int size)
    {
        var coral = new SolidColorBrush(Color.FromRgb(0xFF, 0x6A, 0x55));
        var navy = new SolidColorBrush(Color.FromRgb(0x10, 0x1B, 0x28));
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            double k = size / 100.0;
            dc.PushTransform(new ScaleTransform(k, k));
            dc.DrawEllipse(coral, null, new Point(50, 50), 48, 48);
            if (size >= 32) dc.DrawEllipse(null, new Pen(navy, 3.5), new Point(50, 50), 40.5, 40.5);
            // the B is drawn in its own 1024 box; on 16-24 px a thicker outline keeps the counters and the bar readable
            dc.PushTransform(new ScaleTransform(100.0 / 1024, 100.0 / 1024));
            double outline = size <= 16 ? 40 : size <= 24 ? 26 : 10;
            dc.DrawGeometry(navy, new Pen(navy, outline) { LineJoin = PenLineJoin.Round }, Geometry.Parse(B));
            dc.Pop();
            if (size >= 24)
            {
                // role badge from the style guide: navy disc, coral ring, light lock
                var light = new SolidColorBrush(Color.FromRgb(0xEE, 0xF1, 0xF4));
                dc.DrawEllipse(navy, new Pen(coral, 4), new Point(77, 77), 21, 21);
                dc.DrawRoundedRectangle(light, null, new Rect(67, 75, 20, 14), 2.5, 2.5);
                dc.DrawGeometry(null, new Pen(light, 3.6), Geometry.Parse("M71 75.5V71.5a6 6 0 0 1 12 0V75.5"));
            }            dc.Pop();
        }
        var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        using (var ms = new MemoryStream()) { enc.Save(ms); return ms.ToArray(); }
    }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length < 1) { Console.Error.WriteLine("usage: MakeIcon out.ico [preview.png]"); return 2; }
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var frames = new List<byte[]>();
        foreach (var s in sizes) frames.Add(Render(s));
        using (var f = new BinaryWriter(File.Create(args[0])))
        {
            f.Write((short)0); f.Write((short)1); f.Write((short)sizes.Length);
            int offset = 6 + 16 * sizes.Length;
            for (int i = 0; i < sizes.Length; i++)
            {
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                f.Write((byte)0); f.Write((byte)0);
                f.Write((short)1); f.Write((short)32);
                f.Write(frames[i].Length); f.Write(offset);
                offset += frames[i].Length;
            }
            foreach (var fr in frames) f.Write(fr);
        }
        if (args.Length > 1) File.WriteAllBytes(args[1], frames[sizes.Length - 1]);
        return 0;
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FloatDesk
{
    // Animate the production geometry with sample apps on a synthetic desktop.
    internal sealed class Preview
    {
        const int W = 510, H = 405;
        readonly Grid host;
        readonly Genie genie;
        readonly MemoryStream frames = new MemoryStream();

        public Preview(Grid host, Genie genie)
        {
            this.host = host;
            this.genie = genie;
        }

        public void Write()
        {
            Point start = new Point(W-88,H-18);
            Point end = new Point(W-51,H-315);
            Frame(0,start,42);
            for (int i=1; i<=12; i++) Frame(i/12.0, start, 3);
            for (int i=1; i<=16; i++)
            {
                double v = i / 16.0;
                v = v * v * (3-2*v);
                Frame(1, new Point(start.X + v*(end.X-start.X)-45*Math.Sin(v*Math.PI),
                    start.Y + v*(end.Y-start.Y)), i == 16 ? 105 : 4);
            }
            for (int i=9; i>=0; i--) Frame(i/10.0,end,i == 0 ? 60 : 3);
            frames.WriteByte(59);
            frames.Position = 0;
            var check = new GifBitmapDecoder(frames,BitmapCreateOptions.None,BitmapCacheOption.OnLoad);
            if (check.Frames.Count != 39) throw new InvalidDataException("Unexpected preview length");
            // Catch a missing mesh or a bad palette before replacing the last preview.
            for (int i=12; i<=28; i++)
            {
                var rgba = new FormatConvertedBitmap(check.Frames[i],PixelFormats.Bgra32,null,0);
                // Look for the bright logo and wordmark, independent of the translucent tint.
                byte[] px = new byte[128*27*4];
                rgba.CopyPixels(new Int32Rect(121,78,128,27),px,128*4,0);
                int bright = 0;
                for (int j = 0; j<px.Length; j+=4)
                    if (px[j+1] > 175 && px[j+2] > 125) bright++;
                if (bright < 120) throw new InvalidDataException("Panel missing in preview");
            }
            File.WriteAllBytes("FloatDesk.gif",frames.ToArray());
        }

        static void Label(DrawingContext dc, string text, double x, double y, double size)
        {
            var type = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), size, Brushes.White, 1.0);
            dc.DrawText(type, new Point(x-type.Width/2,y));
        }

        static void Wallpaper(DrawingContext dc)
        {
            var sky = new LinearGradientBrush(Color.FromRgb(96,146,176),Color.FromRgb(40,63,98),62);
            dc.DrawRectangle(sky,null,new Rect(0,0,W,H));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(120,45,78,122)),null,
                Geometry.Parse("M0,253 Q85,120 242,233 T510,128 V405 H0 Z"));
            dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(146,38,50,91)),null,
                Geometry.Parse("M0,285 Q114,333 255,243 T510,299 V405 H0 Z"));
        }

        public static BitmapSource Backdrop()
        {
            var canvas = new DrawingVisual();
            using (var dc = canvas.RenderOpen()) Wallpaper(dc);
            var bitmap = new RenderTargetBitmap(W,H,96,96,PixelFormats.Pbgra32);
            bitmap.Render(canvas);
            return new CroppedBitmap(bitmap,new Int32Rect(W-408,H-344,392,288));
        }

        void Frame(double p, Point mouse, int delay)
        {
            // Skip the zero-area mesh at the two fully hidden endpoints.
            if (p > 0) genie.Frame(p);
            host.UpdateLayout();
            var panel = new RenderTargetBitmap(424,360,96,96,PixelFormats.Pbgra32);
            if (p > 0) panel.Render(host);
            var canvas = new DrawingVisual();
            using (var dc = canvas.RenderOpen())
            {
                Wallpaper(dc);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(27,33,47)),null,new Rect(0,H-40,W,40));
                Label(dc,"13:20",W-88,H-38,13);
                Label(dc,"2026/12/29",W-88,H-22,13);
                dc.DrawGeometry(null,new Pen(Brushes.White,1.1),Geometry.Parse(
                    "M 366,386 L 371,381 376,386 M 477,377 H 491 V 387 H 484 L 481,391 V 387 H 477 Z"));
                if (p > 0) dc.DrawImage(panel,new Rect(W-424,H-360,424,360));
                dc.PushTransform(new TranslateTransform(mouse.X,mouse.Y));
                dc.DrawGeometry(Brushes.White,new Pen(Brushes.Black,1.2),
                    Geometry.Parse("M 0,0 L 1,17 5,13 9,21 12,19 8,12 14,12 Z"));
                dc.Pop();
            }
            var bitmap = new RenderTargetBitmap(W,H,96,96,PixelFormats.Pbgra32);
            bitmap.Render(canvas);
            // Avoid animated noise in the static part of the desktop.
            var palette = new BitmapPalette(bitmap,256);
            var pixels = new int[W*H];
            bitmap.CopyPixels(pixels,W*4,0);
            var colors = new Dictionary<int,byte>();
            var indices = new byte[W*H];
            for (int i=0; i<pixels.Length; i++)
            {
                int rgb = pixels[i];
                byte index;
                if (!colors.TryGetValue(rgb, out index))
                {
                    int best = int.MaxValue;
                    for (int c=0; c<palette.Colors.Count; c++)
                    {
                        Color color = palette.Colors[c];
                        int dr = ((rgb>>16)&255) - color.R;
                        int dg = ((rgb>>8)&255) - color.G;
                        int db = (rgb&255) - color.B;
                        int distance = dr*dr + dg*dg + db*db;
                        if (distance < best) { best = distance; index = (byte)c; }
                    }
                    colors.Add(rgb,index);
                }
                indices[i] = index;
            }
            var indexed = BitmapSource.Create(W,H,96,96,PixelFormats.Indexed8,palette,indices,W);
            var encoder = new GifBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(indexed));
            using (var buffer = new MemoryStream())
            {
                encoder.Save(buffer);
                var bytes = buffer.ToArray();
                if ((bytes[10] & 128) != 0 || bytes[13] != 44)
                    throw new InvalidDataException("Expected WPF GIF with a local palette");
                if (frames.Length == 0)
                {
                    frames.Write(bytes,0,13);
                    byte[] loop = {33,255,11,78,69,84,83,67,65,80,69,50,46,48,3,1,0,0,0};
                    frames.Write(loop,0,loop.Length);
                }
                byte[] control = {33,249,4,4,(byte)delay,0,0,0};
                frames.Write(control,0,control.Length);
                frames.Write(bytes,13,bytes.Length-14);
            }
        }
    }
}

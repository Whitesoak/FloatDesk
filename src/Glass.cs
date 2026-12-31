using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using Drawing = System.Drawing;
using Imaging = System.Drawing.Imaging;

namespace FloatDesk
{
    // Sizes describe the glass itself, excluding its shadow and the taskbar.
    internal struct PanelLayout
    {
        public int BaseWidth, BaseHeight, WidthPx, HeightPx;
        public double Width, Height, Zoom;
        public bool Fitted;

        public PanelLayout(Appearance style, Desktop desk)
        {
            double dpi = desk == null ? 1 : desk.Scale;
            BaseWidth = style.WidthPx == 0 ? (int)Math.Round(392*dpi) : style.WidthPx;
            BaseHeight = style.HeightPx == 0 ? (int)Math.Round(380*dpi) : style.HeightPx;
            double scale = style.Size / 100.0;
            WidthPx = (int)Math.Round(BaseWidth*scale);
            HeightPx = (int)Math.Round(BaseHeight*scale);
            Fitted = false;
            if (desk != null)
            {
                int margin = desk.Px(32);
                Fitted = WidthPx > desk.Work.Width-margin || HeightPx > desk.Work.Height-margin;
                WidthPx = Math.Max(1,Math.Min(WidthPx,desk.Work.Width-margin));
                HeightPx = Math.Max(1,Math.Min(HeightPx,desk.Work.Height-margin));
            }
            Width = WidthPx/dpi;
            Height = HeightPx/dpi;
            // Keep title, buttons and pager apart even in a narrow custom panel.
            Zoom = Math.Min(scale,Math.Min(Width/360,Height/185));
        }
    }

    internal sealed class Glass
    {
        readonly Grid host, face, scaled, backdrop;
        readonly Border card, shadow, plane;
        readonly ImageBrush noise;
        BitmapSource sample;
        ImageBrush filtered;
        int lastStrength;
        double light = 127;
        bool? darkText;

        public Glass(Grid host)
        {
            this.host = host;
            face = (Grid)host.FindName("Face");
            scaled = (Grid)host.FindName("Scaled");
            backdrop = (Grid)host.FindName("Backdrop");
            plane = (Border)host.FindName("ImagePlane");
            card = (Border)host.FindName("Card");
            shadow = (Border)host.FindName("Shadow");
            var random = new Random(123);
            var grain = new byte[64 * 64];
            random.NextBytes(grain);
            var tile = BitmapSource.Create(64,64,96,96,PixelFormats.Gray8,null,grain,64);
            tile.Freeze();
            noise = new ImageBrush(tile) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(0,0,64,64) };
        }

        // Sample only the area under the card, before the layered window appears.
        // No continuous screen reads or disk cache. Release the image on Hide.
        public void Capture(Desktop desk, PositionOptions position)
        {
            int w = desk.Px(face.Width - 32), h = desk.Px(face.Height - 32);
            Box panel = position.Panel(desk,face.Width,face.Height);
            int x = panel.Left + desk.Px(16);
            int y = panel.Top + desk.Px(16);
            try
            {
                using (var bitmap = new Drawing.Bitmap(w,h,Imaging.PixelFormat.Format32bppRgb))
                {
                    using (var g = Drawing.Graphics.FromImage(bitmap))
                        g.CopyFromScreen(x,y,0,0,bitmap.Size,Drawing.CopyPixelOperation.SourceCopy);
                    var bits = bitmap.LockBits(new Drawing.Rectangle(0,0,w,h),
                        Imaging.ImageLockMode.ReadOnly,Imaging.PixelFormat.Format32bppRgb);
                    try
                    {
                        var source = BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,
                            bits.Scan0,bits.Stride*h,bits.Stride);
                        source.Freeze();
                        SetSample(source);
                    }
                    finally { bitmap.UnlockBits(bits); }
                }
            }
            catch (System.ComponentModel.Win32Exception) { Clear(); }
            catch (System.Runtime.InteropServices.ExternalException) { Clear(); }
            catch (System.Security.SecurityException) { Clear(); }
        }

        public void SetSample(BitmapSource source)
        {
            sample = source;
            filtered = null;
            // Estimate contrast from a sparse grid so light tints can use dark labels.
            double total = 0;
            byte[] pixel = new byte[4];
            for (int row = 0; row < 6; row++)
                for (int col = 0; col < 8; col++)
                {
                    int x = (2 * col + 1) * source.PixelWidth / 16;
                    int y = (2 * row + 1) * source.PixelHeight / 12;
                    source.CopyPixels(new Int32Rect(x,y,1,1),pixel,4,0);
                    total += .2126 * pixel[2] + .7152 * pixel[1] + .0722 * pixel[0];
                }
            light = total / 48;
        }

        public void Clear()
        {
            plane.Background = null;
            filtered = null;
            sample = null;
            light = 127;
            backdrop.Visibility = Visibility.Collapsed;
        }

        // Pre-render the blur once at a resolution proportional to the detail
        // that survives the kernel. The Genie mesh only sees a flat texture.
        ImageBrush FrostedBrush(int strength, double width, double height)
        {
            if (filtered != null && lastStrength == strength) return filtered;
            double radius = strength * .46;
            double resolution = Math.Min(Math.Min(sample.PixelWidth/width,sample.PixelHeight/height),8.0/radius);
            int w = Math.Max(1,(int)Math.Round(width * resolution));
            int h = Math.Max(1,(int)Math.Round(height * resolution));
            double kernel = radius * resolution;
            int pad = (int)Math.Ceiling(kernel) + 2;
            var layer = new DrawingVisual {
                Effect = new BlurEffect { Radius = kernel, KernelType = KernelType.Gaussian } };
            var reflected = new ImageBrush(sample) { ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(pad,pad,w,h), TileMode = TileMode.FlipXY, Stretch = Stretch.Fill };
            RenderOptions.SetBitmapScalingMode(layer,BitmapScalingMode.HighQuality);
            using (var dc = layer.RenderOpen())
            {
                dc.PushTransform(new TranslateTransform(-pad,-pad));
                dc.DrawRectangle(reflected,null,new Rect(0,0,w+pad*2,h+pad*2));
                dc.Pop();
            }
            var output = new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
            output.Render(layer);
            output.Freeze();
            filtered = new ImageBrush(output) { Stretch = Stretch.Fill };
            filtered.Freeze();
            lastStrength = strength;
            return filtered;
        }

        public void Resize(Appearance style, Desktop desk)
        {
            var layout = new PanelLayout(style,desk);
            double factor = layout.Zoom;
            double width = layout.Width, height = layout.Height;
            face.Width = width + 32;
            face.Height = height + 32;
            scaled.LayoutTransform = new ScaleTransform(factor,factor);
            shadow.CornerRadius = new CornerRadius(23*factor);
            backdrop.Clip = new RectangleGeometry(new Rect(0,0,width,height),23*factor,23*factor);
        }

        public void Apply(Appearance style, Desktop desk)
        {
            Resize(style,desk);
            double width = face.Width - 32, height = face.Height - 32;
            bool frost = sample != null && style.Frost > 0 && style.Transparency > 0;
            backdrop.Visibility = frost ? Visibility.Visible : Visibility.Collapsed;
            plane.Background = frost ? FrostedBrush(style.Frost,width,height) : null;

            Color tint = (Color)ColorConverter.ConvertFromString(style.Tint);
            double transmission = style.Transparency / 100.0;
            double tone = .2126*tint.R + .7152*tint.G + .0722*tint.B;
            Palette(tone * (1 - transmission) + light * transmission > 137);

            var gradient = new LinearGradientBrush();
            gradient.StartPoint = new Point(.05,0);
            gradient.EndPoint = new Point(.93,1);
            byte alpha = (byte)Math.Round(255 * (1 - transmission));
            gradient.GradientStops.Add(new GradientStop(Mix(tint,alpha,.135),0));
            gradient.GradientStops.Add(new GradientStop(Mix(tint,alpha,.035),.43));
            gradient.GradientStops.Add(new GradientStop(Mix(tint,alpha,0),1));
            var group = new DrawingGroup();
            using (var dc = group.Open())
            {
                var rect = new Rect(0,0,width,height);
                dc.DrawRectangle(gradient,null,rect);
                if (style.Frost > 0 && style.Transparency > 0)
                {
                    dc.PushOpacity(.00048 * style.Frost);
                    dc.DrawRectangle(noise,null,rect);
                    dc.Pop();
                }
            }
            card.Background = new DrawingBrush(group);
        }

        static Color Mix(Color tint, byte alpha, double white)
        {
            return Color.FromArgb(alpha,(byte)(tint.R + (255-tint.R)*white),
                (byte)(tint.G + (255-tint.G)*white),(byte)(tint.B + (255-tint.B)*white));
        }

        void Palette(bool dark)
        {
            if (darkText == dark) return;
            darkText = dark;
            host.Resources["Ink"] = Brush(dark ? "#112035" : "#F8FBFF");
            host.Resources["Muted"] = Brush(dark ? "#2B3B50" : "#DFE7F6");
            host.Resources["Chip"] = Brush(dark ? "#19092346" : "#1FFFFFFF");
            host.Resources["Hover"] = Brush(dark ? "#2B072447" : "#36FFFFFF");
            host.Resources["Accent"] = Brush(dark ? "#005E5A" : "#AAFFEF");
        }

        static SolidColorBrush Brush(string value)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(value));
        }
    }
}

using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace FloatDesk
{
    // Only the transition is a textured mesh. At rest the original WPF controls are live.
    internal sealed class Genie
    {
        const int Rows = 56, Columns = 18;
        readonly Grid face;
        readonly Viewport3D view = new Viewport3D { IsHitTestVisible = false };
        readonly MeshGeometry3D mesh = new MeshGeometry3D();
        readonly ImageBrush texture = new ImageBrush { Stretch = Stretch.Fill };
        readonly Stopwatch elapsed = new Stopwatch();
        readonly Action hidden;
        double progress, from;
        Point origin;
        public bool Opening { get; private set; }
        public bool Moving { get { return elapsed.IsRunning; } }

        public Genie(Grid host, Grid face, Action hidden)
        {
            this.face = face;
            this.hidden = hidden;
            host.Children.Add(view);
            for (int row = 0; row <= Rows; row++)
            {
                double v = (double)row / Rows;
                for (int col = 0; col <= Columns; col++)
                {
                    mesh.TextureCoordinates.Add(new Point((double)col / Columns, v));
                    if (row == Rows || col == Columns) continue;
                    int i = row * (Columns + 1) + col;
                    int j = i + Columns + 1;
                    foreach (int index in new[] { i, j, i+1, i+1, j, j+1 })
                        mesh.TriangleIndices.Add(index);
                }
            }
            mesh.TextureCoordinates.Freeze();
            mesh.TriangleIndices.Freeze();
            var models = new Model3DGroup();
            models.Children.Add(new AmbientLight(Colors.White));
            models.Children.Add(new GeometryModel3D(mesh, new DiffuseMaterial(texture)));
            view.Children.Add(new ModelVisual3D { Content = models });
            view.Visibility = Visibility.Hidden;
        }

        public void Capture(Point start, double scale, double height)
        {
            origin = start;
            double w = face.Width;
            view.Camera = new OrthographicCamera(new Point3D(w / 2, -height / 2, 5),
                new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), w);
            face.Opacity = 1;
            face.UpdateLayout();
            var image = new RenderTargetBitmap((int)Math.Round(w * scale), (int)Math.Round(face.Height * scale),
                scale * 96, scale * 96, PixelFormats.Pbgra32);
            image.Render(face);
            image.Freeze();
            texture.ImageSource = image;
            face.Opacity = 0;
            view.Visibility = Visibility.Visible;
        }

        static double Smooth(double t)
        {
            t = Math.Min(1, Math.Max(0, t));
            return t * t * (3 - 2 * t);
        }

        public void Frame(double p)
        {
            // The top edge leads. Successive horizontal slices leave the neck later,
            // while the lower rim remains attached to the pointer until mid-flight.
            double top = origin.Y * Math.Pow(1 - p, 2.8);
            double bottom = origin.Y + (face.Height - origin.Y) * Smooth((p - .27) / .73);
            double stretch = .40 * Math.Sin(Math.PI * p);
            var points = new Point3DCollection((Columns + 1) * (Rows + 1));
            for (int row = 0; row <= Rows; row++)
            {
                double v = (double)row / Rows;
                double y = top + (bottom - top) * (v + stretch * v * (1 - v));
                double delay = .46 * Smooth(v);
                double width = .035 + .965 * Smooth((p - delay) / .54);
                double left = origin.X * (1 - width);
                double step = face.Width * width / Columns;
                for (int col = 0; col <= Columns; col++)
                    points.Add(new Point3D(left + step * col, -y, 0));
            }
            points.Freeze();
            mesh.Positions = points;
            view.Opacity = Smooth(p / .18);
        }

        public void Play(bool open, Point start, double scale, double height, bool animate)
        {
            Opening = open;
            face.IsHitTestVisible = open;
            if (!animate) { Finish(); return; }
            if (!Moving)
            {
                Capture(start, scale, height);
                CompositionTarget.Rendering += Tick;
            }
            from = progress;
            elapsed.Restart();
            Frame(progress);
        }

        void Tick(object sender, EventArgs args)
        {
            double t = elapsed.Elapsed.TotalMilliseconds;
            progress = from + (Opening ? t / 345 : -t / 285);
            if (progress <= 0 || progress >= 1) Finish();
            else Frame(progress);
        }

        public void CompleteOpen()
        {
            Opening = true;
            face.IsHitTestVisible = true;
            Finish();
        }

        void Finish()
        {
            elapsed.Stop();
            CompositionTarget.Rendering -= Tick;
            view.Visibility = Visibility.Hidden;
            texture.ImageSource = null;
            progress = Opening ? 1 : 0;
            face.Opacity = progress;
            if (!Opening) hidden();
        }
    }
}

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
        double progress, from, viewportHeight;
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
            viewportHeight = height;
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
            // Unfold from the edge facing the trigger. A trigger within the
            // panel expands in place so the mesh can never fold over itself.
            double w = face.Width, h = face.Height;
            double dx = Math.Max(-origin.X,origin.X-w);
            double dy = Math.Max(-origin.Y,origin.Y-h);
            bool sideways = dx > dy;
            bool reverse = sideways ? origin.X < 0 : origin.Y < 0;
            double length = sideways ? w : h, breadth = sideways ? h : w;
            double neck = sideways ? origin.Y : origin.X;
            neck = Math.Max(0,Math.Min(breadth,neck));
            double start = sideways || reverse ? length : Math.Min(viewportHeight,origin.Y);
            double top = start * Math.Pow(1 - p, 2.8);
            double bottom = start + (length - start) * Smooth((p - .27) / .73);
            double stretch = .40 * Math.Sin(Math.PI * p);
            Point3DCollection points;
            if (dx < 0 && dy < 0)
            {
                points = new Point3DCollection(mesh.TextureCoordinates.Count);
                double size = Smooth(p);
                foreach (Point uv in mesh.TextureCoordinates)
                    points.Add(new Point3D(origin.X*(1-size)+uv.X*w*size,-origin.Y*(1-size)-uv.Y*h*size,0));
            }
            else
            {
                int slices = sideways ? Columns : Rows;
                int steps = sideways ? Rows : Columns;
                var vertices = new Point3D[(Columns+1)*(Rows+1)];
                for (int i = 0; i <= slices; i++)
                {
                    double v = (double)(reverse ? slices-i : i) / slices;
                    double y = top + (bottom - top) * (v + stretch * v * (1 - v));
                    if (reverse) y = length-y;
                    double delay = .46 * Smooth(v);
                    double width = .035 + .965 * Smooth((p - delay) / .54);
                    double left = neck * (1 - width);
                    double step = breadth * width / steps;
                    for (int j = 0; j <= steps; j++)
                    {
                        double x = left + step*j;
                        if (sideways) vertices[j*(Columns+1)+i] = new Point3D(y,-x,0);
                        else vertices[i*(Columns+1)+j] = new Point3D(x,-y,0);
                    }
                }
                points = new Point3DCollection(vertices);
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

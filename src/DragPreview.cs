using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace FloatDesk
{
    // Keep the UniformGrid's layout fixed. Only the visuals move, so a tile sliding
    // under the cursor cannot change the insertion point or trigger another shift.
    internal sealed class DragPreview
    {
        readonly UniformGrid tiles;
        readonly Canvas layer;
        readonly Grid ghost;
        readonly TranslateTransform pointer = new TranslateTransform();
        readonly int from, count, columns, capacity;
        readonly double width, height, size;
        readonly bool animate;
        readonly Canvas gaps = new Canvas();
        int target = -2;
        public BitmapSource Icon { get; private set; }

        public DragPreview(UniformGrid tiles, Canvas layer, int from, int count, string name)
        {
            this.tiles = tiles;
            this.layer = layer;
            this.from = from;
            this.count = count;
            columns = tiles.Columns;
            capacity = columns * tiles.Rows;
            width = layer.ActualWidth / columns;
            height = layer.ActualHeight / tiles.Rows;
            size = Math.Max(12, Math.Min(66, Math.Min(width * .62, height * .76)));
            animate = SystemParameters.ClientAreaAnimation;
            tiles.IsHitTestVisible = false;
            layer.Children.Add(gaps);
            ghost = new Grid {
                Width = size, Height = size, Opacity = .82, RenderTransform = pointer,
                Effect = new DropShadowEffect { Color = Colors.Black, BlurRadius = 10, ShadowDepth = 4, Opacity = .48 }
            };
            ghost.Children.Add(new Border {
                Background = new SolidColorBrush(Color.FromRgb(70,89,130)), CornerRadius = new CornerRadius(size * .23),
                Child = new TextBlock { Text = String.IsNullOrEmpty(name) ? "+" : System.Globalization.StringInfo.GetNextTextElement(name),
                    Foreground = Brushes.White, FontSize = size * .46,
                    HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center }
            });
            if (count > 1)
                ghost.Children.Add(new Border {
                    HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                    Background = new SolidColorBrush(Color.FromRgb(24,104,200)), CornerRadius = new CornerRadius(10),
                    Margin = new Thickness(0,-6,-6,0), Padding = new Thickness(6,1,6,2),
                    Child = new TextBlock { Text = count.ToString(), Foreground = Brushes.White, FontSize = 12 }
                });
            layer.Children.Add(ghost);
        }

        public void SetIcon(BitmapSource bitmap)
        {
            if (bitmap == null) return;
            Icon = bitmap;
            var image = new Image { Source = bitmap, Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            ghost.Children.RemoveAt(0);
            ghost.Children.Insert(0, image);
        }

        Point Cell(int i) { return new Point((i % columns) * width, (i / columns) * height); }

        public void Move(Point pos, int to)
        {
            pointer.X = pos.X - size * .5;
            pointer.Y = pos.Y - size * .65;
            if (target == to) return;
            target = to;
            gaps.Children.Clear();
            if (to >= 0)
            {
                double inset = Math.Min(5, Math.Min(width,height) * .08);
                for (int i = to; i < Math.Min(to + count, capacity); i++)
                {
                    var gap = new Border {
                        Width = width - 2 * inset, Height = height - 2 * inset, CornerRadius = new CornerRadius(12),
                        BorderThickness = new Thickness(1.25), Opacity = .6
                    };
                    gap.SetResourceReference(Border.BackgroundProperty, "Chip");
                    gap.SetResourceReference(Border.BorderBrushProperty, "Accent");
                    Canvas.SetLeft(gap, Cell(i).X + inset);
                    Canvas.SetTop(gap, Cell(i).Y + inset);
                    gaps.Children.Add(gap);
                }
            }
            for (int i = 0; i < tiles.Children.Count; i++)
            {
                var tile = tiles.Children[i];
                int slot = i;
                if (to >= 0)
                {
                    if (from < 0 && i >= to) slot += count;
                    else if (from >= 0 && i > from && i <= to) slot--;
                    else if (i >= to && i < from) slot++;
                }
                bool visible = i != from && slot < capacity;
                tile.Opacity = visible ? 1 : 0;
                // Overflow belongs on the next page. Don't animate it back from
                // offscreen when the user changes their mind or cancels.
                Slide(tile, Offset(tile), visible ? Cell(slot) - Cell(i) : new Vector(), animate && visible);
            }
        }

        static Vector Offset(UIElement tile)
        {
            var matrix = tile.RenderTransform.Value;
            return new Vector(matrix.OffsetX, matrix.OffsetY);
        }

        // If the mouse is released mid-animation, continue from the current visual
        // positions when the shelf redraws in its final order.
        public Action Landing()
        {
            if (!animate || target < 0) return null;
            var positions = new Dictionary<Entry, Point>();
            for (int i = 0; i < tiles.Children.Count; i++)
            {
                var tile = (Button)tiles.Children[i];
                if (tile.Opacity != 0) positions[(Entry)tile.Tag] = Cell(i) + Offset(tile);
            }
            var origin = new Point(pointer.X + size * .5 - width / 2, pointer.Y + size * .5 - height / 2 + 10);
            return delegate {
                for (int i = 0; i < tiles.Children.Count; i++)
                {
                    var tile = (Button)tiles.Children[i];
                    Point start;
                    if (!positions.TryGetValue((Entry)tile.Tag, out start)) start = origin;
                    Slide(tile, start - Cell(i), new Vector(), true);
                }
            };
        }

        static void Slide(UIElement tile, Vector start, Vector end, bool animate)
        {
            if (start == end && !tile.RenderTransform.HasAnimatedProperties) return;
            var move = new TranslateTransform(end.X, end.Y);
            tile.RenderTransform = move;
            if (!animate || start == end) return;
            var slide = new DoubleAnimation { Duration = TimeSpan.FromMilliseconds(165),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop };
            slide.From = start.X;
            move.BeginAnimation(TranslateTransform.XProperty, slide);
            slide.From = start.Y;
            move.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        public void Clear()
        {
            layer.Children.Clear();
            tiles.IsHitTestVisible = true;
            foreach (UIElement tile in tiles.Children)
            {
                tile.Opacity = 1;
                Slide(tile, Offset(tile), new Vector(), animate);
            }
        }
    }
}

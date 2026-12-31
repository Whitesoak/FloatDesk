using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace FloatDesk
{
    internal sealed partial class SettingsWindow
    {
        PositionMap map;
        public PositionOptions PositionResult { get { return map.Options.Copy(); } }

        void SetupPosition(PositionOptions initial)
        {
            var screen = desk ?? Desktop.At(new Pixel(0,0));
            map = new PositionMap(screen,initial.Copy(),null);
            map.Changed = RefreshPosition;
            Get<Grid>("PositionPreview").Children.Add(map);
            Get<TextBlock>("ScreenSize").Text = screen.Screen.Width + " × " + screen.Screen.Height + " px";
            Get<Button>("PickTrigger").Click += delegate { PickPosition(true); };
            Get<Button>("PickPanel").Click += delegate { PickPosition(false); };
        }

        void SetPosition(PositionOptions value)
        {
            map.Options = value;
            RefreshPosition();
        }

        void RefreshPosition()
        {
            map.StylePreview = draft;
            var pos = map.Options;
            var origin = map.Desk.Screen;
            var trigger = pos.Origin(map.Desk);
            var panel = map.PanelBounds;
            int pad = map.Desk.Px(16);
            Get<TextBlock>("TriggerLocation").Text = pos.AtClock ? "右下角 · 日期下沿" :
                String.Format("中心  ({0}, {1}) px",trigger.X-origin.Left,trigger.Y-origin.Top);
            Get<TextBlock>("PanelLocation").Text = pos.PanelX == 1 && pos.PanelY == 1 ? "工作区右下角" :
                String.Format("左上角  ({0}, {1}) px",panel.Left+pad-origin.Left,panel.Top+pad-origin.Top);
            map.InvalidateVisual();
        }

        void PickPosition(bool trigger)
        {
            var screen = map.Desk;
            var area = screen.Screen;
            var picker = new PositionMap(screen,PositionResult,trigger) { StylePreview = draft };
            var tip = new Border {
                Child = new TextBlock { Text = (trigger ? "定位触发区域" : "定位面板") +
                    "    ·    单击或拖动，松开确定    ·    Esc 取消", FontSize=15, Foreground=Brushes.White },
                IsHitTestVisible=false, HorizontalAlignment=HorizontalAlignment.Center,
                VerticalAlignment=VerticalAlignment.Top, Margin=new Thickness(18),
                Padding=new Thickness(20,12,20,12), CornerRadius=new CornerRadius(12),
                Background=new SolidColorBrush(Color.FromArgb(242,22,33,53))
            };
            var layer = new Grid();
            layer.Children.Add(picker);
            layer.Children.Add(tip);
            var overlay = new Window {
                Title="FloatDesk · 桌面定位", Owner=this, WindowStyle=WindowStyle.None, ShowInTaskbar=false,
                AllowsTransparency=true, Topmost=true, Background=new SolidColorBrush(Color.FromArgb(91,8,15,31)),
                ResizeMode=ResizeMode.NoResize, Content=layer, Width=area.Width/screen.Scale, Height=area.Height/screen.Scale
            };
            overlay.SourceInitialized += delegate {
                Desktop.Move(new WindowInteropHelper(overlay).Handle,area.Left,area.Top,area.Width,area.Height);
            };
            picker.Confirmed = delegate { overlay.DialogResult = true; };
            overlay.MouseMove += (s,e) => tip.VerticalAlignment = e.GetPosition(layer).Y < 100 ?
                VerticalAlignment.Bottom : VerticalAlignment.Top;
            overlay.PreviewKeyDown += (s,e) => { if (e.Key == Key.Escape) overlay.Close(); };
            overlay.MouseRightButtonDown += delegate { overlay.Close(); };
            // Closing a WPF dialog also deactivates it before IsVisible changes.
            // Wait for that close to finish before handling an actual focus loss.
            overlay.Deactivated += delegate {
                overlay.Dispatcher.BeginInvoke(new Action(delegate {
                    if (overlay.IsVisible && !overlay.IsActive) overlay.Close();
                }));
            };
            // Keep the modal owner alive but out of the way of the real-size ghosts.
            double opacity = Owner == null ? 1 : Owner.Opacity;
            Opacity = 0;
            if (Owner != null) Owner.Opacity = 0;
            try
            {
                if (overlay.ShowDialog() == true) SetPosition(picker.Options);
            }
            finally
            {
                if (Owner != null) Owner.Opacity = opacity;
                Opacity = 1;
            }
        }
    }

    // The miniature and the desktop overlay share physical screen coordinates.
    // Only the miniature enlarges the trigger handle to make it easy to grab.
    internal sealed class PositionMap : FrameworkElement
    {
        internal readonly Desktop Desk;
        internal PositionOptions Options;
        internal Appearance StylePreview;
        internal Action Changed, Confirmed;
        readonly bool? pickTrigger;
        bool movingTrigger;
        Vector offset;

        internal PositionMap(Desktop screen, PositionOptions options, bool? pickTrigger)
        {
            Desk = screen;
            Options = options;
            this.pickTrigger = pickTrigger;
            ClipToBounds = true;
            Cursor = pickTrigger.HasValue ? Cursors.Cross : Cursors.Arrow;
        }

        internal Box PanelBounds
        {
            get
            {
                var layout = new PanelLayout(StylePreview,Desk);
                return Options.Panel(Desk,layout.Width+32,layout.Height+32);
            }
        }

        double Ratio { get { return Math.Min(ActualWidth/Desk.Screen.Width,ActualHeight/Desk.Screen.Height); } }
        Rect Project(Box b)
        {
            double r = Ratio;
            var full = Desk.Screen;
            return new Rect((ActualWidth-full.Width*r)/2+(b.Left-full.Left)*r,
                (ActualHeight-full.Height*r)/2+(b.Top-full.Top)*r,b.Width*r,b.Height*r);
        }

        Rect TriggerHandle()
        {
            var bounds = Project(Desk.Screen);
            var rect = Project(Options.Trigger(Desk));
            if (pickTrigger.HasValue) return rect;
            double w = Math.Max(24,rect.Width), h = Math.Max(10,rect.Height);
            return new Rect(Math.Max(bounds.Left,Math.Min(bounds.Right-w,rect.Left+(rect.Width-w)/2)),
                Math.Max(bounds.Top,Math.Min(bounds.Bottom-h,rect.Top+(rect.Height-h)/2)),w,h);
        }

        bool? Hit(Point point)
        {
            if (pickTrigger.HasValue) return pickTrigger;
            var handle = TriggerHandle();
            handle.Inflate(4,4);
            if (handle.Contains(point)) return true;
            if (Project(PanelBounds).Contains(point)) return false;
            return null;
        }

        internal bool Begin(Point point)
        {
            var target = Hit(point);
            if (!target.HasValue || Ratio <= 0) return false;
            movingTrigger = target.Value;
            Rect item = Project(movingTrigger ? Options.Trigger(Desk) : PanelBounds);
            offset = point-item.TopLeft;
            if (pickTrigger.HasValue && !item.Contains(point))
            {
                offset = new Vector(item.Width/2,item.Height/2);
                Drag(point);
            }
            return true;
        }

        internal void Drag(Point point)
        {
            if (Ratio <= 0) return;
            Vector delta = point - Project(Desk.Screen).TopLeft - offset;
            Options.Move(movingTrigger,Desk,PanelBounds,Desk.Screen.Left+delta.X/Ratio,Desk.Screen.Top+delta.Y/Ratio);
            InvalidateVisual();
            if (Changed != null) Changed();
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            if (!Begin(e.GetPosition(this))) return;
            CaptureMouse();
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            Point point = e.GetPosition(this);
            if (IsMouseCaptured && e.LeftButton == MouseButtonState.Pressed) Drag(point);
            Cursor = IsMouseCaptured || Hit(point).HasValue && !pickTrigger.HasValue ? Cursors.SizeAll :
                pickTrigger.HasValue ? Cursors.Cross : Cursors.Arrow;
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            Drag(e.GetPosition(this));
            ReleaseMouseCapture();
            e.Handled = true;
            if (Confirmed != null) Confirmed();
        }

        static SolidColorBrush Tint(byte a,byte r,byte g,byte b)
        {
            return new SolidColorBrush(Color.FromArgb(a,r,g,b));
        }

        protected override void OnRender(DrawingContext dc)
        {
            if (StylePreview == null || Ratio <= 0) return;
            bool full = pickTrigger.HasValue;
            dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
            if (!full)
            {
                dc.DrawRectangle(Tint(255,17,26,44),null,Project(Desk.Screen));
                Rect work = Project(Desk.Work);
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(34,65,97),Color.FromRgb(55,49,92),35),null,work);
                var grid = new Pen(Tint(29,199,219,255),1) { DashStyle=DashStyles.Dash };
                for (int i=1;i<3;i++)
                {
                    double x = work.X+work.Width*i/3, y = work.Y+work.Height*i/3;
                    dc.DrawLine(grid,new Point(x,work.Top),new Point(x,work.Bottom));
                    dc.DrawLine(grid,new Point(work.Left,y),new Point(work.Right,y));
                }
            }
            var panel = Project(PanelBounds);
            double inset = Desk.Px(16)*Ratio;
            panel.Inflate(-inset,-inset);
            if (!panel.IsEmpty)
            {
                dc.PushOpacity(pickTrigger == true ? .52 : 1);
                double radius = Math.Min(Math.Min(panel.Width,panel.Height)/5,full ? 23 : 6);
                dc.DrawRoundedRectangle(Tint(145,84,132,218),new Pen(Tint(255,192,215,255),full ? 2 : 1.5),
                    panel,radius,radius);
                double header = Math.Min(panel.Height*.23,full ? 54 : 14);
                double margin = Math.Min(header*.65,panel.Width*.1);
                var ink = Tint(195,229,240,255);
                dc.DrawRoundedRectangle(ink,null,new Rect(panel.Left+margin,panel.Top+header*.43,
                    panel.Width*.24,header*.22),header*.1,header*.1);
                double stepX = (panel.Width-2*margin)/StylePreview.Columns;
                double stepY = (panel.Height-header-margin)/StylePreview.Rows;
                double icon = Math.Min(stepX,stepY)*.56;
                for (int row=0; row<StylePreview.Rows; row++)
                    for (int column=0; column<StylePreview.Columns; column++)
                        dc.DrawRoundedRectangle(ink,null,new Rect(panel.Left+margin+(column+.5)*stepX-icon/2,
                            panel.Top+header+(row+.5)*stepY-icon/2,icon,icon),icon*.24,icon*.24);
                dc.Pop();
            }
            var mint = Tint(255,146,255,225);
            var hot = TriggerHandle();
            if (full && Options.AtClock)
            {
                dc.DrawRectangle(mint,null,Project(Desk.DateArea));
                dc.DrawRectangle(mint,null,Project(Desk.CornerArea));
            }
            else
            {
                dc.DrawRoundedRectangle(Tint(215,20,151,135),new Pen(mint,2),hot,4,4);
                dc.DrawLine(new Pen(mint,2),new Point(hot.Left+hot.Width*.28,hot.Top+hot.Height/2),
                    new Point(hot.Right-hot.Width*.28,hot.Top+hot.Height/2));
            }
        }
    }
}

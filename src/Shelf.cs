using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace FloatDesk
{
    internal sealed class Shelf
    {
        int PageSize { get { return tiles.Rows * tiles.Columns; } }
        public int FirstVisible { get { return page * PageSize; } }
        readonly Library data;
        readonly UniformGrid tiles;
        readonly Canvas dragLayer;
        DragPreview preview;
        string[] incoming;
        bool leaving, returnToHistory;
        readonly Func<int, CancellationToken, List<Entry>> readHistory;
        CancellationTokenSource history;
        readonly Dictionary<Guid, BitmapSource> cache = new Dictionary<Guid, BitmapSource>();
        readonly BlockingCollection<Action> iconQueue = new BlockingCollection<Action>();
        int page, wheelDelta, lastWheel;
        Entry dragging;
        Button pressed;
        Point down;
        public readonly Grid Host, Face;
        public readonly Glass Glass;
        public Action Collapse, Configure, Help, ToggleGame;
        public bool Busy { get; private set; }

        T Get<T>(string name) where T : class { return (T)Host.FindName(name); }

        public Shelf(Library data, Func<int, CancellationToken, List<Entry>> readHistory = null)
        {
            this.data = data;
            this.readHistory = readHistory ?? RecentItems.Load;
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Panel.xaml"))
                Host = (Grid)XamlReader.Load(stream);
            Face = Get<Grid>("Face");
            Glass = new Glass(Host);
            tiles = Get<UniformGrid>("Tiles");
            dragLayer = Get<Canvas>("DragLayer");
            Get<Button>("Settings").Click += delegate { Dialog(Configure); };
            Get<Button>("History").Click += delegate {
                if (history == null) ShowHistory();
                else ExitHistory();
            };
            Get<Button>("Help").Click += delegate { Dialog(Help); };
            Get<Button>("GameMode").Click += delegate { if (ToggleGame != null) ToggleGame(); };
            Get<Button>("Minimize").Click += delegate { if (Collapse != null) Collapse(); };
            Get<Button>("Add").Click += delegate { Browse(); };
            Get<Button>("Browse").Click += delegate { Browse(); };
            Host.PreviewMouseWheel += Scroll;
            Host.AllowDrop = true;
            Host.PreviewDragEnter += Over;
            Host.PreviewDragOver += Over;
            Host.PreviewDrop += Drop;
            Host.PreviewDragLeave += Leave;
            Host.IsVisibleChanged += delegate { if (!Host.IsVisible) EndPreview(false); };
            var worker = new Thread(delegate() {
                foreach (var load in iconQueue.GetConsumingEnumerable()) load();
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
            tiles.Rows = data.Style.Rows;
            tiles.Columns = data.Style.Columns;
            Glass.Apply(data.Style,null);
            Draw();
        }

        public void ShowUpdate(ReleaseInfo release)
        {
            Get<FrameworkElement>("UpdateDot").Visibility = release == null ? Visibility.Collapsed : Visibility.Visible;
            Get<Button>("Help").ToolTip = release == null ? "使用帮助与更新" : "发现新版 " + release.Tag + "，点击查看";
        }

        public void ShowGameMode(bool enabled, bool automatic)
        {
            var button = Get<Button>("GameMode");
            var glyph = Get<Grid>("GameGlyph");
            button.ToolTip = automatic ? "游戏模式已自动开启，点击本次关闭" :
                enabled ? "关闭游戏模式" : "开启游戏模式";
            System.Windows.Automation.AutomationProperties.SetItemStatus(button,enabled ? "已开启" : "已关闭");
            glyph.Opacity = enabled ? 1 : .48;
            glyph.Effect = enabled ? new System.Windows.Media.Effects.DropShadowEffect {
                BlurRadius=7, ShadowDepth=0, Color=Color.FromRgb(42,255,215), Opacity=1 } : null;
            Get<Border>("GameLight").Background = enabled ?
                new SolidColorBrush(Color.FromArgb(220,8,68,75)) : Brushes.Transparent;
            if (enabled) button.Foreground = new SolidColorBrush(Color.FromRgb(172,255,235));
            else button.ClearValue(Button.ForegroundProperty);
        }

        public void Dialog(Action show)
        {
            if (Busy || show == null) return;
            Busy = true;
            try { Try(show); }
            finally { Busy = false; }
        }

        public void ApplyStyle(Appearance style, Desktop desk, int anchor)
        {
            int next = anchor / (style.Columns * style.Rows);
            if (tiles.Rows != style.Rows || tiles.Columns != style.Columns || page != next)
            {
                tiles.Rows = style.Rows;
                tiles.Columns = style.Columns;
                page = next;
                if (history == null) Draw();
                else ShowHistory();
            }
            Glass.Apply(style,desk);
        }

        public void Try(Action task)
        {
            try { task(); }
            catch (Exception e)
            {
                bool wasBusy = Busy;
                Busy = true;
                try { MessageBox.Show(Window.GetWindow(Host), e.Message, "FloatDesk", MessageBoxButton.OK, MessageBoxImage.Warning); }
                finally { Busy = wasBusy; }
            }
        }

        public void Browse(Window owner = null)
        {
            bool wasBusy = Busy;
            Busy = true;
            try
            {
                var picker = new Microsoft.Win32.OpenFileDialog { Title = "添加到 FloatDesk",
                    DereferenceLinks = false, Multiselect = true, Filter = "所有文件|*.*" };
                if (picker.ShowDialog(owner ?? Window.GetWindow(Host)) == true) Import(picker.FileNames);
            }
            finally { Busy = wasBusy; }
        }

        public void Import(string[] files)
        {
            Try(() => Insert(files, -1));
        }

        void Insert(string[] files, int index, BitmapSource firstIcon = null, string firstPath = null)
        {
            int added = data.Add(files, index);
            if (added > 0)
            {
                page = (index < 0 ? data.Items.Count - 1 : index) / PageSize;
                var first = data.Items[index < 0 ? data.Items.Count - added : index];
                if (firstIcon != null && first.Source == firstPath) cache[first.Id] = firstIcon;
            }
            CancelHistory();
            Draw();
        }

        void Scroll(object sender, MouseWheelEventArgs e)
        {
            if (Busy || preview != null || e.Delta == 0) return;
            e.Handled = true;
            if (history != null || data.Items.Count <= PageSize) return;
            // Precision wheels can send multiple fractions of one detent.
            int now = Environment.TickCount;
            if (unchecked((uint)(now - lastWheel)) > 400 || Math.Sign(e.Delta) != Math.Sign(wheelDelta))
                wheelDelta = 0;
            lastWheel = now;
            wheelDelta += e.Delta;
            if (Math.Abs(wheelDelta) < Mouse.MouseWheelDeltaForOneLine) return;
            int next = page - Math.Sign(wheelDelta);
            wheelDelta = 0;
            if (next < 0 || next * PageSize >= data.Items.Count) return;
            page = next;
            Draw();
        }

        void CancelHistory()
        {
            if (history == null) return;
            history.Cancel();
            history.Dispose();
            history = null;
        }

        public void ExitHistory()
        {
            if (history == null) return;
            CancelHistory();
            Draw();
        }

        void ShowHistory()
        {
            CancelHistory();
            history = new CancellationTokenSource();
            var cancel = history.Token;
            int capacity = PageSize;
            Display(null, status: "正在读取历史记录…");
            // The shell icon worker already runs in an STA. Ignore late results after
            // a toggle, dismissal or a change to the grid capacity.
            iconQueue.Add(delegate {
                if (cancel.IsCancellationRequested) return;
                List<Entry> items;
                try { items = readHistory(capacity, cancel); }
                catch (Exception) { items = null; }
                Host.Dispatcher.BeginInvoke(new Action(delegate {
                    if (cancel.IsCancellationRequested) return;
                    if (items == null)
                        Display(null, status: "无法读取历史记录", hint: "请稍后重新打开历史记录");
                    else if (items.Count == 0)
                        Display(null, status: "暂无最近打开的项目", hint: "Windows 记录的本地文件和文件夹会显示在这里");
                    else
                        Display(items);
                }));
            });
        }

        void Draw()
        {
            int count = data.Items.Count;
            int pages = Math.Max(1, (count + PageSize - 1) / PageSize);
            page = Math.Min(page, pages - 1);
            Display(count == 0 ? null : data.Items.Skip(FirstVisible).Take(PageSize),
                pages > 1 ? (page + 1) + " / " + pages : "");
        }

        void Display(IEnumerable<Entry> items, string badge = "", string status = "", string hint = "")
        {
            bool empty = items == null, recent = history != null;
            var button = Get<Button>("History");
            button.ToolTip = recent ? "返回快捷方式" : "历史记录 · 最近打开的文件和文件夹";
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, recent ? "已打开" : "已关闭");
            if (recent)
            {
                button.SetResourceReference(Button.ForegroundProperty, "Accent");
                button.SetResourceReference(Button.BackgroundProperty, "Hover");
            }
            else
            {
                button.ClearValue(Button.ForegroundProperty);
                button.ClearValue(Button.BackgroundProperty);
            }
            Get<Grid>("Empty").Visibility = empty && !recent ? Visibility.Visible : Visibility.Collapsed;
            Get<Viewbox>("HistoryMessage").Visibility = empty && recent ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("HistoryStatus").Text = status;
            Get<TextBlock>("HistoryHint").Text = hint;
            Get<Border>("Badge").Visibility = badge.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            Get<Grid>("Shelf").Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
            Get<TextBlock>("Count").Text = badge;
            wheelDelta = 0;
            pressed = null;
            tiles.Children.Clear();
            if (empty) return;
            foreach (var item in items) tiles.Children.Add(Tile(item));
        }

        Button Tile(Entry item)
        {
            var stack = new StackPanel();
            var icon = new Grid { Width = 46, Height = 46, RenderTransformOrigin = new Point(.5,.5) };
            var scale = new ScaleTransform();
            icon.RenderTransform = scale;
            icon.Children.Add(new Border { Background = new SolidColorBrush(Color.FromRgb(70,89,130)), CornerRadius = new CornerRadius(12),
                Child = new TextBlock { Text = System.Globalization.StringInfo.GetNextTextElement(item.Name),
                    FontSize = 21, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } });
            LoadIcon(item, icon);
            stack.Children.Add(icon);
            stack.Children.Add(new TextBlock { Text = item.Name, Width = 85, TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Margin = new Thickness(0,7,0,0) });
            var fit = new Viewbox { Child = stack, MaxWidth = 110, MaxHeight = 94, Stretch = Stretch.Uniform };
            var button = new Button { Content = fit, Style = (Style)Host.Resources["Action"], Tag = item,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Stretch,
                ToolTip = item.Name + Environment.NewLine + item.Source, Padding = new Thickness(0), Margin = new Thickness(0) };
            button.MouseEnter += delegate { Zoom(scale, 1.12); };
            button.MouseLeave += delegate { Zoom(scale, 1); };
            button.Click += delegate { Try(() => Launch(item)); };
            if (history != null) return button;
            button.ContextMenu = Menu(item);
            button.PreviewMouseLeftButtonDown += (s,e) => { pressed = button; down = e.GetPosition(Host); };
            button.PreviewMouseLeftButtonUp += (s,e) => pressed = null;
            button.PreviewMouseMove += (s,e) => {
                if (pressed != button || e.LeftButton != MouseButtonState.Pressed) return;
                Vector delta = e.GetPosition(Host) - down;
                if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance &&
                    Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
                pressed = null;
                button.ReleaseMouseCapture();
                Drag(item, () => DragDrop.DoDragDrop(button, new DataObject("FloatDesk.Entry", item.Id.ToString()), DragDropEffects.Move));
            };
            return button;
        }

        internal void Drag(Entry item, Action run)
        {
            dragging = item;
            Busy = true;
            try { run(); }
            finally { EndPreview(false); dragging = null; Busy = false; }
        }

        void LoadIcon(Entry item, Grid target)
        {
            Action<BitmapSource> show = bitmap => {
                if (bitmap == null) return;
                var image = new Image { Source = bitmap, Stretch = Stretch.Uniform };
                RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
                target.Children.Clear();
                target.Children.Add(image);
            };
            BitmapSource cached;
            if (cache.TryGetValue(item.Id, out cached)) { show(cached); return; }
            string path = data.Target(item);
            var cancel = history == null ? CancellationToken.None : history.Token;
            iconQueue.Add(delegate {
                if (cancel.IsCancellationRequested) return;
                BitmapSource bitmap;
                try { bitmap = Desktop.Icon(path); }
                catch (Exception) { return; } // Keep the letter tile if a shell extension fails.
                Host.Dispatcher.BeginInvoke(new Action(delegate {
                    if (cancel.IsCancellationRequested) return;
                    if (!cancel.CanBeCanceled && data.Items.Contains(item)) cache[item.Id] = bitmap;
                    show(bitmap);
                }));
            });
        }

        static void Zoom(ScaleTransform scale, double value)
        {
            var animation = new DoubleAnimation(value, TimeSpan.FromMilliseconds(135)) {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, animation);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, animation);
        }

        ContextMenu Menu(Entry item)
        {
            var menu = new ContextMenu();
            menu.Opened += delegate { Busy = true; };
            menu.Closed += delegate { Busy = false; };
            var launch = new MenuItem { Header = "打开" };
            launch.Click += delegate { Try(() => Launch(item)); };
            var first = new MenuItem { Header = "移到最前", IsEnabled = data.Items[0] != item };
            first.Click += delegate { Try(delegate { data.Move(item,0); page = 0; Draw(); }); };
            var remove = new MenuItem { Header = "从面板移除" };
            remove.Click += delegate { Try(delegate { data.Remove(item); cache.Remove(item.Id); Draw(); }); };
            menu.Items.Add(launch);
            menu.Items.Add(first);
            menu.Items.Add(new Separator());
            menu.Items.Add(remove);
            return menu;
        }

        void Launch(Entry item)
        {
            string path = data.Target(item);
            if (!File.Exists(path) && !Directory.Exists(path))
                throw new FileNotFoundException((history == null ? "文件已移动或删除，请重新添加。" :
                    "项目已移动或删除，请重新打开历史记录。") + "\n" + item.Source);
            var info = new ProcessStartInfo(path) { UseShellExecute = true };
            if (!item.IsShortcut && File.Exists(path)) info.WorkingDirectory = Path.GetDirectoryName(path);
            using (Process.Start(info)) { }
            if (Collapse != null) Collapse();
        }

        internal int DropIndex(Point pos, bool insert = false)
        {
            int columns = tiles.Columns, rows = tiles.Rows;
            double width = dragLayer.ActualWidth, height = dragLayer.ActualHeight;
            if (pos.X < 0 || pos.Y < 0 || pos.X >= width || pos.Y >= height) return -1;
            int col = (int)(columns * pos.X / width);
            int row = (int)(rows * pos.Y / height);
            return Math.Min(data.Items.Count - (insert ? 0 : 1), FirstVisible + columns * row + col);
        }

        void Leave(object sender, DragEventArgs e)
        {
            // WPF also sends leave/enter pairs when a child changes under the pointer.
            leaving = true;
            Host.Dispatcher.BeginInvoke(new Action(delegate { if (leaving) EndPreview(true); }));
        }

        void EndPreview(bool cancelled)
        {
            leaving = false;
            incoming = null;
            if (preview != null)
            {
                preview.Clear();
                preview = null;
                Get<Grid>("Empty").Opacity = 1;
                Get<Border>("DropGuide").Visibility = Visibility.Collapsed;
            }
            if (returnToHistory && cancelled) ShowHistory();
            returnToHistory = false;
        }

        void BeginPreview()
        {
            bool external = dragging == null;
            if (external && history != null)
            {
                returnToHistory = true;
                ExitHistory();
            }
            int from = external ? -1 : data.Items.IndexOf(dragging) - FirstVisible;
            string name = external ? Path.GetFileName(incoming[0]) : dragging.Name;
            preview = new DragPreview(tiles, dragLayer, from, external ? incoming.Length : 1, name);
            Get<Grid>("Empty").Opacity = 0;
            if (external) Get<Border>("DropGuide").Visibility = Visibility.Visible;
            BitmapSource icon;
            if (!external && cache.TryGetValue(dragging.Id, out icon)) { preview.SetIcon(icon); return; }
            string path = external ? incoming[0] : data.Target(dragging);
            var current = preview;
            iconQueue.Add(delegate {
                BitmapSource image;
                try { image = Desktop.Icon(path); }
                catch (Exception) { return; }
                Host.Dispatcher.BeginInvoke(new Action(delegate {
                    if (preview == current) current.SetIcon(image);
                }));
            });
        }

        void Over(object sender, DragEventArgs e)
        {
            leaving = false;
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            bool external = dragging == null;
            if (external && incoming == null)
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
                try
                {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files == null) return;
                    incoming = data.NewPaths(files).ToArray();
                }
                catch (Exception) { return; }
            }
            if (external && incoming.Length == 0) return;
            Point pos = e.GetPosition(dragLayer);
            if (preview == null) BeginPreview();
            int index = DropIndex(pos, external);
            preview.Move(pos, index < 0 ? -1 : index - FirstVisible);
            if (external) e.Effects = DragDropEffects.Copy;
            else if (index >= 0) e.Effects = DragDropEffects.Move;
        }

        void Drop(object sender, DragEventArgs e)
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None;
            bool external = dragging == null;
            int index = DropIndex(e.GetPosition(dragLayer), external);
            var land = preview == null || index < 0 ? null : preview.Landing();
            var firstIcon = preview == null ? null : preview.Icon;
            string firstPath = incoming == null ? null : incoming.FirstOrDefault();
            EndPreview(false);
            if (!external)
            {
                if (index < 0) return;
                Try(delegate {
                    data.Move(dragging, index);
                    Draw();
                    if (land != null) land();
                    e.Effects = DragDropEffects.Move;
                });
            }
            else if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                Try(delegate {
                    var files = e.Data.GetData(DataFormats.FileDrop) as string[];
                    if (files == null || files.Length == 0) return;
                    Insert(files, index, firstIcon, firstPath);
                    if (land != null) land();
                    e.Effects = DragDropEffects.Copy;
                });
            }
        }
    }
}

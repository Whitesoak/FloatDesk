using System;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Shapes;
using Forms = System.Windows.Forms;

namespace FloatDesk
{
    internal sealed partial class SettingsWindow : Window, Forms.IWin32Window
    {
        readonly Grid content;
        readonly Action<Appearance> preview;
        readonly Desktop desk;
        readonly TextBox widthBox, heightBox, columns, rows;
        readonly TextBlock summary;
        readonly UniformGrid swatches;
        readonly Slider scale, transparency, frost;
        readonly Button hex;
        readonly string[] colors = { "#1C2942", "#17191F", "#005D61", "#3259A1", "#633F91", "#A34563", "#E5EEF9" };
        readonly string[] names = { "午夜蓝", "石墨黑", "松石青", "海蓝", "鸢尾紫", "玫瑰", "冰白" };
        Appearance draft;
        bool updating;
        public Appearance Result { get { return draft.Copy(); } }
        IntPtr Forms.IWin32Window.Handle { get { return new WindowInteropHelper(this).Handle; } }

        T Get<T>(string name) where T : class { return (T)content.FindName(name); }

        const int DialogWidth = 396, DialogHeight = 586, HelpHeight = 666;

        public SettingsWindow(Desktop desk, Appearance initial = null, Action<Appearance> preview = null,
            GameOptions game = null, UpdateMonitor updates = null, GeneralSettings general = null,
            PositionOptions position = null)
        {
            this.desk = desk;
            this.preview = preview;
            Title = "FloatDesk · 设置";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            Width = DialogWidth;
            Height = DialogHeight;
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Settings.xaml"))
                Content = content = (Grid)XamlReader.Load(s);
            Get<TextBlock>("TitleArea").MouseLeftButtonDown += (s,e) => DragMove();
            Get<Button>("CloseButton").Click += delegate { Close(); };
            PreviewKeyDown += (s,e) => { if (e.Key == Key.Escape) Close(); };
            if (initial == null)
            {
                Title = "FloatDesk · 使用帮助";
                Height = HelpHeight;
                Get<TextBlock>("TitleArea").Text = "使用帮助";
                Get<Border>("Sections").Visibility = Visibility.Collapsed;
                Get<StackPanel>("Editor").Visibility = Visibility.Collapsed;
                Get<StackPanel>("HelpBody").Visibility = Visibility.Visible;
                Get<Button>("Reset").Visibility = Visibility.Collapsed;
                Get<Button>("Cancel").Visibility = Visibility.Collapsed;
                var done = Get<Button>("Save");
                done.Content = "知道了";
                done.Click += delegate { Close(); };
                SetupUpdates(updates);
                return;
            }
            summary = Get<TextBlock>("Summary");
            widthBox = Get<TextBox>("WidthPx");
            heightBox = Get<TextBox>("HeightPx");
            columns = Get<TextBox>("Columns");
            rows = Get<TextBox>("Rows");
            foreach (var box in new[] { widthBox,heightBox,columns,rows })
            {
                box.TextChanged += delegate { Update(); };
                box.PreviewKeyDown += (s,e) => {
                    if (e.Key != Key.Up && e.Key != Key.Down) return;
                    Step((TextBox)s,e.Key == Key.Up ? 1 : -1);
                    e.Handled = true;
                };
            }
            content.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(StepClick));
            scale = Get<Slider>("Scale");
            transparency = Get<Slider>("Transparency");
            frost = Get<Slider>("Frost");
            hex = Get<Button>("Hex");
            swatches = Get<UniformGrid>("Swatches");
            for (int i = 0; i <= colors.Length; i++) AddSwatch(i);
            hex.Click += delegate { Pick(); };
            Get<RadioButton>("AppearanceTab").Checked += delegate { SelectSection("Editor"); };
            Get<RadioButton>("GeneralTab").Checked += delegate { SelectSection("GeneralEditor"); };
            Get<RadioButton>("PositionTab").Checked += delegate {
                SelectSection("PositionEditor");
                RefreshPosition();
            };
            Get<RadioButton>("GameTab").Checked += delegate { SelectSection("GameEditor"); };
            SetupGeneral(general ?? new GeneralSettings());
            SetupPosition(position ?? new PositionOptions());
            SetupGame(game ?? new GameOptions());
            Get<Button>("Reset").Click += delegate {
                if (Get<RadioButton>("GameTab").IsChecked == true) SetGame(new GameOptions());
                else if (Get<RadioButton>("GeneralTab").IsChecked == true) SetGeneral(new GeneralSettings());
                else if (Get<RadioButton>("PositionTab").IsChecked == true) SetPosition(new PositionOptions());
                else Set(new Appearance());
            };
            Get<Button>("Cancel").Click += delegate { Close(); };
            RoutedEventHandler save = delegate {
                if (gameDraft.Trigger == GameTrigger.Programs) AddTypedProgram();
                DialogResult = true;
            };
            Get<Button>("Save").Click += save;
            Get<Button>("ReturnToPanel").Click += save;
            scale.ValueChanged += delegate { Update(); };
            transparency.ValueChanged += delegate { Update(); };
            frost.ValueChanged += delegate { Update(); };
            Set(initial.Copy());
        }

        void SelectSection(string name)
        {
            foreach (string section in new[] { "Editor", "GeneralEditor", "PositionEditor", "GameEditor" })
                Get<StackPanel>(section).Visibility = section == name ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("Body").ScrollToTop();
        }

        public void Locate(Desktop desk)
        {
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            double height = Math.Min(Height,desk.Work.Height/desk.Scale);
            double width = Math.Min(DialogWidth,desk.Work.Width/desk.Scale);
            Box bounds;
            if (Owner == null || !Desktop.GetWindowRect(new WindowInteropHelper(Owner).Handle,out bounds))
                bounds = new Box { Left = desk.Work.Right-desk.Px(424), Right = desk.Work.Right, Bottom = desk.Work.Bottom };
            int x = bounds.Left - desk.Px(width);
            if (x < desk.Work.Left && desk.Work.Right-bounds.Right > bounds.Left-desk.Work.Left)
                x = bounds.Right;
            x = Math.Max(desk.Work.Left,Math.Min(x,desk.Work.Right-desk.Px(width)));
            int y = Math.Max(desk.Work.Top, Math.Min(bounds.Bottom,desk.Work.Bottom)-desk.Px(height+4));
            Desktop.Move(hwnd,x,y,desk.Px(width),desk.Px(height));
            Width = width;
            Height = height;
        }

        void StepClick(object sender, RoutedEventArgs e)
        {
            var button = e.OriginalSource as RepeatButton;
            if (button == null) return;
            var box = button.TemplatedParent as TextBox;
            if (box != null) Step(box, (string)button.Tag == "1" ? 1 : -1);
        }

        int Minimum(TextBox box)
        {
            return box == widthBox ? Appearance.MinWidth : box == heightBox ? Appearance.MinHeight : 1;
        }

        int Maximum(TextBox box)
        {
            return box == widthBox || box == heightBox ? Appearance.MaxPixels : Appearance.MaxCount;
        }

        void Step(TextBox box, int delta)
        {
            int value;
            if (!int.TryParse(box.Text,out value)) value = Minimum(box);
            box.Text = Math.Max(Minimum(box), Math.Min(Maximum(box), value+delta)).ToString();
            box.CaretIndex = box.Text.Length;
        }

        void AddSwatch(int index)
        {
            bool custom = index == colors.Length;
            Brush fill;
            if (custom)
            {
                var gradient = new LinearGradientBrush { StartPoint = new Point(.1,.1), EndPoint = new Point(.9,.9) };
                gradient.GradientStops.Add(new GradientStop(Color.FromRgb(72,205,187),0));
                gradient.GradientStops.Add(new GradientStop(Color.FromRgb(136,115,240),.5));
                gradient.GradientStops.Add(new GradientStop(Color.FromRgb(253,137,154),1));
                fill = gradient;
            }
            else fill = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[index]));
            var disc = new Grid { Width = 26, Height = 26 };
            disc.Children.Add(new Ellipse { Fill = fill, Stroke = new SolidColorBrush(Color.FromArgb(103,255,255,255)) });
            if (custom) disc.Children.Add(new Path { Data = Geometry.Parse("M 7,13 H 19 M 13,7 V 19"),
                Stroke = Brushes.White, StrokeThickness = 1.7 });
            var ring = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(18),
                BorderThickness = new Thickness(2), Child = disc };
            var button = new Button { Padding = new Thickness(0), Content = ring, ToolTip = custom ? "自定义颜色" : names[index] };
            button.Click += delegate {
                if (custom) Pick();
                else { draft.Tint = colors[index]; Update(); }
            };
            swatches.Children.Add(button);
        }

        void Pick()
        {
            using (var dialog = new Forms.ColorDialog { FullOpen = true, AnyColor = true,
                Color = System.Drawing.ColorTranslator.FromHtml(draft.Tint) })
            {
                if (dialog.ShowDialog(this) != Forms.DialogResult.OK) return;
                draft.Tint = String.Format("#{0:X2}{1:X2}{2:X2}", dialog.Color.R, dialog.Color.G, dialog.Color.B);
                Update();
            }
        }

        void Set(Appearance style)
        {
            updating = true;
            draft = style;
            var layout = new PanelLayout(style,desk);
            widthBox.Text = layout.BaseWidth.ToString();
            heightBox.Text = layout.BaseHeight.ToString();
            columns.Text = style.Columns.ToString();
            rows.Text = style.Rows.ToString();
            scale.Value = draft.Size;
            transparency.Value = draft.Transparency;
            frost.Value = draft.Frost;
            updating = false;
            Update();
        }

        void Update()
        {
            if (updating) return;
            draft.Size = (int)Math.Round(scale.Value);
            draft.Transparency = (int)Math.Round(transparency.Value);
            draft.Frost = (int)Math.Round(frost.Value);
            Get<TextBlock>("ScaleValue").Text = draft.Size + "%";
            Get<TextBlock>("TransparencyValue").Text = draft.Transparency + "%";
            Get<TextBlock>("FrostValue").Text = draft.Frost == 0 ? "关闭" : draft.Frost + "%";
            hex.Content = draft.Tint;
            int selected = Array.IndexOf(colors,draft.Tint);
            if (selected < 0) selected = colors.Length;
            for (int i = 0; i < swatches.Children.Count; i++)
                ((Border)((Button)swatches.Children[i]).Content).BorderBrush = i == selected
                    ? (Brush)content.Resources["Mint"] : Brushes.Transparent;
            foreach (var box in new[] { widthBox,heightBox,columns,rows })
            {
                int n;
                if (!int.TryParse(box.Text,out n) || n < Minimum(box) || n > Maximum(box))
                {
                    summary.Text = AutomationProperties.GetName(box) + "请输入 " + Minimum(box) + " 到 " + Maximum(box) + " 的整数";
                    summary.Foreground = Brushes.LightSalmon;
                    appearanceValid = false;
                    ValidateSettings();
                    return;
                }
            }
            var previous = new PanelLayout(draft,desk);
            int w = int.Parse(widthBox.Text), h = int.Parse(heightBox.Text);
            if (w != previous.BaseWidth) draft.WidthPx = w;
            if (h != previous.BaseHeight) draft.HeightPx = h;
            draft.Columns = int.Parse(columns.Text);
            draft.Rows = int.Parse(rows.Text);
            var layout = new PanelLayout(draft,desk);
            summary.Text = String.Format("实际 {0} × {1} px   ·   每页 {2} 个{3}",
                layout.WidthPx, layout.HeightPx, draft.Columns*draft.Rows, layout.Fitted ? "   ·   已适配屏幕" : "");
            summary.Foreground = (Brush)content.Resources["Mint"];
            appearanceValid = true;
            ValidateSettings();
            if (preview != null) preview(draft);
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

[assembly: AssemblyTitle("FloatDesk")]
[assembly: AssemblyProduct("FloatDesk")]
[assembly: AssemblyVersion("1.9.0.0")]
[assembly: AssemblyFileVersion("1.9.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace FloatDesk
{
    internal sealed class Launcher : Window
    {
        readonly Library library;
        readonly Shelf shelf;
        readonly Genie genie;
        readonly DispatcherTimer timer = new DispatcherTimer();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Forms.NotifyIcon tray;
        readonly LoginStartup startup;
        internal Forms.ContextMenuStrip TrayMenu { get { return tray.ContextMenuStrip; } }
        readonly GameMode game = new GameMode();
        readonly UpdateMonitor updates;
        readonly Forms.ToolStripMenuItem gameItem = new Forms.ToolStripMenuItem("游戏模式（暂停悬停）");
        readonly IntPtr hwnd;
        Desktop current, active;
        long refresh, dwell = -1, left = -1, grace;
        bool entered, suppressed, armed;
        Pixel anchor;
        Box panel;
        bool draggingToPanel;

        [STAThread]
        static void Main(string[] args)
        {
            UpdateInstaller.WaitForPrevious(args);
            bool trayOnly = Array.IndexOf(args, "--tray") >= 0;
            bool first;
            using (var wake = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\FloatDesk.Show", out first))
            {
                if (!first)
                {
                    if (!trayOnly) wake.Set();
                    return;
                }
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
                    var library = Library.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data"));
                    var window = new Launcher(library);
                    var registration = ThreadPool.RegisterWaitForSingleObject(wake, delegate {
                        window.Dispatcher.BeginInvoke(new Action(window.Reveal));
                    }, null, Timeout.Infinite, false);
                    if (!trayOnly) window.Reveal();
                    app.Run();
                    registration.Unregister(null);
                }
                catch (Exception e)
                {
                    MessageBox.Show(e.GetBaseException().Message, "FloatDesk 启动失败", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        internal Launcher(Library library, bool watch = true, LoginStartup startup = null)
        {
            this.library = library;
            this.startup = startup ?? new LoginStartup(Assembly.GetExecutingAssembly().Location);
            Title = "FloatDesk";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            shelf = new Shelf(library);
            Content = shelf.Host;
            Width = shelf.Face.Width;
            Height = shelf.Face.Height;
            shelf.Face.Opacity = 0;
            genie = new Genie(shelf.Host, shelf.Face, HidePanel);
            shelf.Collapse = delegate { Dismiss(true); };
            shelf.Configure = Configure;
            shelf.Help = ShowHelp;
            shelf.ToggleGame = ToggleGame;
            hwnd = new WindowInteropHelper(this).EnsureHandle();
            HwndSource.FromHwnd(hwnd).AddHook(Hook);
            tray = CreateTray();
            if (watch)
            {
                updates = new UpdateMonitor(ReleaseInfo.Latest);
                updates.Changed += delegate { shelf.ShowUpdate(updates.Available); };
                updates.Start();
            }
            game.Configure(library.Game);
            RefreshGame(true);
            timer.Interval = TimeSpan.FromMilliseconds(32);
            timer.Tick += Poll;
            if (watch) timer.Start();
            Closed += delegate {
                timer.Stop();
                if (updates != null) updates.Stop();
                tray.Visible = false;
                tray.ContextMenuStrip.Dispose();
                tray.Dispose();
            };
        }

        void ApplyStyle(Appearance style, int first)
        {
            shelf.ApplyStyle(style,active,first);
            if (active != null && (Width != shelf.Face.Width || Math.Abs(Height - WindowHeight) > .01))
                Position();
        }

        void ShowHelp() { ShowHelp(this); }

        void ShowHelp(Window owner)
        {
            if (active == null) return;
            if (genie.Moving) genie.CompleteOpen();
            var help = new SettingsWindow(active, updates: updates) { Owner = owner };
            help.Locate(active);
            help.ShowDialog();
            left = -1;
            grace = clock.ElapsedMilliseconds + 850;
        }

        void Configure()
        {
            if (active == null) return;
            if (genie.Moving) genie.CompleteOpen();
            if (library.Style.Frost == 0 || library.Style.Transparency == 0)
            {
                // The normal reveal skips sampling for clear and solid panels.
                // Temporarily hide the panel so the editor can preview frost.
                Hide();
                try { shelf.Glass.Capture(active,library.Position); }
                finally { Show(); Position(); }
            }
            int first = shelf.FirstVisible;
            var initial = new GeneralSettings {
                Delay = library.Delay, Animate = library.Animate, GameActive = game.Active, Automatic = game.Automatic
            };
            try { initial.Startup = startup.Enabled; }
            catch (Exception) { initial.Startup = null; }
            var original = library.Position;
            var settings = new SettingsWindow(active, library.Style, style => ApplyStyle(style,first),
                library.Game, general: initial, position: original) { Owner = this };
            settings.AddFiles = delegate {
                int before = library.Items.Count;
                shelf.Browse(settings);
                if (library.Items.Count != before) first = shelf.FirstVisible;
            };
            settings.OpenHelp = () => ShowHelp(settings);
            settings.Locate(active);
            try
            {
                if (settings.ShowDialog() == true)
                {
                    var next = settings.GeneralResult;
                    // A tray click or automatic trigger may have changed the live state
                    // while the editor was open. Apply only edited general preferences.
                    library.SetSettings(settings.Result, settings.GameResult,
                        next.Delay == initial.Delay ? library.Delay : next.Delay,
                        next.Animate == initial.Animate ? library.Animate : next.Animate, settings.PositionResult);
                    game.Configure(library.Game);
                    RefreshGame(true);
                    if (next.GameActive != initial.GameActive && next.GameActive != game.Active) ToggleGame();
                    if (next.Startup.HasValue && next.Startup != initial.Startup) ChangeStartup(next.Startup.Value);
                }
                else if (settings.ExitRequested) Dispatcher.BeginInvoke(new Action(() => Application.Current.Shutdown()));
            }
            finally
            {
                var saved = library.Position;
                bool moved = saved.PanelX != original.PanelX || saved.PanelY != original.PanelY;
                if (moved && library.Style.Frost > 0 && library.Style.Transparency > 0)
                {
                    Hide();
                    try { shelf.Glass.Capture(active,saved); }
                    finally { Show(); }
                }
                ApplyStyle(library.Style,first);
                Position();
                anchor = saved.Origin(active);
                ShowGameState();
                entered = draggingToPanel = false;
                left = -1;
                grace = clock.ElapsedMilliseconds + (moved ? 3000 : 850);
            }
        }

        IntPtr Hook(IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Let taskbar input through, including during the curved transition.
            if (msg == 0x84 && active != null && (short)(lParam.ToInt64() >> 16) >= active.Work.Bottom)
            {
                handled = true;
                return new IntPtr(-1);
            }
            if (msg == 0x7E || msg == 0x1A) refresh = 0; // monitor or work-area change
            return IntPtr.Zero;
        }

        Forms.NotifyIcon CreateTray()
        {
            var menu = new Forms.ContextMenuStrip();
            // Only preference changes stay open. Commands dismiss the menu before
            // opening a modal window, and Esc and outside clicks remain native.
            menu.Closing += (s,e) => {
                if (e.CloseReason == Forms.ToolStripDropDownCloseReason.ItemClicked) e.Cancel = true;
            };
            Action<string,Action> command = (label,run) => menu.Items.Add(label, null, delegate {
                menu.Close();
                run();
            });
            command("打开 FloatDesk", Reveal);
            command("添加应用或文件…", delegate { Reveal(); shelf.Browse(); });
            command("设置…", delegate { Reveal(); shelf.Dialog(Configure); });
            command("使用帮助", delegate { Reveal(); shelf.Dialog(ShowHelp); });
            menu.Items.Add(new Forms.ToolStripSeparator());
            gameItem.Click += delegate { ToggleGame(); };
            menu.Items.Add(gameItem);
            var animate = new Forms.ToolStripMenuItem("神奇效果");
            animate.Click += delegate {
                shelf.Try(() => library.Preferences(library.Delay, !library.Animate));
                animate.Checked = library.Animate;
            };
            menu.Items.Add(animate);
            var delays = new Forms.ToolStripMenuItem("悬停时间");
            // Stop WinForms from dismissing the entire menu chain. Close just the
            // delay list once this click has finished so outside clicks still work.
            delays.DropDown.Closing += (s,e) => {
                if (e.CloseReason != Forms.ToolStripDropDownCloseReason.ItemClicked) return;
                e.Cancel = true;
                Dispatcher.BeginInvoke(new Action(delays.HideDropDown));
            };
            Action refreshDelays = delegate {
                foreach (Forms.ToolStripMenuItem option in delays.DropDownItems)
                    option.Checked = library.Delay == (int)option.Tag;
            };
            foreach (int ms in GeneralSettings.Delays)
            {
                var item = new Forms.ToolStripMenuItem(GeneralSettings.DelayLabel(ms)) { Tag = ms };
                item.Click += delegate {
                    shelf.Try(() => library.Preferences(ms, library.Animate));
                    refreshDelays();
                };
                delays.DropDownItems.Add(item);
            }
            menu.Items.Add(delays);
            string executable = Assembly.GetExecutingAssembly().Location;
            var startupItem = new Forms.ToolStripMenuItem("开机自启");
            Action refreshStartup = delegate {
                try
                {
                    startupItem.Checked = startup.Enabled;
                    startupItem.Enabled = true;
                    startupItem.ToolTipText = "登录 Windows 后自动驻留托盘";
                }
                catch (Exception error)
                {
                    startupItem.Enabled = startupItem.Checked = false;
                    startupItem.ToolTipText = "无法读取启动项：" + error.Message;
                }
            };
            menu.Opening += delegate {
                animate.Checked = library.Animate;
                refreshDelays();
                refreshStartup();
            };
            startupItem.Click += delegate {
                shelf.Try(() => ChangeStartup(!startupItem.Checked));
                refreshStartup();
            };
            menu.Items.Add(startupItem);
            menu.Items.Add(new Forms.ToolStripSeparator());
            command("退出 FloatDesk", () => Application.Current.Shutdown());
            var icon = new Forms.NotifyIcon {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(executable),
                Text = HoverHint, ContextMenuStrip = menu, Visible = true };
            icon.MouseClick += (s,e) => { if (e.Button == Forms.MouseButtons.Left) Reveal(); };
            return icon;
        }

        void ChangeStartup(bool enabled)
        {
            startup.SetEnabled(enabled, () => MessageBox.Show(this,
                "已有其他名为 FloatDesk 的启动项。要改用当前程序吗？\n\n" + Assembly.GetExecutingAssembly().Location,
                "开机自启", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes);
        }

        void ToggleGame()
        {
            // Toggle the state the user clicked, even if the foreground just changed.
            game.Toggle();
            ShowGameState();
        }

        void RefreshGame(bool force)
        {
            bool wasAutomatic = game.Automatic;
            game.Poll(clock.ElapsedMilliseconds,force);
            if (gameItem.Checked != game.Active || wasAutomatic != game.Automatic) ShowGameState();
        }

        string HoverHint
        {
            get { return library.Position.AtClock ? "FloatDesk  ·  悬停在日期下沿打开" : "FloatDesk  ·  悬停在自定义区域打开"; }
        }

        void ShowGameState()
        {
            dwell = -1;
            if (game.Active) armed = false;
            gameItem.Checked = game.Active;
            gameItem.Text = game.Automatic ? "游戏模式（本次关闭）" : "游戏模式（暂停悬停）";
            tray.Text = game.Active ? "FloatDesk  ·  游戏模式，单击打开面板" : HoverHint;
            shelf.ShowGameMode(game.Active,game.Automatic);
        }

        void Poll(object sender, EventArgs args)
        {
            Pixel p;
            if (Desktop.GetCursorPos(out p)) Observe(p);
        }

        internal void Observe(Pixel p)
        {
            RefreshGame(false);
            long now = clock.ElapsedMilliseconds;
            if (current == null || !current.Screen.Has(p) || now >= refresh)
            {
                current = Desktop.At(p);
                refresh = now + 1600;
                if (current == null) return;
            }
            bool hot = library.Position.Hot(current,p);
            if (!hot) { dwell = -1; suppressed = false; }
            if (!IsVisible)
            {
                if (!hot || game.Active || suppressed || tray.ContextMenuStrip.Visible) return;
                if (dwell < 0) dwell = now;
                if (now - dwell >= library.Delay) Expand(current, p, false);
                return;
            }
            if (shelf.Busy || tray.ContextMenuStrip.Visible)
            {
                left = -1;
                grace = now + 320;
                return;
            }
            int inset = active.Px(13);
            bool inside = p.X >= panel.Left + inset && p.X < panel.Right - inset &&
                p.Y >= panel.Top + inset && p.Y < panel.Bottom - inset;
            if (!genie.Opening)
            {
                if (armed && !game.Active && (inside || (hot && !suppressed && active.Screen.Has(p))))
                {
                    RefreshGame(true);
                    if (game.Active) return;
                    entered = inside;
                    Transition(true);
                }
                return;
            }
            if (Desktop.GetAsyncKeyState(0x1B) < 0) { Dismiss(true); return; }
            if (inside) { entered = true; draggingToPanel = false; grace = 0; }
            bool custom = !library.Position.IsDefault;
            bool near = custom ? hot && active.Screen.Has(p) : active.NearPanel(p, Width, shelf.Face.Height);
            if (inside || (!game.Active && !entered && near))
            {
                if (custom && !inside) grace = Math.Max(grace,now + 2500);
                left = -1;
                return;
            }
            if (left < 0) left = now;
            bool down = Desktop.GetAsyncKeyState(1) < 0;
            if (!down) draggingToPanel = false;
            bool click = (down && !draggingToPanel) || Desktop.GetAsyncKeyState(2) < 0;
            if ((click && !genie.Moving) || (now >= grace && now - left >= 210)) Dismiss(false);
        }

        internal void Reveal()
        {
            Pixel p;
            if (!Desktop.GetCursorPos(out p)) p = new Pixel(0,0);
            var desk = Desktop.At(p);
            if (desk == null) return;
            Expand(desk, library.Position.Origin(desk), true);
        }

        internal void Expand(Desktop desk, Pixel p, bool manual)
        {
            if (shelf.Busy) return;
            RefreshGame(true);
            if (!manual && game.Active) return;
            left = dwell = -1;
            entered = false;
            draggingToPanel = !manual && !library.Position.IsDefault && Desktop.GetAsyncKeyState(1) < 0;
            grace = clock.ElapsedMilliseconds + (manual ? 4000 : library.Position.IsDefault ? 380 : 2500);
            if (IsVisible)
            {
                if (!genie.Opening) Transition(true);
                return;
            }
            active = desk;
            anchor = p;
            if (library.Style.Frost > 0 && library.Style.Transparency > 0)
            {
                shelf.Glass.Resize(library.Style,active);
                shelf.Glass.Capture(active,library.Position);
            }
            shelf.ApplyStyle(library.Style,active,shelf.FirstVisible);
            Position();
            Show();
            Position();
            Transition(true);
        }

        double WindowHeight
        {
            // Only the original clock animation needs a transparent taskbar extension.
            get { return shelf.Face.Height + (library.Position.IsDefault ?
                (active.Screen.Bottom - active.Work.Bottom) / active.Scale : 0); }
        }

        void Position()
        {
            // A cross-monitor SetWindowPos can write the old monitor's logical
            // dimensions back into Window.Width/Height during WM_DPICHANGED.
            double width = shelf.Face.Width;
            double height = WindowHeight;
            panel = library.Position.Panel(active,width,shelf.Face.Height);
            Desktop.Move(hwnd,panel.Left,panel.Top,panel.Width,active.Px(height));
            Width = width;
            Height = height;
            UpdateLayout();
        }

        void Transition(bool open)
        {
            left = -1;
            var origin = new Point((anchor.X - panel.Left) / active.Scale, (anchor.Y - panel.Top) / active.Scale);
            if (library.Position.IsDefault)
            {
                origin.X = Math.Min(Width - 6, Math.Max(6, origin.X));
                origin.Y = Math.Min(Height, Math.Max(shelf.Face.Height - 8, origin.Y));
            }
            genie.Play(open, origin, active.Scale, Height, library.Animate && SystemParameters.ClientAreaAnimation);
        }

        internal void Dismiss(bool explicitClose)
        {
            armed = !explicitClose;
            suppressed = true;
            Transition(false);
        }

        void HidePanel()
        {
            Hide();
            shelf.ExitHistory();
            shelf.Glass.Clear();
            active = null;
            dwell = -1;
        }
    }
}

using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FloatDesk
{
    internal partial class Tests
    {
        static string folder;
        static void Check(bool ok, string name)
        {
            if (!ok) throw new Exception(name);
            Console.WriteLine("OK  " + name);
        }

        [STAThread]
        public static int Main(string[] args)
        {
            if (Path.GetFileName(typeof(Tests).Assembly.Location) == "HistoryProbe.exe")
            {
                File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "history.ok"), args.Length.ToString());
                return 0;
            }
            if (args.Length == 1 && args[0] == "--update-network") return CheckUpdateNetwork();
            if (args.Length == 2 && args[0] == "--update-probe") return UpdateProbe(args[1]);
            if (args.Length == 1 && args[0] == "--game-probe")
            {
                Console.ReadLine();
                return 0;
            }
            if (args.Length == 1 && args[0] == "--link-probe")
            {
                File.WriteAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "probe.ok"), "ok");
                return 0;
            }
            folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "run-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                if (args.Contains("--tray-menu"))
                {
                    TrayMenuTests();
                    app.Shutdown();
                    return 0;
                }
                CheckGeometry();
                CheckLoginStartup();
                Storage();
                StyleStorage();
                PositionTests();
                GameDetection();
                UpdateTests();
                HistoryTests();
                DragTests();
                var library = Library.Load(Path.Combine(folder, "profile"));
                if (args.Contains("--desktop")) Smoke(library);
                else Panels(library, args.Contains("--preview"));
                app.Shutdown();
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
            finally { Directory.Delete(folder, true); }
        }

        static void CheckGeometry()
        {
            var primary = Desktop.At(new Pixel(1, 1));
            if (primary != null)
            {
                Console.WriteLine("Monitor {0}x{1}, work bottom {2}, scale {3}, clock [{4},{5},{6},{7}]",
                    primary.Screen.Width, primary.Screen.Height, primary.Work.Bottom, primary.Scale,
                    primary.Clock.Left, primary.Clock.Top, primary.Clock.Right, primary.Clock.Bottom);
                Check(primary.Hot(new Pixel(primary.Screen.Right - 1, primary.Screen.Bottom - 1)), "primary corner");
            }
            var secondary = new Desktop { Scale = 1.5,
                Screen = new Box { Left = -1920, Right = 0, Top = 0, Bottom = 1080 },
                Work = new Box { Left = -1920, Right = 0, Top = 0, Bottom = 1020 },
                Clock = new Box { Left = -166, Right = -48, Top = 1020, Bottom = 1080 } };
            Check(secondary.Hot(new Pixel(-100,1068)) && !secondary.Hot(new Pixel(-100,1031))
                && !secondary.Hot(new Pixel(-400,1079)) && !secondary.Hot(new Pixel(0,1079)), "negative coordinates, clock lower half only");
            Check(secondary.NearPanel(new Pixel(-160,1023),424,320) && !secondary.NearPanel(new Pixel(-800,1023),424,320), "clock to panel gap");
        }

        static void Storage()
        {
            string path = Path.Combine(folder, "store");
            var data = Library.Load(path);
            string link = Path.Combine(folder,"测试 1.lnk");
            string other = Path.Combine(folder,"Tool.url");
            string file = Path.Combine(folder,"Data & files.txt");
            File.WriteAllText(link, "fixture");
            File.WriteAllText(other, "[InternetShortcut]\r\nURL=https://example.org");
            File.WriteAllText(file, "file");
            Check(data.Add(new[] { link, other, file, folder, link }) == 4, "batch import, unicode, deduplication");
            string copy = data.Target(data.Items[0]);
            Check(copy != link && File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(link)), "shortcut bytes preserved");
            File.Delete(link);
            Check(File.Exists(copy), "copy survives original deletion");
            Check(data.Target(data.Items[2]) == file && data.Target(data.Items[3]) == folder, "files and folders stored by reference");
            data.Move(data.Items[2], 0);
            data.Preferences(300, false);
            data = Library.Load(path);
            Check(data.Items[0].Source == file && data.Delay == 300 && !data.Animate, "persisted order and preferences");
            data.Remove(data.Items[0]);
            data.Remove(data.Items[0]);
            data.Remove(data.Items[0]);
            Check(File.Exists(file) && File.Exists(other) && !File.Exists(copy), "remove keeps original files");
            try { data.Add(new[] { other, link }); } catch (FileNotFoundException) { }
            Check(data.Items.Count == 1 && Directory.GetFiles(Path.Combine(path,"Links")).Length == 0, "import rollback");
        }

        static void Click(Shelf shelf, string name)
        {
            var button = (Button)shelf.Host.FindName(name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static void Wheel(Shelf shelf, int delta)
        {
            var e = new MouseWheelEventArgs(Mouse.PrimaryDevice,Environment.TickCount,delta)
                { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            ((UniformGrid)shelf.Host.FindName("Tiles")).Children[0].RaiseEvent(e);
            if (!e.Handled) throw new Exception("Wheel input was not handled");
        }

        static void Pump(int ms)
        {
            var frame = new DispatcherFrame();
            var until = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            until.Tick += delegate { until.Stop(); frame.Continue = false; };
            until.Start();
            Dispatcher.PushFrame(frame);
        }

        static BitmapSource Render(FrameworkElement visual, int w, int h, double dpi)
        {
            visual.UpdateLayout();
            var bmp = new RenderTargetBitmap((int)(w*dpi/96), (int)(h*dpi/96), dpi, dpi, PixelFormats.Pbgra32);
            bmp.Render(visual);
            return bmp;
        }

        static void Save(BitmapSource image, string name)
        {
            using (var stream = File.Create(Path.Combine("build", name + ".png")))
            {
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(image));
                png.Save(stream);
            }
        }

        static void Arrange(Grid host, int height)
        {
            host.Measure(new Size(424, height));
            host.Arrange(new Rect(0, 0, 424, height));
            host.UpdateLayout();
        }

        static void Panels(Library library, bool preview)
        {
            var shelf = new Shelf(library);
            Grid host = shelf.Host;
            var genie = new Genie(host, shelf.Face, delegate {});
            Arrange(host,452);
            Save(Render(host,424,452,144),"empty");
            bool closed = false;
            shelf.Collapse = delegate { closed = true; };
            Click(shelf, "Minimize");
            Check(closed, "minus button");
            var win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            string[] paths = { @"System32\notepad.exe", @"System32\calc.exe", "explorer.exe",
                @"System32\mspaint.exe", @"System32\cmd.exe", @"System32\SnippingTool.exe",
                @"System32\mstsc.exe", @"System32\charmap.exe" };
            var samples = paths.Select(f => Path.Combine(win,f)).Where(File.Exists).ToArray();
            var payload = new DataObject(DataFormats.FileDrop, samples);
            var drop = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.NonPublic |
                BindingFlags.Instance, null, new object[] { payload, DragDropKeyStates.None, DragDropEffects.Copy,
                    host, new Point(120,180) }, null);
            drop.RoutedEvent = DragDrop.PreviewDropEvent;
            host.RaiseEvent(drop);
            Check(drop.Handled && drop.Effects == DragDropEffects.Copy && library.Items.Count == samples.Length,
                "WPF multi-file drop event");
            string[] labels = { "记事本", "计算器", "文件资源管理器", "画图", "命令提示符", "截图工具", "远程桌面", "字符映射表" };
            for (int i = 0; i < library.Items.Count; i++) library.Items[i].Name = labels[i];
            shelf.Import(samples);
            Pump(950);
            Arrange(host,452);
            var tiles = (UniformGrid)host.FindName("Tiles");
            Check(tiles.Children.Count == samples.Length && tiles.Rows == 3 && tiles.Columns == 4 &&
                host.FindName("Pages")==null && host.FindName("Hint")==null, "default 4 by 3 grid without instructions");
            Check(((Border)host.FindName("Badge")).Visibility == Visibility.Collapsed &&
                ((TextBlock)host.FindName("Count")).Text == "", "single page has no item count");
            Console.WriteLine("Shell icons: {0}", tiles.Children.OfType<Button>().Count(b =>
                ((Grid)((StackPanel)((Viewbox)b.Content).Child).Children[0]).Children[0] is Image));
            Save(Render(host,424,452,144),"panel");
            StylePreview(shelf);
            shelf.ApplyStyle(new Appearance { Rows=2,HeightPx=288 },null,0);
            Arrange(host,360);
            shelf.Glass.SetSample(Preview.Backdrop());
            shelf.Glass.Apply(new Appearance { Rows=2,HeightPx=288 },null);
            genie.Capture(new Point(336,356),1.5,360);
            foreach (int percent in new[] { 28, 52, 76, 100 })
            {
                genie.Frame(percent/100.0);
                Save(Render(host,424,360,144), "motion" + percent);
            }
            if (preview) new Preview(host,genie).Write();
            genie.CompleteOpen();
            shelf.Glass.Clear();
            shelf.ApplyStyle(library.Style,null,0);
            var more = Enumerable.Range(0,13).Select(i => Path.Combine(folder, i+".txt")).ToArray();
            foreach (var path in more) File.WriteAllText(path, "");
            shelf.Import(more);
            Arrange(host,452);
            var badge = (TextBlock)host.FindName("Count");
            Check(tiles.Rows == 3 && badge.Text == "2 / 2" &&
                ((Border)host.FindName("Badge")).Visibility == Visibility.Visible, "page on import");
            Wheel(shelf,-120);
            Check(badge.Text == "2 / 2","wheel stops on last page");
            Wheel(shelf,120);
            Wheel(shelf,120);
            Check(tiles.Children.Count == 12 && badge.Text == "1 / 2", "wheel up stops on first page");
            shelf.ApplyStyle(new Appearance { Columns=3,Rows=2 },null,0);
            Arrange(host,452);
            Wheel(shelf,-60);
            Check(badge.Text=="1 / 4","partial wheel input");
            Wheel(shelf,-60);
            Arrange(host,452);
            Check(tiles.Children.Count == 6 && badge.Text == "2 / 4" &&
                ((Button)tiles.Children[0]).Tag == library.Items[6], "custom page capacity");
            Save(Render(host,424,452,144),"paged");
            Check(shelf.DropIndex(new Point(tiles.ActualWidth*.46,tiles.ActualHeight*.74))==10 &&
                shelf.DropIndex(new Point(-1,0))==-1, "drag targets on custom grid page 2");
            Wheel(shelf,-120); Wheel(shelf,-120);
            Check(tiles.Children.Count==3 && shelf.FirstVisible==18, "custom grid last page");
            shelf.ApplyStyle(new Appearance { Columns=1,Rows=1 },null,20);
            Check(tiles.Children.Count==1 && shelf.FirstVisible==20, "one-item pages");
        }

        static void Smoke(Library library)
        {
            TrayMenuTests();
            var window = new Launcher(library, false);
            var desk = Desktop.At(new Pixel(0,0));
            var cursor = new Pixel(desk.Screen.Right-80, desk.Screen.Bottom-1);
            var away = new Pixel(20,20);
            int frames = 0;
            EventHandler count = delegate { frames++; };
            window.Observe(cursor);
            Check(!window.IsVisible, "wait for hover");
            Pump(180);
            CompositionTarget.Rendering += count;
            var timing = Stopwatch.StartNew();
            window.Observe(cursor);
            Console.WriteLine("First show {0} ms, animation enabled {1}, tier {2}", timing.ElapsedMilliseconds,
                SystemParameters.ClientAreaAnimation, RenderCapability.Tier >> 16);
            Pump(350);
            CompositionTarget.Rendering -= count;
            Console.WriteLine("Rendering ticks during open: {0}", frames);
            Pump(120);
            var inside = new Pixel(desk.Work.Right - desk.Px(120), desk.Work.Bottom - desk.Px(160));
            window.Observe(inside);
            Pump(530);
            Box r;
            Desktop.GetWindowRect(new WindowInteropHelper(window).Handle, out r);
            Console.WriteLine("Panel ({0},{1}), {2}x{3}", r.Left,r.Top,r.Width,r.Height);
            Check(window.IsVisible && window.Topmost && !window.ShowActivated && r.Right == desk.Work.Right &&
                r.Bottom == desk.Screen.Bottom && r.Width == desk.Px(424), "visible topmost window placement");
            ExerciseSettings(window,library,desk);
            Press((Grid)window.Content, "History");
            ((Button)((Grid)window.Content).FindName("Minimize")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump(420);
            Check(!window.IsVisible, "minimize finishes");
            Check(((Grid)((Grid)window.Content).FindName("Empty")).Visibility == Visibility.Visible,
                "dismissal clears recent items and restores the shortcut view");
            Check(((Border)((Grid)window.Content).FindName("ImagePlane")).Background == null,
                "release glass backdrop on hide");
            window.Observe(away);
            window.Observe(cursor);
            Pump(180);
            timing.Restart();
            window.Observe(cursor);
            Console.WriteLine("Warm show {0} ms",timing.ElapsedMilliseconds);
            Pump(435);
            window.Observe(new Pixel(desk.Work.Right-100,desk.Work.Bottom+3));
            Pump(235);
            window.Observe(inside);
            Check(window.IsVisible, "enter from taskbar");
            window.Observe(away);
            Pump(245);
            window.Observe(away);
            Pump(100);
            if (SystemParameters.ClientAreaAnimation)
            {
                window.Observe(inside);
                Pump(345);
                Check(window.IsVisible && ((Grid)((Grid)window.Content).FindName("Face")).Opacity == 1,
                    "reverse closing animation");
                window.Observe(away);
                Pump(245);
                window.Observe(away);
            }
            Pump(410);
            Check(!window.IsVisible, "auto-close when leaving");
            var second = Desktop.At(new Pixel(-50,200));
            if (second != null && second.Screen.Left < 0)
            {
                window.Expand(second, new Pixel(second.Screen.Right - 50, second.Screen.Bottom - 2), true);
                Pump(510);
                Desktop.GetWindowRect(new WindowInteropHelper(window).Handle, out r);
                Console.WriteLine("Secondary ({0},{1}), {2}x{3}, scale {4}, actual {5}x{6}, visual dpi {7}",r.Left,r.Top,r.Width,r.Height,second.Scale,
                    window.ActualWidth, window.ActualHeight, VisualTreeHelper.GetDpi(window).DpiScaleX);
                Check(r.Right == second.Work.Right && r.Bottom == second.Screen.Bottom && r.Width == second.Px(424),
                    "mixed-DPI position");
                window.Dismiss(true);
                Pump(370);
                window.Expand(desk, cursor, true);
                Pump(490);
                Desktop.GetWindowRect(new WindowInteropHelper(window).Handle, out r);
                Check(r.Right == desk.Work.Right && r.Bottom == desk.Screen.Bottom && r.Width == desk.Px(424)
                    && Math.Abs(window.ActualWidth-424)<1, "return to primary");
            }
            else Console.WriteLine("Skip secondary monitor (not attached)");
            if (!window.IsVisible) { window.Expand(desk, cursor, true); Pump(460); }
            Picker(window);
            window.Close();
            PositionDesktop(desk);
            if (second != null && second.Screen.Left < 0) PositionDesktop(second);
            GameDesktop(desk,cursor,away);
            LinkLaunch(library);
            HistoryLaunch();
        }

        [DllImport("user32.dll", CharSet=CharSet.Unicode)]
        static extern IntPtr FindWindow(string cls, string title);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint process);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

        static void Picker(Launcher window)
        {
            bool seen = false;
            var cancel = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(260) };
            cancel.Tick += delegate {
                uint pid;
                var dialog = FindWindow("#32770", "添加到 FloatDesk");
                if (dialog == IntPtr.Zero || GetWindowThreadProcessId(dialog, out pid) == 0
                    || pid != (uint)Process.GetCurrentProcess().Id) return;
                seen = true;
                PostMessage(dialog, 0x10, IntPtr.Zero, IntPtr.Zero);
            };
            cancel.Start();
            ((Button)((Grid)window.Content).FindName("Add")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            cancel.Stop();
            Check(seen && window.IsVisible, "plus button opens picker, cancel returns to panel");
        }

        static void LinkLaunch(Library library)
        {
            string signal = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "probe.ok");
            File.Delete(signal);
            string path = Path.Combine(folder, "FloatDesk test.lnk");
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = typeof(Tests).Assembly.Location;
            link.Arguments = "--link-probe";
            link.WorkingDirectory = folder;
            link.WindowStyle = 7;
            link.Save();
            var shelf = new Shelf(library);
            shelf.Import(new[] { path });
            File.Delete(path);
            var tiles = (UniformGrid)shelf.Host.FindName("Tiles");
            var launch = (Button)tiles.Children[0];
            launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i = 0; i < 20 && !File.Exists(signal); i++) Pump(100);
            Check(File.Exists(signal), "copied Windows shortcut launches with arguments");
            File.Delete(signal);
        }
    }
}

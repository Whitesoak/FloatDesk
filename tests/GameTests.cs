using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

namespace FloatDesk
{
    internal partial class Tests
    {
        static void GameDetection()
        {
            var monitor = new Box { Left=-1920,Top=32,Right=0,Bottom=1112 };
            Check(Desktop.Covers(monitor,monitor) &&
                !Desktop.Covers(new Box { Left=-1920,Top=32,Right=0,Bottom=1072 },monitor) &&
                !Desktop.Covers(new Box { Left=-1920,Top=64,Right=0,Bottom=1112 },monitor),
                "fullscreen excludes taskbar and title bar on offset monitor");
            var mode = new GameMode();
            mode.Poll(0,true);
            Check(!mode.Active,"game mode off by default");
            mode.Toggle();
            mode.Detect(true);
            mode.Detect(false);
            Check(mode.Active && !mode.Automatic,"manual mode stays on across detection changes");
            mode.Toggle();
            mode.Configure(new GameOptions { Trigger=GameTrigger.Fullscreen });
            mode.Detect(true);
            mode.Detect(null);
            Check(mode.Automatic,"fullscreen remains active with own dialog in front");
            mode.Toggle();
            mode.Detect(true);
            Check(!mode.Active,"manual override suppresses continuous match");
            mode.Detect(false);
            mode.Detect(true);
            Check(mode.Active && mode.Automatic,"new fullscreen session reactivates game mode");
            mode.Detect(false);
            Check(!mode.Active,"leaving fullscreen restores hover");
            var root = Path.Combine(folder,"game");
            var data = Library.Load(root);
            var options = new GameOptions { Trigger = GameTrigger.Programs,
                Programs = { "Missing_3abcf.exe", "TESTS", "tests.exe", "C:\\invalid", " " } };
            data.SetSettings(data.Style,options);
            options.Programs.Clear();
            data = Library.Load(root);
            Check(data.Game.Trigger == GameTrigger.Programs && data.Game.Programs.SequenceEqual(
                new[] {"Missing_3abcf.exe","TESTS.exe"}),"program list persisted, normalized and deduplicated");
            mode.Configure(data.Game);
            mode.Poll(0,true);
            Check(mode.Automatic,"matching one running process, case insensitive");
            mode.Toggle();
            mode.Configure(data.Game.Copy());
            mode.Poll(1200,false);
            Check(!mode.Active,"saving unrelated settings preserves manual override");
            mode.Toggle();
            Check(mode.Automatic,"re-enable current automatic trigger");
            var missing = new GameOptions { Trigger = GameTrigger.Programs, Programs = { "Missing_3abcf.exe" } };
            mode.Configure(missing);
            mode.Poll(1210,false);
            Check(!mode.Active && GameMode.Running(missing.Programs)==false,"unmatched program restores hover");
            mode.Configure(data.Game);
            mode.Poll(1230,true);
            mode.Configure(new GameOptions());
            Check(!mode.Active,"turning off detection clears automatic state");
        }

        static void GameEditor(SettingsWindow settings)
        {
            var grid = (Grid)settings.Content;
            var save = (Button)grid.FindName("Save");
            ((RadioButton)grid.FindName("GameTab")).IsChecked = true;
            ((RadioButton)grid.FindName("OnFullscreen")).IsChecked = true;
            Check(settings.GameResult.Trigger==GameTrigger.Fullscreen && save.IsEnabled,"choose fullscreen detection");
            ((RadioButton)grid.FindName("OnProgram")).IsChecked = true;
            Check(!save.IsEnabled,"empty custom list blocks save");
            var input = (TextBox)grid.FindName("ProgramName");
            input.Text = @"D:\sample.exe";
            Check(!save.IsEnabled,"exclude path from process name");
            input.Text = "Arena";
            Press(grid,"AddProgram");
            settings.AddPrograms(new[] {"arena.exe", "Racing.exe"});
            Check(save.IsEnabled && settings.GameResult.Programs.Count==2,"type, browse and merge program names");
            var list = (StackPanel)grid.FindName("ProgramList");
            ((Button)((DockPanel)list.Children[0]).Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(settings.GameResult.Programs.Single()=="Racing.exe","remove program");
            ((RadioButton)grid.FindName("ManualOnly")).IsChecked = true;
            Check(settings.GameResult.Trigger==GameTrigger.Off && settings.GameResult.Programs.Count==1,
                "disable detection without losing list");
            Press(grid,"Reset");
            Check(settings.GameResult.Programs.Count==0,"game reset clears list");
            ((RadioButton)grid.FindName("OnProgram")).IsChecked = true;
            settings.AddPrograms(new[] {"Arena.exe", "Racing.exe"});
            grid.Measure(new Size(settings.Width,settings.Height));
            grid.Arrange(new Rect(0,0,settings.Width,settings.Height));
        }

        static void GameDesktop(Desktop desk,Pixel corner,Pixel away)
        {
            var test = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize,
                ShowActivated=false, ShowInTaskbar=false, Width=240, Height=120,
                AllowsTransparency=true, Background=Brushes.Black, Opacity=.01, IsHitTestVisible=false };
            test.Show();
            IntPtr handle = new WindowInteropHelper(test).Handle;
            try
            {
                var screen = desk.Screen;
                Desktop.Move(handle,screen.Left,screen.Top,screen.Width,screen.Height);
                Pump(80);
                Check(Desktop.FullscreenWindow(handle),"borderless fullscreen window detected");
                Desktop.Move(handle,screen.Left,screen.Top,screen.Width,screen.Height-60);
                Pump(80);
                Check(!Desktop.FullscreenWindow(handle),"ordinary window excluded");
            }
            finally { test.Close(); }
            var data = Library.Load(Path.Combine(folder,"game-smoke"));
            data.Preferences(0,false);
            var window = new Launcher(data,false);
            var grid = (Grid)window.Content;
            var glyph = (Grid)grid.FindName("GameGlyph");
            window.Observe(corner);
            Check(window.IsVisible && glyph.Opacity<.6 && glyph.Effect==null,"hover opens with dim controller");
            Press(grid,"GameMode");
            Check(glyph.Effect!=null && glyph.Opacity==1,"controller glows on click");
            window.Dismiss(true);
            window.Observe(away);
            window.Observe(corner);
            Check(!window.IsVisible,"manual mode blocks zero-delay corner");
            window.Reveal();
            Check(window.IsVisible && glyph.Effect!=null,"tray reveal available in game mode");
            Press(grid,"GameMode");
            window.Dismiss(true);
            window.Observe(away);
            window.Observe(corner);
            Check(window.IsVisible && glyph.Effect==null,"turning off restores corner");
            window.Close();
            data.SetSettings(data.Style,new GameOptions { Trigger=GameTrigger.Programs,Programs={ "Tests.exe" } });
            window = new Launcher(data,false);
            grid = (Grid)window.Content;
            window.Observe(corner);
            Check(!window.IsVisible && ((Grid)grid.FindName("GameGlyph")).Effect!=null,"running program blocks hover on startup");
            window.Reveal();
            Press(grid,"GameMode");
            window.Dismiss(true);
            window.Observe(away);
            window.Observe(corner);
            Check(window.IsVisible,"per-session dismissal survives immediate process check");
            window.Close();
            LiveProgramDetection();
        }

        static void LiveProgramDetection()
        {
            string file = Path.Combine(folder,"FloatDeskProbe-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(typeof(Tests).Assembly.Location,file);
            var data = Library.Load(Path.Combine(folder,"live-game"));
            data.Preferences(0,false);
            data.SetSettings(data.Style,new GameOptions { Trigger=GameTrigger.Programs,
                Programs={ Path.GetFileName(file) } });
            var window = new Launcher(data,false);
            var glyph = (Grid)((Grid)window.Content).FindName("GameGlyph");
            Check(glyph.Effect==null,"no match before custom program starts");
            using (var process = Process.Start(new ProcessStartInfo(file,"--game-probe") {
                UseShellExecute=false, RedirectStandardInput=true, CreateNoWindow=true }))
            {
                try
                {
                    Pump(1100);
                    window.Observe(new Pixel(10,10));
                    Check(glyph.Effect!=null,"program start automatically lights up the controller");
                }
                finally { process.StandardInput.Close(); process.WaitForExit(5000); }
            }
            Pump(1100);
            window.Observe(new Pixel(10,10));
            Check(glyph.Effect==null,"exiting the last program automatically turns game mode off");
            window.Close();
        }
    }
}

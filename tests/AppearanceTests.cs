using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FloatDesk
{
    internal partial class Tests
    {
        static void StyleStorage()
        {
            var root = Directory.CreateDirectory(Path.Combine(folder,"old")).FullName;
            string path = Path.Combine(root,"library.xml");
            File.WriteAllText(path,"<Library><Items/><Delay>300</Delay><Animate>false</Animate></Library>");
            var old = Library.Load(root);
            Check(old.Style.Size == 100 && old.Style.Frost > 0 && !old.Animate && old.Style.Columns==4 && old.Style.Rows==3, "v1.0 defaults");
            Check(old.Game.Trigger==GameTrigger.Off && old.Game.Programs.Count==0,"old profile keeps hover enabled");
            old.Add(new[] {root});
            old.SetAppearance(new Appearance { Size=125, Transparency=53, Frost=81, Tint="#55AAFF", WidthPx=621, HeightPx=387, Columns=5, Rows=2 });
            var data = Library.Load(root);
            Check(data.Style.Size == 125 && data.Style.Tint == "#55AAFF" && data.Style.Transparency == 53 &&
                data.Style.Frost == 81 && data.Delay == 300 && !data.Animate && data.Items[0].Source == root &&
                data.Style.WidthPx == 621 && data.Style.HeightPx == 387 && data.Style.Columns == 5 && data.Style.Rows == 2,
                "style persisted with existing library");
            var bad = new Appearance { Size = -20, Frost = -2, Transparency=106, Tint = "unknown" };
            bad.Normalize();
            Check(bad.Size == 25 && bad.Frost == 0 && bad.Transparency == 90 && bad.Tint == "#1C2942", "style validation");
            var testScreen = new Desktop { Scale=1.5,Work=new Box { Right=1920,Bottom=1020 } };
            var layout = new PanelLayout(new Appearance { Size=200 },testScreen);
            Check(layout.Fitted && layout.WidthPx==1176 && layout.HeightPx==972,"fit oversized panel in work area");
            layout = new PanelLayout(new Appearance { Size=25,WidthPx=640,HeightPx=480 },testScreen);
            Check(!layout.Fitted && layout.WidthPx==160 && layout.HeightPx==120,"physical pixel dimensions at 150% DPI");
        }

        static void Press(Grid grid,string name)
        {
            ((Button)grid.FindName(name)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        static RepeatButton Plus(DependencyObject element)
        {
            var button = element as RepeatButton;
            if (button != null && (string)button.Tag=="1") return button;
            for (int i=0; i<VisualTreeHelper.GetChildrenCount(element); i++)
            {
                var found = Plus(VisualTreeHelper.GetChild(element,i));
                if (found != null) return found;
            }
            return null;
        }

        static int Contrast(BitmapSource bmp)
        {
            var bytes = new byte[bmp.PixelWidth*4];
            bmp.CopyPixels(new Int32Rect(0,81,bmp.PixelWidth,1),bytes,bytes.Length,0);
            int sum = 0;
            for (int i=50; i<360; i++) sum += Math.Abs(bytes[i*4]-bytes[(i-1)*4]);
            return sum;
        }

        static void StylePreview(Shelf shelf)
        {
            Grid host = shelf.Host;
            var pattern = new DrawingVisual();
            using (var dc = pattern.RenderOpen())
            {
                for (int i=0;i<392;i+=8) dc.DrawRectangle(i%16 == 0 ? Brushes.White : Brushes.Black,null,new Rect(i,0,8,288));
            }
            var bars = new RenderTargetBitmap(392,288,96,96,PixelFormats.Pbgra32);
            bars.Render(pattern);
            shelf.Glass.SetSample(bars);
            var initial = new Appearance();
            shelf.Glass.Apply(new Appearance { Frost = 3, Transparency = 77 },null);
            int weak = Contrast(Render(host,424,452,96));
            shelf.Glass.Apply(new Appearance { Frost = 90, Transparency = 77 },null);
            int strong = Contrast(Render(host,424,452,96));
            Console.WriteLine("Stripe contrast {0} -> {1}",weak,strong);
            Check(weak>500 && strong<weak/4,"blur visibly attenuates background detail");
            var settings = new SettingsWindow(null,initial, value => shelf.ApplyStyle(value,null,0));
            var grid = (Grid)settings.Content;
            grid.Measure(new Size(396,586));
            grid.Arrange(new Rect(0,0,396,586));
            Save(Render(grid,396,586,144),"settings");
            var updates = new UpdateMonitor(() => SampleRelease(ReleaseInfo.Current.ToString()));
            var help = new SettingsWindow(null,updates:updates);
            updates.Check(true);
            WaitForCheck(updates);
            var helpGrid = (Grid)help.Content;
            helpGrid.Measure(new Size(help.Width,help.Height));
            helpGrid.Arrange(new Rect(0,0,help.Width,help.Height));
            Save(Render(helpGrid,(int)help.Width,(int)help.Height,144),"help");
            help.Close();
            var widthBox = (TextBox)grid.FindName("WidthPx");
            Plus(widthBox).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Check(settings.Result.WidthPx==393,"pixel stepper");
            widthBox.Text = "0";
            Check(!((Button)grid.FindName("Save")).IsEnabled,"invalid dimensions disable save");
            widthBox.Text="560";
            ((TextBox)grid.FindName("HeightPx")).Text="300";
            ((TextBox)grid.FindName("Columns")).Text="5";
            ((TextBox)grid.FindName("Rows")).Text="1";
            ((Slider)grid.FindName("Scale")).Value=25;
            Check(shelf.Face.Width==172 && shelf.Face.Height==107 && ((UniformGrid)host.FindName("Tiles")).Children.Count==5,
                "live custom layout at 25%");
            ((Slider)grid.FindName("Scale")).Value=200;
            Check(shelf.Face.Width==1152 && shelf.Face.Height==632,"live 200% scale");
            Press(grid,"Reset");
            ((Slider)grid.FindName("Scale")).Value = 80;
            ((Slider)grid.FindName("Transparency")).Value = 16;
            ((Slider)grid.FindName("Frost")).Value = 0;
            ((Button)((UniformGrid)grid.FindName("Swatches")).Children[6]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(settings.Result.Tint == "#E5EEF9" && ((Grid)host.FindName("Backdrop")).Visibility == Visibility.Collapsed &&
                shelf.Face.Width < 350 && initial.Tint=="#1C2942","color picker preset, compact and zero frost");
            Save(Render(host,424,452,144),"compact");
            Press(grid,"Reset");
            Check(settings.Result.Size == 100 && settings.Result.Frost == 60 && settings.Result.Transparency == 34 &&
                settings.Result.Tint == initial.Tint, "reset appearance");
            var scene = new DrawingVisual();
            using (var dc = scene.RenderOpen())
            {
                dc.DrawRectangle(new LinearGradientBrush(Color.FromRgb(31,55,130),Color.FromRgb(176,152,230),60),
                    null,new Rect(0,0,860,620));
                dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(30,190,177),Color.FromRgb(0,44,105),60),null,
                    Geometry.Parse("M0 120 Q380 170 420 330 T860 150 L860 620 H0Z"));
                dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(251,151,157),Color.FromRgb(247,198,160),45),null,
                    Geometry.Parse("M 860 85 Q510 125 465 620 H 560 Q510 300 860 185 Z"));
            }
            var sky = new RenderTargetBitmap(860,620,96,96,PixelFormats.Pbgra32);
            sky.Render(scene);
            shelf.Glass.SetSample(new CroppedBitmap(sky,new Int32Rect(436,120,392,380)));
            shelf.Glass.Apply(initial,null);
            Action<string> saveScene = name => {
                var combined = new DrawingVisual();
                using (var dc = combined.RenderOpen())
                {
                    dc.DrawImage(sky,new Rect(0,0,860,620));
                    dc.DrawImage(Render(grid,396,586,144),new Rect(12,17,396,586));
                    dc.DrawImage(Render(host,424,452,144),new Rect(420,104,424,452));
                }
                var result = new RenderTargetBitmap(1290,930,144,144,PixelFormats.Pbgra32);
                result.Render(combined);
                Save(result,name);
            };
            saveScene("appearance");
            ((RadioButton)grid.FindName("GeneralTab")).IsChecked = true;
            grid.Measure(new Size(settings.Width,settings.Height));
            grid.Arrange(new Rect(0,0,settings.Width,settings.Height));
            saveScene("general");
            Check(((ScrollViewer)grid.FindName("Body")).ScrollableHeight < 1,
                "all general settings and commands fit at the default size");
            ((CheckBox)grid.FindName("GameSwitch")).IsChecked = true;
            ((CheckBox)grid.FindName("AnimationSwitch")).IsChecked = false;
            ((CheckBox)grid.FindName("StartupSwitch")).IsChecked = true;
            ((RadioButton)((UniformGrid)grid.FindName("DelayOptions")).Children[0]).IsChecked = true;
            ((RadioButton)grid.FindName("AppearanceTab")).IsChecked = true;
            ((RadioButton)grid.FindName("GeneralTab")).IsChecked = true;
            var edited = settings.GeneralResult;
            Check(edited.Delay == 0 && edited.Startup == true && !edited.Animate && edited.GameActive,
                "switching tabs preserves pending general changes");
            Press(grid,"Reset");
            var defaults = settings.GeneralResult;
            Check(defaults.Delay == 150 && defaults.Startup == false && defaults.Animate && !defaults.GameActive,
                "general reset restores tray defaults");
            ((RadioButton)grid.FindName("PositionTab")).IsChecked = true;
            grid.Measure(new Size(settings.Width,settings.Height));
            grid.Arrange(new Rect(0,0,settings.Width,settings.Height));
            var map = (PositionMap)((Grid)grid.FindName("PositionPreview")).Children[0];
            map.Options.TriggerX = .09;
            map.Options.TriggerY = .52;
            map.Options.PanelX = .34;
            map.Options.PanelY = .39;
            map.Changed();
            saveScene("position");
            Check(((ScrollViewer)grid.FindName("Body")).ScrollableHeight < 1,
                "position preview and both desktop pickers fit without scrolling");
            ((RadioButton)grid.FindName("GeneralTab")).IsChecked = true;
            Press(grid,"Reset");
            ((RadioButton)grid.FindName("PositionTab")).IsChecked = true;
            Check(settings.PositionResult.TriggerX == .09 && settings.PositionResult.PanelY == .39,
                "general reset keeps position draft");
            Press(grid,"Reset");
            Check(settings.PositionResult.IsDefault,"position reset restores clock and bottom right");
            GameEditor(settings);
            shelf.ShowGameMode(true,true);
            saveScene("game");
            shelf.ShowGameMode(false,false);
            settings.Close();
            shelf.Glass.Clear();
            shelf.Glass.Apply(initial,null);
            Arrange(host,452);
        }

        static void ExerciseSettings(Launcher window, Library library, Desktop desk)
        {
            var host = (Grid)window.Content;
            Check(((Border)host.FindName("ImagePlane")).Background is ImageBrush,"background sampled on show");
            bool seen = false;
            var inspect = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            inspect.Tick += delegate {
                var help = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(d => d.IsVisible);
                if (help==null) return;
                inspect.Stop();
                var content = (Grid)help.Content;
                seen = ((StackPanel)content.FindName("HelpBody")).IsVisible &&
                    !((StackPanel)content.FindName("Editor")).IsVisible;
                Press(content,"Save");
            };
            inspect.Start();
            Press(host,"Help");
            Check(seen && window.IsVisible,"help opens and returns to panel");
            foreach (bool save in new[] {false,true})
            {
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
                bool changed = false;
                timer.Tick += delegate {
                    var dialog = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(d => d.IsVisible);
                    if (dialog == null) return;
                    timer.Stop();
                    Grid grid = (Grid)dialog.Content;
                    ((TextBox)grid.FindName("WidthPx")).Text="512";
                    ((TextBox)grid.FindName("HeightPx")).Text="360";
                    ((TextBox)grid.FindName("Columns")).Text="5";
                    ((TextBox)grid.FindName("Rows")).Text="2";
                    ((Slider)grid.FindName("Scale")).Value = 125;
                    ((Slider)grid.FindName("Frost")).Value = 31;
                    ((Slider)grid.FindName("Transparency")).Value = 52;
                    ((Button)((UniformGrid)grid.FindName("Swatches")).Children[2]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    ((RadioButton)grid.FindName("GameTab")).IsChecked = true;
                    ((RadioButton)grid.FindName("OnProgram")).IsChecked = true;
                    ((TextBox)grid.FindName("ProgramName")).Text = "FloatDeskMissing_3abcf";
                    window.Observe(new Pixel(0,0));
                    Box bounds;
                    Desktop.GetWindowRect(new WindowInteropHelper(window).Handle,out bounds);
                    changed = bounds.Width == 640+desk.Px(32) && bounds.Height == 450+desk.Px(32)+desk.Screen.Bottom-desk.Work.Bottom &&
                        ((UniformGrid)host.FindName("Tiles")).Columns==5 && bounds.Right == desk.Work.Right &&
                        bounds.Bottom == desk.Screen.Bottom && window.IsVisible;
                    Press(grid, save ? "Save" : "Cancel");
                };
                timer.Start();
                Press(host,"Settings");
                Check(library.Game.Trigger == (save ? GameTrigger.Programs : GameTrigger.Off) &&
                    library.Game.Programs.Count == (save ? 1 : 0),save ? "save game options" : "cancel game options");
                Check(changed && library.Style.Size == (save ? 125 : 100) &&
                    ((UniformGrid)host.FindName("Tiles")).Rows==(save ? 2 : 3) &&
                    Math.Abs(window.Width-(save ? 640/desk.Scale+32 : 424))<.9,
                    save ? "live resize and save" : "live resize and cancel");
            }
            var persisted = Library.Load(Path.Combine(folder,"profile"));
            Check(persisted.Game.Programs.Single()=="FloatDeskMissing_3abcf.exe","program saved directly from input");
            Check(persisted.Style.Frost == 31 && persisted.Style.Transparency == 52 && persisted.Style.Tint == "#005D61" &&
                persisted.Style.Columns==5 && persisted.Style.Rows==2 && persisted.Style.WidthPx==512 && persisted.Style.HeightPx==360,
                "saved changes reloaded");
            library.SetAppearance(new Appearance());
            // Restore the initial dimensions for the next open.
        }
    }
}

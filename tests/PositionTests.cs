using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace FloatDesk
{
    internal partial class Tests
    {
        static void PositionTests()
        {
            var root = Path.Combine(folder,"positions");
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root,"library.xml"),"<Library><Delay>300</Delay></Library>");
            var data = Library.Load(root);
            var desk = new Desktop {
                Scale = 1.5, Screen = new Box { Left=-1920, Top=-180, Bottom=900 },
                Work = new Box { Left=-1860, Top=-180, Bottom=900 },
                Clock = new Box { Left=-160,Top=840,Right=-48,Bottom=900 }
            };
            var pos = data.Position.Copy();
            var corner = new Pixel(-1,899);
            Check(pos.IsDefault && pos.Hot(desk,corner) && pos.Hot(desk,new Pixel(-100,875)) &&
                !pos.Hot(desk,new Pixel(-100,858)),"legacy profile retains date and corner");
            var map = new PositionMap(desk,pos,null) { StylePreview=new Appearance() };
            map.Measure(new Size(320,180));
            map.Arrange(new Rect(0,0,320,180));
            Check(map.Begin(new Point(309,176)),"grab miniature trigger");
            map.Drag(new Point(-30,-20));
            Check(pos.TriggerX==0 && pos.TriggerY==0 && pos.Hot(desk,new Pixel(-1920,-180)) &&
                !pos.Hot(desk,corner) && !pos.Hot(desk,new Pixel(-1921,-180)) && pos.PanelX==1 && pos.PanelY==1,
                "trigger clamps to screen and replaces default zone");
            Check(map.Begin(new Point(267,130)),"grab miniature panel");
            map.Drag(new Point(-70,-30));
            Check(map.PanelBounds.Left==desk.Work.Left && map.PanelBounds.Top==desk.Work.Top &&
                pos.TriggerX==0 && pos.TriggerY==0,"panel respects a left taskbar and negative origin");
            pos.PanelX = .5;
            pos.PanelY = .5;
            Check(map.PanelBounds.Left == -1248 && map.PanelBounds.Top == 51,"center panel at 150 percent");
            map.StylePreview = new Appearance { Size=200,WidthPx=3000,HeightPx=3000 };
            Check(map.PanelBounds.Equals(desk.Work),"oversized panel stays in work area");
            pos.Move(false,desk,map.PanelBounds,100,200);
            Check(pos.PanelX==.5 && pos.PanelY==.5,"fitted panel remembers anchor when resized");
            data.SetSettings(data.Style,data.Game,position:pos);
            pos.PanelX = 0;
            data.Preferences(500,false);
            var saved = Library.Load(root);
            Check(saved.Position.PanelX==.5 && saved.Position.TriggerX==0 && saved.Delay==500,
                "save copies position and tray changes preserve it");
            pos = new PositionOptions { PanelX=-1,PanelY=1.5,TriggerX=double.NaN,TriggerY=double.NegativeInfinity };
            pos.Normalize();
            Check(pos.PanelX==0 && pos.PanelY==1 && pos.AtClock,"invalid position values normalized");
            var host = new Grid();
            var face = new Grid { Width=300,Height=200 };
            host.Children.Add(face);
            var genie = new Genie(host,face,delegate {});
            Arrange(host,200);
            foreach (var start in new[] { new Point(-200,90), new Point(650,110), new Point(120,-400),
                new Point(135,700), new Point(132,83) })
            {
                genie.Capture(start,1,200);
                var view = host.Children.OfType<Viewport3D>().Single();
                var model = (Model3DGroup)((ModelVisual3D)view.Children[0]).Content;
                var mesh = (MeshGeometry3D)((GeometryModel3D)model.Children[1]).Geometry;
                genie.Frame(.45);
                bool valid = mesh.Positions.All(p => p.X>=0 && p.X<=300.001 && p.Y<=0 && p.Y>=-200.001);
                genie.Frame(1);
                Check(valid && mesh.Positions.First()==new Point3D(0,0,0) &&
                    mesh.Positions.Last()==new Point3D(300,-200,0),"unfold and align from " + start);
                genie.CompleteOpen();
            }
        }

        static void PositionDesktop(Desktop desk)
        {
            string root = Path.Combine(folder,"desktop-positions-" + desk.Screen.Left);
            var data = Library.Load(root);
            data.Preferences(0,false);
            var window = new Launcher(data,false);
            var host = (Grid)window.Content;
            var corner = new Pixel(desk.Screen.Right-1,desk.Screen.Bottom-1);
            window.Observe(corner);
            foreach (bool save in new[] {false,true})
            {
                var timer = new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(120) };
                int picks = 0;
                bool covered = true;
                timer.Tick += delegate {
                    var overlay = Application.Current.Windows.OfType<Window>().FirstOrDefault(w =>
                        w.Title=="FloatDesk · 桌面定位" && w.IsVisible);
                    if (overlay != null)
                    {
                        var picker = (PositionMap)((Grid)overlay.Content).Children[0];
                        Box actual;
                        Desktop.GetWindowRect(new WindowInteropHelper(overlay).Handle,out actual);
                        if (!actual.Equals(desk.Screen))
                            Console.WriteLine("Overlay {0},{1} {2} x {3}",actual.Left,actual.Top,actual.Width,actual.Height);
                        covered &= actual.Equals(desk.Screen) && desk.Px(picker.ActualWidth)==desk.Screen.Width &&
                            desk.Px(picker.ActualHeight)==desk.Screen.Height;
                        if (picks++ == 0)
                        {
                            picker.Begin(new Point(0,0));
                            overlay.Close();
                        }
                        else
                        {
                            picker.Begin(new Point(picker.ActualWidth/2,picker.ActualHeight/2));
                            picker.Drag(new Point(-picker.ActualWidth,picks==2 ? -picker.ActualHeight : picker.ActualHeight*2));
                            picker.Confirmed();
                        }
                    }
                };
                window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(delegate {
                    var dialog = Application.Current.Windows.OfType<SettingsWindow>().First(d => d.IsVisible);
                    var grid = (Grid)dialog.Content;
                    ((RadioButton)grid.FindName("PositionTab")).IsChecked = true;
                    Press(grid,"PickPanel");
                    covered &= dialog.PositionResult.IsDefault;
                    Press(grid,"PickPanel");
                    Press(grid,"PickTrigger");
                    timer.Stop();
                    covered &= window.Opacity==1 && dialog.Opacity==1;
                    Press(grid,save ? "Save" : "Cancel");
                }));
                timer.Start();
                Press(host,"Settings");
                Check(picks==3 && covered && window.IsVisible && data.Position.IsDefault!=save,
                    save ? "real-size desktop picking and save" : "cancel overlay and pending positions");
            }
            Box bounds;
            Desktop.GetWindowRect(new WindowInteropHelper(window).Handle,out bounds);
            Check(bounds.Left==desk.Work.Left && bounds.Top==desk.Work.Top &&
                bounds.Height==desk.Px(412) && Library.Load(root).Position.TriggerX==0,
                "saved position moves open panel immediately");
            window.Dismiss(true);
            window.Observe(corner);
            Check(!window.IsVisible,"old trigger disabled");
            var trigger = new Pixel(desk.Screen.Left,desk.Screen.Bottom-1);
            window.Observe(trigger);
            window.Observe(new Pixel(desk.Screen.Right-10,desk.Screen.Top+10));
            Pump(470);
            window.Observe(new Pixel(desk.Screen.Right-10,desk.Screen.Top+10));
            Check(window.IsVisible,"keep open while travelling from custom trigger");
            window.Observe(new Pixel(bounds.Left+desk.Px(64),bounds.Top+desk.Px(64)));
            window.Observe(corner);
            Pump(245);
            window.Observe(corner);
            Check(!window.IsVisible,"ordinary auto-close after reaching custom panel");
            window.Close();
        }
    }
}

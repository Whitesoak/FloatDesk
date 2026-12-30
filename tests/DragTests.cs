using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FloatDesk
{
    internal partial class Tests
    {
        static DragDropEffects DragEvent(Shelf shelf, RoutedEvent action, Point pos, params string[] paths)
        {
            var payload = paths.Length == 0 ? new DataObject("FloatDesk.Entry","move") :
                new DataObject(DataFormats.FileDrop, paths);
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), BindingFlags.NonPublic |
                BindingFlags.Instance, null, new object[] { payload, DragDropKeyStates.LeftMouseButton,
                    DragDropEffects.Copy | DragDropEffects.Move, shelf.Host.FindName("DragLayer"), pos }, null);
            args.RoutedEvent = action;
            shelf.Host.RaiseEvent(args);
            return args.Effects;
        }

        static void DragTests()
        {
            var profile = Path.Combine(folder,"drag-profile");
            var library = Library.Load(profile);
            var shelf = new Shelf(library);
            var host = shelf.Host;
            var tiles = (UniformGrid)host.FindName("Tiles");
            var layer = (Canvas)host.FindName("DragLayer");
            var names = new[] { "文档", "会议纪要.docx", "设计稿", "计划.xlsx", "需求.pdf", "参考图片",
                "风景.png", "笔记.txt", "演示.pptx", "项目", "清单.csv", "归档", "报告.pdf", "下载" };
            var files = names.Select(name => Path.Combine(folder, name)).ToArray();
            foreach (string file in files)
            {
                if (Path.HasExtension(file)) File.WriteAllText(file, "");
                else Directory.CreateDirectory(file);
            }
            Arrange(host,452);
            double w = layer.ActualWidth / 4, h = layer.ActualHeight / 3;
            Func<int,Point> cell = i => new Point((i % 4 + .5) * w, (i / 4 + .5) * h);
            Func<int,Vector> shift = i => tiles.Children[i].RenderTransform.Transform(new Point()) - new Point();
            var enter = DragDrop.PreviewDragEnterEvent;
            var over = DragDrop.PreviewDragOverEvent;
            var drop = DragDrop.PreviewDropEvent;
            var leave = DragDrop.PreviewDragLeaveEvent;
            DragEvent(shelf, enter, cell(4), files[0]);
            Check(layer.Children.Count == 2 && ((Canvas)layer.Children[0]).Children.Count == 1 &&
                library.Items.Count == 0, "empty shelf previews only the first available slot");
            DragEvent(shelf, leave, cell(4), files[0]);
            Pump(50);
            Check(layer.Children.Count == 0 && !Directory.Exists(profile), "external cancel leaves the library untouched");
            shelf.Import(files.Take(12).ToArray());
            Arrange(host,452);
            Pump(500);
            string config = Path.Combine(profile, "library.xml");
            string before = File.ReadAllText(config);
            var source = library.Items[1];
            shelf.Drag(source, delegate {
                Check(DragEvent(shelf,enter,cell(6)) == DragDropEffects.Move &&
                    tiles.Children[1].Opacity == 0 && layer.Children.Count == 2, "internal drag lifts one icon");
                var ghost = (Grid)layer.Children[1];
                Check(ghost.Opacity > 0 && ghost.Opacity < 1 && !layer.IsHitTestVisible,
                    "translucent drag icon cannot intercept the pointer");
                if (SystemParameters.ClientAreaAnimation)
                {
                    Pump(60);
                    Console.WriteLine("Drag preview horizontal movement {0:F1} / {1:F1}", shift(2).X, -w);
                    Check(tiles.Children[2].RenderTransform.HasAnimatedProperties,
                        "neighbor positions use animated transforms");
                }
                Pump(240);
                Check((shift(2)-new Vector(-w,0)).Length < 1 && (shift(4)-new Vector(3*w,-h)).Length < 1 &&
                    shift(7).Length < 1, "forward drag shifts the intervening items across rows");
                Save(Render(host,424,452,144), "drag-forward");
                double x = ghost.RenderTransform.Value.OffsetX;
                DragEvent(shelf, over, cell(0));
                Pump(240);
                Check((shift(0)-new Vector(w,0)).Length < 1 && shift(4).Length < 1 &&
                    ghost.RenderTransform.Value.OffsetX < x, "backward drag and ghost follow the new target");
                Check(File.ReadAllText(config) == before && library.Items[1] == source, "hovering does not commit the order");
            });
            Pump(240);
            Check(layer.Children.Count == 0 && tiles.IsHitTestVisible && shift(0).Length < 1 &&
                tiles.Children[1].Opacity == 1 && !shelf.Busy, "cancel restores all icons and hit testing");
            shelf.Drag(source, delegate {
                DragEvent(shelf, enter, cell(6));
                DragEvent(shelf, over, cell(3));
                DragEvent(shelf, over, cell(6));
                Check(DragEvent(shelf, drop, cell(6)) == DragDropEffects.Move, "internal drop after quick reversals");
            });
            Pump(230);
            Check(Library.Load(profile).Items[6].Id == source.Id && shift(6).Length < 1,
                "final pointer position persists and lands on the grid");

            string[] batch = { files[0], files[12], files[12], files[13] };
            var pos = cell(3) + new Vector(-w * .21,h * .15);
            DragEvent(shelf, enter, pos, batch);
            DragEvent(shelf, leave, pos, batch);
            DragEvent(shelf, enter, pos, batch);
            Pump(500);
            Check(((Canvas)layer.Children[0]).Children.Count == 2 && ((Grid)layer.Children[1]).Children[0] is Image &&
                (shift(3)-new Vector(-2*w,h)).Length < 1 && tiles.Children[10].Opacity == 0,
                "external drag reserves only new slots, shows the shell icon and previews overflow");
            Save(Render(host,424,452,144), "drag-insert");
            var oldOrder = library.Items.Select(i => i.Source).ToList();
            oldOrder.InsertRange(3,files.Skip(12));
            Check(DragEvent(shelf,drop,pos,batch) == DragDropEffects.Copy &&
                Library.Load(profile).Items.Select(i => i.Source).SequenceEqual(oldOrder) && shelf.FirstVisible == 0,
                "insert at pointer in selection order and retain displaced items on the next page");
            Wheel(shelf,-120);
            Arrange(host,452);
            Check(shelf.FirstVisible == 12 && shelf.DropIndex(cell(9),true) == 14 &&
                shelf.DropIndex(cell(1),true) == 13, "insertion on later pages and in empty space");
            string extra = Path.Combine(folder,"more.lnk");
            File.WriteAllText(extra,"test");
            try { library.Add(new[] { extra, Path.Combine(folder,"missing.file") }, 3); }
            catch (FileNotFoundException) { }
            Check(library.Items.Select(i => i.Source).SequenceEqual(oldOrder) &&
                Directory.GetFiles(Path.Combine(profile,"Links")).Length == 0, "failed insertion rolls back copied links");
            shelf.ApplyStyle(new Appearance { Columns = 5, Rows = 3, Size = 80 }, null, 0);
            Arrange(host,452);
            var last = new Point(layer.ActualWidth * .96,layer.ActualHeight * .9);
            Check(DragEvent(shelf,enter,last,files[1]) == DragDropEffects.None && layer.Children.Count == 0,
                "duplicates alone do not displace icons");
            DragEvent(shelf,leave,last,files[1]);
            Pump(40);
            DragEvent(shelf,enter,last,extra);
            Check(shelf.DropIndex(last,true) == 14 && ((Canvas)layer.Children[0]).Children.Count == 1,
                "scaled five-column grid accepts an external shortcut in the final empty cell");
            DragEvent(shelf,drop,last,extra);
            var saved = Library.Load(profile);
            Check(saved.Items.Last().Source == extra && File.Exists(saved.Target(saved.Items.Last())) &&
                File.Exists(extra), "dropping a shortcut appends a copy without moving the original");
        }
    }
}

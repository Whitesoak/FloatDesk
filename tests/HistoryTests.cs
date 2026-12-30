using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FloatDesk
{
    internal partial class Tests
    {
        static void HistoryLaunch()
        {
            var recent = Directory.CreateDirectory(Path.Combine(folder, "launch")).FullName;
            string probe = Path.Combine(recent, "HistoryProbe.exe");
            string signal = Path.Combine(recent, "history.ok");
            File.Copy(typeof(Tests).Assembly.Location, probe);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(Path.Combine(recent, "recent.lnk"));
            link.TargetPath = probe;
            link.Arguments = "--must-not-run";
            link.Save();
            var shelf = new Shelf(Library.Load(Path.Combine(folder, "launch-profile")),
                (limit, cancel) => RecentItems.Read(recent, limit, cancel));
            bool collapsed = false;
            shelf.Collapse = delegate { collapsed = true; };
            Click(shelf, "History");
            var tiles = (UniformGrid)shelf.Host.FindName("Tiles");
            for (int i=0; i<100 && tiles.Children.Count == 0; i++) Pump(30);
            Check(tiles.Children.Count == 1, "history shows available items without padding");
            ((Button)tiles.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            for (int i=0; i<50 && !File.Exists(signal); i++) Pump(50);
            Pump(150);
            Check(collapsed && File.Exists(signal) && File.ReadAllText(signal) == "0",
                "history opens the actual target without link arguments and dismisses the panel");
        }

        static void HistoryTests()
        {
            var recent = Directory.CreateDirectory(Path.Combine(folder, "Recent")).FullName;
            var files = Directory.CreateDirectory(Path.Combine(folder, "示例 项目")).FullName;
            string profile = Path.Combine(folder, "history-profile");
            var library = Library.Load(profile);
            library.Style.Columns = 5;
            library.Style.Rows = 3;
            var shelf = new Shelf(library, (limit, cancel) => RecentItems.Read(recent, limit, cancel));
            var host = shelf.Host;
            var tiles = (UniformGrid)host.FindName("Tiles");
            var message = (Viewbox)host.FindName("HistoryMessage");
            var status = (TextBlock)host.FindName("HistoryStatus");
            var button = (Button)host.FindName("History");
            var tools = (StackPanel)button.Parent;
            int index = tools.Children.IndexOf(button);
            Check(tools.Children[index-1] == host.FindName("Settings") && tools.Children[index+1] == host.FindName("GameMode"),
                "history clock between settings and game mode");
            Action wait = delegate {
                for (int i=0; i<250 && status.Text.StartsWith("正在"); i++) Pump(20);
                Arrange(host, 452);
            };
            Click(shelf, "History");
            wait();
            Check(message.Visibility == Visibility.Visible && status.Text.StartsWith("暂无") &&
                ((Grid)host.FindName("Empty")).Visibility == Visibility.Collapsed, "empty history has its own message");
            Save(Render(host,424,452,144), "history-empty");
            Click(shelf, "History");
            Check(!Directory.Exists(profile), "reading history creates no profile");

            string[] names = { "项目资料", "会议纪要.docx", "设计稿", "计划.xlsx", "需求说明.pdf",
                "参考图片", "示意图.png", "备忘.txt", "演示.pptx", "代码",
                "报告.pdf", "下载", "日志.txt", "清单.csv", "归档", "其他", "笔记.txt" };
            var paths = names.Select(n => Path.Combine(files, n)).ToArray();
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            DateTime now = DateTime.UtcNow;
            Action<string, int> addLink = (path, order) => {
                string name = Path.Combine(recent, "记录 " + order + ".lnk");
                dynamic link = shell.CreateShortcut(name);
                link.TargetPath = path;
                link.Save();
                File.SetLastWriteTimeUtc(name, now.AddMinutes(-order));
            };
            for (int i=0; i<paths.Length; i++)
            {
                if (Path.HasExtension(paths[i])) File.WriteAllText(paths[i], "");
                else Directory.CreateDirectory(paths[i]);
                addLink(paths[i], i);
            }
            addLink(paths[1], 30);
            addLink(paths[0], -1);
            addLink(Path.Combine(files, "missing.txt"), -2);
            File.WriteAllText(Path.Combine(recent, "broken.lnk"), "invalid");
            string temp = Path.Combine(files, "~$temp.docx");
            File.WriteAllText(temp, "");
            addLink(temp, -3);
            var all = RecentItems.Read(recent, 100, CancellationToken.None);
            Check(all.Select(i => i.Source).SequenceEqual(paths) && all[0].Folder && !all[1].Folder &&
                all[1].Name == names[1], "recent files and folders ordered by link time, unique and valid");
            shelf.Import(paths);
            string config = Path.Combine(profile, "library.xml");
            string before = File.ReadAllText(config);
            Click(shelf, "History");
            wait();
            Check(tiles.Columns == 5 && tiles.Rows == 3 && tiles.Children.Count == 15 &&
                tiles.Children.Cast<Button>().Select(b => ((Entry)b.Tag).Source).SequenceEqual(paths.Take(15)) &&
                tiles.Children.Cast<Button>().All(b => b.ContextMenu == null) &&
                ((Border)host.FindName("Badge")).Visibility == Visibility.Collapsed, "read-only 5 by 3 history with no count");
            Wheel(shelf, 120);
            Check(shelf.FirstVisible == 15 && tiles.Children.Count == 15, "history wheel leaves the shortcut page alone");
            Pump(500);
            Save(Render(host,424,452,144), "history-5x3");
            shelf.ApplyStyle(new Appearance { Columns = 4, Rows = 3 }, null, 15);
            wait();
            Check(tiles.Columns == 4 && tiles.Rows == 3 && tiles.Children.Cast<Button>()
                .Select(b => ((Entry)b.Tag).Source).SequenceEqual(paths.Take(12)),
                "4 by 3 history shows exactly the latest 12 valid items");
            Pump(500);
            Save(Render(host,424,452,144), "history");
            shelf.ApplyStyle(new Appearance { Columns = 3, Rows = 2 }, null, 15);
            wait();
            Check(tiles.Children.Count == 6 && tiles.Columns == 3 && tiles.Rows == 2, "history follows live grid edits");
            shelf.ApplyStyle(library.Style, null, 15);
            Click(shelf, "History");
            Pump(150);
            Check(tiles.Children.Count == 2 && ((Button)tiles.Children[0]).Tag == library.Items[15] &&
                ((TextBlock)host.FindName("Count")).Text == "2 / 2" && File.ReadAllText(config) == before,
                "return to original shortcut page, ignoring late history loads without saving");
            addLink(paths.Last(), -4);
            Click(shelf, "History");
            wait();
            Check(((Entry)((Button)tiles.Children[0]).Tag).Source == paths.Last(), "reopen refreshes recent items");
            DragEvent(shelf, DragDrop.PreviewDragEnterEvent, new Point(15,15), files);
            Check(tiles.Children.Count == 2 && ((Button)tiles.Children[0]).Tag == library.Items[15],
                "file drag over history previews insertion on the shortcut page");
            DragEvent(shelf, DragDrop.PreviewDragLeaveEvent, new Point(15,15), files);
            Pump(30);
            wait();
            Check(tiles.Children.Count == 15 && ((Entry)((Button)tiles.Children[0]).Tag).Source == paths.Last(),
                "cancelled external drag returns to history");
            shelf.Import(new[] { files });
            Check(library.Items.Count == 18 && ((Button)tiles.Children[2]).Tag == library.Items.Last(),
                "import from history returns to the newly added shortcut");
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FloatDesk
{
    internal sealed partial class SettingsWindow
    {
        GameOptions gameDraft;
        bool appearanceValid;
        public GameOptions GameResult { get { return gameDraft.Copy(); } }

        void SetupGame(GameOptions initial)
        {
            Get<RadioButton>("AppearanceTab").Checked += delegate { SelectSection(false); };
            Get<RadioButton>("GameTab").Checked += delegate { SelectSection(true); };
            Get<RadioButton>("ManualOnly").Checked += delegate { SelectTrigger(GameTrigger.Off); };
            Get<RadioButton>("OnFullscreen").Checked += delegate { SelectTrigger(GameTrigger.Fullscreen); };
            Get<RadioButton>("OnProgram").Checked += delegate { SelectTrigger(GameTrigger.Programs); };
            Get<Button>("BrowsePrograms").Click += delegate {
                var dialog = new Microsoft.Win32.OpenFileDialog {
                    Title = "选择要检测的程序（可多选）", Multiselect = true, Filter = "应用程序 (*.exe)|*.exe" };
                if (dialog.ShowDialog(this) == true) AddPrograms(dialog.FileNames.Select(Path.GetFileName));
            };
            Get<Button>("AddProgram").Click += delegate { AddTypedProgram(); };
            var input = Get<TextBox>("ProgramName");
            input.PreviewKeyDown += (s,e) => {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                AddTypedProgram();
            };
            input.TextChanged += delegate { ValidateSettings(); };
            SetGame(initial.Copy());
        }

        void SelectSection(bool game)
        {
            Get<StackPanel>("Editor").Visibility = game ? Visibility.Collapsed : Visibility.Visible;
            Get<StackPanel>("GameEditor").Visibility = game ? Visibility.Visible : Visibility.Collapsed;
            Get<ScrollViewer>("Body").ScrollToTop();
        }

        void SetGame(GameOptions options)
        {
            gameDraft = options;
            Get<TextBox>("ProgramName").Clear();
            string name = options.Trigger == GameTrigger.Fullscreen ? "OnFullscreen" :
                options.Trigger == GameTrigger.Programs ? "OnProgram" : "ManualOnly";
            Get<RadioButton>(name).IsChecked = true;
            DrawPrograms();
        }

        void SelectTrigger(GameTrigger trigger)
        {
            gameDraft.Trigger = trigger;
            Get<StackPanel>("ProgramEditor").Visibility =
                trigger == GameTrigger.Programs ? Visibility.Visible : Visibility.Collapsed;
            ValidateSettings();
        }

        void AddTypedProgram()
        {
            var input = Get<TextBox>("ProgramName");
            string name = GameOptions.Executable(input.Text);
            if (name == null) return;
            input.Clear();
            AddPrograms(new[] { name });
        }

        internal void AddPrograms(IEnumerable<string> programs)
        {
            foreach (var item in programs)
            {
                string name = GameOptions.Executable(item);
                if (name != null && !gameDraft.Programs.Contains(name,StringComparer.OrdinalIgnoreCase))
                    gameDraft.Programs.Add(name);
            }
            DrawPrograms();
        }

        void DrawPrograms()
        {
            var list = Get<StackPanel>("ProgramList");
            list.Children.Clear();
            foreach (string name in gameDraft.Programs)
            {
                var row = new DockPanel { Height = 29 };
                var remove = new Button { Content = "×", FontSize = 17, Padding = new Thickness(8,0,8,0), ToolTip = "移除 " + name };
                AutomationProperties.SetName(remove,"移除 " + name);
                remove.Click += delegate { gameDraft.Programs.Remove(name); DrawPrograms(); };
                DockPanel.SetDock(remove,Dock.Right);
                row.Children.Add(remove);
                row.Children.Add(new TextBlock { Text = name, ToolTip = name, FontSize = 13, Margin = new Thickness(8,0,4,0),
                    TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                list.Children.Add(row);
            }
            ValidateSettings();
        }

        void ValidateSettings()
        {
            string input = Get<TextBox>("ProgramName").Text;
            bool empty = string.IsNullOrWhiteSpace(input);
            bool typed = GameOptions.Executable(input) != null;
            bool invalid = !empty && !typed;
            int count = gameDraft.Programs.Count;
            bool valid = gameDraft.Trigger != GameTrigger.Programs || (!invalid && (count > 0 || typed));
            Get<TextBlock>("ProgramHint").Visibility = input.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("AddProgram").IsEnabled = typed;
            var label = Get<TextBlock>("ProgramLabel");
            label.Text = invalid ? "请输入文件名，不含路径" : count == 0 ? "请添加要检测的程序" : "按进程名检测  ·  " + count + " 个";
            label.Foreground = invalid ? Brushes.LightSalmon : (Brush)content.Resources["Mint"];
            var save = Get<Button>("Save");
            save.IsEnabled = valid && appearanceValid;
            save.Opacity = save.IsEnabled ? 1 : .45;
            Get<RadioButton>("GameTab").Content = valid ? "游戏模式" : "游戏模式 !";
            Get<RadioButton>("AppearanceTab").Content = appearanceValid ? "外观" : "外观 !";
        }
    }
}

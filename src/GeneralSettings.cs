using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace FloatDesk
{
    internal sealed class GeneralSettings
    {
        public static readonly int[] Delays = { 0, 150, 300, 500 };
        public static string DelayLabel(int ms) { return ms == 0 ? "立即" : ms + " 毫秒"; }

        public int Delay = 150;
        public bool Animate = true;
        public bool? Startup = false;
        public bool GameActive, Automatic;
    }

    internal sealed partial class SettingsWindow
    {
        int delay;
        public Action AddFiles, OpenHelp;
        public bool ExitRequested { get; private set; }

        public GeneralSettings GeneralResult
        {
            get
            {
                var startup = Get<CheckBox>("StartupSwitch");
                return new GeneralSettings {
                    Delay = delay, Animate = Get<CheckBox>("AnimationSwitch").IsChecked == true,
                    Startup = startup.IsEnabled ? startup.IsChecked : null,
                    GameActive = Get<CheckBox>("GameSwitch").IsChecked == true
                };
            }
        }

        void SetupGeneral(GeneralSettings initial)
        {
            var options = Get<UniformGrid>("DelayOptions");
            foreach (int ms in GeneralSettings.Delays)
            {
                var choice = new RadioButton {
                    Content = GeneralSettings.DelayLabel(ms), Tag = ms, Padding = new Thickness(0),
                    Style = (Style)content.Resources["Section"]
                };
                choice.Checked += delegate { SelectDelay(ms); };
                options.Children.Add(choice);
            }
            if (!initial.Startup.HasValue)
            {
                var startup = Get<CheckBox>("StartupSwitch");
                startup.IsEnabled = false;
                startup.Tag = "无法读取当前用户的启动项";
            }
            if (initial.Automatic)
                Get<CheckBox>("GameSwitch").Tag = "已自动开启，关闭仅对本次触发生效";
            Get<Button>("GeneralAdd").Click += delegate { if (AddFiles != null) AddFiles(); };
            Get<Button>("GeneralHelp").Click += delegate { if (OpenHelp != null) OpenHelp(); };
            Get<Button>("GeneralExit").Click += delegate {
                if (MessageBox.Show(this, "退出 FloatDesk？未保存的设置将丢失。", "退出 FloatDesk",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
                ExitRequested = true;
                Close();
            };
            SetGeneral(initial);
        }

        void SelectDelay(int value)
        {
            delay = value;
            Get<TextBlock>("DelayLabel").Text = GeneralSettings.DelayLabel(value);
        }

        void SetGeneral(GeneralSettings value)
        {
            // A migrated profile may contain a delay other than the four presets.
            SelectDelay(value.Delay);
            foreach (RadioButton button in Get<UniformGrid>("DelayOptions").Children)
                button.IsChecked = (int)button.Tag == delay;
            Get<CheckBox>("AnimationSwitch").IsChecked = value.Animate;
            Get<CheckBox>("StartupSwitch").IsChecked = value.Startup == true;
            Get<CheckBox>("GameSwitch").IsChecked = value.GameActive;
        }
    }
}

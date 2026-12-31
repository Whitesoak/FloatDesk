using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace FloatDesk
{
    internal partial class Tests
    {
        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);

        // Exercise actual WinForms mouse handling without moving the user's pointer.
        static void MenuClick(Forms.ToolStripItem item)
        {
            var menu = item.Owner;
            var rect = item.Bounds;
            var point = new IntPtr(((rect.Top + rect.Height/2) << 16) | (rect.Left + rect.Width/2));
            SendMessage(menu.Handle, 0x200, IntPtr.Zero, point);
            SendMessage(menu.Handle, 0x201, new IntPtr(1), point);
            SendMessage(menu.Handle, 0x202, IntPtr.Zero, point);
            Pump(80);
        }

        static void TrayMenuTests()
        {
            string root = Path.Combine(folder,"tray");
            string key = @"Software\FloatDeskTest-" + Guid.NewGuid().ToString("N");
            var startup = new LoginStartup(typeof(Tests).Assembly.Location,key);
            var library = Library.Load(root);
            var launcher = new Launcher(library,false,startup);
            try
            {
                var menu = launcher.TrayMenu;
                Func<string,Forms.ToolStripMenuItem> find = label => menu.Items.OfType<Forms.ToolStripMenuItem>()
                    .Single(i => i.Text.StartsWith(label));
                var motion = find("神奇效果");
                var game = find("游戏模式");
                var delay = find("悬停时间");
                var login = find("开机自启");
                var slow = (Forms.ToolStripMenuItem)delay.DropDownItems[3];
                menu.Show(100,120);
                Pump(100);
                MenuClick(motion);
                Check(menu.Visible && !motion.Checked && !library.Animate, "tray stays open after animation change");
                MenuClick(game);
                Check(menu.Visible && game.Checked, "second tray change without reopening");
                delay.ShowDropDown();
                Pump(100);
                MenuClick(slow);
                Check(menu.Visible && !delay.DropDown.Visible && slow.Checked && library.Delay == 500 &&
                    delay.DropDownItems.OfType<Forms.ToolStripMenuItem>().Count(i => i.Checked) == 1,
                    "delay selection preserves main tray menu and updates check mark");
                MenuClick(login);
                Check(menu.Visible && startup.Enabled && login.Checked, "continue with startup after the delay submenu");
                MenuClick(login);
                Check(menu.Visible && !startup.Enabled && !login.Checked, "second startup click uses live state");
                // Post to our test window so WinForms' message filter sees an outside
                // click. Calling Close(reason) bypasses its native menu cleanup.
                var outside = new System.Windows.Interop.WindowInteropHelper(launcher).Handle;
                PostMessage(outside,0x201,new IntPtr(1),IntPtr.Zero);
                PostMessage(outside,0x202,IntPtr.Zero,IntPtr.Zero);
                Pump(100);
                Check(!menu.Visible, "outside click dismisses the menu after consecutive changes");
                menu.Show(100,120);
                Pump(80);
                MenuClick(find("打开 FloatDesk"));
                Check(!menu.Visible && launcher.IsVisible, "commands dismiss the menu");

                foreach (bool save in new[] { false,true })
                {
                    bool initial = false, returned = false;
                    var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
                    timer.Tick += delegate {
                        var dialog = Application.Current.Windows.OfType<SettingsWindow>().FirstOrDefault(d => d.IsVisible);
                        if (dialog == null) return;
                        timer.Stop();
                        var grid = (Grid)dialog.Content;
                        ((RadioButton)grid.FindName("GeneralTab")).IsChecked = true;
                        var state = dialog.GeneralResult;
                        initial = state.Delay == 500 && !state.Animate && state.Startup == false && state.GameActive;
                        ((RadioButton)((UniformGrid)grid.FindName("DelayOptions")).Children[2]).IsChecked = true;
                        ((CheckBox)grid.FindName("AnimationSwitch")).IsChecked = true;
                        ((CheckBox)grid.FindName("StartupSwitch")).IsChecked = true;
                        ((CheckBox)grid.FindName("GameSwitch")).IsChecked = false;
                        if (save)
                        {
                            var helpTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
                            helpTimer.Tick += delegate {
                                var help = Application.Current.Windows.OfType<SettingsWindow>()
                                    .FirstOrDefault(w => w.IsVisible && w.Owner == dialog);
                                if (help == null) return;
                                helpTimer.Stop();
                                Press((Grid)help.Content,"Save");
                            };
                            helpTimer.Start();
                            Press(grid,"GeneralHelp");
                            returned = dialog.IsVisible && dialog.GeneralResult.Delay == 300;
                        }
                        Press(grid,save ? "Save" : "Cancel");
                    };
                    timer.Start();
                    Press((Grid)launcher.Content,"Settings");
                    Check(initial, "general settings reflect tray choices");
                    if (save) Check(returned, "help returns to the pending general edits");
                    var saved = Library.Load(root);
                    Check(saved.Delay == (save ? 300 : 500) && saved.Animate == save &&
                        startup.Enabled == save && game.Checked != save, save ? "save all general choices" : "cancel all general choices");
                }
                menu.Show(100,120);
                Pump(80);
                Check(login.Checked && motion.Checked && !game.Checked && !slow.Checked &&
                    ((Forms.ToolStripMenuItem)delay.DropDownItems[2]).Checked, "tray refreshes after settings save");
                MenuClick(motion);
                var escape = Forms.Message.Create(menu.Handle,0x100,new IntPtr(27),IntPtr.Zero);
                menu.PreProcessMessage(ref escape);
                Pump(100);
                Check(!menu.Visible, "Escape closes the tray menu");
            }
            finally
            {
                launcher.Close();
                Registry.CurrentUser.DeleteSubKey(key,false);
                Pump(200);
            }
        }
    }
}

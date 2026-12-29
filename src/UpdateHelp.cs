using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;

namespace FloatDesk
{
    internal sealed partial class SettingsWindow
    {
        UpdateMonitor monitor;
        CancellationTokenSource download;
        bool helpClosed;

        void SetupUpdates(UpdateMonitor updates)
        {
            monitor = updates;
            Get<TextBlock>("UpdatePolicy").Visibility = Visibility.Visible;
            Get<TextBlock>("VersionLabel").Text = "FloatDesk  v" + ReleaseInfo.Current;
            if (monitor == null) return;
            monitor.Changed += ShowUpdates;
            Get<Button>("CheckUpdate").Click += delegate { monitor.Check(true); };
            Get<Button>("ReleasePage").Click += delegate {
                if (monitor.Available == null) return;
                try { Process.Start(new ProcessStartInfo(monitor.Available.Page) { UseShellExecute=true }); }
                catch (Exception) { Get<TextBlock>("UpdateStatus").Text = "无法打开浏览器"; }
            };
            Get<Button>("InstallUpdate").Click += delegate { ConfirmUpdate(); };
            Closed += delegate {
                helpClosed = true;
                monitor.Changed -= ShowUpdates;
                if (download != null) download.Cancel();
            };
            Loaded += delegate { monitor.Check(false); };
            ShowUpdates();
        }

        void ShowUpdates()
        {
            if (download != null || helpClosed) return;
            var release = monitor.Available;
            var check = Get<Button>("CheckUpdate");
            check.Content = monitor.Checking ? "检查中…" : monitor.Failed ? "重试" : "检查更新";
            check.IsEnabled = !monitor.Checking;
            Get<Button>("Save").Content = release == null ? "知道了" : "稍后";
            Get<StackPanel>("ReleaseDetails").Visibility = release == null ? Visibility.Collapsed : Visibility.Visible;
            var status = Get<TextBlock>("UpdateStatus");
            status.Text = monitor.Checking ? "正在检查稳定版…" :
                monitor.Failed ? "未能连接 GitHub，请重试" :
                release != null ? "发现新版 " + release.Tag :
                monitor.Checked ? "已是最新稳定版" : "启动后自动检查更新";
            if (release == null) return;
            var install = Get<Button>("InstallUpdate");
            install.IsEnabled = !monitor.Checking && !monitor.Failed;
            install.Visibility = release.CanInstall ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("ReleasePage").Content = release.CanInstall ? "完整说明 ↗" : "查看说明并手动下载 ↗";
            string notes = (release.Notes ?? "").Trim();
            notes = Regex.Replace(notes,@"(?m)^#+[ \t]*","").Replace("**","").Replace("\r","").Replace("\n\n","\n");
            Get<TextBlock>("ReleaseNotes").Text = notes.Length > 0 ? notes.Substring(0,Math.Min(500,notes.Length)) :
                "可前往 GitHub 查看本次更新的详细信息。";
        }

        async void ConfirmUpdate()
        {
            var release = monitor.Available;
            if (release == null || !release.CanInstall || download != null || monitor.Failed || monitor.Checking) return;
            if (MessageBox.Show(this,"下载并安装 FloatDesk " + release.Tag + "？\n\n更新后会重启到托盘，保留快捷方式和设置。",
                "确认更新",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No) != MessageBoxResult.Yes) return;
            var request = download = new CancellationTokenSource();
            Get<TextBlock>("UpdatePolicy").Text = "下载期间可取消，取消后不安装";
            Get<Button>("CheckUpdate").IsEnabled = Get<Button>("InstallUpdate").IsEnabled = false;
            Get<Button>("Save").Content = "取消";
            var status = Get<TextBlock>("UpdateStatus");
            status.Text = "正在下载 " + release.Tag + "…";
            try
            {
                byte[] bytes = await Task.Run(() => release.Download(request.Token));
                // Closing Help abandons this request, including any pending restart.
                if (helpClosed || Application.Current.Dispatcher.HasShutdownStarted) return;
                UpdateInstaller.Install(release,bytes);
            }
            catch (Exception error)
            {
                download = null;
                if (helpClosed) return;
                Get<TextBlock>("UpdatePolicy").Text = "每天自动检查，确认后才更新";
                ShowUpdates();
                status.Text = error is InvalidDataException || error is BadImageFormatException ?
                    "文件校验失败，未安装" : "更新失败，可重试或手动下载";
                Get<Button>("ReleasePage").Content = "手动下载 ↗";
                return;
            }
            finally { download = null; request.Dispose(); }
            Application.Current.Shutdown();
        }
    }
}

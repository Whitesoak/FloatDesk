using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;

namespace FloatDesk
{
    internal partial class Tests
    {
        static ReleaseInfo SampleRelease(string version,byte[] file=null,bool preview=false,string host="github.com")
        {
            if (file==null) file=new byte[] {1,2,3};
            string digest;
            using (var sha = SHA256.Create()) digest = BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
            string body = @"{""tag_name"":""vVERSION"",""draft"":false,""prerelease"":PREVIEW,
                ""body"":""## 更新说明\n\n- 支持在帮助中检查更新。\n- 保留本地快捷方式和设置。"",
                ""assets"":[{""name"":""FloatDesk.exe"",""size"":SIZE,""digest"":""sha256:DIGEST"",
                ""browser_download_url"":""https://HOST/Whitesoak/FloatDesk/releases/download/vVERSION/FloatDesk.exe""}]}";
            return ReleaseInfo.Parse(Encoding.UTF8.GetBytes(body.Replace("VERSION",version)
                .Replace("PREVIEW",preview ? "true" : "false").Replace("HOST",host)
                .Replace("SIZE",file.Length.ToString()).Replace("DIGEST",digest)));
        }

        static void WaitForCheck(UpdateMonitor updates)
        {
            for (int i=0;i<150 && updates.Checking;i++) Pump(20);
            if (updates.Checking) throw new Exception("Update check timeout");
        }

        static void UpdateTests()
        {
            bool rejected=false;
            try { SampleRelease("9.1.0",preview:true); } catch (InvalidDataException) { rejected=true; }
            Check(rejected,"ignore prereleases");
            rejected=false;
            try { SampleRelease("1.0.1/other"); } catch (InvalidDataException) { rejected=true; }
            Check(rejected,"reject malformed release tags");
            Check(!SampleRelease("1.0.0").CanInstall && !SampleRelease(ReleaseInfo.Current.ToString()).CanInstall,
                "no downgrade or reinstall");
            Check(!SampleRelease("9.1.0",host:"other.invalid").CanInstall &&
                !ReleaseInfo.AssetLocation(new Uri("http://github.com/example")) &&
                !ReleaseInfo.AssetLocation(new Uri("https://github.com.other.invalid/example")) &&
                ReleaseInfo.AssetLocation(new Uri("https://release-assets.githubusercontent.com/asset")),
                "only allow HTTPS GitHub release downloads");
            var next = SampleRelease("9.10.0");
            bool cancelled=false;
            try { next.Download(new System.Threading.CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled=true; }
            Check(cancelled,"cancel before download starts");
            rejected=false;
            try { UpdateInstaller.Verify(next,new MemoryStream(new byte[]{3,2,1})); }
            catch (InvalidDataException) { rejected=true; }
            Check(rejected,"SHA-256 mismatch rejected before replacement");

            int checks=0;
            var monitor = new UpdateMonitor(delegate {
                checks++;
                if (checks==1) throw new IOException("offline");
                return checks==2 ? next : SampleRelease(ReleaseInfo.Current.ToString());
            });
            var help = new SettingsWindow(null,updates:monitor);
            Grid grid = (Grid)help.Content;
            monitor.Check(false);
            WaitForCheck(monitor);
            Check(monitor.Failed && ((Button)grid.FindName("CheckUpdate")).IsEnabled,"offline check offers retry");
            Press(grid,"CheckUpdate");
            WaitForCheck(monitor);
            Check(monitor.Available==next && next.CanInstall && !monitor.Failed &&
                ((StackPanel)grid.FindName("ReleaseDetails")).Visibility==Visibility.Visible &&
                ((Button)grid.FindName("InstallUpdate")).IsEnabled && !((Button)grid.FindName("InstallUpdate")).IsDefault &&
                (string)((Button)grid.FindName("Save")).Content=="稍后","new stable version offered, default is later");
            grid.Measure(new Size(help.Width,help.Height));
            grid.Arrange(new Rect(0,0,help.Width,help.Height));
            Save(Render(grid,(int)help.Width,(int)help.Height,144),"available");
            Press(grid,"Save");
            monitor.Check(false);
            Check(checks==2 && monitor.Available==next,"later closes help without download or repeated automatic checks");
            monitor.Check(true);
            WaitForCheck(monitor);
            Check(checks==3 && monitor.Available==null && !monitor.Failed,"manual recheck bypasses cache");

            var dir = Directory.CreateDirectory(Path.Combine(folder,"更新 测试")).FullName;
            string probe = Path.Combine(dir,"UpdateProbe.exe");
            string candidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"FloatDesk.exe");
            File.Copy(typeof(Tests).Assembly.Location,probe);
            using (var child = Process.Start(new ProcessStartInfo(probe,"--update-probe \""+candidate+"\"") {
                UseShellExecute=false, CreateNoWindow=true, WorkingDirectory=dir }))
            {
                Check(child.WaitForExit(15000) && child.ExitCode==0,"running EXE rollback and replacement in isolated folder");
            }
            Check(File.ReadAllBytes(probe).SequenceEqual(File.ReadAllBytes(candidate)) &&
                File.ReadAllBytes(probe+".previous").SequenceEqual(File.ReadAllBytes(typeof(Tests).Assembly.Location)) &&
                Directory.GetFiles(dir,"*.tmp").Length==0,"backup preserved and temporary files cleaned");
        }

        static int UpdateProbe(string path)
        {
            try
            {
                string target = typeof(Tests).Assembly.Location;
                if (Path.GetFileName(target)!="UpdateProbe.exe") return 2;
                byte[] bytes = File.ReadAllBytes(path);
                var release = SampleRelease(ReleaseInfo.Current.ToString(),bytes);
                bool rollback=false;
                try { UpdateInstaller.Replace(target,release,bytes,delegate { throw new IOException("simulated start failure"); }); }
                catch (IOException) { rollback=true; }
                if (!rollback || !File.Exists(target) || File.Exists(target+".previous")) return 3;
                UpdateInstaller.Replace(target,release,bytes,delegate {});
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }

        static int CheckUpdateNetwork()
        {
            try
            {
                var release = ReleaseInfo.Latest();
                Console.WriteLine("GitHub stable {0}, local {1}, update eligible {2}",release.Tag,ReleaseInfo.Current,release.CanInstall);
                using (var source = new MemoryStream(release.Download())) UpdateInstaller.Verify(release,source);
                Console.WriteLine("Verified {0} bytes, SHA256 {1}",release.Size,release.Hash);
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e); return 1; }
        }
    }
}

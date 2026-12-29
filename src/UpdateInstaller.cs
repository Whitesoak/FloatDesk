using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;

namespace FloatDesk
{
    internal static class UpdateInstaller
    {
        public static void WaitForPrevious(string[] args)
        {
            int pid;
            if (args.Length != 3 || args[0] != "--tray" || args[1] != "--after-update" ||
                !int.TryParse(args[2],out pid) || pid <= 0) return;
            try
            {
                using (var previous = Process.GetProcessById(pid)) previous.WaitForExit(15000);
            }
            catch (ArgumentException) { } // The previous instance has already exited.
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
        }

        public static void Install(ReleaseInfo release,byte[] bytes)
        {
            if (!release.CanInstall) throw new InvalidDataException();
            string target = Assembly.GetExecutingAssembly().Location;
            Replace(target,release,bytes,delegate {
                using (var current = Process.GetCurrentProcess())
                using (var next = Process.Start(new ProcessStartInfo(target,"--tray --after-update " + current.Id) {
                    WorkingDirectory = Path.GetDirectoryName(target), UseShellExecute = false }))
                {
                    if (next == null || next.WaitForExit(350)) throw new IOException("新版启动失败");
                }
            });
        }

        internal static void Verify(ReleaseInfo release,Stream data)
        {
            if (data.Length != release.Size || release.Hash == null) throw new InvalidDataException();
            using (var sha = SHA256.Create())
            {
                string actual = BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");
                if (!String.Equals(actual,release.Hash,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("下载文件校验失败");
            }
        }

        internal static void Replace(string target,ReleaseInfo release,byte[] bytes,Action start)
        {
            string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            string backup = target + ".previous";
            using (var file = new FileStream(staged,FileMode.CreateNew,FileAccess.Write,FileShare.None))
            {
                try { file.Write(bytes,0,bytes.Length); file.Flush(true); }
                catch { file.Close(); File.Delete(staged); throw; }
            }
            try
            {
                using (var input = File.OpenRead(staged)) Verify(release,input);
                var assembly = AssemblyName.GetAssemblyName(staged);
                if (assembly.Name != "FloatDesk" || assembly.Version.ToString(3) != release.Number.ToString() ||
                    assembly.Version.Revision != 0) throw new InvalidDataException("下载文件版本不符");
                // Windows allows a running image to be renamed in its own directory.
                // Leave the old executable in place as a recovery copy after success.
                if (File.Exists(backup))
                {
                    if (AssemblyName.GetAssemblyName(backup).Name != "FloatDesk") throw new IOException();
                    File.Delete(backup);
                }
                File.Move(target,backup);
                try
                {
                    File.Move(staged,target);
                    try { start(); }
                    catch { File.Move(target,staged); throw; }
                }
                catch { File.Move(backup,target); throw; }
            }
            finally { if (File.Exists(staged)) File.Delete(staged); }
        }
    }
}

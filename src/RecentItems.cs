using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

namespace FloatDesk
{
    internal static class RecentItems
    {
        public static List<Entry> Load(int limit, CancellationToken cancel)
        {
            return Read(Environment.GetFolderPath(Environment.SpecialFolder.Recent), limit, cancel);
        }

        internal static List<Entry> Read(string folder, int limit, CancellationToken cancel)
        {
            var items = new List<Entry>();
            if (String.IsNullOrEmpty(folder) || limit <= 0 || cancel.IsCancellationRequested) return items;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var buffer = new StringBuilder(32768);
            // The link timestamp tracks use, even when the target file wasn't edited.
            var links = new DirectoryInfo(folder).EnumerateFiles("*.lnk")
                .OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase);
            foreach (var link in links)
            {
                if (cancel.IsCancellationRequested) break;
                try
                {
                    string path = Target(link.FullName, buffer);
                    // Never probe network shares or mapped network drives while drawing the panel.
                    if (path.Length < 3 || path[1] != ':' || path[2] != '\\' ||
                        new DriveInfo(path.Substring(0, 1)).DriveType == DriveType.Network) continue;
                    path = Path.GetFullPath(path);
                    if (path.Length > 3) path = path.TrimEnd('\\');
                    if (!seen.Add(path)) continue;
                    var attributes = File.GetAttributes(path);
                    if ((attributes & (FileAttributes.Hidden | FileAttributes.Temporary)) != 0) continue;
                    bool directory = (attributes & FileAttributes.Directory) != 0;
                    string name = directory ? new DirectoryInfo(path).Name : Path.GetFileName(path);
                    if (String.IsNullOrWhiteSpace(name) || (!directory && (name.StartsWith("~$", StringComparison.Ordinal)
                        || name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)))) continue;
                    var entry = new Entry { Id = Guid.NewGuid(), Source = path, Name = name, Folder = directory };
                    if (entry.IsShortcut) continue;
                    items.Add(entry);
                    if (items.Count == limit) break;
                }
                // A stale, unreadable or malformed link must not hide older valid targets.
                catch (COMException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
            }
            return items;
        }

        // Read just the saved path. Do not run the .lnk, use its arguments or resolve missing targets.
        static string Target(string file, StringBuilder path)
        {
            var link = (IShellLinkW)new ShellLink();
            try
            {
                ((IPersistFile)link).Load(file, 0);
                const int SLGP_RAWPATH = 4;
                path.Clear();
                if (link.GetPath(path, path.Capacity, IntPtr.Zero, SLGP_RAWPATH) != 0) return "";
                return Environment.ExpandEnvironmentVariables(path.ToString());
            }
            finally { Marshal.ReleaseComObject(link); }
        }

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellLinkW
        {
            [PreserveSig]
            int GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int capacity, IntPtr data, int flags);
        }
    }
}

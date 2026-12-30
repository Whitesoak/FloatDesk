using System;
using System.IO;
using Microsoft.Win32;

namespace FloatDesk
{
    internal partial class Tests
    {
        static void CheckLoginStartup()
        {
            // Isolate these tests from the user's real Windows login items.
            string path = @"Software\FloatDeskTest-" + Guid.NewGuid().ToString("N");
            string exe = Path.Combine(folder, "应用 1", "FloatDesk.exe");
            var startup = new LoginStartup(exe, path);
            try
            {
                Check(!startup.Enabled, "login startup defaults to off");
                using (var key = Registry.CurrentUser.CreateSubKey(path))
                {
                    key.SetValue("Other", "untouched");
                    Func<bool> unexpected = delegate { throw new Exception("Unexpected replacement prompt"); };
                    startup.SetEnabled(true, unexpected);
                    startup.SetEnabled(true, unexpected);
                    Check((string)key.GetValue("FloatDesk") == "\"" + exe + "\" --tray" &&
                        new LoginStartup(exe.ToUpperInvariant(), path).Enabled, "quoted tray command persists for this copy");
                    startup.SetEnabled(false, unexpected);
                    Check(!startup.Enabled && key.GetValue("FloatDesk") == null &&
                        (string)key.GetValue("Other") == "untouched", "disable removes only FloatDesk");

                    key.SetValue("FloatDesk", "other command");
                    startup.SetEnabled(false, unexpected);
                    startup.SetEnabled(true, () => false);
                    Check(!startup.Enabled && (string)key.GetValue("FloatDesk") == "other command",
                        "preserve another registration unless replacement is confirmed");
                    startup.SetEnabled(true, () => true);
                    Check(startup.Enabled, "confirmed change to a new location");
                    bool rejected = false;
                    try { new LoginStartup(new string('x', 252), path).SetEnabled(true, () => true); }
                    catch (PathTooLongException) { rejected = true; }
                    Check(rejected && startup.Enabled, "reject overlong Run command without losing the old entry");
                }
            }
            finally { Registry.CurrentUser.DeleteSubKey(path, false); }
        }
    }
}

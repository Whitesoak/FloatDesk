using System;
using System.IO;
using Microsoft.Win32;

namespace FloatDesk
{
    internal sealed class LoginStartup
    {
        const string Name = "FloatDesk";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        readonly string keyPath, command;

        public LoginStartup(string executable, string keyPath = RunKey)
        {
            this.keyPath = keyPath;
            command = "\"" + executable + "\" --tray";
        }

        public bool Enabled
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(keyPath))
                    return key != null && Matches(key.GetValue(Name));
            }
        }

        bool Matches(object value)
        {
            return String.Equals(value as string, command, StringComparison.OrdinalIgnoreCase);
        }

        public void SetEnabled(bool enabled, Func<bool> confirmReplace)
        {
            // Windows limits the entire Run command, including quotes and arguments.
            if (enabled && command.Length > 260)
                throw new PathTooLongException("开机自启命令超过 260 个字符，请将 FloatDesk 移到较短的路径后重试。");

            using (var key = Registry.CurrentUser.CreateSubKey(keyPath))
            {
                object existing = key.GetValue(Name);
                if (Matches(existing) == enabled) return;
                if (enabled)
                {
                    if (existing != null && !confirmReplace()) return;
                    key.SetValue(Name, command, RegistryValueKind.String);
                }
                else key.DeleteValue(Name, false);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace FloatDesk
{
    public enum GameTrigger { Off, Fullscreen, Programs }

    public sealed class GameOptions
    {
        public GameTrigger Trigger;
        public List<string> Programs = new List<string>();

        public GameOptions Copy()
        {
            return new GameOptions { Trigger = Trigger, Programs = new List<string>(Programs) };
        }

        public static string Executable(string input)
        {
            string name = (input ?? "").Trim().Trim('"');
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            if (!name.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) name += ".exe";
            return name.Length > 255 || name.Length <= 4 ? null : name;
        }

        internal void Normalize()
        {
            Programs = (Programs ?? new List<string>()).Select(Executable).Where(n => n != null)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (Trigger == GameTrigger.Programs && Programs.Count == 0) Trigger = GameTrigger.Off;
        }
    }

    // A manual switch lasts until toggled again or the app exits. Dismissing an
    // automatic trigger silences only the current continuous match.
    internal sealed class GameMode
    {
        GameOptions options = new GameOptions();
        bool manual, matched, dismissed;
        long nextCheck;
        public bool Active { get { return manual || (matched && !dismissed); } }
        public bool Automatic { get { return Active && !manual; } }

        public void Configure(GameOptions value)
        {
            if (options.Trigger == value.Trigger &&
                options.Programs.SequenceEqual(value.Programs,StringComparer.OrdinalIgnoreCase)) return;
            options = value.Copy();
            matched = dismissed = false;
            nextCheck = 0;
        }

        public void Toggle()
        {
            if (Active)
            {
                manual = false;
                dismissed = matched;
            }
            else if (matched) dismissed = false;
            else manual = true;
        }

        internal void Detect(bool? result)
        {
            if (!result.HasValue) return;
            matched = result.Value;
            if (!matched) dismissed = false;
        }

        public void Poll(long now, bool force)
        {
            if (options.Trigger == GameTrigger.Off || (!force && now < nextCheck)) return;
            bool full = options.Trigger == GameTrigger.Fullscreen;
            nextCheck = now + (full ? 200 : 1000);
            Detect(full ? Desktop.ForegroundFullscreen() : Running(options.Programs));
        }

        // A process snapshot gives file names without opening game processes.
        internal static bool? Running(IEnumerable<string> names)
        {
            var wanted = new HashSet<string>(names,StringComparer.OrdinalIgnoreCase);
            if (wanted.Count == 0) return false;
            uint session;
            if (!ProcessIdToSessionId(GetCurrentProcessId(),out session)) return null;
            IntPtr snapshot = CreateToolhelp32Snapshot(2,0);
            if (snapshot == new IntPtr(-1)) return null;
            try
            {
                var entry = new ProcessEntry { Size = (uint)Marshal.SizeOf(typeof(ProcessEntry)) };
                if (!Process32First(snapshot,ref entry)) return null;
                do
                {
                    uint other;
                    if (wanted.Contains(entry.Name) && ProcessIdToSessionId(entry.Id,out other) && session == other)
                        return true;
                } while (Process32Next(snapshot,ref entry));
                return false;
            }
            finally { CloseHandle(snapshot); }
        }

        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct ProcessEntry
        {
            public uint Size, Usage, Id;
            public IntPtr Heap;
            public uint Module, Threads, Parent;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        }

        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("kernel32.dll")] static extern bool ProcessIdToSessionId(uint process, out uint session);
        [DllImport("kernel32.dll")] static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool Process32First(IntPtr snapshot,ref ProcessEntry entry);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool Process32Next(IntPtr snapshot,ref ProcessEntry entry);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Serialization;

namespace FloatDesk
{
    public sealed class Appearance
    {
        public const int MinWidth = 128, MinHeight = 96, MaxPixels = 32768, MaxCount = 32;
        // Zero keeps the original DPI-aware default until a dimension is edited.
        public int WidthPx, HeightPx;
        public int Columns = 4, Rows = 3;
        public int Size = 100;
        public int Transparency = 34;
        public int Frost = 60;
        public string Tint = "#1C2942";

        public Appearance Copy() { return (Appearance)MemberwiseClone(); }

        internal void Normalize()
        {
            Size = Math.Max(25, Math.Min(200, Size));
            WidthPx = WidthPx < MinWidth ? 0 : Math.Min(MaxPixels, WidthPx);
            HeightPx = HeightPx < MinHeight ? 0 : Math.Min(MaxPixels, HeightPx);
            Columns = Math.Max(1, Math.Min(MaxCount, Columns));
            Rows = Math.Max(1, Math.Min(MaxCount, Rows));
            Transparency = Math.Max(0, Math.Min(90, Transparency));
            Frost = Math.Max(0, Math.Min(100, Frost));
            if (Tint == null || !System.Text.RegularExpressions.Regex.IsMatch(Tint, @"\A#[0-9a-fA-F]{6}\z"))
                Tint = new Appearance().Tint;
        }
    }

    public sealed class Entry
    {
        public Guid Id;
        public string Name;
        public string Source;
        public bool Folder;

        internal bool IsShortcut
        {
            get
            {
                if (Folder) return false;
                var ext = Path.GetExtension(Source);
                return ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)
                    || ext.Equals(".url", StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    public sealed class Library
    {
        public List<Entry> Items = new List<Entry>();
        public int Delay = 150;
        public bool Animate = true;
        public Appearance Style = new Appearance();
        public GameOptions Game = new GameOptions();
        public PositionOptions Position = new PositionOptions();
        private string root;
        private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(Library));
        private string Config { get { return Path.Combine(root, "library.xml"); } }

        public static Library Load(string folder)
        {
            var data = new Library { root = folder };
            if (!File.Exists(data.Config)) return data;
            using (var reader = XmlReader.Create(data.Config,
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                data = (Library)Serializer.Deserialize(reader);
            data.root = folder;
            if (data.Items.Any(i => i == null || String.IsNullOrWhiteSpace(i.Source) ||
                String.IsNullOrWhiteSpace(i.Name) || i.Id == Guid.Empty)
                || data.Items.Select(i => i.Id).Distinct().Count() != data.Items.Count)
                throw new InvalidDataException("快捷方式列表存在无效项目。");
            data.Delay = Math.Max(0, Math.Min(1500, data.Delay));
            if (data.Style == null) data.Style = new Appearance();
            data.Style.Normalize();
            if (data.Game == null) data.Game = new GameOptions();
            data.Game.Normalize();
            if (data.Position == null) data.Position = new PositionOptions();
            data.Position.Normalize();
            return data;
        }

        public string Target(Entry item)
        {
            if (!item.IsShortcut) return item.Source;
            return Path.Combine(root, "Links", item.Id.ToString("N") + Path.GetExtension(item.Source));
        }

        [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
        private static extern bool MoveFileEx(string from, string to, int flags);

        private void Save()
        {
            Directory.CreateDirectory(root);
            string temp = Config + ".tmp";
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write))
                Serializer.Serialize(stream, this);
            // Same-directory rename with replace and write-through, including on removable drives.
            if (!MoveFileEx(temp, Config, 1 | 8))
                throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }

        public void Preferences(int delay, bool animate)
        {
            SetSettings(Style, Game, delay, animate);
        }

        public void SetAppearance(Appearance next)
        {
            SetSettings(next, Game);
        }

        public void SetSettings(Appearance next, GameOptions game, int? delay = null, bool? animate = null,
            PositionOptions position = null)
        {
            Appearance previous = Style;
            var previousGame = Game;
            var previousPosition = Position;
            int previousDelay = Delay;
            bool previousAnimation = Animate;
            Style = next.Copy();
            Style.Normalize();
            Game = game.Copy();
            Game.Normalize();
            Position = (position ?? Position).Copy();
            Position.Normalize();
            Delay = Math.Max(0, Math.Min(1500, delay ?? Delay));
            Animate = animate ?? Animate;
            try { Save(); }
            catch
            {
                Style = previous;
                Game = previousGame;
                Position = previousPosition;
                Delay = previousDelay;
                Animate = previousAnimation;
                throw;
            }
        }

        // Preview and commit must reserve the same number of slots, including for mixed batches.
        internal IEnumerable<string> NewPaths(IEnumerable<string> paths)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in Items)
            {
                seen.Add(item.Source);
                if (item.IsShortcut) seen.Add(Target(item));
            }
            foreach (string path in paths)
            {
                string source = Path.GetFullPath(path);
                if (seen.Add(source)) yield return source;
            }
        }

        // Keep shell link arguments, working directory, icons and other metadata intact.
        public int Add(IEnumerable<string> paths, int index = -1)
        {
            int before = Items.Count;
            if (index < 0 || index > before) index = before;
            var batch = new List<Entry>();
            try
            {
                foreach (string source in NewPaths(paths))
                {
                    bool folder = Directory.Exists(source);
                    if (!folder && !File.Exists(source)) throw new FileNotFoundException("找不到文件 " + source);
                    string name = folder ? new DirectoryInfo(source).Name : Path.GetFileNameWithoutExtension(source);
                    var entry = new Entry { Id = Guid.NewGuid(), Source = source, Folder = folder,
                        Name = String.IsNullOrWhiteSpace(name) ? Path.GetFileName(source) : name };
                    if (entry.IsShortcut)
                    {
                        Directory.CreateDirectory(Path.Combine(root, "Links"));
                        File.Copy(source, Target(entry));
                    }
                    batch.Add(entry);
                }
                if (batch.Count == 0) return 0;
                Items.InsertRange(index, batch);
                Save();
                return batch.Count;
            }
            catch
            {
                if (Items.Count > before) Items.RemoveRange(index, Items.Count - before);
                foreach (var item in batch) DeleteCopy(item);
                throw;
            }
        }

        private void DeleteCopy(Entry item)
        {
            if (!item.IsShortcut) return;
            try { File.Delete(Target(item)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Remove(Entry item)
        {
            int index = Items.IndexOf(item);
            Items.RemoveAt(index);
            try { Save(); }
            catch { Items.Insert(index, item); throw; }
            DeleteCopy(item);
        }

        public void Move(Entry item, int index)
        {
            int from = Items.IndexOf(item);
            if (from == index || from < 0 || index < 0 || index >= Items.Count) return;
            Items.RemoveAt(from);
            Items.Insert(index, item);
            try { Save(); }
            catch { Items.RemoveAt(index); Items.Insert(from, item); throw; }
        }
    }
}

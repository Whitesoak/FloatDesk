using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace FloatDesk
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Pixel
    {
        public int X, Y;
        public Pixel(int x, int y) { X = x; Y = y; }
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Box
    {
        public int Left, Top, Right, Bottom;
        public int Width { get { return Right - Left; } }
        public int Height { get { return Bottom - Top; } }
        public bool Has(Pixel p)
        {
            return p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
        }
    }

    internal sealed class Desktop
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo
        {
            public int Size;
            public Box Bounds, Work;
            public uint Flags;
        }

        public Box Screen, Work, Clock;
        public double Scale;

        public int Px(double dip) { return (int)Math.Round(dip * Scale); }

        public bool Hot(Pixel p)
        {
            if (!Screen.Has(p)) return false;
            // A narrow extension lets the user throw the pointer into the corner.
            if (p.X >= Screen.Right - Px(155) && p.Y >= Screen.Bottom - Px(10)) return true;
            return Clock.Has(p) && p.Y >= Clock.Top + Clock.Height / 2;
        }

        public bool NearPanel(Pixel p, double w, double h)
        {
            if (!Screen.Has(p)) return false;
            if (Hot(p)) return true;
            int bottomGap = p.Y - Work.Bottom;
            if (bottomGap > 0 && p.X < Screen.Right - Px(180)) return false;
            return p.X >= Work.Right - Px(w - 9) && p.Y >= Work.Bottom - Px(h - 9);
        }

        internal static bool Covers(Box client, Box monitor)
        {
            return client.Left <= monitor.Left + 1 && client.Top <= monitor.Top + 1 &&
                client.Right >= monitor.Right - 1 && client.Bottom >= monitor.Bottom - 1;
        }

        // Compare the client area with the entire monitor. Window frames on
        // maximized applications may extend past the work area.
        internal static bool? ForegroundFullscreen()
        {
            IntPtr window = GetForegroundWindow();
            if (window == IntPtr.Zero) return null;
            uint process;
            GetWindowThreadProcessId(window,out process);
            if (process == GetCurrentProcessId()) return null;
            return FullscreenWindow(window);
        }

        internal static bool FullscreenWindow(IntPtr window)
        {
            if (!IsWindowVisible(window) || IsIconic(window) || window == GetShellWindow()) return false;
            var name = new StringBuilder(64);
            GetClassName(window,name,name.Capacity);
            switch (name.ToString())
            {
                case "Progman": case "WorkerW": case "Shell_TrayWnd":
                case "Shell_SecondaryTrayWnd": return false;
            }
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            var origin = new Pixel(0,0);
            Box client;
            if (!GetMonitorInfo(MonitorFromWindow(window,0),ref info) ||
                !GetClientRect(window,out client) || !ClientToScreen(window,ref origin)) return false;
            client.Left += origin.X;
            client.Right += origin.X;
            client.Top += origin.Y;
            client.Bottom += origin.Y;
            return Covers(client,info.Bounds);
        }

        public static Desktop At(Pixel p)
        {
            IntPtr monitor = MonitorFromPoint(p, 2);
            var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
            if (!GetMonitorInfo(monitor, ref info)) return null;
            uint dpi, y;
            if (GetDpiForMonitor(monitor, 0, out dpi, out y) != 0) dpi = 96;
            var desk = new Desktop { Screen = info.Bounds, Work = info.Work, Scale = dpi / 96.0 };
            string bar = (info.Flags & 1) == 1 ? "Shell_TrayWnd" : "Shell_SecondaryTrayWnd";
            IntPtr hwnd = IntPtr.Zero;
            while ((hwnd = FindWindowEx(IntPtr.Zero, hwnd, bar, null)) != IntPtr.Zero)
            {
                if (MonitorFromWindow(hwnd, 0) != monitor) continue;
                EnumChildWindows(hwnd, delegate(IntPtr child, IntPtr data) {
                    var name = new StringBuilder(64);
                    GetClassName(child, name, name.Capacity);
                    Box rect;
                    if ((name.ToString() == "TrayClockWClass" || name.ToString() == "ClockButton")
                        && IsWindowVisible(child) && GetWindowRect(child, out rect)
                        && rect.Bottom > desk.Screen.Bottom - desk.Px(8) && rect.Height > 0)
                    {
                        desk.Clock = rect;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
                break;
            }
            if (desk.Clock.Width == 0)
                desk.Clock = new Box { Left = desk.Screen.Right - desk.Px(138), Right = desk.Screen.Right - desk.Px(12),
                    Top = desk.Screen.Bottom - desk.Px(40), Bottom = desk.Screen.Bottom };
            return desk;
        }

        // Position in physical pixels on the target monitor. WPF handles WM_DPICHANGED.
        public void Place(IntPtr hwnd, double width, double height)
        {
            int w = Px(width), h = Px(height);
            Move(hwnd, Work.Right - w, Screen.Bottom - h, w, h);
        }

        internal static void Move(IntPtr hwnd, int x, int y, int w, int h)
        {
            SetWindowPos(hwnd, new IntPtr(-1), x,y,w,h,0x0010);
        }

        public static BitmapSource Icon(string file)
        {
            IShellItemImageFactory factory = null;
            IntPtr image = IntPtr.Zero;
            try
            {
                Guid id = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(file, IntPtr.Zero, ref id, out factory) != 0) return null;
                if (factory.GetImage(new Pixel(96, 96), 0x04, out image) != 0 || image == IntPtr.Zero) return null;
                BitmapSource bitmap = Imaging.CreateBitmapSourceFromHBitmap(image, IntPtr.Zero,
                    Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bitmap.Freeze();
                return bitmap;
            }
            finally
            {
                if (image != IntPtr.Zero) DeleteObject(image);
                if (factory != null) Marshal.ReleaseComObject(factory);
            }
        }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b")]
        private interface IShellItemImageFactory
        {
            [PreserveSig] int GetImage(Pixel size, uint flags, out IntPtr bitmap);
        }
        [DllImport("shell32.dll", CharSet=CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(string path, IntPtr ctx, ref Guid id,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory item);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] internal static extern bool GetCursorPos(out Pixel point);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out Box rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr hwnd,ref Pixel pt);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
        [DllImport("kernel32.dll")] static extern uint GetCurrentProcessId();
        [DllImport("user32.dll")] internal static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")] internal static extern bool GetWindowRect(IntPtr hwnd, out Box rect);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Pixel pt, int flags);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
        private delegate bool Visit(IntPtr child, IntPtr data);
        [DllImport("user32.dll")] private static extern bool EnumChildWindows(IntPtr parent, Visit visit, IntPtr data);
        [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int count);
        [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hwnd, IntPtr order, int x, int y, int w, int h, uint flags);
    }
}

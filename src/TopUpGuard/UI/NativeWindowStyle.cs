using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;

namespace TopUpGuard.UI
{
    internal static class NativeWindowStyle
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct Margins
        {
            public int LeftWidth;
            public int RightWidth;
            public int TopHeight;
            public int BottomHeight;
        }

        public static void ApplyRoundedShadow(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return;
            try
            {
                var pref = 2;
                DwmSetWindowAttribute(hwnd, 33, ref pref, sizeof(int));

                var dark = 1;
                DwmSetWindowAttribute(hwnd, 20, ref dark, sizeof(int));

                var margins = new Margins { LeftWidth = 1, RightWidth = 1, TopHeight = 1, BottomHeight = 1 };
                DwmExtendFrameIntoClientArea(hwnd, ref margins);
            }
            catch
            {
            }
        }

        public static Size GetNativeClientSize(IntPtr hwnd)
        {
            RECT r;
            if (hwnd != IntPtr.Zero && GetClientRect(hwnd, out r))
            {
                return new Size(r.Right - r.Left, r.Bottom - r.Top);
            }
            return Size.Empty;
        }

        public static void SetNativeWindowSize(IntPtr hwnd, int width, int height)
        {
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(hwnd, IntPtr.Zero, 0, 0, width, height, 0x0002 | 0x0004 | 0x0010 | 0x0020);
        }

        public static void CenterOnWorkArea(IntPtr hwnd, bool nearCursor)
        {
            if (hwnd == IntPtr.Zero) return;
            IntPtr mon;
            POINT pt;
            if (nearCursor && GetCursorPos(out pt))
            {
                mon = MonitorFromPoint(pt, 2);
            }
            else
            {
                mon = MonitorFromWindow(hwnd, 2);
            }

            var mi = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
            if (mon == IntPtr.Zero || !GetMonitorInfo(mon, ref mi)) return;

            RECT wr;
            if (!GetWindowRect(hwnd, out wr)) return;
            var w = wr.Right - wr.Left;
            var h = wr.Bottom - wr.Top;
            if (w <= 0 || h <= 0) return;

            var work = Rectangle.FromLTRB(mi.rcWork.Left, mi.rcWork.Top, mi.rcWork.Right, mi.rcWork.Bottom);
            var pos = WindowPlacement.CenterInWorkArea(work, new Size(w, h));
            SetWindowPos(hwnd, IntPtr.Zero, pos.X, pos.Y, 0, 0, 0x0001 | 0x0004 | 0x0010);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X, Y; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        public static int GetWindowDpi(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return 96;
            try
            {
                var dpi = GetDpiForWindow(hwnd);
                return dpi > 0 ? (int)dpi : 96;
            }
            catch
            {
                return 96;
            }
        }

        public static void TrimWorkingSet()
        {
            try
            {
                SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, new IntPtr(-1), new IntPtr(-1));
            }
            catch
            {
            }
        }

        public static int GetGuiCount(bool userObjects)
        {
            try
            {
                return GetGuiResources(Process.GetCurrentProcess().Handle, userObjects ? 1u : 0u);
            }
            catch
            {
                return -1;
            }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

        [DllImport("dwmapi.dll")]
        private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins pMarInset);

        [DllImport("kernel32.dll")]
        private static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr dwMinimumWorkingSetSize, IntPtr dwMaximumWorkingSetSize);

        [DllImport("user32.dll")]
        private static extern int GetGuiResources(IntPtr hProcess, uint uiFlags);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);
    }
}

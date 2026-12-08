using System;
using System.Text;

namespace Viewers
{
    /// <summary>全屏检测（插件自己实现一份，不依赖主程序内部类）</summary>
    internal static class FullscreenHelper
    {
        private enum UserNotificationState
        {
            NotPresent = 1,
            Busy = 2,
            RunningD3DFullScreen = 3,
            PresentationMode = 4,
            AcceptsNotifications = 5,
            QuietTime = 6,
            App = 7
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int state);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowThreadProcessId(IntPtr hWnd, out int pid);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowText(IntPtr hWnd, StringBuilder s, int n);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder s, int n);

        public static bool IsFullscreen()
        {
            try
            {
                if (SHQueryUserNotificationState(out int s) == 0)
                {
                    var st = (UserNotificationState)s;
                    if (st == UserNotificationState.RunningD3DFullScreen ||
                        st == UserNotificationState.Busy ||
                        st == UserNotificationState.PresentationMode)
                        return true;
                }
            }
            catch (Exception ex) { LiveHelper.PluginApi.ApiDiag.Ignore("Viewers", "忽略的异常", ex); }
            return false;
        }

        /// <summary>
        /// 前台是不是别的程序（不是本程序自己）。
        ///
        /// 用来防止「打游戏时误触锁定按钮」：
        /// 锁定会把窗口置顶，如果当前正有别的程序在前台，
        /// 一不小心点到就会把游戏切出去。
        /// </summary>
        public static bool IsOtherAppForeground()
        {
            try
            {
                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;

                GetWindowThreadProcessId(fg, out int pid);
                if (pid == 0) return false;

                int myPid = System.Diagnostics.Process.GetCurrentProcess().Id;
                return pid != myPid;
            }
            catch { return false; }
        }

        /// <summary>
        /// 前台是不是「全屏类的应用」（游戏、视频、演示、远程桌面）。
        ///
        /// 比单纯判断「不是自己」更准确 —— 桌面上随便点一下也算别的程序在前台，
        /// 那种情况不该拦。这里结合全屏状态和窗口特征一起看。
        /// </summary>
        public static bool IsImmersiveForeground()
        {
            try
            {
                // 系统报告的沉浸状态优先
                if (IsFullscreen()) return true;

                var fg = GetForegroundWindow();
                if (fg == IntPtr.Zero) return false;

                GetWindowThreadProcessId(fg, out int pid);
                int myPid = System.Diagnostics.Process.GetCurrentProcess().Id;
                if (pid == myPid) return false;   // 前台就是我们自己

                // 排除桌面和任务栏 —— 它们在前台是正常情况
                var cls = new StringBuilder(256);
                GetClassName(fg, cls, 256);
                string c = cls.ToString();

                if (c == "Progman" || c == "WorkerW" ||
                    c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd")
                    return false;

                // 排除没有标题的空窗口（比如某些浮动提示）
                var title = new StringBuilder(256);
                GetWindowText(fg, title, 256);
                if (title.Length == 0) return false;

                // 剩下的：有标题的其他程序在前台
                // 是否算「沉浸」看它是不是真的全屏
                return IsWindowFullScreen(fg);
            }
            catch { return false; }
        }

        /// <summary>判断某个窗口是不是铺满了它所在的显示器</summary>
        private static bool IsWindowFullScreen(IntPtr hwnd)
        {
            try
            {
                if (!GetWindowRect(hwnd, out RECT wr)) return false;

                var mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (mon == IntPtr.Zero) return false;

                var mi = new MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>() };
                if (!GetMonitorInfo(mon, ref mi)) return false;

                int mw = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int mh = mi.rcMonitor.Bottom - mi.rcMonitor.Top;
                int ww = wr.Right - wr.Left;
                int wh = wr.Bottom - wr.Top;

                // 覆盖 98% 以上且贴左上角才算全屏。
                // 95% 太松：普通最大化的窗口只被任务栏占一点，
                // 会被误判成全屏，导致面板莫名其妙不刷新。
                return ww >= mw * 0.98 && wh >= mh * 0.98 &&
                       wr.Left <= mi.rcMonitor.Left + 2 &&
                       wr.Top <= mi.rcMonitor.Top + 2;
            }
            catch { return false; }
        }

        private const int MONITOR_DEFAULTTONEAREST = 2;

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);
    }
}

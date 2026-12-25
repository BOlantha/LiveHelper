using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using LiveHelper.Core;

namespace LiveHelper.Views
{
    /// <summary>
    /// 给「点击穿透」的紧凑插件窗口补鼠标滚轮（不改点击穿透）。
    ///
    /// 墙面背景：悬浮窗的空白/列表区会加 WS_EX_TRANSPARENT，鼠标点击会穿到
    /// 后面的游戏/窗口；但鼠标滚轮也跟着穿过去了，列表滚不动。
    ///
    /// 不能把 ListBox 改成可交互 —— 那样压在下面的窗口按钮会被挡住。
    /// 也不能装 WH_MOUSE_LL 全局钩子 —— 会拦截游戏里每一次鼠标移动，可能卡顿。
    ///
    /// 这里用 Raw Input：光标停在可滚动的插件列表上时才注册接收鼠标输入，
    /// 离开就注销，平时零开销。滚轮到此手动滚列表，点击照旧穿透。
    /// </summary>
    internal static class PluginWheelRouter
    {
        private const int WM_INPUT = 0x00FF;

        private const uint RID_INPUT = 0x10000003;
        private const uint RIDEV_INPUTSINK = 0x00000100;
        private const uint RIDEV_REMOVE = 0x00000001;
        private const ushort HID_USAGE_PAGE_GENERIC = 0x01;
        private const ushort HID_USAGE_GENERIC_MOUSE = 0x02;
        private const ushort RI_MOUSE_WHEEL = 0x0400;

        [StructLayout(LayoutKind.Sequential)]
        private struct RAWINPUTDEVICE
        {
            public ushort usUsagePage;
            public ushort usUsage;
            public uint dwFlags;
            public IntPtr hwndTarget;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] pRawInputDevices,
            uint uiNumDevices, uint cbSize);

        [DllImport("user32.dll")]
        private static extern uint GetRawInputData(IntPtr hRawInput, uint uiCommand,
            IntPtr pData, ref uint pcbSize, uint cbSizeHeader);

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT p);

        [DllImport("user32.dll")]
        private static extern IntPtr GetTopWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private const uint GW_HWNDNEXT = 2;

        private static readonly HashSet<Window> Windows = new HashSet<Window>();
        private static readonly Dictionary<IntPtr, Window> HwndCache = new Dictionary<IntPtr, Window>();
        private static DispatcherTimer _timer;
        private static HwndSource _sink;
        private static bool _registered;
        private static ListBox _activeList;
        private static POINT _lastCursor;
        private static bool _hasLastCursor;

        /// <summary>登记一个紧凑插件窗口（由 AttachClickThrough 调用）</summary>
        public static void Attach(Window win)
        {
            if (win == null) return;
            if (!Windows.Add(win)) return;
            win.Closed += (s, e) => Detach(win);

            if (_timer == null)
            {
                _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
                _timer.Tick += (s, e) => Poll();
                _timer.Start();
            }
        }

        private static void Detach(Window win)
        {
            Windows.Remove(win);
            _hasLastCursor = false;
            if (_activeList != null)
            {
                try
                {
                    if (Window.GetWindow(_activeList) == win || PresentationSource.FromVisual(_activeList) == null)
                        SetActive(null);
                }
                catch { SetActive(null); }
            }
            if (Windows.Count == 0)
            {
                HwndCache.Clear();
                if (_timer != null) { _timer.Stop(); _timer = null; }
                SetActive(null);
                if (_sink != null)
                {
                    try { _sink.Dispose(); } catch { }
                    _sink = null;
                }
            }
        }

        /// <summary>30ms 看一次光标：在不在某个插件列表上。</summary>
        private static void Poll()
        {
            try
            {
                if (!GetCursorPos(out POINT pt)) { SetActive(null); return; }
                // 光标未移动且当前不在任何插件列表上 → 零开销跳过
                if (_hasLastCursor && pt.X == _lastCursor.X && pt.Y == _lastCursor.Y && _activeList == null)
                    return;
                _lastCursor = pt;
                _hasLastCursor = true;
                SetActive(FindTopListAt(pt));
            }
            catch (Exception ex) { Log.Ignore("UI", "滚轮检测异常", ex); SetActive(null); }
        }

        /// <summary>按 Z 序找光标下最上面那个紧凑窗口里的 ListBox。</summary>
        private static ListBox FindTopListAt(POINT pt)
        {
            if (Windows.Count == 0) return null;

            // 先检查光标是否落在任一已登记插件窗口矩形内：
            // 99% 时间（尤其打游戏时）光标不在插件窗上，直接 O(窗口数) 返回，
            // 避免每 30ms 遍历全系统 100+ 顶层窗口的 Z 序。
            HwndCache.Clear();
            bool hitAnyPluginRect = false;
            foreach (var w in Windows)
            {
                try
                {
                    if (!w.IsVisible) continue;
                    IntPtr h = new WindowInteropHelper(w).Handle;
                    if (h == IntPtr.Zero) continue;
                    HwndCache[h] = w;
                    if (!hitAnyPluginRect && GetWindowRect(h, out RECT wr) &&
                        pt.X >= wr.Left && pt.X <= wr.Right && pt.Y >= wr.Top && pt.Y <= wr.Bottom)
                    {
                        hitAnyPluginRect = true;
                    }
                }
                catch { }
            }
            if (!hitAnyPluginRect) return null;

            var screen = new Point(pt.X, pt.Y);
            for (IntPtr h = GetTopWindow(IntPtr.Zero); h != IntPtr.Zero; h = GetWindow(h, GW_HWNDNEXT))
            {
                if (!IsWindowVisible(h)) continue;
                if (!GetWindowRect(h, out RECT r)) continue;
                if (pt.X < r.Left || pt.X > r.Right || pt.Y < r.Top || pt.Y > r.Bottom) continue;

                if (!HwndCache.TryGetValue(h, out var win))
                {
                    // 普通窗口挡在上面：它不是点击穿透窗，滚轮应该归它，不该滚后面的插件。
                    // WS_EX_TRANSPARENT 的其它窗口直接跳过（它们对鼠标透明）。
                    int ex = GetWindowLong(h, -20);
                    if ((ex & 0x20) != 0) continue;
                    return null;
                }

                Point p;
                try
                {
                    p = win.PointFromScreen(screen);
                    if (p.X < 0 || p.Y < 0 || p.X > win.ActualWidth || p.Y > win.ActualHeight)
                        continue;
                }
                catch { continue; }

                // 这是光标下最上面的插件窗口；它这里没有列表就不该去滚下面的窗口。
                return FindListAt(win, screen);
            }
            return null;
        }

        private static ListBox FindListAt(Window win, Point screen)
        {
            ListBox best = null;
            double bestArea = double.MaxValue;
            Walk(win);
            return best;

            void Walk(DependencyObject node)
            {
                int count = VisualTreeHelper.GetChildrenCount(node);
                for (int i = 0; i < count; i++)
                {
                    var child = VisualTreeHelper.GetChild(node, i);
                    if (child is ListBox lb)
                    {
                        try
                        {
                            if (lb.IsVisible && lb.ActualWidth > 0 && lb.ActualHeight > 0)
                            {
                                Point p = lb.PointFromScreen(screen);
                                if (p.X >= 0 && p.Y >= 0 &&
                                    p.X <= lb.ActualWidth && p.Y <= lb.ActualHeight)
                                {
                                    double area = lb.ActualWidth * lb.ActualHeight;
                                    if (area < bestArea) { bestArea = area; best = lb; }
                                }
                            }
                        }
                        catch { }
                    }
                    Walk(child);
                }
            }
        }

        private static void SetActive(ListBox list)
        {
            if (ReferenceEquals(_activeList, list)) return;
            _activeList = list;

            if (list == null) { Unregister(); return; }

            try
            {
                EnsureSink();
                if (_registered) return;

                var devices = new[]
                {
                    new RAWINPUTDEVICE
                    {
                        usUsagePage = HID_USAGE_PAGE_GENERIC,
                        usUsage = HID_USAGE_GENERIC_MOUSE,
                        dwFlags = RIDEV_INPUTSINK,
                        hwndTarget = _sink.Handle
                    }
                };
                _registered = RegisterRawInputDevices(devices, 1u, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
                if (!_registered)
                    Log.Warn("UI", "RawInput 注册失败: " + Marshal.GetLastWin32Error());
            }
            catch (Exception ex) { Log.Ignore("UI", "RawInput 注册异常", ex); }
        }

        private static void Unregister()
        {
            if (!_registered) return;
            try
            {
                var devices = new[]
                {
                    new RAWINPUTDEVICE
                    {
                        usUsagePage = HID_USAGE_PAGE_GENERIC,
                        usUsage = HID_USAGE_GENERIC_MOUSE,
                        dwFlags = RIDEV_REMOVE,
                        hwndTarget = IntPtr.Zero
                    }
                };
                RegisterRawInputDevices(devices, 1u, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
            }
            catch (Exception ex) { Log.Ignore("UI", "RawInput 注销异常", ex); }
            _registered = false;
        }

        private static void EnsureSink()
        {
            if (_sink != null) return;

            var args = new HwndSourceParameters("LiveHelper.WheelSink")
            {
                Width = 0,
                Height = 0,
                WindowStyle = 0
            };
            _sink = new HwndSource(args);
            _sink.AddHook(WndProc);
        }

        private static IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == WM_INPUT)
            {
                try { HandleRawInput(lParam); }
                catch (Exception ex) { Log.Ignore("UI", "RawInput 处理异常", ex); }
            }
            return IntPtr.Zero;
        }

        private static void HandleRawInput(IntPtr hRawInput)
        {
            uint headerSize = (uint)(IntPtr.Size == 8 ? 24 : 16);  // sizeof(RAWINPUTHEADER)
            uint size = 0;
            GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, headerSize);
            if (size == 0) return;

            IntPtr buf = Marshal.AllocHGlobal((int)size);
            try
            {
                uint got = GetRawInputData(hRawInput, RID_INPUT, buf, ref size, headerSize);
                if (got == 0xFFFFFFFF || got < headerSize) return;
                if (Marshal.ReadInt32(buf, 0) != 0) return;   // 只要鼠标(RAWINPUTHEADER.dwType==RIM_TYPEMOUSE)

                int mouse = (int)headerSize;
                // RAWMOUSE: usFlags(2) + pad(2) + usButtonFlags(2) + usButtonData(2) ...
                ushort flags = (ushort)Marshal.ReadInt16(buf, mouse + 4);
                short data = Marshal.ReadInt16(buf, mouse + 6);
                if ((flags & RI_MOUSE_WHEEL) == 0 || data == 0) return;

                var list = _activeList;
                if (list != null && list.IsVisible &&
                    PresentationSource.FromVisual(list) != null &&
                    GetCursorPos(out POINT now))
                {
                    // 光标可能刚移出列表（Poll 还没跑到）；这时不能滚旧列表。
                    Point rel = list.PointFromScreen(new Point(now.X, now.Y));
                    bool inside = rel.X >= 0 && rel.Y >= 0 &&
                                  rel.X <= list.ActualWidth && rel.Y <= list.ActualHeight;
                    if (inside)
                    {
                        ScrollList(list, data);
                    }
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
        }

        private static void ScrollList(ListBox list, int delta)
        {
            ScrollViewer sv = FindScrollViewer(list);
            if (sv == null || sv.ScrollableHeight <= 0.5) return;

            double lines = SystemParameters.WheelScrollLines;
            if (lines < 1) lines = 1;

            // 虚拟化列表若使用 ScrollUnit.Item，VerticalOffset 的单位是「条」而非像素，
            // 不能乘 16px，否则滚一下会直接跳到头/尾。
            bool itemScroll = sv.CanContentScroll &&
                              VirtualizingPanel.GetIsVirtualizing(list) &&
                              VirtualizingPanel.GetScrollUnit(list) == ScrollUnit.Item;
            double step = itemScroll ? lines : lines * 16.0;
            double target = sv.VerticalOffset - delta / 120.0 * step;
            target = Math.Max(0.0, Math.Min(sv.ScrollableHeight, target));
            sv.ScrollToVerticalOffset(target);
        }

        private static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            if (root == null) return null;
            if (root is ScrollViewer sv) return sv;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var found = FindScrollViewer(VisualTreeHelper.GetChild(root, i));
                if (found != null) return found;
            }
            return null;
        }
    }
}

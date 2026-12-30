using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using LiveHelper.Core;

namespace LiveHelper.Views
{
    /// <summary>
    /// 紧凑插件悬浮窗的 Win32 窗口外壳能力：空白处点击穿透、工具窗口隐藏、WPF 层边缘缩放。
    /// 从 PluginsView.xaml.cs 拆分，保持主视图只关心插件列表与生命周期。
    /// </summary>
    public partial class PluginsView
    {
        // ── 诊断用的 Win32 ──────────────────────

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        // ── 鼠标穿透 ────────────────────────────
        //
        // 目标：面板空白区域点下去能点到「后面」的窗口/软件，
        //       只有标题栏和按钮、输入框这些真控件才接收点击。
        //
        // 做法：WS_EX_TRANSPARENT 让整个窗口不接收鼠标，
        //       再用定时器盯着光标位置：
        //         · 光标在按钮/输入框上 → 去掉该标志（可点击）
        //         · 光标在别处          → 加上该标志（穿透）
        //
        // 为什么不能只加一次：加了之后按钮也点不到，
        // 所以必须根据光标位置动态切换。

        private const int WS_EX_TRANSPARENT = 0x00000020;

        private const int VK_LBUTTON = 0x01;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT pt);

        /// <summary>给紧凑窗口挂上「空白处点击穿透」</summary>
        private static void AttachClickThrough(Window win)
        {
            if (win == null) return;

            var timer = new System.Windows.Threading.DispatcherTimer
            {
                // 25ms：切得太慢的话，光标刚移到输入框就点下去会被穿透掉
                Interval = TimeSpan.FromMilliseconds(25)
            };

            bool passThrough = false;

            // ⚠ 拖动时暂停穿透检测。
            //
            //   拖动由插件自己的 8ms 定时器 + SetWindowPos 驱动，
            //   每帧都要重绘整个分层窗口。这时候再叠加一次
            //   VisualTreeHelper.HitTest（25ms 一次，很贵），
            //   两者抢 UI 线程 → 拖动明显掉帧（用户反馈）。
            //
            //   拖动期间鼠标一直按着，不需要切换穿透状态，
            //   直接跳过检测即可。
            bool lastLeftDown = false;

            IntPtr cachedHwnd = IntPtr.Zero;
            POINT lastPt = default;
            bool hasLastPt = false;

            timer.Tick += (s, e) =>
            {
                try
                {
                    if (!win.IsVisible) return;

                    // 左键按下中 → 认为在拖动，跳过本轮检测
                    bool leftDown = (GetAsyncKeyState(VK_LBUTTON) & 0x8000) != 0;
                    if (leftDown || lastLeftDown)
                    {
                        lastLeftDown = leftDown;
                        hasLastPt = false;
                        return;
                    }

                    if (cachedHwnd == IntPtr.Zero)
                        cachedHwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                    if (cachedHwnd == IntPtr.Zero) return;

                    // 光标静止时跳过 PointFromScreen + VisualTreeHelper.HitTest
                    if (!GetCursorPos(out POINT pt)) return;
                    if (hasLastPt && pt.X == lastPt.X && pt.Y == lastPt.Y) return;
                    lastPt = pt;
                    hasLastPt = true;

                    // 光标在控件上 → 不能穿透；否则穿透
                    bool wantPassThrough = !IsCursorOverInteractive(win, pt);
                    if (wantPassThrough == passThrough) return;

                    int ex = GetWindowLong(cachedHwnd, -20);
                    int newEx = wantPassThrough
                        ? (ex | WS_EX_TRANSPARENT)
                        : (ex & ~WS_EX_TRANSPARENT);

                    if (newEx != ex)
                        SetWindowLong(cachedHwnd, -20, newEx);

                    passThrough = wantPassThrough;
                }
                catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            };

            timer.Start();
            win.Closed += (s, e) => timer.Stop();

            // 列表区域仍是穿透的，所以滚轮单独用 RawInput 接管（见 PluginWheelRouter）。
            PluginWheelRouter.Attach(win);
        }

        /// <summary>
        /// 光标是不是落在「该接收点击」的地方：
        /// 标题栏区域、按钮、输入框、下拉框、滑块、滚动条。
        /// </summary>
        private static bool IsCursorOverInteractive(Window win, POINT pt)
        {
            // ⚠ 不要用 win.IsActive 判断。
            //
            //   面板本身是置顶悬浮窗，几乎永远是前台窗口，
            //   用 IsActive 挡住穿透会导致「永远不能穿透」（用户反馈）。
            //   输入框的例外情况由 Tag="interactive" 覆盖。

            var p = win.PointFromScreen(new System.Windows.Point(pt.X, pt.Y));

            // 不在窗口范围内（含圆角外）→ 穿透
            if (p.X < 0 || p.Y < 0 ||
                p.X > win.ActualWidth || p.Y > win.ActualHeight)
                return false;

            bool locked = IsLocked(win);

            // ⚠ 窗口四周那一圈「缩放边」必须算可交互 —— 但仅在允许缩放时。
            //
            //   缩放是靠 PreviewMouseMove 抓的，而屏幕四周本来就是空白，
            //   一旦这里判定成穿透，鼠标事件整个被系统转给后面的窗口 ——
            //   结果就是「拖四周改不了大小」（用户反馈）。
            //   和 HitEdge 用同一个边距，保证爪子和判定范围一致。
            //
            //   锁定后必须取消：否则鼠标移到边缘还是被窗口吃掉（不穿透），
            //   而且光标可能保持缩放箭头，等于锁了个寂寞。
            const double ResizeBand = 8.0;
            if (!locked &&
                (p.X <= ResizeBand || p.Y <= ResizeBand ||
                 p.X >= win.ActualWidth - ResizeBand ||
                 p.Y >= win.ActualHeight - ResizeBand))
                return true;

            // ⚠ 标题栏不再写死高度判断。
            //
            //   之前这里用 p.Y <= 46 直接留出一整条不可穿透的横条。
            //   问题：插件锁定时标题栏拖不动了，但那一条仍然挡住穿透，
            //   用户点标题栏后面的窗口没反应（用户反馈）。
            //
            //   现在改由插件按「锁定与否」给标题栏打 interactive 标记：
            //     解锁 → 标记上（能拖，不穿透）
            //     锁定 → 去掉标记（不能拖，可以穿透）

            var hit = System.Windows.Media.VisualTreeHelper.HitTest(win, p);
            if (hit == null) return false;

            DependencyObject cur = hit.VisualHit;
            while (cur != null)
            {
                // 锁定态严格收紧：除解锁 🔒 按钮外，其余任何按钮/输入框/滚动条/区域一律穿透，
                // 防止打游戏或桌面操作时误点或误选中悬浮窗里的内容。
                if (locked)
                {
                    if (IsLockToggleButton(cur)) return true;
                    cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
                    continue;
                }

                if (cur is Button || cur is TextBox || cur is PasswordBox ||
                    cur is ComboBox || cur is Slider ||
                    cur is System.Windows.Controls.Primitives.Thumb ||
                    cur is System.Windows.Controls.Primitives.ScrollBar)
                    return true;

                // 插件可以给整块区域打上标记，让它不被穿透
                if (cur is FrameworkElement fe && fe.Tag as string == "interactive")
                    return true;

                cur = System.Windows.Media.VisualTreeHelper.GetParent(cur);
            }

            return false;
        }

        /// <summary>判断控件是否为悬浮窗的「锁定/解锁」按钮（锁定时唯一允许点击的控件）</summary>
        private static bool IsLockToggleButton(DependencyObject obj)
        {
            if (obj is not Button btn) return false;
            if (btn.Tag as string == "lock-toggle") return true;
            if (btn.Content is string s && (s == "\uE72E" || s == "\uE785" || s == "🔒" || s == "🔓"))
                return true;
            if (btn.ToolTip is string tip && (tip.Contains("解锁") || tip.Contains("锁定")))
                return true;
            return false;
        }

        /// <summary>
        /// 把窗口变成「工具窗口」：从 Alt+Tab 和任务栏列表里隐藏。
        ///
        /// 原理：WS_EX_TOOLWINDOW (0x00000080) 是 Windows 官方的工具窗口标志。
        /// 加了之后：
        ///   · Alt+Tab 不显示
        ///   · 任务栏不显示
        ///   · 窗口功能完全正常（置顶 / 拖动 / 缩放都不受影响）
        ///
        /// 典型用途就是这种悬浮小窗 —— 不该在窗口切换列表里占位置。
        /// </summary>
        private static void MakeToolWindow(Window win)
        {
            if (win == null) return;

            var helper = new System.Windows.Interop.WindowInteropHelper(win);
            IntPtr hwnd = helper.Handle;
            if (hwnd == IntPtr.Zero) return;

            const int GWL_EXSTYLE = -20;
            const int WS_EX_TOOLWINDOW = 0x00000080;
            const int WS_EX_APPWINDOW = 0x00040000;

            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);

            // 加上 TOOLWINDOW，同时去掉 APPWINDOW
            // （两者互斥，APPWINDOW 会强制出现在任务栏）
            int newEx = (ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW;

            if (newEx != ex)
                SetWindowLong(hwnd, GWL_EXSTYLE, newEx);

            // 必须刷新框架样式，否则改动要等下次窗口状态变化才生效
            try
            {
                SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_FRAMECHANGED);
            }
            catch (Exception ignore) { Log.Ignore("UI", "刷新窗口框架样式", ignore); }

            Log.Info("UI", $"已设为工具窗口（Alt+Tab 隐藏）: 0x{ex:X8} → 0x{newEx:X8}");
        }

        // ── 边缘缩放（纯 WPF 实现）──────────────────
        // ⚠ AllowsTransparency=true 的窗口是「分层窗口」，
        //   系统对它不做非客户区命中测试，所以：
        //     WindowChrome.ResizeBorderThickness  → 无效
        //     WM_NCHITTEST 钩子                    → 无效（实测）
        //
        //   唯一可行的办法：自己在 WPF 层做。
        //   监听鼠标移动，靠近边缘时改光标；按下左键时进入缩放模式，
        //   之后按鼠标位移直接改 Window.Width/Height/Left/Top。

        /// <summary>
        /// 边缘缩放的热区宽度。
        ///
        /// 插件只留 3px 阴影边距，所以 8px 足够覆盖边框 + 少量容错。
        /// 之前设 14 是因为边距有 9px，热区显得比可见边框大一圈。
        /// </summary>
        private const double EdgePx = 8;

        private enum Edge
        {
            None, Left, Right, Top, Bottom,
            TopLeft, TopRight, BottomLeft, BottomRight
        }

        /// <summary>缩放会话状态</summary>
        private sealed class ResizeState
        {
            public Edge Edge;
            public bool Active;
            public Point StartMouse;      // 屏幕坐标（物理像素）
            public double StartW, StartH, StartL, StartT;   // 物理像素
            public double MinW, MinH;                       // 物理像素
            public Window Win;
            public IntPtr Hwnd;
        }

        private static readonly Dictionary<IntPtr, ResizeState> ResizeStates = new();

        /// <summary>该窗口当前是否允许缩放（锁定按钮控制）</summary>
        private static readonly HashSet<IntPtr> LockedWindows = new();

        /// <summary>供插件调用：锁定/解锁窗口缩放</summary>
        public static void SetWindowResizable(Window win, bool resizable)
        {
            try
            {
                var h = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                if (h == IntPtr.Zero) return;

                lock (LockedWindows)
                {
                    if (resizable) LockedWindows.Remove(h);
                    else LockedWindows.Add(h);
                }

                if (!resizable) win.Cursor = null;
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>给窗口挂上 WPF 层的边缘缩放</summary>
        private static void AttachResizeHitTest(Window win)
        {
            win.Loaded += (s, e) =>
            {
                try
                {
                    var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                    var state = new ResizeState
                    {
                            Win = win,
                        Hwnd = hwnd,
                        MinW = win.MinWidth > 0 ? win.MinWidth : 200,
                        MinH = win.MinHeight > 0 ? win.MinHeight : 150
                    };

                    lock (ResizeStates) ResizeStates[hwnd] = state;
                    win.Closed += (s, e) =>
                    {
                        lock (ResizeStates) ResizeStates.Remove(hwnd);
                        lock (LockedWindows) LockedWindows.Remove(hwnd);
                    };

                    // 整个窗口范围监听（用 Preview 保证先于子控件收到）
                    win.PreviewMouseMove += (s2, e2) => OnWindowMouseMove(win, state, e2);
                    win.PreviewMouseLeftButtonDown += (s3, e3) => OnWindowMouseDown(win, state, e3);
                    win.PreviewMouseLeftButtonUp += (s4, e4) => OnWindowMouseUp(state);

                    // 鼠标离开窗口时恢复默认光标
                    win.MouseLeave += (s5, e5) =>
                    {
                        if (!state.Active) win.Cursor = null;
                    };

                    Log.Info("UI", $"已启用 WPF 层边缘缩放 hwnd={hwnd}");
                }
                catch (Exception ex)
                {
                    Log.Warn("UI", "启用边缘缩放失败: " + ex.Message);
                }
            };
        }

        /// <summary>判断鼠标在窗口边缘的哪个位置</summary>
        private static Edge HitEdge(Window win, Point posInWindow)
        {
            double w = win.ActualWidth;
            double h = win.ActualHeight;

            bool left = posInWindow.X <= EdgePx;
            bool right = posInWindow.X >= w - EdgePx;
            bool top = posInWindow.Y <= EdgePx;
            bool bottom = posInWindow.Y >= h - EdgePx;

            // 先判四角（斜向），再判四边
            if (top && left) return Edge.TopLeft;
            if (top && right) return Edge.TopRight;
            if (bottom && left) return Edge.BottomLeft;
            if (bottom && right) return Edge.BottomRight;
            if (left) return Edge.Left;
            if (right) return Edge.Right;
            if (top) return Edge.Top;
            if (bottom) return Edge.Bottom;
            return Edge.None;
        }

        private static System.Windows.Input.Cursor CursorFor(Edge e) => e switch
        {
            Edge.Left or Edge.Right => System.Windows.Input.Cursors.SizeWE,
            Edge.Top or Edge.Bottom => System.Windows.Input.Cursors.SizeNS,
            Edge.TopLeft or Edge.BottomRight => System.Windows.Input.Cursors.SizeNWSE,
            Edge.TopRight or Edge.BottomLeft => System.Windows.Input.Cursors.SizeNESW,
            _ => null
        };

        private static bool IsLocked(Window win)
        {
            try
            {
                var h = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                lock (LockedWindows) return LockedWindows.Contains(h);
            }
            catch { return false; }
        }

        private static void OnWindowMouseMove(Window win, ResizeState st,
            System.Windows.Input.MouseEventArgs e)
        {
            if (IsLocked(win)) return;

            // 正在缩放 → 按位移改尺寸
            if (st.Active)
            {
                var screen = win.PointToScreen(e.GetPosition(win));
                double dx = screen.X - st.StartMouse.X;
                double dy = screen.Y - st.StartMouse.Y;

                try
                {
                    ApplyResize(st, dx, dy);
                }
                catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

                e.Handled = true;
                return;
            }

            // 没在缩放 → 只是根据位置换光标
            var edge = HitEdge(win, e.GetPosition(win));
            st.Edge = edge;
            win.Cursor = CursorFor(edge);
        }

        private static void OnWindowMouseDown(Window win, ResizeState st,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            if (IsLocked(win)) return;

            var edge = HitEdge(win, e.GetPosition(win));
            if (edge == Edge.None) return;

            st.Edge = edge;
            st.Active = true;
            st.StartMouse = win.PointToScreen(e.GetPosition(win));

            // ⚠ 起点直接用窗口的物理像素矩形。
            //   用 win.Width/Left（DIP）再换算会有累计误差，拖动时会漂。
            if (st.Hwnd != IntPtr.Zero && GetWindowRect(st.Hwnd, out RECT wr))
            {
                st.StartL = wr.Left;
                st.StartT = wr.Top;
                st.StartW = wr.Right - wr.Left;
                st.StartH = wr.Bottom - wr.Top;
            }
            else
            {
                st.StartL = win.Left;
                st.StartT = win.Top;
                st.StartW = win.Width;
                st.StartH = win.Height;
            }

            // 最小尺寸也换算成物理像素
            var src = System.Windows.Interop.HwndSource.FromHwnd(st.Hwnd);
            var mx = src?.CompositionTarget?.TransformToDevice ?? System.Windows.Media.Matrix.Identity;

            st.MinW = Math.Max(80, (win.MinWidth > 0 ? win.MinWidth : 200) * mx.M11);
            st.MinH = Math.Max(60, (win.MinHeight > 0 ? win.MinHeight : 150) * mx.M22);

            // 抓住鼠标，避免移出窗口后丢失事件
            try { win.CaptureMouse(); } catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

            e.Handled = true;
        }

        /// <summary>物理像素的窗口矩形</summary>
        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        private static void OnWindowMouseUp(ResizeState st)
        {
            if (!st.Active) return;

            st.Active = false;
            try { st.Win.ReleaseMouseCapture(); } catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            try { st.Win.Cursor = null; } catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

            // 通知插件：位置变了，该存了。
            // 缩放走 SetWindowPos，不触发 WPF 的 SizeChanged。
            try
            {
                // Win.Content 是外层 Border host，插件视图在 host.Child；
                // 以前直接判断 st.Win.Content is IWindowResizeControl 永远 false。
                if (st.Win.Content is System.Windows.Controls.Border host &&
                    host.Child is LiveHelper.PluginApi.IWindowResizeControl rc)
                {
                    rc.OnGeometryChanged();
                }
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>
        /// 鎸夐紶鏍囦綅绉诲簲鐢ㄦ柊灏哄銆?        ///
        /// 鈿?鍏ㄧ▼鐢ㄣ€屽睆骞曠墿鐞嗗儚绱犮€嶏紝骞朵笖鐩存帴 SetWindowPos锛?        ///   1. 璧?WPF 鐨?Width/Height 浼氳Е鍙戝畬鏁村竷灞€閲嶆帓锛屾嫋璧锋潵鏈夊欢杩燂紱
        ///      SetWindowPos 鏄郴缁熺骇鎿嶄綔锛屽拰鍘熺敓缂╂斁涓€鏍疯窡鎵嬨€?        ///   2. 璧风偣鍊煎凡缁忔槸鐗╃悊鍍忕礌锛堣 OnWindowMouseDown锛夛紝
        ///      鎹㈢畻涓€鑷村氨涓嶄細鍥犱负 DPI 鑰屾紓绉汇€?        /// </summary>
        private static void ApplyResize(ResizeState st, double dx, double dy)
        {
            double w = st.StartW;
            double h = st.StartH;
            double l = st.StartL;
            double t = st.StartT;

            switch (st.Edge)
            {
                case Edge.Right:
                    w = Math.Max(st.MinW, st.StartW + dx);
                    break;
                case Edge.Left:
                    w = Math.Max(st.MinW, st.StartW - dx);
                    l = st.StartL + (st.StartW - w);
                    break;
                case Edge.Bottom:
                    h = Math.Max(st.MinH, st.StartH + dy);
                    break;
                case Edge.Top:
                    h = Math.Max(st.MinH, st.StartH - dy);
                    t = st.StartT + (st.StartH - h);
                    break;
                case Edge.BottomRight:
                    w = Math.Max(st.MinW, st.StartW + dx);
                    h = Math.Max(st.MinH, st.StartH + dy);
                    break;
                case Edge.BottomLeft:
                    w = Math.Max(st.MinW, st.StartW - dx);
                    l = st.StartL + (st.StartW - w);
                    h = Math.Max(st.MinH, st.StartH + dy);
                    break;
                case Edge.TopRight:
                    w = Math.Max(st.MinW, st.StartW + dx);
                    h = Math.Max(st.MinH, st.StartH - dy);
                    t = st.StartT + (st.StartH - h);
                    break;
                case Edge.TopLeft:
                    w = Math.Max(st.MinW, st.StartW - dx);
                    l = st.StartL + (st.StartW - w);
                    h = Math.Max(st.MinH, st.StartH - dy);
                    t = st.StartT + (st.StartH - h);
                    break;
            }

            if (st.Hwnd == IntPtr.Zero) return;

            SetWindowPos(st.Hwnd, IntPtr.Zero,
                (int)Math.Round(l), (int)Math.Round(t),
                (int)Math.Round(w), (int)Math.Round(h),
                SWP_NOZORDER | SWP_NOACTIVATE);
        }

        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const uint SWP_FRAMECHANGED = 0x0020;

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy, uint flags);


    }
}

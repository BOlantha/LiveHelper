using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Viewers
{
    /// <summary>
    /// 在线观众面板的窗口行为：拖动、锁定、边缘缩放。
    ///
    /// 从 ViewersView.cs 拆出来（原文件 1960 行）。
    ///
    /// ⚠ 这个文件是从编译产物反编译恢复的，逻辑正确但样式偏啰嗦，
    ///   改动前务必先编译验证。
    ///
    /// 关键点：
    ///   · 拖动用 CompositionTarget.Rendering 逐帧 SetWindowPos（21 = NOSIZE|NOZORDER|NOACTIVATE）
    ///   · 拖动期间摘掉 DropShadowEffect，否则每帧重算模糊会掉帧
    ///   · 锁定时标题栏去掉 "interactive" 标记（可穿透），X/设置按钮 IsHitTestVisible=false
    /// </summary>
    public sealed partial class ViewersView
    {
    /// <summary>
    /// 应用锁定状态：只控制窗口置顶，不控制内容交互。
    /// 列表本来就不可交互（IsHitTestVisible=false），锁定与否都一样。
    /// </summary>
    private void ApplyLockState(Window w, bool locked)
    {
        if (w == null)
        {
            return;
        }
        if (_embedded && locked)
        {
            _plugin.Context?.Log("在线观众：嵌入模式，忽略置顶请求");
            return;
        }
        w.Topmost = locked;
        _locked = locked;

        // ⚠ WPF 的 Topmost=true 不是「100% 锁死在最前」：
        //   1) 别的 Topmost 窗口出现时，可能把它盖到下面
        //   2) 全屏独占程序退出后，Windows 会重排 Z 序，置顶状态会丢
        //   所以锁定时起个定时器周期性地重新置顶。
        StartTopmostGuard(w, locked);
        try
        {
            _setResizable?.Invoke(obj: true);
        }
        catch
        {
        }
        try
        {
            if (_titleBar != null)
            {
                _titleBar.Tag = (locked ? null : "interactive");
            }
        }
        catch
        {
        }
        ApplyButtonLockState(locked);
    }

    /// <summary>
    /// 锁定时周期性地把窗口重新提到最前。
    ///
    /// 为什么需要这个：WPF 的 Topmost 只是设置一个标志位，
    /// 遇到以下情况会「掉下来」：
    ///   · 另一个程序弹出自己的 Topmost 窗口
    ///   · 全屏独占程序（游戏）退出，Windows 重排 Z 序
    ///
    /// 每 2 秒检查一次：如果窗口还在、还是锁定状态、但已经不是
    /// 最顶层，就用 SetWindowPos 重新提上去。
    ///
    /// 用 HWND_TOPMOST + SWP_NOACTIVATE：只改 Z 序，不抢焦点
    /// —— 抢焦点会打断用户正在玩的游戏。
    /// </summary>
    private void StartTopmostGuard(Window w, bool locked)
    {
        try
        {
            _topmostTimer?.Stop();
            _topmostTimer = null;

            if (!locked) return;

            _topmostTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            _topmostTimer.Tick += (s, e) => EnsureTopmost(w);
            _topmostTimer.Start();

            EnsureTopmost(w);      // 立刻来一次，不用等 2 秒
        }
        catch (Exception ex) { _plugin.Context?.LogIgnore("启动置顶保护", ex); }
    }

    private void EnsureTopmost(Window w)
    {
        if (w == null || !_locked) return;

        try
        {
            var hwnd = new WindowInteropHelper(w).Handle;
            if (hwnd == IntPtr.Zero) return;

            // HWND_TOPMOST = -1
            // SWP_NOMOVE|SWP_NOSIZE|SWP_NOACTIVATE = 0x0002|0x0001|0x0010 = 0x0013
            SetWindowPos(hwnd, new IntPtr(-1), 0, 0, 0, 0, 0x0013);
        }
        catch (Exception ex) { _plugin.Context?.LogIgnore("保持窗口置顶", ex); }
    }

    private void TryDragWindow(MouseButtonEventArgs e)
    {
        if (_embedded || _locked)
        {
            return;
        }
        object originalSource = e.OriginalSource;
        DependencyObject value = (DependencyObject)((originalSource is DependencyObject) ? originalSource : null);
        if (value == null || FindButtonAncestor(value) == null)
        {
            Window window = Window.GetWindow(this);
            if (window != null)
            {
                StartDrag(window, e);
            }
        }
    }

    private void DetachDragFrameHandler()
    {
        try
        {
            if (_dragFrameHandler != null)
            {
                CompositionTarget.Rendering -= _dragFrameHandler;
                _dragFrameHandler = null;
            }
        }
        catch
        {
        }
    }

    private void StartDrag(Window win, MouseButtonEventArgs e)
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(win).Handle;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out var rect))
            {
                return;
            }
            _drag = new DragState
            {
                Hwnd = handle,
                StartMouse = win.PointToScreen(e.GetPosition(win)),
                StartL = rect.Left,
                StartT = rect.Top,
                Active = true
            };
            try
            {
                if (_frame != null)
                {
                    _frame.Effect = null;
                }
            }
            catch
            {
            }
            DispatcherTimer dragTimer = _dragTimer;
            if (dragTimer != null)
            {
                dragTimer.Stop();
            }
            _dragTimer = null;
            DetachDragFrameHandler();
            _dragFrameHandler = delegate
            {
                POINT pt;
                if (_drag == null || !_drag.Active)
                {
                    DetachDragFrameHandler();
                }
                else if (!GetCursorPos(out pt))
                {
                    EndDrag(win);
                }
                else if ((GetAsyncKeyState(1) & 0x8000) == 0)
                {
                    EndDrag(win);
                }
                else
                {
                    int offset = pt.X - (int)Math.Round(_drag.StartMouse.X);
                    int topDelta = pt.Y - (int)Math.Round(_drag.StartMouse.Y);
                    SetWindowPos(_drag.Hwnd, IntPtr.Zero, _drag.StartL + offset, _drag.StartT + topDelta, 0, 0, 21);
                }
            };
            CompositionTarget.Rendering += _dragFrameHandler;
        }
        catch
        {
        }
    }

    private void EndDrag(Window win)
    {
        try
        {
            DispatcherTimer dragTimer = _dragTimer;
            if (dragTimer != null)
            {
                dragTimer.Stop();
            }
        }
        catch
        {
        }
        DetachDragFrameHandler();
        if (_drag != null)
        {
            _drag.Active = false;
        }
        try
        {
            if (_frame != null && !_embedded)
            {
                _frame.Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12.0,
                    ShadowDepth = 0.0,
                    Opacity = _configuredShadowOpacity,
                    RenderingBias = RenderingBias.Performance
                };
            }
        }
        catch
        {
        }
        _lastGeometrySave = DateTime.MinValue;
        SaveWindowGeometry(win);
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static Button FindButtonAncestor(DependencyObject node)
    {
        int offset = 0;
        while (node != null && offset++ < 20)
        {
            if (node is Button result)
            {
                return result;
            }
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }

    private void ApplyPinStyle(Button btn, bool pinned)
    {
        if (btn == null)
        {
            return;
        }
        try
        {
            if (btn.Content is TextBlock textBlock)
            {
                textBlock.Text = (pinned ? "\ue72e" : "\ue785");
            }
            if (pinned)
            {
                Brush brush2 = (btn.Foreground = Comm("AccentBrush"));
                if (brush2 is SolidColorBrush solidColorBrush)
                {
                    btn.Background = new SolidColorBrush(Color.FromArgb(40, solidColorBrush.Color.R, solidColorBrush.Color.G, solidColorBrush.Color.B));
                }
                btn.BorderThickness = new Thickness(1.0);
                btn.BorderBrush = brush2;
                btn.ToolTip = "已锁定：内容不可操作 — 点击解锁";
            }
            else
            {
                btn.Foreground = Comm("SubTextBrush");
                btn.Background = Brushes.Transparent;
                btn.BorderThickness = new Thickness(0.0);
                btn.ToolTip = "锁定面板 — 点击开启";
            }
        }
        catch
        {
        }
    }

    }
}

using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace LivePanel
{
    /// <summary>
    /// 面板的窗口行为：拖动、几何记忆、锁定状态。
    ///
    /// 从 LivePanelView.cs 拆出来（原文件 1792 行）。
    ///
    /// 这一块很容易改出 bug，改动前先看清楚：
    ///   · 拖动用 CompositionTarget.Rendering 逐帧 SetWindowPos，
    ///     不是 Win32 的 SendMessage(WM_NCLBUTTONDOWN) ——后者会出现虚线预览框
    ///   · 拖动期间必须摘掉 DropShadowEffect，否则每帧重算模糊，掉帧明显
    ///   · 锁定时 X/设置按钮要 IsHitTestVisible=false，否则鼠标划过容易误点
    /// </summary>
    public sealed partial class LivePanelView
    {
        /// <summary>
        /// 拖动窗口（自己实现）。
        ///
        /// ⚠ 不用 Window.DragMove()：无边框窗口上会显示虚线预览框，
        ///   松开后才「跳」过去，手感很差。
        ///   这里用定时器轮询鼠标位置 + SetWindowPos，窗口实时跟手。
        /// </summary>
        private void StartDrag(System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_embedded) return;   // 嵌入模式：不许拖主程序的窗口

            if (_locked) return;     // 锁定状态：不能拖

            try
            {
                var win = Window.GetWindow(this);
                if (win == null) return;

                var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;
                if (!GetWindowRect(hwnd, out RECT wr)) return;

                _dragHwnd = hwnd;
                _dragStartMouse = win.PointToScreen(e.GetPosition(win));
                _dragStartL = wr.Left;
                _dragStartT = wr.Top;
                _dragging = true;

                // ⚠ 拖动期间关掉外框投影。
                //   分层窗口 + 12px 模糊，每帧重做一次高斯合成，
                //   会把 UI 线程打满 → 掉帧。
                //   松手后装回去。
                try { if (_frame != null) _frame.Effect = null; } catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

                // ⚠ 用 CompositionTarget.Rendering 替代 DispatcherTimer。
                //
                //   DispatcherTimer 是按时间间隔触发的，和 WPF 的实际渲染帧
                //   不同步 —— 有时候在帧之间改了窗口位置，下一次合成才显示出来，
                //   看起来就是「拖一下卡一下」。
                //
                //   CompositionTarget.Rendering 每渲染帧触发一次，
                //   正好在合成之前改位置，跟手程度明显更好。
                
                _dragFrameHandler = (s2, e2) =>
                {
                    if (!_dragging)
                    {
                        DetachDragFrameHandler();
                        return;
                    }

                    if (!GetCursorPos(out POINT pt))
                    {
                        _dragging = false;
                        DetachDragFrameHandler();
                        RestoreFrameShadow();
                        return;
                    }

                    // 左键松开 → 结束
                    if ((GetAsyncKeyState(VK_LBUTTON) & 0x8000) == 0)
                    {
                        _dragging = false;
                        DetachDragFrameHandler();
                        RestoreFrameShadow();
                        return;
                    }

                    int dx = pt.X - (int)Math.Round(_dragStartMouse.X);
                    int dy = pt.Y - (int)Math.Round(_dragStartMouse.Y);

                    SetWindowPos(_dragHwnd, IntPtr.Zero,
                        _dragStartL + dx, _dragStartT + dy, 0, 0,
                        SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                };

                System.Windows.Media.CompositionTarget.Rendering += _dragFrameHandler;
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr,
            ref int value, int size);

        /// <summary>拖动结束后把外框投影装回去（拖动时为了流畅被摘掉了）</summary>
        private void RestoreFrameShadow()
        {
            try
            {
                if (_frame == null || _embedded) return;

                _frame.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 0,
                    Opacity = _pal != null && _pal.IsDarkBg ? 0.45 : 0.22,
                    RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                };
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>已打开的设置窗（非模态，只允许一个）</summary>
        private Window _settingsWindow;

        /// <summary>拖动用的逐帧回调（CompositionTarget.Rendering）</summary>
        private EventHandler _dragFrameHandler;

        /// <summary>解绑逐帧回调（必须解绑，否则会一直跑）</summary>
        private void DetachDragFrameHandler()
        {
            try
            {
                if (_dragFrameHandler != null)
                {
                    System.Windows.Media.CompositionTarget.Rendering -= _dragFrameHandler;
                    _dragFrameHandler = null;
                }
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        private bool _dragging;
        private IntPtr _dragHwnd;
        private Point _dragStartMouse;
        private int _dragStartL, _dragStartT;

        private const int VK_LBUTTON = 0x01;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINT
        {
            public int X, Y;
        }

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT pt);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy, uint flags);

        // ── 窗口位置记忆 ──────────────────────
        //
        // 和在线观众面板一样的做法：
        // 关掉再打开，回到上次的位置和大小。
        // 位置存的是 DIP，换分辨率/DPI 也能大概还原。

        private DateTime _lastGeometrySave = DateTime.MinValue;

        /// <summary>恢复上次的窗口位置和大小</summary>
        private void RestoreWindowGeometry(Window w)
        {
            if (w == null) return;

            try
            {
                var c = _plugin.Config;
                if (!c.HasPosition) return;

                if (c.WindowWidth > 0) w.Width = c.WindowWidth;
                if (c.WindowHeight > 0) w.Height = c.WindowHeight;

                // 检查位置是否还在屏幕内（拔掉副屏后不能跑到屏幕外）
                bool onScreen =
                    c.WindowLeft >= SystemParameters.VirtualScreenLeft - 50 &&
                    c.WindowTop >= SystemParameters.VirtualScreenTop - 50 &&
                    c.WindowLeft < SystemParameters.VirtualScreenLeft +
                        SystemParameters.VirtualScreenWidth - 100 &&
                    c.WindowTop < SystemParameters.VirtualScreenTop +
                        SystemParameters.VirtualScreenHeight - 100;

                if (!onScreen)
                {
                    _ctx?.Log("上次的窗口位置不在屏幕内，改为默认位置");
                    return;
                }

                w.Left = c.WindowLeft;
                w.Top = c.WindowTop;

                _ctx?.Log($"恢复窗口位置: {c.WindowLeft:F0},{c.WindowTop:F0} " +
                          $"{c.WindowWidth:F0}x{c.WindowHeight:F0}");
            }
            catch (Exception ex)
            {
                _ctx?.Log("恢复窗口位置失败: " + ex.Message);
            }
        }

        /// <summary>记录当前位置和大小（防抖 800ms）</summary>
        private void SaveWindowGeometry(Window w)
        {
            if (w == null || _embedded) return;
            if (w.WindowState == WindowState.Minimized) return;

            // 拖动时事件很密，合并一下
            if ((DateTime.Now - _lastGeometrySave).TotalMilliseconds < 800) return;
            _lastGeometrySave = DateTime.Now;

            try
            {
                var c = _plugin.Config;

                // 位置没变就不写盘
                if (c.HasPosition &&
                    Math.Abs(c.WindowLeft - w.Left) < 1 &&
                    Math.Abs(c.WindowTop - w.Top) < 1 &&
                    Math.Abs(c.WindowWidth - w.Width) < 1 &&
                    Math.Abs(c.WindowHeight - w.Height) < 1)
                    return;

                c.HasPosition = true;
                c.WindowLeft = w.Left;
                c.WindowTop = w.Top;
                c.WindowWidth = w.Width;
                c.WindowHeight = w.Height;

                _plugin.SaveConfig();
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>
        /// 弹幕行模板：昵称用彩色，内容用普通色，不显示时间。        ///
        /// 这样做的好处：小窗里省掉 10 个字符的时间戳，
        /// 昵称又足够显眼，一眼能看出谁在说话。
        /// </summary>
        private DataTemplate BuildLineTemplate()
        {
            // 用 TextBlock + 代码拼 Inlines：昵称彩色 + 内容普通色
            var tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            tb.SetValue(TextBlock.FontSizeProperty, 13.0);
            tb.SetValue(TextBlock.FontFamilyProperty,
                new FontFamily("Segoe UI Emoji, Microsoft YaHei UI, Consolas"));

            // 背景透明时给文字加描边，否则字浮在桌面上读不出来。
            // 用 DropShadow 做一圈淡边（ShadowDepth=0 是四周均匀）。
            try
            {
                if (_plugin.Config.BackgroundOpacity < 0.6 && !_embedded)
                {
                    var halo = _pal.IsDarkBg ? Colors.Black : Colors.White;
                    tb.SetValue(UIElement.EffectProperty,
                        new System.Windows.Media.Effects.DropShadowEffect
                        {
                            Color = halo,
                            BlurRadius = 2.5,
                            ShadowDepth = 0,
                            Opacity = 0.9,
                            RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                        });
                }
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

            tb.AddHandler(FrameworkElement.LoadedEvent,
                new RoutedEventHandler((s, e) =>
                {
                    try
                    {
                        var block = s as TextBlock;
                        var line = block?.DataContext as PanelLine;
                        if (block == null || line == null) return;
                        if (block.Inlines.Count > 0) return;   // 已经填过

                        block.Inlines.Clear();
                        block.Inlines.Add(new System.Windows.Documents.Run(line.User + " ")
                        {
                            Foreground = line.UserBrush,
                            FontWeight = FontWeights.SemiBold
                        });

                        // 内容：有表情就切成「文字 Run + 图片 InlineUIContainer」
                        if (line.HasEmoticon)
                        {
                            foreach (var seg in SplitEmoticon(line.Text, line.Emoticons))
                            {
                                if (seg.Url != null)
                                {
                                    var img = new System.Windows.Controls.Image
                                    {
                                        Width = seg.W,
                                        Height = seg.H,
                                        Stretch = Stretch.Uniform,
                                        VerticalAlignment = VerticalAlignment.Center
                                    };
                                    RenderOptions.SetBitmapScalingMode(img,
                                        BitmapScalingMode.HighQuality);

                                    // 缓存有就直接挂；否则异步加载后补上
                                    System.Windows.Media.Imaging.BitmapImage cached = null;
                                    lock (EmoticonCache)
                                    {
                                        EmoticonCache.TryGetValue(seg.Url, out cached);
                                    }
                                    if (cached != null) img.Source = cached;
                                    else _ = LoadEmoticonAsync(img, seg.Url);

                                    block.Inlines.Add(new System.Windows.Documents.InlineUIContainer(img)
                                    {
                                        BaselineAlignment = BaselineAlignment.Center
                                    });
                                }
                                else
                                {
                                    block.Inlines.Add(new System.Windows.Documents.Run(seg.Text)
                                    {
                                        Foreground = _pal.TextBrush
                                    });
                                }
                            }
                        }
                        else
                        {
                            block.Inlines.Add(new System.Windows.Documents.Run(line.Text ?? "")
                            {
                                Foreground = _pal.TextBrush
                            });
                        }
                    }
                    catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
                }));

            void ApplyHighlight(Border bd)
            {
                if (bd == null) return;
                if (bd.DataContext is PanelLine ln && ln.IsHighlighted)
                {
                    bd.Background = new SolidColorBrush(Color.FromArgb(0x2E, 0xE0, 0x52, 0x7B));
                    bd.BorderBrush = _pal.AccentBrush;
                    bd.BorderThickness = new Thickness(2.5, 0, 0, 0);
                    bd.CornerRadius = new CornerRadius(4);
                    bd.Padding = new Thickness(6, 2, 6, 2);
                    bd.Margin = new Thickness(-2, 1, 0, 1);
                }
                else
                {
                    bd.Background = Brushes.Transparent;
                    bd.BorderBrush = null;
                    bd.BorderThickness = new Thickness(0);
                    bd.Padding = new Thickness(0);
                    bd.Margin = new Thickness(0);
                }
            }

            var rowBorder = new FrameworkElementFactory(typeof(Border));
            rowBorder.AppendChild(tb);
            rowBorder.AddHandler(FrameworkElement.LoadedEvent,
                new RoutedEventHandler((s, e) =>
                {
                    if (s is Border bd)
                    {
                        ApplyHighlight(bd);
                        if (bd.Tag as string != "hl-hooked")
                        {
                            bd.Tag = "hl-hooked";
                            bd.DataContextChanged += (_, _) => ApplyHighlight(bd);
                        }
                    }
                }));

            return new DataTemplate(typeof(PanelLine)) { VisualTree = rowBorder };
        }

        /// <summary>内容片段：要么文字，要么表情图片</summary>
        private sealed class Seg
        {
            public string Text;
            public string Url;
            public int W = 20, H = 20;
        }

        /// <summary>表情图片内存缓存（同一个表情只下载一次）</summary>
        private static readonly System.Collections.Generic.Dictionary<string, System.Windows.Media.Imaging.BitmapImage>
            EmoticonCache = new System.Collections.Generic.Dictionary<string, System.Windows.Media.Imaging.BitmapImage>();

        /// <summary>把文本按表情占位符切开</summary>
        private static System.Collections.Generic.List<Seg> SplitEmoticon(
            string text, System.Collections.Generic.List<LiveHelper.PluginApi.DanmakuEmoticon> emoticons)
        {
            var result = new System.Collections.Generic.List<Seg>();
            text ??= "";

            if (string.IsNullOrEmpty(text) || emoticons == null || emoticons.Count == 0)
            {
                result.Add(new Seg { Text = text });
                return result;
            }

            var hits = new System.Collections.Generic.List<(int Index, int Len, LiveHelper.PluginApi.DanmakuEmoticon Emo)>();
            foreach (var emo in emoticons)
            {
                if (string.IsNullOrEmpty(emo.Placeholder)) continue;
                int idx = text.IndexOf(emo.Placeholder, StringComparison.Ordinal);
                while (idx >= 0)
                {
                    hits.Add((idx, emo.Placeholder.Length, emo));
                    idx = text.IndexOf(emo.Placeholder, idx + emo.Placeholder.Length, StringComparison.Ordinal);
                }
            }

            if (hits.Count == 0)
            {
                result.Add(new Seg { Text = text });
                return result;
            }

            hits.Sort((a, b) => a.Index.CompareTo(b.Index));

            int pos = 0;
            foreach (var h in hits)
            {
                if (h.Index < pos) continue;
                if (h.Index > pos)
                    result.Add(new Seg { Text = text.Substring(pos, h.Index - pos) });

                result.Add(new Seg { Url = h.Emo.Url, W = h.Emo.Width, H = h.Emo.Height });
                pos = h.Index + h.Len;
            }
            if (pos < text.Length)
                result.Add(new Seg { Text = text.Substring(pos) });

            return result;
        }

        private static readonly System.Net.Http.HttpClient SharedEmoticonHttp = CreateEmoticonHttp();

        private static System.Net.Http.HttpClient CreateEmoticonHttp()
        {
            var handler = new System.Net.Http.SocketsHttpHandler
            {
                UseProxy = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                ConnectTimeout = TimeSpan.FromSeconds(5)
            };
            var http = new System.Net.Http.HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.Referrer = new Uri("https://live.bilibili.com/");
            http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/120.0 Safari/537.36");
            return http;
        }

        /// <summary>异步下载表情图片并挂到 Image 上</summary>
        private async System.Threading.Tasks.Task LoadEmoticonAsync(
            System.Windows.Controls.Image target, string url)
        {
            try
            {
                var cached = EmoticonCache.TryGetValue(url, out var c) ? c : null;
                if (cached != null)
                {
                    _ = target.Dispatcher.BeginInvoke(new Action(() => target.Source = cached));
                    return;
                }

                var bytes = await SharedEmoticonHttp.GetByteArrayAsync(url).ConfigureAwait(false);

                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.StreamSource = new System.IO.MemoryStream(bytes);
                bmp.EndInit();
                bmp.Freeze();

                lock (EmoticonCache)
                {
                    if (EmoticonCache.Count > 300) EmoticonCache.Clear();
                    EmoticonCache[url] = bmp;
                }

                _ = target.Dispatcher.BeginInvoke(new Action(() =>
                {
                    try { target.Source = bmp; }
                    catch (Exception ex) { _ctx?.LogIgnore("设置表情图片", ex); }
                }));
            }
            catch (Exception ex) { _ctx?.LogIgnore("加载表情图片失败", ex); }
        }

        /// <summary>
        /// 窗口是否固定在最前。状态存配置里，关掉再开还记得。
        /// </summary>
        private bool _pinned
        {
            get => _plugin.Config.PinToTop;
            set
            {
                if (_plugin.Config.PinToTop == value) return;
                _plugin.Config.PinToTop = value;
                _plugin.SaveConfig();
            }
        }

        /// <summary>当前是否锁定</summary>
        private bool _locked;

        /// <summary>
        /// 应用锁定状态。
        ///
        /// 锁定只控制「窗口置顶」。
        /// 内容（弹幕列表）本来就永远不可交互 —— 见 _list.IsHitTestVisible = false；
        /// 输入框也始终可用，不受锁定影响。
        /// 嵌入模式下不生效（窗口归主程序管）。
        /// </summary>
        private void ApplyLockState(Window w, bool locked)
        {
            if (w == null || _embedded) return;

            try
            {
                w.Topmost = locked;
                _locked = locked;

                // 锁定时关闭边缘缩放：否则鼠标移到边缘还是被窗口吃掉（不穿透），
                // 而且拖动边缘会改窗口大小。
                try { _setResizable?.Invoke(!locked); } catch { }
                try { if (locked) w.Cursor = null; } catch { }

                // ⚠ 不再用定时器强制 SetWindowPos 置顶 ——
                //   每 2 秒抢一次最顶层会打乱其他窗口的 Z 序，
                //   全屏游戏会被挤出独占模式甚至闪退。
                //   只用 Topmost 属性，偶尔掉到后面就掉吧。

                // 标题栏的穿透标记跟着锁定状态走：
                //   解锁 → 打标记（不穿透，可拖动）
                //   锁定 → 去标记（可穿透，反正也拖不动了）
                if (_titleBar != null)
                    _titleBar.Tag = locked ? null : "interactive";

                // 锁定后关掉 X 和设置按钮 ——
                //   否则鼠标划过面板时很容易误点，一关就没了。
                //   锁定键自己保留（不然锁死了解不开）。
                ApplyButtonLockState(locked);

                _ctx?.Log(locked ? "面板已锁定（置顶，X/设置已禁用）" : "面板已解锁");
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>
        /// 注册「设置可否缩放」的回调（由主程序注入）。
        /// 锁定时调用 false，让边缘 8px 不再吃鼠标、也不再允许缩放。
        /// </summary>
        private Action<bool> _setResizable;

        public void BindResizeControl(Action<bool> setResizable)
        {
            _setResizable = setResizable;
        }

        /// <summary>窗口位置/大小改变后的通知（主程序调）。</summary>
        public void OnGeometryChanged()
        {
            try
            {
                var w = Window.GetWindow(this);
                if (w != null) SaveWindowGeometry(w);
            }
            catch (Exception ex) { _ctx?.LogIgnore("保存窗口几何", ex); }
        }

        /// <summary>锁定时禁用「关闭」和「设置」按钮。
        /// ⚠ 用 IsHitTestVisible 而不是 IsEnabled：
        ///   IsEnabled=false 会让按钮变灰，视觉上和「坏了」一样；
        ///   IsHitTestVisible=false 只是点不到，外观不变。
        /// </summary>
        private void ApplyButtonLockState(bool locked)
        {
            try
            {
                if (_closeBtn != null)
                {
                    _closeBtn.IsHitTestVisible = !locked;
                    _closeBtn.Cursor = locked ? Cursors.Arrow : Cursors.Hand;
                    _closeBtn.Opacity = locked ? 0.35 : 1.0;
                }

                if (_settingsBtn != null)
                {
                    _settingsBtn.IsHitTestVisible = !locked;
                    _settingsBtn.Cursor = locked ? Cursors.Arrow : Cursors.Hand;
                    _settingsBtn.Opacity = locked ? 0.35 : 1.0;
                }
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>锁定按钮的视觉状态</summary>
        private void ApplyPinStyle(Button btn, bool pinned)
        {
            if (btn == null) return;

            try
            {
                var iconTb = btn.Content as TextBlock;

                // icon: closed lock when pinned, open lock otherwise
                if (iconTb != null)
                    iconTb.Text = pinned ? "\uE72E" : "\uE785";

                if (pinned)
                {
                    var accent = Brush("AccentBrush");
                    btn.Foreground = accent;
                    if (iconTb != null) iconTb.Foreground = accent;
                    if (accent is SolidColorBrush scb)
                    {
                        btn.Background = new SolidColorBrush(
                            Color.FromArgb(0x28, scb.Color.R, scb.Color.G, scb.Color.B));
                    }
                    btn.BorderThickness = new Thickness(1);
                    btn.BorderBrush = accent;
                    btn.ToolTip = "已锁定：内容不可操作 — 点击解锁";
                }
                else
                {
                    btn.Foreground = _pal.TextBrush;
                    if (iconTb != null) iconTb.Foreground = _pal.TextBrush;
                    btn.Background = Brushes.Transparent;
                    btn.BorderThickness = new Thickness(0);
                    btn.ToolTip = "锁定面板 — 点击开启";
                }
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>
        /// 检查系统里有没有这个字体。
        ///
        /// 用于图标字体的兜底：没有 Segoe MDL2 Assets 时，
        /// 图标会渲染成空白方块 —— 不如换成普通文字。
        /// </summary>
        private static bool IconFontAvailable(string fontName)
        {
            try
            {
                foreach (var ff in Fonts.SystemFontFamilies)
                {
                    // 字体家族名可能带本地化名称，逐个别名比对
                    if (string.Equals(ff.Source, fontName, StringComparison.OrdinalIgnoreCase))
                        return true;

                    foreach (var n in ff.FamilyNames.Values)
                    {
                        if (string.Equals(n, fontName, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            catch { }   // static 方法里没有 _ctx，字体探测失败就按「没有」处理

            return false;
        }

    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using LiveHelper.Core;

namespace LiveHelper.Views
{
    /// <summary>
    /// 插件管理页。
    ///
    /// 从「设置」里拆出来的独立页面 ——
    /// 插件列表和插件设置本来就属于这里，塞在设置页里每次都要翻。
    /// </summary>
    public partial class PluginsView : UserControl
    {
        /// <summary>
        /// 已打开的插件窗口（插件 id → 窗口）。
        /// 同一个插件只允许一个窗口，重复点「打开」就激活已有的那个。
        /// </summary>
        private static readonly Dictionary<string, Window> OpenPluginWindows = new();

        public PluginsView()
        {
            InitializeComponent();
        }

        public void OnEnter()
        {
            RefreshPluginList();
        }

        // ── 列表 ─────────────────────────────

        public sealed class PluginItem : System.ComponentModel.INotifyPropertyChanged
        {
            public LiveHelper.Core.LoadedPlugin Plugin { get; set; }
            public string Display { get; set; } = "";
            public string Version { get; set; } = "";
            public string Glyph { get; set; } = "◈";

            public string StatusText => _isEnabled ? "运行中" : "已停用";

            private string _detail = "";
            /// <summary>状态说明文字（启用后显示「工作中」）</summary>
            public string Detail
            {
                get => _detail;
                set
                {
                    if (_detail == value) return;
                    _detail = value;
                    PropertyChanged?.Invoke(this,
                        new System.ComponentModel.PropertyChangedEventArgs(nameof(Detail)));
                }
            }

            private bool _isEnabled = true;

            /// <summary>
            /// 插件是否「启用」—— 控制它接不接收消息，和窗口开不开无关。
            ///
            /// 用户要的是：不用的时候取消勾选就停工，
            /// 但点「打开」看看窗口不该把它自动重新启用。
            /// </summary>
            public bool IsEnabled
            {
                get => _isEnabled;
                set
                {
                    if (_isEnabled == value) return;
                    _isEnabled = value;
                    PropertyChanged?.Invoke(this,
                        new System.ComponentModel.PropertyChangedEventArgs(nameof(IsEnabled)));
                    PropertyChanged?.Invoke(this,
                        new System.ComponentModel.PropertyChangedEventArgs(nameof(StatusText)));
                }
            }

            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        }

        public void RefreshPluginList()
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            var items = new List<PluginItem>();

            try
            {
                var host = mw.Session.Plugins;
                if (host != null)
                {
                    foreach (var p in host.Plugins)
                    {
                        string detail = !string.IsNullOrEmpty(p.Error)
                            ? "加载失败：" + p.Error
                            : (p.Enabled ? "已连接消息通道" : "已暂停接收消息");

                        items.Add(new PluginItem
                        {
                            Plugin = p,
                            Display = p.DisplayName,
                            Version = "v" + (p.Instance?.Version ?? "?"),
                            Glyph = GlyphFor(p.DisplayName),
                            Detail = detail,
                            IsEnabled = p.Enabled
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "刷新插件列表失败: " + ex.Message);
            }

            PluginList.ItemsSource = items;
            if (CountLabel != null)
            {
                int on = 0;
                foreach (var it in items) if (it.IsEnabled) on++;
                CountLabel.Text = items.Count == 0 ? "" : $"{on}/{items.Count} 已启用";
            }
            EmptyHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string GlyphFor(string name)
        {
            if (string.IsNullOrEmpty(name)) return "◈";
            if (name.Contains("观众")) return "◎";
            if (name.Contains("互动")) return "▤";
            if (name.Contains("朗读")) return "♪";
            if (name.Contains("关键词") || name.Contains("回复")) return "✦";
            if (name.Contains("统计")) return "▥";
            return "◈";
        }

        // ── 按钮 ─────────────────────────────

        private void Rescan_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var mw = MainWindow.Instance;
                if (mw == null) return;
                // 重扫会卸载旧 host 并解绑旧上下文；旧窗口/旧嵌入里还是旧插件实例，
                // 不关掉的话再点「打开」只会激活已失效的旧视图。先全部清掉。
                try { mw.ViewDanmaku?.ResetEmbeddedPlugins(); } catch (Exception ex) { Log.Ignore("UI", "重扫前清理嵌入插件", ex); }
                var wins = new System.Collections.Generic.List<Window>();
                foreach (var w in OpenPluginWindows.Values) if (w != null) wins.Add(w);
                foreach (var w in wins) { try { w.Close(); } catch { } }
                mw.Session.LoadPlugins();
                RefreshPluginList();
                Log.Info("UI", "插件已重新扫描");
            }
            catch (Exception ex)
            {
                MessageBox.Show("重新扫描失败：" + ex.Message, "插件");
            }
        }

        private void OpenPluginsDir_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.PluginsDir);

        private static void OpenFolder(string path)
        {
            try
            {
                if (Directory.Exists(path)) Process.Start("explorer.exe", path);
            }
            catch (Exception ex)
            {
                MessageBox.Show("打开目录失败：" + ex.Message, "LiveHelper");
            }
        }

        // ── 打开插件窗口 ──────────────────────

        /// <summary>
        /// 打开各插件上次留下的「自动启动」标记。
        ///
        /// 主程序启动时调一次。插件窗口会自动出现在上次的位置。
        /// </summary>
        public void RestoreAutoOpenPlugins()
        {
            try
            {
                var mw = MainWindow.Instance;
                var host = mw?.Session?.Plugins;
                if (host == null) return;

                int opened = 0;
                foreach (var p in host.Plugins)
                {
                    try
                    {
                        if (p?.Instance == null) continue;
                        if (!IsAutoOpen(p)) continue;

                        Log.Info("UI", $"自动打开插件（上次关闭时是开着的）: {p.DisplayName}");
                        OpenPluginWindow(p);
                        opened++;
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("UI", $"自动打开插件失败: {ex.Message}");
                    }
                }

                if (opened > 0)
                    Log.Info("UI", $"共自动打开 {opened} 个插件窗口");
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "恢复插件窗口失败: " + ex.Message);
            }
        }

        /// <summary>读取插件的 AutoOpen 配置（不同插件配置类型不同，用反射统一处理）</summary>
        private static bool IsAutoOpen(LoadedPlugin plugin)
        {
            try
            {
                var inst = plugin?.Instance;
                if (inst == null) return false;

                var prop = inst.GetType().GetProperty("Config",
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance);

                object cfg = prop?.GetValue(inst);
                if (cfg == null) return false;

                var ap = cfg.GetType().GetProperty("AutoOpen");
                return ap != null && ap.GetValue(cfg) is bool b && b;
            }
            catch { return false; }
        }

        /// <summary>设置插件的 AutoOpen 标记并落盘</summary>
        private static void TrySetAutoOpen(LoadedPlugin plugin, bool value)
        {
            try
            {
                var inst = plugin?.Instance;
                if (inst == null) return;

                var prop = inst.GetType().GetProperty("Config",
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance);

                object cfg = prop?.GetValue(inst);
                if (cfg == null) return;

                var ap = cfg.GetType().GetProperty("AutoOpen");
                if (ap == null || !ap.CanWrite) return;

                if (ap.GetValue(cfg) is bool cur && cur == value) return;

                ap.SetValue(cfg, value);

                var save = inst.GetType().GetMethod("SaveConfig",
                    System.Reflection.BindingFlags.Public |
                    System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Instance);
                save?.Invoke(inst, null);
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>
        /// 勾选状态变化 → 启用或停用插件。
        ///
        /// 和窗口开关完全分开：停用不会关窗口，只是不再转发消息。
        /// 用 Click 而不是 Checked/Unchecked —— 后者在代码改状态时也会触发。
        /// </summary>
        private void PluginToggle_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is CheckBox cb) || !(cb.Tag is PluginItem item)) return;

            bool enable = cb.IsChecked == true;

            try
            {
                var host = MainWindow.Instance?.Session?.Plugins;
                host?.SetEnabled(item.Plugin, enable);

                item.IsEnabled = enable;
                item.Detail = enable ? "已连接消息通道" : "已暂停接收消息";
                if (CountLabel != null && PluginList.ItemsSource is List<PluginItem> list)
                {
                    int on = 0;
                    foreach (var it in list) if (it.IsEnabled) on++;
                    CountLabel.Text = $"{on}/{list.Count} 已启用";
                }

                // 停用时把窗口一起关掉 ——
                // 插件都停工了还留个空窗口没意义，而且「打开」按钮也已经禁用了。
                if (!enable)
                    ClosePluginWindow(item.Plugin);

                Log.Info("UI", $"插件 [{(enable ? "启用" : "停用")}]: {item.Plugin?.DisplayName}");
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "切换插件启用状态失败: " + ex.Message);
            }
        }

        private void PluginOpen_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button b) || !(b.Tag is PluginItem item))
            {
                Log.Warn("UI", "打开插件失败：sender 不是插件按钮");
                return;
            }

            OpenPluginWindow(item.Plugin);
            // 「打开」只开窗口，不改启用状态 —— 用户点了看看不代表要启用它
        }

        /// <summary>关闭插件窗口</summary>
        private void ClosePluginWindow(LiveHelper.Core.LoadedPlugin plugin)
        {
            try
            {
                if (plugin == null) return;

                string key = KeyOf(plugin);
                if (string.IsNullOrEmpty(key)) return;

                if (OpenPluginWindows.TryGetValue(key, out var win) && win != null)
                {
                    Log.Info("UI", $"关闭插件窗口: {plugin.DisplayName}");
                    win.Close();
                }
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "关闭插件窗口失败: " + ex.Message);
            }
        }

        /// <summary>插件窗口的唯一标识（和 OpenPluginWindow 里保持一致）</summary>
        private static string KeyOf(LiveHelper.Core.LoadedPlugin plugin)
        {
            if (plugin == null) return "";
            string key = plugin.Manifest?.Id;
            if (string.IsNullOrEmpty(key)) key = plugin.DisplayName ?? plugin.Directory;
            return key;
        }

        /// <summary>
        /// 打开指定插件的窗口（按钮点击和「随主程序启动」共用）。
        /// 窗口已开着就激活，不重复创建。
        /// </summary>
        public void OpenPluginWindow(LiveHelper.Core.LoadedPlugin plugin)
        {
            if (!CanOpenPlugin(plugin)) return;

            Log.Info("UI", $"打开插件主界面: {plugin.DisplayName}");

            try
            {
                string key = KeyOf(plugin);

                // ⚠ 先判重再 CreateMainView！
                //   以前是反过来：窗口已经开着时再点「打开」/嵌入，会先 new 一个副本来
                //   LivePanelPlugin.CreatePanel() 里还会 Cleanup 正在显示的那个旧实例
                //   （冷却计时器被 dispose、拖动被解绑、订阅丢失），然后新副本又没人用。
                if (TryActivateExisting(key, plugin.DisplayName)) return;

                object view = plugin.Instance.CreateMainView();
                Log.Info("UI", $"  CreateMainView 返回: {(view == null ? "null" : view.GetType().Name)}");

                if (view == null)
                {
                    MessageBox.Show("该插件没有主界面", plugin.DisplayName ?? "插件");
                    return;
                }

                DetachFromParent(view as System.Windows.FrameworkElement);

                // 插件可以自定义窗口外观（紧凑无边框那种）
                var style = view as LiveHelper.PluginApi.IPluginWindowStyle;
                bool compact = style?.CompactChrome == true;

                var host = new Border
                {
                    Padding = compact ? new Thickness(0) : new Thickness(16),
                    Child = view as System.Windows.UIElement
                };

                if (compact && view is System.Windows.FrameworkElement fev)
                {
                    fev.HorizontalAlignment = HorizontalAlignment.Stretch;
                    fev.VerticalAlignment = VerticalAlignment.Stretch;
                }

                var win = CreatePluginWindow(plugin, style, compact, host);

                if (compact) ConfigureCompactWindow(win, view);

                OpenPluginWindows[key] = win;

                WireWindowLifetime(win, host, view, key);
                win.Show();

                // 面板淡入（150ms）。
                // ⚠ 只动 Opacity，不碰 Window.Opacity、不改布局尺寸 ——
                //   这两个都会干扰拖动用的 SetWindowPos 和穿透轮询。
                try
                {
                    var content = win.Content as System.Windows.FrameworkElement;
                    if (content != null)
                    {
                        content.Opacity = 0;
                        content.BeginAnimation(System.Windows.UIElement.OpacityProperty,
                            new System.Windows.Media.Animation.DoubleAnimation
                            {
                                From = 0,
                                To = 1,
                                Duration = TimeSpan.FromMilliseconds(150),
                                EasingFunction = new System.Windows.Media.Animation.CubicEase
                                {
                                    EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                                }
                            });
                    }
                }
                catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

                if (compact) AttachClickThrough(win);

                // 标记「下次启动要自动开」—— 用户关掉时会清掉这个标记
                TrySetAutoOpen(plugin, true);

                Log.Info("UI", $"  窗口已显示: {win.Title}  Visible={win.IsVisible}");
            }
            catch (Exception ex)
            {
                Log.Error("UI", $"{plugin.DisplayName} 主界面打开失败", ex);
                MessageBox.Show("打开失败：" + ex.Message, plugin.DisplayName ?? "插件");
            }
        }

        /// <summary>插件能不能开窗口：实例存在且未被停用</summary>
        private static bool CanOpenPlugin(LiveHelper.Core.LoadedPlugin plugin)
        {
            if (plugin?.Instance == null)
            {
                Log.Warn("UI", $"打开插件失败：{plugin?.DisplayName} 实例为空");
                return false;
            }

            // 停用的插件不给开窗口（按钮已禁用，这里是兜底）
            if (!plugin.Enabled)
            {
                Log.Warn("UI", $"插件已停用，忽略打开请求: {plugin.DisplayName}");
                return false;
            }

            return true;
        }

        /// <summary>窗口已存在就激活并返回 true</summary>
        private bool TryActivateExisting(string key, string displayName)
        {
            if (!OpenPluginWindows.TryGetValue(key, out var existing) ||
                existing == null || !existing.IsVisible)
                return false;

            existing.Activate();
            if (existing.WindowState == WindowState.Minimized)
                existing.WindowState = WindowState.Normal;

            Log.Info("UI", $"插件窗口已存在，激活: {displayName}");
            return true;
        }

        /// <summary>创建窗口壳（尺寸/背景按插件的 IPluginWindowStyle）</summary>
        private Window CreatePluginWindow(LiveHelper.Core.LoadedPlugin plugin,
            LiveHelper.PluginApi.IPluginWindowStyle style, bool compact, Border host)
        {
            return new Window
            {
                Title = style?.WindowTitle ?? plugin.DisplayName,
                Width = style?.WindowWidth > 0 ? style.WindowWidth : 620,
                Height = style?.WindowHeight > 0 ? style.WindowHeight : 720,
                MinWidth = style?.WindowMinWidth > 0 ? style.WindowMinWidth : 480,
                MinHeight = style?.WindowMinHeight > 0 ? style.WindowMinHeight : 500,

                // ⚠ 不设 Owner：插件窗口要独立存在。
                WindowStartupLocation = WindowStartupLocation.CenterScreen,

                // 紧凑面板不在任务栏显示
                ShowInTaskbar = !compact,

                Background = compact
                    ? System.Windows.Media.Brushes.Transparent
                    : (System.Windows.Media.Brush)FindResource("BgBrush"),

                Content = host
            };
        }

        /// <summary>紧凑窗口：无边框、透明、缩放钩子、工具窗口样式</summary>
        private void ConfigureCompactWindow(Window win, object view)
        {
            win.WindowStyle = WindowStyle.None;

            // AllowsTransparency 必须开，否则窗口透明度无效
            win.AllowsTransparency = true;
            win.ResizeMode = ResizeMode.CanResize;

            // 分层窗口不能用 WindowChrome 缩放，自己挂
            AttachResizeHitTest(win);

            // 把「改可否缩放」的能力交给插件（锁定按钮要用）
            if (view is LiveHelper.PluginApi.IWindowResizeControl rc)
            {
                var captured = win;
                rc.BindResizeControl(resizable => SetWindowResizable(captured, resizable));
            }

            var dbg = win;
            win.Loaded += (s, e) =>
            {
                try
                {
                    var h = new System.Windows.Interop.WindowInteropHelper(dbg).Handle;
                    int st = GetWindowLong(h, -16);
                    int exSt = GetWindowLong(h, -20);
                    Log.Info("UI", $"插件窗口样式: style=0x{st:X8} ex=0x{exSt:X8} " +
                        $"ResizeMode={dbg.ResizeMode} Transparency={dbg.AllowsTransparency}");
                }
                catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

                // ⚠ 插件窗口不要出现在 Alt+Tab 里
                try { MakeToolWindow(dbg); }
                catch (Exception ex) { Log.Warn("UI", "设置工具窗口样式失败: " + ex.Message); }
            };
        }

        /// <summary>窗口关闭清理</summary>
        private void WireWindowLifetime(Window win, Border host, object view, string key)
        {
            // 主窗口关闭时，插件窗口也要跟着关掉
            var owner = Window.GetWindow(this);
            EventHandler ownerClosed = null;
            if (owner != null)
            {
                ownerClosed = (s, e) => { try { win.Close(); } catch { } };
                owner.Closed += ownerClosed;
            }

            win.Closed += (s, e) =>
            {
                // 已关闭的插件窗口不能继续挂在 owner.Closed 的委托链上（否则每开一次就泄漏一份窗口/视图）
                if (owner != null && ownerClosed != null) owner.Closed -= ownerClosed;
                OpenPluginWindows.Remove(key);

                try
                {
                    if (view is LiveHelper.PluginApi.IPluginPanel panel)
                        panel.OnWindowClosed();
                }
                catch (Exception ex)
                {
                    Log.Warn("UI", "插件窗口清理失败: " + ex.Message);
                }

                try { host.Child = null; } catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            };
        }

        private void PluginSettings_Click(object sender, RoutedEventArgs e)
        {
            if (!(sender is Button b) || !(b.Tag is PluginItem item))
                return;

            var plugin = item.Plugin;
            if (plugin?.Instance == null) return;

            try
            {
                object view = plugin.Instance.CreateSettingsView();
                if (view == null)
                {
                    MessageBox.Show("该插件没有设置界面", plugin.DisplayName ?? "插件");
                    return;
                }

                var win = new Window
                {
                    Title = plugin.DisplayName + " 设置",
                    Width = 480,
                    Height = 620,
                    Owner = Window.GetWindow(this),
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Background = (System.Windows.Media.Brush)FindResource("BgBrush"),
                    Content = view
                };

                win.ShowDialog();
            }
            catch (Exception ex)
            {
                Log.Error("UI", $"{plugin.DisplayName} 设置窗口打开失败", ex);
                MessageBox.Show("打开设置失败：" + ex.Message, plugin.DisplayName ?? "插件");
            }
        }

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
            if (!IsLocked(win) &&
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


        /// <summary>把元素从它当前的父级上摘下来（插件视图复用时需要）</summary>
        private static void DetachFromParent(System.Windows.FrameworkElement fe)
        {
            if (fe == null) return;

            try
            {
                var parent = System.Windows.Media.VisualTreeHelper.GetParent(fe);
                if (parent == null) return;

                switch (parent)
                {
                    case Border b:
                        b.Child = null;
                        break;
                    case ContentControl cc:
                        cc.Content = null;
                        break;
                    case Panel p:
                        p.Children.Remove(fe);
                        break;
                    default:
                        if (System.Windows.LogicalTreeHelper.GetParent(fe) is Border lb)
                            lb.Child = null;
                        break;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "摘除插件视图父级失败: " + ex.Message);
            }
        }
    }
}

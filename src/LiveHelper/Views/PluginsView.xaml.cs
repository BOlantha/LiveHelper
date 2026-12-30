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

        /// <summary>供托盘右键菜单一键显示/隐藏所有已打开的插件悬浮窗</summary>
        public static void ToggleAllPluginWindows()
        {
            bool anyVisible = false;
            foreach (var win in OpenPluginWindows.Values)
            {
                try { if (win.IsVisible) { anyVisible = true; break; } } catch { }
            }
            foreach (var win in OpenPluginWindows.Values)
            {
                try
                {
                    if (anyVisible) win.Hide();
                    else win.Show();
                }
                catch { }
            }
        }

        public PluginsView()
        {
            InitializeComponent();
        }

        public void OnEnter()
        {
            RefreshPluginList();
            Services.UiMotion.StaggerIn(new UIElement[] { PosterColumn, GalleryColumn },
                offsetY: 12, ms: 230, stepDelayMs: 55);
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
            if (name.Contains("排队")) return "☰";
            if (name.Contains("投票") || name.Contains("抽奖")) return "★";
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
                    Services.UiMotion.Pop(CountLabel, 0.84, 240);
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
            var win = new Window
            {
                Title = style?.WindowTitle ?? plugin.DisplayName,
                Icon = MainWindow.Instance?.Icon,
                Width = style?.WindowWidth > 0 ? style.WindowWidth : 620,
                Height = style?.WindowHeight > 0 ? style.WindowHeight : 720,
                MinWidth = style?.WindowMinWidth > 0 ? style.WindowMinWidth : 480,
                MinHeight = style?.WindowMinHeight > 0 ? style.WindowMinHeight : 500,

                // ⚠ 不设 Owner：插件窗口要独立存在。
                WindowStartupLocation = WindowStartupLocation.CenterScreen,

                // 紧凑面板不在任务栏显示
                ShowInTaskbar = !compact,

                Content = host
            };

            if (compact)
            {
                win.Background = System.Windows.Media.Brushes.Transparent;
            }
            else
            {
                win.SetResourceReference(Control.BackgroundProperty, "BgBrush");
                win.SourceInitialized += (_, _) => Services.ThemeService.ApplyTitleBarTheme(win);
            }

            return win;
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
                    Icon = MainWindow.Instance?.Icon,
                    Width = 540,
                    Height = 650,
                    MinWidth = 440,
                    MinHeight = 460,
                    Owner = Window.GetWindow(this),
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Content = view
                };
                System.Windows.Media.TextOptions.SetTextFormattingMode(win, System.Windows.Media.TextFormattingMode.Ideal);
                System.Windows.Media.TextOptions.SetTextRenderingMode(win, System.Windows.Media.TextRenderingMode.ClearType);
                win.SetResourceReference(Control.BackgroundProperty, "WindowBgBrush");
                win.SourceInitialized += (_, _) =>
                {
                    Services.ThemeService.ApplyTitleBarTheme(win);
                    Services.ThemeService.ApplyBackdrop(win);
                };

                win.ShowDialog();
            }
            catch (Exception ex)
            {
                Log.Error("UI", $"{plugin.DisplayName} 设置窗口打开失败", ex);
                MessageBox.Show("打开设置失败：" + ex.Message, plugin.DisplayName ?? "插件");
            }
        }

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

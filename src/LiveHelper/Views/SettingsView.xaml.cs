using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using LiveHelper.Core;
using LiveHelper.Services;

namespace LiveHelper.Views
{
    public partial class SettingsView : UserControl
    {
        /// <summary>
        /// 已打开的插件窗口（插件 id → 窗口）。
        /// 同一个插件只允许一个窗口，重复点「打开」就激活已有的那个。
        /// </summary>
        private static readonly System.Collections.Generic.Dictionary<string, Window> OpenPluginWindows
            = new System.Collections.Generic.Dictionary<string, Window>();

        public SettingsView()
        {
            InitializeComponent();

            // 版本号（唯一来源是 csproj 的 <Version>）
            try { VersionLabel.Text = $"LiveHelper {AppVersion.Number}"; }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

            // 侧边栏「◐ 换肤」切换主题时，同步更新下拉框选中项，避免点保存时覆盖回旧主题
            Services.ThemeService.ThemeChanged += SyncThemeBox;
        }

        private void SyncThemeBox()
        {
            if (_loadingConfig || ThemeBox == null) return;
            _loadingConfig = true;
            try
            {
                ThemeBox.SelectedIndex = Services.ThemeService.Mode switch
                {
                    Services.ThemeService.ThemeMode.Light => 1,
                    Services.ThemeService.ThemeMode.Dark => 2,
                    _ => 0
                };
            }
            finally { _loadingConfig = false; }
        }

        public void OnEnter()
        {
            LoadFromConfig();
        }

        /// <summary>正在从配置加载 —— 期间不响应 Change 事件，避免自己改自己</summary>
        private bool _loadingConfig;

        private void LoadFromConfig()
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;
            var c = mw.Session.Config;

            _loadingConfig = true;
            try
            {
                ThemeBox.SelectedIndex = c.Theme?.ToLowerInvariant() switch
                {
                    "light" => 1,
                    "dark" => 2,
                    _ => 0
                };

            AutoStartBox.IsChecked = c.AutoStart;
            MinimizeToTrayBox.IsChecked = c.MinimizeToTray;
            StartInTrayBox.IsChecked = c.StartInTray;
            PauseOnFullscreenBox.IsChecked = c.PauseViewersOnFullscreen;
            AutoRecordBox.IsChecked = c.AutoRecordWithStream;
            SafeSceneBox.Text = c.ViolationSafeScene ?? "";
            MaxLinesBox.Text = c.MaxDanmakuLines.ToString();
            LogKeepBox.Text = c.LogKeepDays.ToString();

            LogLevelBox.SelectedIndex = c.LogLevel?.ToLowerInvariant() switch
            {
                "debug" => 1,
                "trace" => 2,
                "warn" => 3,
                "error" => 4,
                _ => 0
            };

            DataDirLabel.Text = AppPaths.Root;
            }
            finally
            {
                _loadingConfig = false;
            }
        }

        private void Theme_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            if (_loadingConfig) return;   // 正在从配置加载，不要反向写回
            if (ThemeBox.SelectedItem is ComboBoxItem item && item.Tag is string tag)
            {
                // 立即应用（用户要马上看到效果）
                ThemeService.Apply(tag switch
                {
                    "light" => ThemeService.ThemeMode.Light,
                    "dark" => ThemeService.ThemeMode.Dark,
                    _ => ThemeService.ThemeMode.System
                });

                // ⚠ 关键：必须立刻写进配置。
                //
                //   之前只应用不保存，导致：
                //     选「深色」→ 界面变了 → 切到别的页再回来
                //     → LoadFromConfig 读回旧值（system）→ 又变回「跟随系统」
                //
                //   主题是「即时生效」的选项，不该要求用户再去点保存。
                try
                {
                    var mw = MainWindow.Instance;
                    if (mw != null)
                    {
                        mw.Session.Config.Theme = tag;
                        mw.ConfigService?.Save();
                        Log.Info("UI", $"主题已切换并保存: {tag}");
                    }
                }
                catch (Exception ex)
                {
                    Log.Warn("UI", "保存主题失败: " + ex.Message);
                }
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;
            var c = mw.Session.Config;

            if (ThemeBox.SelectedItem is ComboBoxItem t && t.Tag is string tag)
                c.Theme = tag;

            c.AutoStart = AutoStartBox.IsChecked == true;
            c.MinimizeToTray = MinimizeToTrayBox.IsChecked == true;
            c.StartInTray = StartInTrayBox.IsChecked == true;
            c.PauseViewersOnFullscreen = PauseOnFullscreenBox.IsChecked == true;
            c.AutoRecordWithStream = AutoRecordBox.IsChecked == true;
            c.ViolationSafeScene = SafeSceneBox.Text?.Trim() ?? "";

            if (int.TryParse(MaxLinesBox.Text, out int max) && max > 100)
                c.MaxDanmakuLines = max;
            if (int.TryParse(LogKeepBox.Text, out int days) && days > 0)
                c.LogKeepDays = days;

            if (LogLevelBox.SelectedItem is ComboBoxItem l && l.Tag is string lv)
                c.LogLevel = lv;

            mw.ConfigService.Save();
            Log.MinLevel = ParseLevel(c.LogLevel);

            ApplyAutoStart(c.AutoStart);

            ShowToast("已保存设置 ✓");
        }

        private System.Windows.Threading.DispatcherTimer _toastTimer;

        private void ShowToast(string message)
        {
            if (SaveToast == null) return;
            SaveToast.Text = message;
            SaveToast.Visibility = Visibility.Visible;
            Services.UiMotion.ToastIn(SaveToast, 200);

            _toastTimer ??= new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2.5)
            };
            _toastTimer.Stop();
            _toastTimer.Tick -= ToastTimer_Tick;
            _toastTimer.Tick += ToastTimer_Tick;
            _toastTimer.Start();
        }

        private void ToastTimer_Tick(object sender, EventArgs e)
        {
            _toastTimer?.Stop();
            if (SaveToast != null) Services.UiMotion.ToastOutAndCollapse(SaveToast, 180);
        }

        private static LogLevel ParseLevel(string s) => s?.ToLowerInvariant() switch
        {
            "trace" => LogLevel.Trace,
            "debug" => LogLevel.Debug,
            "warn" => LogLevel.Warn,
            "error" => LogLevel.Error,
            _ => LogLevel.Info
        };

        private static void ApplyAutoStart(bool enable)
        {
            try
            {
                string exe = Process.GetCurrentProcess().MainModule.FileName;
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                if (key == null) return;

                // 开机自启必须带 --tray：与设置页文案“随 Windows 登录在后台静默待命”一致
                if (enable) key.SetValue("LiveHelper", $"\"{exe}\" --tray");
                else key.DeleteValue("LiveHelper", throwOnMissingValue: false);
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "设置开机自启失败: " + ex.Message);
            }
        }

        private void OpenLogs_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.LogsDir);
        private void OpenPlugins_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.PluginsDir);
        private void OpenData_Click(object sender, RoutedEventArgs e) => OpenFolder(AppPaths.Root);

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

        private void CopyLogs_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var latest = Directory.GetFiles(AppPaths.LogsDir, "*.log")
                    .OrderByDescending(f => f)
                    .FirstOrDefault();

                if (latest == null)
                {
                    MessageBox.Show("没有日志文件", "LiveHelper");
                    return;
                }

                string content = File.ReadAllText(latest);
                // 只取最后 200 行，避免太大
                var lines = content.Split('\n');
                if (lines.Length > 200)
                    content = "... (前面省略) ...\n" + string.Join("\n", lines.Skip(lines.Length - 200));

                Clipboard.SetText(content);
                ShowToast("已复制最近日志 ✓");
            }
            catch (Exception ex)
            {
                MessageBox.Show("复制日志失败：" + ex.Message, "LiveHelper");
            }
        }

    }
}

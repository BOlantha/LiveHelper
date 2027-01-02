using System;
using System.Windows;
using System.Windows.Controls;
using LiveHelper.Core;
using LiveHelper.Services;
using LiveHelper.Views;

namespace LiveHelper
{
    public partial class MainWindow : Window
    {
        public static MainWindow Instance { get; private set; }

        public ConfigService ConfigService { get; }
        public LiveSession Session { get; }

        private readonly Action<bool, string> _connectionHandler;
        private readonly Action<bool> _liveStatusHandler;
        private readonly Action<bool> _obsStatusHandler;
        private readonly Action _loginExpiredHandler;
        private bool _initialized;
        private bool _trayMode;
        private bool _trayInitCompleted;

        public MainWindow()
        {
            Log.Info("UI", "MainWindow 构造开始");
            InitializeComponent();
            Log.Info("UI", "InitializeComponent 完成");

            Instance = this;

            ConfigService = new ConfigService();
            ConfigService.Load();

            Log.MinLevel = ParseLogLevel(ConfigService.Current.LogLevel);

            // 把 PluginApi 的诊断回调接上宿主日志。
            // PluginApi 故意不依赖 Core，所以由这里注入。
            LiveHelper.PluginApi.ApiDiag.Sink = (module, doing, ex) =>
                Log.Ignore(module, doing, ex);


            // ── 焦点诊断（默认关闭）──
            // 查「主窗口莫名抢焦点」用。在 config.json 里设 "DiagnoseFocus": true 开启。
            if (ConfigService.Current.DiagnoseFocus)
            {
                Log.Info("UI", "焦点诊断已开启");

                Activated += (s, e) =>
                {
                    try
                    {
                        var st = new System.Diagnostics.StackTrace(true);
                        var sb = new System.Text.StringBuilder("[焦点] 主窗口被激活");
                        int n = 0;
                        foreach (var f in st.GetFrames())
                        {
                            if (n++ > 12) break;
                            var m = f.GetMethod();
                            if (m == null) continue;
                            sb.Append("\n    ").Append(m.DeclaringType?.Name).Append('.').Append(m.Name);
                        }
                        Log.Info("UI", sb.ToString());
                    }
                    catch (Exception ex) { Log.Ignore("MainWindow.xaml", "忽略的异常", ex); }
                };

                Deactivated += (s, e) => Log.Info("UI", "[焦点] 主窗口失去焦点");
            }

            Log.Info("UI", $"===== LiveHelper 启动 (v{AppVersion.Number}) =====");
            Log.Info("UI", $"数据目录: {AppPaths.Root}");

            try
            {
                ThemeService.Apply(ParseTheme(ConfigService.Current.Theme));
                Log.Info("UI", "主题已应用");
            }
            catch (Exception ex)
            {
                Log.Error("UI", "应用主题失败", ex);
            }

            Loaded += (_, _) =>
            {
                var now = DateTime.Now;
                if (now.Month == 12 && now.Day >= 24 && now.Day <= 26 && !_snowEnabled)
                    SetSnowEnabled(true);
            };
            ThemeService.ThemeChanged += () =>
            {
                if (_snowEnabled)
                {
                    // 换肤后按新主题色重建雪花，避免深色白雪切浅色后隐身
                    SetSnowEnabled(false);
                    SetSnowEnabled(true);
                }
            };
            Closed += (_, _) => _snowTimer?.Stop();

            try
            {
                Microsoft.Win32.SystemEvents.UserPreferenceChanged += (s, e) =>
                {
                    if (e.Category == Microsoft.Win32.UserPreferenceCategory.General)
                        Dispatcher.Invoke(ThemeService.Reapply);
                };
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "监听系统主题失败: " + ex.Message);
            }

            Session = new LiveSession(ConfigService);
            Log.Info("UI", "LiveSession 已创建");

            // 直播事故通知：超管警告 / 直播间封禁
            // 走托盘气泡，不弹窗 —— 用户可能在玩游戏，弹窗会打断
            Session.LiveWarning += warn => Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    if (warn.IsUrgent)
                    {
                        string body = string.IsNullOrEmpty(warn.Detail) || warn.Detail == warn.Text
                            ? warn.Text
                            : $"{warn.Text}\n{warn.Detail}";
                        Services.Notifier.Show("直播间涉及违规 / 画面告警", body, System.Windows.Forms.ToolTipIcon.Error);
                        Services.Notifier.SpeakUrgent("警告，直播间收到违规提示或画面被遮罩，请立即查看");
                        ShowViolationBanner("直播间涉及违规 / 画面告警", body.Replace('\n', ' '));

                        string safeScene = Session?.Config?.ViolationSafeScene?.Trim();
                        if (!string.IsNullOrEmpty(safeScene) && Session?.GoLive?.ObsConnected == true)
                        {
                            _ = Session.GoLive.SwitchObsSceneAsync(safeScene);
                            Log.Warn("UI", $"违规告警已自动切换 OBS 安全场景: {safeScene}");
                        }
                    }
                    else
                    {
                        Services.Notifier.ShowWarning(warn.Text, warn.Detail);
                        string detail = string.IsNullOrEmpty(warn.Detail) || warn.Detail == warn.Text
                            ? warn.Text : $"{warn.Text} · {warn.Detail}";
                        ShowViolationBanner("收到超管警告", detail);
                    }
                }
                catch (Exception ex) { Log.Ignore("UI", "显示超管警告通知", ex); }
            }));

            Session.LiveBlocked += block => Dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    // ⚠ 第一件事：停推流。
                    //   直播间都没了还继续推 = 白费带宽和电，
                    //   而且在 B 站那边可能被记为「违规后仍在推」。
                    // 先让看门狗失效并停止：否则它会在应急停 OBS 的 500ms 空窗里
                    // 看到「该直播却没在推」→ 又把 OBS 重推起来。
                    try
                    {
                        var wd = Session.Watchdog;
                        if (wd != null) { wd.ExpectLive = false; wd.Stop(); }
                    }
                    catch (Exception ex) { Log.Ignore("UI", "应急停止看门狗", ex); }
                    var (stopped, msg) = await Session.GoLive.EmergencyStopStreamAsync();

                    Log.Warn("UI", $"直播间被封禁，应急停推流: {stopped} / {msg}");

                    // 尝试补全封禁时长（CUT_OFF 推送常不带时长，需查 room_init 的 lock_till）
                    long roomId = Session.ConnectedRoomId;
                    if (roomId <= 0 && long.TryParse(Session.Config?.RoomId, out long cfgRoom))
                        roomId = cfgRoom;

                    if (!block.UnlockTime.HasValue && roomId > 0)
                    {
                        var lockInfo = await Session.Api.GetRoomLockStatusAsync(roomId);
                        if (lockInfo.UnlockTime.HasValue)
                            block.UnlockTime = lockInfo.UnlockTime;
                    }

                    string lockPart = string.IsNullOrEmpty(block.LockSummary) ? "" : $" · {block.LockSummary}";
                    string title = block.Kind == "cut" ? "直播已被切断" : "直播间已被封禁";

                    // 通知里带上封禁时长 +「推流已停」或「需要手动停」
                    Services.Notifier.ShowBlocked(
                        block.Reason + (string.IsNullOrEmpty(block.LockSummary) ? "" : "\n" + block.LockSummary) + "\n" + msg,
                        block.Kind);
                    ShowBanBanner(title, $"{block.Reason} · {msg}", block.UnlockTime);

                    // 界面状态也跟着变：置为未开播，按钮恢复
                    try
                    {
                        ViewStream?.ResetLiveState(block.Reason + lockPart);
                    }
                    catch (Exception ex2) { Log.Ignore("UI", "封禁后重置界面状态", ex2); }

                    // B 站后端偶发在 CUT_OFF 推送 1~2 秒后才写入 lock_till，延迟复查一次补齐倒计时
                    if (!block.UnlockTime.HasValue && roomId > 0)
                    {
                        await System.Threading.Tasks.Task.Delay(1800);
                        var retry = await Session.Api.GetRoomLockStatusAsync(roomId);
                        if (retry.UnlockTime.HasValue)
                        {
                            block.UnlockTime = retry.UnlockTime;
                            ShowBanBanner(title, $"{block.Reason} · {msg}", block.UnlockTime);
                            try { ViewStream?.ResetLiveState($"{block.Reason} · {block.LockSummary}"); } catch { }
                        }
                    }
                }
                catch (Exception ex) { Log.Ignore("UI", "显示封禁通知", ex); }
            }));


            _connectionHandler = (ok, msg) => Dispatcher.Invoke(() => OnConnectionChanged(ok, msg));
            Session.ConnectionChanged += _connectionHandler;

            _liveStatusHandler = live => Dispatcher.BeginInvoke(new Action(() => UpdateLivePill(live)));
            Session.LiveStatusChanged += _liveStatusHandler;

            Session.ViewersUpdated += _ => Dispatcher.BeginInvoke(new Action(UpdateWindowTitle));

            _obsStatusHandler = obsOk => Dispatcher.BeginInvoke(new Action(() => UpdateObsPill(obsOk)));
            if (Session.GoLive != null)
                Session.GoLive.ObsConnectionChanged += _obsStatusHandler;

            _loginExpiredHandler = () => Dispatcher.BeginInvoke(new Action(() =>
            {
                try { OnLoginLost(); } catch (Exception ex) { Log.Ignore("App", "登录失效后切回登录页", ex); }
            }));
            Session.LoginExpired += _loginExpiredHandler;

            UpdateRoomPill(false, null);
            UpdateObsPill(Session.GoLive?.ObsConnected == true);
            UpdateLivePill(Session.IsLive);

            Loaded += OnLoaded;
            SourceInitialized += (s, e) =>
            {
                ThemeService.ApplyTitleBarTheme(this);
                ThemeService.ApplyBackdrop(this);
                InitGlobalHotkeys();
            };
            Closed += (_, _) =>
            {
                try { _hotkeys?.Dispose(); } catch { }
            };
            Closing += OnClosing;
            IsVisibleChanged += (_, _) => UpdateBackgroundTimersForVisibility();
            StateChanged += (_, _) => UpdateBackgroundTimersForVisibility();

            UpdateTabStates(false);
            Log.Info("UI", "MainWindow 构造完成");
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            // 关主窗口只是隐藏；再次从托盘打开会重新触发 Loaded。
            // 不拦住的话会再 Session.LoadPlugins() 一次，插件就真的装两遍了。
            if (_initialized)
            {
                // 托盘启动时已在后台初始化完：现在用户首次把窗口打开，才恢复自动打开的插件窗口
                if (_trayMode && _trayInitCompleted)
                {
                    _trayMode = false;
                    try { ViewPlugins.RestoreAutoOpenPlugins(); }
                    catch (Exception ex) { Log.Warn("UI", "恢复自动打开插件失败: " + ex.Message); }
                }
                return;
            }
            _initialized = true;

            Log.Info("UI", "窗口已加载，开始初始化");
            try
            {
                // 登录网络校验与本地插件加载互不依赖：先并发起登录校验，立刻加载本地插件与悬浮窗
                var loginTask = Session.TryRestoreLoginAsync();

                try
                {
                    Session.LoadPlugins();
                    Log.Info("UI", $"插件已加载: {Session.Plugins?.Plugins.Count ?? 0} 个");
                }
                catch (Exception ex) { Log.Error("UI", "插件加载失败", ex); }

                ViewPlugins.RefreshPluginList();

                // 插件加载完后，把「上次关闭时开着」的插件窗口自动打开
                try
                {
                    _ = Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try { ViewPlugins.RestoreAutoOpenPlugins(); }
                        catch (Exception ex) { Log.Warn("UI", "自动打开插件失败: " + ex.Message); }
                    }), System.Windows.Threading.DispatcherPriority.Background);
                }
                catch (Exception ex) { Log.Warn("UI", "排程自动打开插件失败: " + ex.Message); }

                bool restored = await loginTask;
                Log.Info("UI", $"登录恢复: {restored}");

                if (restored)
                {
                    // SwitchTab 会触发 Tab_Checked → ShowView → ViewStream.OnEnter，
                    // 这里不能再手动调一次 OnEnter，否则会初始化两遍。
                    SwitchTab("stream");
                }
                else
                {
                    SwitchTab("login");
                }
            }
            catch (Exception ex)
            {
                Log.Error("UI", "初始化失败", ex);
                SwitchTab("login");
            }
        }

        /// <summary>
        /// 托盘/开机自启模式的后台初始化：不显示窗口，但把登录恢复、插件加载、
        /// 推流页首次自动初始化都跑起来（原来 OnAppStartup 只建托盘就直接 return，
        /// 结果“后台静默待命”实际什么也没启动）。
        /// </summary>
        public async System.Threading.Tasks.Task InitializeBackendInTrayAsync()
        {
            if (_initialized) return;
            _initialized = true;
            _trayMode = true;
            try
            {
                Log.Info("UI", "托盘模式：开始后台初始化（不显示窗口）");
                bool restored = await Session.TryRestoreLoginAsync();
                Log.Info("UI", $"登录恢复: {restored}");
                try
                {
                    Session.LoadPlugins();
                    Log.Info("UI", $"插件已加载: {Session.Plugins?.Plugins.Count ?? 0} 个");
                }
                catch (Exception ex) { Log.Error("UI", "插件加载失败", ex); }
                ViewPlugins.RefreshPluginList();

                if (restored)
                {
                    TabStream.IsChecked = true;
                    _currentTag = "stream";
                    ShowView("stream");
                }
                else
                {
                    TabLogin.IsChecked = true;
                    _currentTag = "login";
                    ShowView("login");
                }
            }
            catch (Exception ex)
            {
                Log.Error("UI", "托盘后台初始化失败", ex);
            }
            _trayInitCompleted = true;
            if (_trayMode && IsVisible)
            {
                _trayMode = false;
                try { ViewPlugins.RestoreAutoOpenPlugins(); }
                catch (Exception ex) { Log.Warn("UI", "恢复自动打开插件失败: " + ex.Message); }
            }
        }

        private void QuickTheme_Click(object sender, RoutedEventArgs e)
        {
            var next = Services.ThemeService.IsDark
                ? Services.ThemeService.ThemeMode.Light
                : Services.ThemeService.ThemeMode.Dark;
            Services.ThemeService.Apply(next);
            if (Session?.Config != null)
            {
                Session.Config.Theme = next == Services.ThemeService.ThemeMode.Dark ? "dark" : "light";
                ConfigService?.Save();
            }
        }

        // ── 圣诞飘雪彩蛋（极轻量：32 片六瓣晶体矢量雪花 + 缓慢自转 + 前后景深，仅开启且可见时跑 30fps） ──
        private sealed class SnowFlake
        {
            public FrameworkElement Visual;
            public System.Windows.Media.RotateTransform Rotate;
            public double X, Y, Vy, Phase, Amp, Freq, Angle, Spin;
        }

        private static readonly System.Windows.Media.Geometry CrystalGeo = CreateFrozenGeo(
            "M12,1 L12,23 M2.47,6.5 L21.53,17.5 M21.53,6.5 L2.47,17.5 " +
            "M9.5,3.8 L12,6.2 L14.5,3.8 M9.5,20.2 L12,17.8 L14.5,20.2 " +
            "M4.2,9.8 L7.4,9.3 L6.2,6.2 M19.8,14.2 L16.6,14.7 L17.8,17.8 " +
            "M17.8,6.2 L16.6,9.3 L19.8,9.8 M6.2,17.8 L7.4,14.7 L4.2,14.2");

        private static readonly System.Windows.Media.Geometry StarGeo = CreateFrozenGeo(
            "M12,2 L13.8,9.2 L21,11 L13.8,12.8 L12,20 L10.2,12.8 L3,11 L10.2,9.2 Z");

        private static System.Windows.Media.Geometry CreateFrozenGeo(string data)
        {
            var g = System.Windows.Media.Geometry.Parse(data);
            if (g.CanFreeze) g.Freeze();
            return g;
        }

        private System.Windows.Threading.DispatcherTimer _snowTimer;
        private readonly System.Collections.Generic.List<SnowFlake> _flakes = new();
        private readonly Random _snowRng = new();
        private bool _snowEnabled;
        private double _lastSnowW;
        private double _lastSnowH;

        private void SnowCanvas_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double newW = e.NewSize.Width;
            double newH = e.NewSize.Height;
            if (newW <= 10 || newH <= 10) return;

            if (_flakes.Count > 0 && _lastSnowW > 10 && _lastSnowH > 10)
            {
                double sx = newW / _lastSnowW;
                double sy = newH / _lastSnowH;
                foreach (var f in _flakes)
                {
                    f.X *= sx;
                    f.Y *= sy;
                    Canvas.SetLeft(f.Visual, f.X);
                    Canvas.SetTop(f.Visual, f.Y);
                }
            }
            _lastSnowW = newW;
            _lastSnowH = newH;
        }

        private void SnowBtn_Click(object sender, RoutedEventArgs e)
        {
            SetSnowEnabled(!_snowEnabled);
        }

        private void SetSnowEnabled(bool on)
        {
            _snowEnabled = on;
            if (SnowCanvas == null) return;

            if (!on)
            {
                _snowTimer?.Stop();
                SnowCanvas.Visibility = Visibility.Collapsed;
                SnowCanvas.Children.Clear();
                _flakes.Clear();
                if (SnowBtn != null) SnowBtn.ClearValue(Control.ForegroundProperty);
                return;
            }

            SnowCanvas.Visibility = Visibility.Visible;
            if (SnowBtn != null) SnowBtn.SetResourceReference(Control.ForegroundProperty, "AccentBrush");

            if (_flakes.Count == 0)
            {
                double w = SnowCanvas.ActualWidth > 10 ? SnowCanvas.ActualWidth : (ActualWidth > 100 ? ActualWidth : 1080);
                double h = SnowCanvas.ActualHeight > 10 ? SnowCanvas.ActualHeight : (ActualHeight > 100 ? ActualHeight : 660);
                _lastSnowW = w;
                _lastSnowH = h;
                bool dark = Services.ThemeService.IsDark;

                var brushMain = new System.Windows.Media.SolidColorBrush(
                    dark ? System.Windows.Media.Color.FromRgb(0xF8, 0xFA, 0xFC)
                         : System.Windows.Media.Color.FromRgb(0x60, 0xA5, 0xFA));
                var brushPink = new System.Windows.Media.SolidColorBrush(
                    System.Windows.Media.Color.FromRgb(0xFB, 0x72, 0x99));
                var brushIce = new System.Windows.Media.SolidColorBrush(
                    dark ? System.Windows.Media.Color.FromRgb(0x7D, 0xD3, 0xFC)
                         : System.Windows.Media.Color.FromRgb(0x38, 0xBD, 0xF8));
                brushMain.Freeze(); brushPink.Freeze(); brushIce.Freeze();

                for (int i = 0; i < 32; i++)
                {
                    // 景深分层：0=远景小光点，1=中景星芒，2=近景六瓣晶体雪花
                    int layer = i < 10 ? 0 : (i < 18 ? 1 : 2);
                    var brush = (i % 5 == 0) ? brushPink : (i % 3 == 0 ? brushIce : brushMain);

                    FrameworkElement vis;
                    double size;
                    if (layer == 2)
                    {
                        size = 11 + _snowRng.NextDouble() * 8;
                        vis = new System.Windows.Shapes.Path
                        {
                            Data = CrystalGeo,
                            Width = size,
                            Height = size,
                            Stretch = System.Windows.Media.Stretch.Uniform,
                            Stroke = brush,
                            StrokeThickness = 1.35,
                            StrokeStartLineCap = System.Windows.Media.PenLineCap.Round,
                            StrokeEndLineCap = System.Windows.Media.PenLineCap.Round,
                            Opacity = 0.45 + _snowRng.NextDouble() * 0.40,
                            IsHitTestVisible = false
                        };
                    }
                    else if (layer == 1)
                    {
                        size = 6 + _snowRng.NextDouble() * 4;
                        vis = new System.Windows.Shapes.Path
                        {
                            Data = StarGeo,
                            Width = size,
                            Height = size,
                            Stretch = System.Windows.Media.Stretch.Uniform,
                            Fill = brush,
                            Opacity = 0.35 + _snowRng.NextDouble() * 0.35,
                            IsHitTestVisible = false
                        };
                    }
                    else
                    {
                        size = 3 + _snowRng.NextDouble() * 2.5;
                        vis = new System.Windows.Shapes.Ellipse
                        {
                            Width = size,
                            Height = size,
                            Fill = brush,
                            Opacity = 0.25 + _snowRng.NextDouble() * 0.30,
                            IsHitTestVisible = false
                        };
                    }

                    var rot = new System.Windows.Media.RotateTransform(_snowRng.NextDouble() * 360);
                    vis.RenderTransformOrigin = new Point(0.5, 0.5);
                    vis.RenderTransform = rot;

                    double speedScale = layer == 2 ? 1.25 : (layer == 1 ? 0.9 : 0.6);
                    var f = new SnowFlake
                    {
                        Visual = vis,
                        Rotate = rot,
                        X = _snowRng.NextDouble() * w,
                        Y = _snowRng.NextDouble() * h,
                        Vy = (0.55 + _snowRng.NextDouble() * 0.75) * speedScale,
                        Phase = _snowRng.NextDouble() * Math.PI * 2,
                        Amp = 0.35 + _snowRng.NextDouble() * 0.65,
                        Freq = 0.025 + _snowRng.NextDouble() * 0.025,
                        Angle = rot.Angle,
                        Spin = (_snowRng.NextDouble() - 0.5) * (layer == 2 ? 2.4 : 1.4)
                    };
                    Canvas.SetLeft(vis, f.X);
                    Canvas.SetTop(vis, f.Y);
                    SnowCanvas.Children.Add(vis);
                    _flakes.Add(f);
                }
            }

            if (_snowTimer == null)
            {
                _snowTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(33)
                };
                _snowTimer.Tick += (_, _) => TickSnow();
            }
            _snowTimer.Start();
        }

        private void TickSnow()
        {
            if (!_snowEnabled || !IsVisible || WindowState == WindowState.Minimized) return;
            double w = SnowCanvas.ActualWidth > 10 ? SnowCanvas.ActualWidth : _lastSnowW;
            double h = SnowCanvas.ActualHeight > 10 ? SnowCanvas.ActualHeight : _lastSnowH;
            if (w <= 10 || h <= 10) return;
            foreach (var f in _flakes)
            {
                f.Y += f.Vy;
                f.Phase += f.Freq;
                f.X += Math.Sin(f.Phase) * f.Amp;
                f.Angle += f.Spin;
                if (f.Y > h + 20)
                {
                    f.Y = -20;
                    f.X = _snowRng.NextDouble() * w;
                }
                if (f.X < -20) f.X = w + 16;
                else if (f.X > w + 20) f.X = -16;

                Canvas.SetLeft(f.Visual, f.X);
                Canvas.SetTop(f.Visual, f.Y);
                f.Rotate.Angle = f.Angle;
            }
        }

        private void Tab_Checked(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            if (sender is RadioButton rb && rb.Tag is string tag)
            {
                Log.Info("UI", $"Tab 切换到: {tag}");
                _currentTag = tag;
                ShowView(tag);
            }
        }

        public void SwitchTab(string tag)
        {
            // 注意：设置 IsChecked=true 会触发 Tab_Checked，那里已经调了 ShowView。
            // 这里不要再调一次，否则 OnEnter 会跑两遍（弹幕会重复连、日志重复写）。
            switch (tag)
            {
                case "login": TabLogin.IsChecked = true; break;
                case "stream": TabStream.IsChecked = true; break;
                case "danmaku": TabDanmaku.IsChecked = true; break;
                case "plugins": TabPlugins.IsChecked = true; break;
                case "settings": TabSettings.IsChecked = true; break;
            }

            // 如果目标 Tab 本来就是选中状态，IsChecked 不会触发事件，
            // 这种情况下才需要手动刷新一次。
            if (_currentTag == tag)
                ShowView(tag);

            _currentTag = tag;
        }

        private string _currentTag;
        private string _lastShownTag;
        private DateTime? _lastShowTime;

        private void ShowView(string tag)
        {
            // 同一页面在极短时间内被连续触发两次（SwitchTab + Tab_Checked 双触发），
            // 第二次直接挡掉，避免 OnEnter 跑两遍。
            if (_lastShownTag == tag && _lastShowTime.HasValue &&
                (DateTime.Now - _lastShowTime.Value).TotalMilliseconds < 300)
            {
                Log.Info("UI", $"ShowView({tag}) 重复触发，已忽略");
                return;
            }

            string prevTag = _lastShownTag;
            _lastShownTag = tag;
            _lastShowTime = DateTime.Now;
            ViewLogin.Visibility = tag == "login" ? Visibility.Visible : Visibility.Collapsed;
            ViewStream.Visibility = tag == "stream" ? Visibility.Visible : Visibility.Collapsed;
            ViewDanmaku.Visibility = tag == "danmaku" ? Visibility.Visible : Visibility.Collapsed;
            ViewPlugins.Visibility = tag == "plugins" ? Visibility.Visible : Visibility.Collapsed;
            ViewSettings.Visibility = tag == "settings" ? Visibility.Visible : Visibility.Collapsed;

            MoveTabIndicator(tag, animate: !string.IsNullOrEmpty(prevTag));

            // 离开弹幕页时停掉它的每秒统计定时器 ——
            // 页面不可见还在算，白费 CPU
            if (tag != "danmaku")
            {
                try { ViewDanmaku.OnLeave(); }
                catch (Exception ex) { Log.Ignore("UI", "离开弹幕页", ex); }
            }
            if (tag != "stream")
            {
                try { ViewStream.OnLeave(); }
                catch (Exception ex) { Log.Ignore("UI", "离开推流页", ex); }
            }

            // 方向感知切页动画：向右切从右轻滑入，向左切从左轻滑入，带微缩放景深
            try
            {
                var shown = tag switch
                {
                    "login" => (UIElement)ViewLogin,
                    "stream" => ViewStream,
                    "danmaku" => ViewDanmaku,
                    "plugins" => ViewPlugins,
                    "settings" => ViewSettings,
                    _ => null
                };
                if (shown != null)
                {
                    int prevIdx = GetTabOrder(prevTag);
                    int nextIdx = GetTabOrder(tag);
                    int dir = (prevIdx < 0 || nextIdx < 0 || prevIdx == nextIdx)
                        ? 0
                        : (nextIdx > prevIdx ? 1 : -1);
                    Services.UiMotion.SlideInDirectional(shown, dir, offset: 22, ms: 230);
                }
            }
            catch (Exception ex) { Log.Ignore("MainWindow.xaml", "忽略的异常", ex); }

            Log.Info("UI", $"ShowView({tag}) 开始");
            try
            {
                switch (tag)
                {
                    case "login": ViewLogin.OnEnter(); break;
                    case "stream": ViewStream.OnEnter(); break;
                    case "danmaku":
                        Log.Info("UI", "准备调用 ViewDanmaku.OnEnter");
                        ViewDanmaku.OnEnter();
                        Log.Info("UI", "ViewDanmaku.OnEnter 完成");
                        break;
                    case "plugins": ViewPlugins.OnEnter(); break;
                    case "settings": ViewSettings.OnEnter(); break;
                }
            }
            catch (Exception ex)
            {
                Log.Error("UI", $"切换到 {tag} 页失败", ex);
            }
        }

        public void UpdateTabStates(bool loggedIn)
        {
            _loggedIn = loggedIn;

            // 推流码和弹幕页：没登录也能看，只是功能受限
            // （禁用 Tab 会让用户以为程序卡死，体验很差）
            TabStream.IsEnabled = true;
            TabDanmaku.IsEnabled = true;
        }

        private bool _loggedIn;

        private void OnConnectionChanged(bool connected, string message)
        {
            Log.Info("UI", $"连接状态: {connected} - {message}");
            UpdateRoomPill(connected, message);
        }

        private static int GetTabOrder(string tag) => tag switch
        {
            "login" => 0,
            "stream" => 1,
            "danmaku" => 2,
            "plugins" => 3,
            "settings" => 4,
            _ => -1
        };

        private void MoveTabIndicator(string tag, bool animate)
        {
            if (TabIndicator == null || TabIndicatorShift == null || TabStrip == null) return;
            RadioButton target = tag switch
            {
                "login" => TabLogin,
                "stream" => TabStream,
                "danmaku" => TabDanmaku,
                "plugins" => TabPlugins,
                "settings" => TabSettings,
                _ => null
            };
            if (target == null) return;

            void Apply()
            {
                try
                {
                    if (target.ActualWidth <= 0) return;
                    var pos = target.TranslatePoint(new Point(0, 0), TabStrip);
                    double targetW = Math.Max(20, target.ActualWidth - 28);
                    double targetX = pos.X + (target.ActualWidth - targetW) / 2.0;

                    TabIndicator.Opacity = 1;
                    if (!animate)
                    {
                        TabIndicatorShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty, null);
                        TabIndicator.BeginAnimation(FrameworkElement.WidthProperty, null);
                        TabIndicatorShift.X = targetX;
                        TabIndicator.Width = targetW;
                        return;
                    }

                    var ease = new System.Windows.Media.Animation.BackEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut,
                        Amplitude = 0.22
                    };
                    var dur = new Duration(TimeSpan.FromMilliseconds(240));
                    TabIndicatorShift.BeginAnimation(System.Windows.Media.TranslateTransform.XProperty,
                        new System.Windows.Media.Animation.DoubleAnimation { To = targetX, Duration = dur, EasingFunction = ease });
                    TabIndicator.BeginAnimation(FrameworkElement.WidthProperty,
                        new System.Windows.Media.Animation.DoubleAnimation { To = targetW, Duration = dur, EasingFunction = ease });
                }
                catch (Exception ex) { Log.Ignore("UI", "移动页签指示条", ex); }
            }

            if (target.ActualWidth > 0) Apply();
            else Dispatcher.BeginInvoke(new Action(Apply), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        private bool? _lastRoomState;
        private bool? _lastObsState;
        private bool? _lastLiveState;

        private void UpdateRoomPill(bool connected, string message)
        {
            try
            {
                if (PillRoom == null) return;
                string roomId = Session?.Config?.RoomId;
                PillRoom.SetResourceReference(Border.BackgroundProperty, connected ? "SuccessTintBrush" : "PillBgBrush");
                PillRoomDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, connected ? "SuccessBrush" : "SubTextBrush");
                PillRoomText.SetResourceReference(TextBlock.ForegroundProperty, connected ? "SuccessBrush" : "SubTextBrush");
                PillRoomText.Text = connected ? "已连接" : "未连接";
                PillRoom.ToolTip = connected
                    ? $"弹幕已连接{(string.IsNullOrEmpty(roomId) ? "" : $"（房间 {roomId}）")}"
                    : (string.IsNullOrEmpty(message) ? "弹幕未连接" : $"弹幕未连接：{message}");
                if (_lastRoomState.HasValue && _lastRoomState.Value != connected)
                    Services.UiMotion.Pop(PillRoom, 0.88, 220);
                _lastRoomState = connected;
                RefreshStatusPulseRings();
                UpdateWindowTitle();
            }
            catch (Exception ex) { Log.Ignore("UI", "更新房间状态胶囊", ex); }
        }

        private void UpdateObsPill(bool connected)
        {
            try
            {
                if (PillObs == null) return;
                PillObs.SetResourceReference(Border.BackgroundProperty, connected ? "SuccessTintBrush" : "PillBgBrush");
                PillObsDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, connected ? "SuccessBrush" : "SubTextBrush");
                PillObsText.SetResourceReference(TextBlock.ForegroundProperty, connected ? "SuccessBrush" : "SubTextBrush");
                PillObsText.Text = connected ? "OBS 已连" : "OBS";
                PillObs.ToolTip = connected ? "OBS WebSocket 已连接" : "OBS WebSocket 未连接";
                if (_lastObsState.HasValue && _lastObsState.Value != connected)
                    Services.UiMotion.Pop(PillObs, 0.88, 220);
                _lastObsState = connected;
            }
            catch (Exception ex) { Log.Ignore("UI", "更新 OBS 状态胶囊", ex); }
        }

        private void UpdateLivePill(bool live)
        {
            try
            {
                if (PillLive == null) return;
                PillLive.SetResourceReference(Border.BackgroundProperty, live ? "DangerTintBrush" : "PillBgBrush");
                PillLiveDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, live ? "DangerBrush" : "SubTextBrush");
                PillLiveText.SetResourceReference(TextBlock.ForegroundProperty, live ? "DangerBrush" : "SubTextBrush");
                PillLiveText.Text = live ? "直播中" : "未开播";
                PillLive.ToolTip = live ? "直播间正在开播" : "当前未开播";
                if (_lastLiveState.HasValue && _lastLiveState.Value != live)
                {
                    Services.UiMotion.Pop(PillLive, 0.88, 220);
                    string targetScene = live
                        ? Session?.Config?.LiveStartScene?.Trim()
                        : Session?.Config?.LiveEndScene?.Trim();
                    if (!string.IsNullOrEmpty(targetScene) && Session?.GoLive?.ObsConnected == true)
                    {
                        _ = System.Threading.Tasks.Task.Run(async () =>
                        {
                            bool ok = await Session.GoLive.SwitchObsSceneAsync(targetScene);
                            Log.Info("OBS", $"{(live ? "开播" : "下播")}自动切换场景「{targetScene}」: {ok}");
                        });
                    }
                }
                _lastLiveState = live;
                RefreshStatusPulseRings();
                UpdateWindowTitle();
            }
            catch (Exception ex) { Log.Ignore("UI", "更新直播状态胶囊", ex); }
        }

        private void UpdateWindowTitle()
        {
            try
            {
                int online = Session?.LastOnlineCount ?? 0;
                if (_lastLiveState == true)
                {
                    Title = "LiveHelper · 直播中";
                    App.UpdateTrayTooltip(online > 0
                        ? $"LiveHelper · 直播中 · {online}人在线"
                        : "LiveHelper · 直播中");
                }
                else if (_lastRoomState == true)
                {
                    Title = "LiveHelper · 已连接";
                    App.UpdateTrayTooltip(online > 0
                        ? $"LiveHelper · 已连接 · {online}人在线"
                        : "LiveHelper · 已连接");
                }
                else
                {
                    Title = "LiveHelper";
                    App.UpdateTrayTooltip("LiveHelper（双击打开）");
                }
                if (ChromeTitleText != null) ChromeTitleText.Text = Title;
            }
            catch { }
        }

        public void OnLoginSuccess()
        {
            UpdateTabStates(true);

            // 换了/重新登录了账号：允许重新走一遍首次自动初始化。
            // 否则上一次登录已经把 _autoLoaded 置 true，登出再扫码回来时只跑
            // EnsureConnected 不会拉标题/分区/推流码。
            ViewStream.ResetAutoInit();

            // 登录后自动把自己的直播间号填上 —— 用户不用去翻
            _ = AutoFillOwnRoomAsync();

            // SwitchTab 内部会触发 OnEnter，不用再手动调
            SwitchTab("stream");
        }

        /// <summary>
        /// 登录后按自己的 uid 查出直播间号，存进配置。
        ///
        /// 目的：不开播也能直接连自己的直播间看弹幕。
        /// 之前 RoomId 是空的，进弹幕页不会自动连，
        /// 用户得等到开播才有数据 —— 体验很差。
        /// </summary>
        private async System.Threading.Tasks.Task AutoFillOwnRoomAsync()
        {
            try
            {
                long uid = Session.Uid;
                if (uid <= 0) return;

                // 已经有房间号就不覆盖（用户可能手动填了别人的）
                if (!string.IsNullOrWhiteSpace(Session.Config.RoomId)) return;

                long roomId = await Session.Api.GetRoomIdByUidAsync(uid);
                if (roomId <= 0)
                {
                    Log.Info("App", "登录用户没有直播间，跳过自动填房间号");
                    return;
                }

                Session.Config.RoomId = roomId.ToString();
                ConfigService?.Save();

                Log.Info("App", $"已自动填入自己的直播间号: {roomId}");
            }
            catch (Exception ex)
            {
                Log.Warn("App", "自动获取直播间号失败: " + ex.Message);
            }
        }

        public void OnLoginLost()
        {
            UpdateTabStates(false);
            ViewStream.ResetAutoInit();
            DisconnectAll();
            // 后台复验发现登录失效时，LoginView 还停在“已登录”那套界面上；
            // 必须切回扫码区并清掉旧二维码，否则 OnEnter 看到 QrImage.Source 非空
            // 也不会重新生成二维码。
            ViewLogin.ShowLoggedOut();
            SwitchTab("login");
        }

        private void RefreshStatusPulseRings()
        {
            try
            {
                bool active = IsVisible && WindowState != WindowState.Minimized;
                if (active && _lastLiveState == true)
                    Services.UiMotion.StartPulseRing(PillLiveRing, periodMs: 1700, maxScale: 2.6);
                else
                    Services.UiMotion.StopPulseRing(PillLiveRing);

                if (active && _lastRoomState == true)
                    Services.UiMotion.StartPulseRing(PillRoomRing, periodMs: 2400, maxScale: 2.3);
                else
                    Services.UiMotion.StopPulseRing(PillRoomRing);
            }
            catch (Exception ex) { Log.Ignore("UI", "刷新状态呼吸光环", ex); }
        }

        private Services.GlobalHotkeyService _hotkeys;

        public void RefreshGlobalHotkeys()
        {
            try { _hotkeys?.SetEnabled(Session?.Config?.EnableGlobalHotkeys != false); }
            catch (Exception ex) { Log.Ignore("Hotkey", "刷新快捷键开关", ex); }
        }

        private void InitGlobalHotkeys()
        {
            try
            {
                _hotkeys = new Services.GlobalHotkeyService();
                _hotkeys.Attach(this,
                    onSafeScene: () => _ = TriggerSafeSceneHotkeyAsync(),
                    onSkipTts: TriggerSkipTtsHotkey,
                    onHighlight: TriggerHighlightHotkey);
                _hotkeys.SetEnabled(Session?.Config?.EnableGlobalHotkeys != false);
            }
            catch (Exception ex) { Log.Warn("Hotkey", "初始化全局快捷键失败: " + ex.Message); }
        }

        private async System.Threading.Tasks.Task TriggerSafeSceneHotkeyAsync()
        {
            string scene = Session?.Config?.ViolationSafeScene?.Trim();
            if (string.IsNullOrEmpty(scene))
            {
                Services.Notifier.Show("全局快捷键", "尚未在「设置 → OBS 联动护航」里配置安全场景名", System.Windows.Forms.ToolTipIcon.Info);
                return;
            }
            if (Session?.GoLive?.ObsConnected != true)
            {
                Services.Notifier.Show("全局快捷键", "OBS 未连接，无法切换安全场景", System.Windows.Forms.ToolTipIcon.Warning);
                return;
            }
            bool ok = await Session.GoLive.SwitchObsSceneAsync(scene);
            Services.Notifier.Show("安全场景切换", ok ? $"已切换至「{scene}」" : $"切换至「{scene}」失败，请检查场景名称",
                ok ? System.Windows.Forms.ToolTipIcon.Info : System.Windows.Forms.ToolTipIcon.Warning);
        }

        private void TriggerSkipTtsHotkey()
        {
            try
            {
                var host = Session?.Plugins;
                if (host != null)
                {
                    foreach (var p in host.Plugins)
                    {
                        var mi = p.Instance?.GetType().GetMethod("SkipAndClearQueue");
                        if (mi != null)
                        {
                            mi.Invoke(p.Instance, null);
                            Services.Notifier.Show("弹幕朗读", "已跳过并清空朗读队列", System.Windows.Forms.ToolTipIcon.Info);
                            return;
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Hotkey", "清空朗读队列失败: " + ex.Message); }
        }

        private void TriggerHighlightHotkey()
        {
            try
            {
                var host = Session?.Plugins;
                if (host != null)
                {
                    foreach (var p in host.Plugins)
                    {
                        var mi = p.Instance?.GetType().GetMethod("AddHighlight");
                        if (mi != null)
                        {
                            string stamp = mi.Invoke(p.Instance, new object[] { "快捷键打点" }) as string ?? "";
                            Services.Notifier.Show("高能切片打点", $"已记录高能时间点 {stamp}", System.Windows.Forms.ToolTipIcon.Info);
                            return;
                        }
                    }
                }
            }
            catch (Exception ex) { Log.Warn("Hotkey", "高能打点失败: " + ex.Message); }
        }

        private void DisconnectAll()
        {
            try
            {
                Session.StopViewerPolling();
                Session.Disconnect();
            }
            catch (Exception ex) { Log.Ignore("MainWindow.xaml", "忽略的异常", ex); }
        }

        private void UpdateBackgroundTimersForVisibility()
        {
            // WindowChrome 最大化时补 7px 边缘防止系统裁切窗口四边
            if (RootShell != null)
                RootShell.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);

            bool active = IsVisible && WindowState != WindowState.Minimized;
            RefreshStatusPulseRings();
            if (!active)
            {
                // 窗口隐藏到托盘或最小化时暂停当前页的后台轮询定时器，省 CPU 与无意义 API 请求
                try { _banCountdownTimer?.Stop(); } catch { }
                try { ViewDanmaku?.OnLeave(); } catch { }
                try { ViewStream?.OnLeave(); } catch { }
                return;
            }
            if (_activeBanUnlockTime.HasValue && ViolationBanner?.Visibility == Visibility.Visible)
            {
                RefreshBanBannerText();
                if (_activeBanUnlockTime.HasValue && _activeBanUnlockTime.Value > DateTime.Now && _activeBanUnlockTime.Value.Year < 2099)
                    try { _banCountdownTimer?.Start(); } catch { }
            }

            if (!_initialized) return;
            if (_lastShownTag == "danmaku")
            {
                try { ViewDanmaku?.OnEnter(); } catch { }
            }
            else if (_lastShownTag == "stream")
            {
                try { ViewStream?.OnEnter(); } catch { }
            }
        }

        private DateTime? _activeBanUnlockTime;
        private string _activeBanTitle = "";
        private string _activeBanDetail = "";
        private System.Windows.Threading.DispatcherTimer _banCountdownTimer;

        private static void AppendViolationArchive(string kind, string title, string detail)
        {
            try
            {
                string file = System.IO.Path.Combine(AppPaths.Root, "violation-history.log");
                string line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{kind}] {title} | {(detail ?? "").Replace('\r', ' ').Replace('\n', ' ')}{Environment.NewLine}";
                System.IO.File.AppendAllText(file, line, System.Text.Encoding.UTF8);
            }
            catch (Exception ex) { Log.Ignore("UI", "写入违规留档", ex); }
        }

        private void ShowViolationBanner(string title, string detail)
        {
            if (ViolationBanner == null) return;
            AppendViolationArchive("WARN", title, detail);
            StopBanCountdown();
            ViolationBannerTitle.Text = $"{title}  ({DateTime.Now:HH:mm:ss})";
            ViolationBannerDetail.Text = detail ?? "";
            ViolationBanner.Visibility = Visibility.Visible;
            Services.UiMotion.FadeInUp(ViolationBanner, offset: -6, ms: 200);
        }

        /// <summary>展示带实时剩余时长倒计时的封禁/切断横幅</summary>
        public void ShowBanBanner(string title, string detail, DateTime? unlockTime)
        {
            if (ViolationBanner == null) return;
            string lockText = unlockTime.HasValue ? LiveAlertParser.FormatLockTime(unlockTime.Value) : "";
            AppendViolationArchive("BAN", string.IsNullOrEmpty(lockText) ? title : $"{title} ({lockText})", detail);
            _activeBanTitle = title ?? "直播间封禁中";
            _activeBanDetail = detail ?? "";
            _activeBanUnlockTime = unlockTime;

            bool wasHidden = ViolationBanner.Visibility != Visibility.Visible;
            ViolationBanner.Visibility = Visibility.Visible;
            RefreshBanBannerText();
            if (wasHidden)
                Services.UiMotion.FadeInUp(ViolationBanner, offset: -6, ms: 200);

            if (unlockTime.HasValue && unlockTime.Value > DateTime.Now && unlockTime.Value.Year < 2099)
            {
                if (_banCountdownTimer == null)
                {
                    _banCountdownTimer = new System.Windows.Threading.DispatcherTimer
                    {
                        Interval = TimeSpan.FromSeconds(15)
                    };
                    _banCountdownTimer.Tick += (_, _) => RefreshBanBannerText();
                }
                if (!_banCountdownTimer.IsEnabled) _banCountdownTimer.Start();
            }
            else
            {
                StopBanCountdown();
            }
        }

        private void RefreshBanBannerText()
        {
            if (ViolationBanner == null || ViolationBanner.Visibility != Visibility.Visible)
            {
                StopBanCountdown();
                return;
            }
            string lockStr = _activeBanUnlockTime.HasValue
                ? LiveAlertParser.FormatLockTime(_activeBanUnlockTime.Value)
                : "";
            ViolationBannerTitle.Text = string.IsNullOrEmpty(lockStr)
                ? $"{_activeBanTitle}  ({DateTime.Now:HH:mm:ss})"
                : $"{_activeBanTitle} · {lockStr}";
            ViolationBannerDetail.Text = _activeBanDetail;

            if (_activeBanUnlockTime.HasValue && _activeBanUnlockTime.Value <= DateTime.Now)
                StopBanCountdown();
        }

        private void StopBanCountdown()
        {
            try { _banCountdownTimer?.Stop(); } catch { }
            _activeBanUnlockTime = null;
        }

        private void CloseViolationBanner_Click(object sender, RoutedEventArgs e)
        {
            StopBanCountdown();
            if (ViolationBanner != null)
                ViolationBanner.Visibility = Visibility.Collapsed;
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            // 关闭主窗口 = 收进托盘，不销毁窗口/Session。
            // 之前这里直接 Dispose 了 Session，但后台还有旧视图的计时器没停；
            // 再次打开又会 new 一套 MainWindow + 再加载一遍插件 → 后台跑两份。
            // 现在改成隐藏，下次打开直接 Show 同一个窗口；只有托盘「退出」才真正清理。
            if (!App.IsExiting)
            {
                bool minimizeToTray = ConfigService?.Current?.MinimizeToTray != false;
                if (minimizeToTray)
                {
                    e.Cancel = true;
                    try { Hide(); } catch { }
                    Log.Info("UI", "主窗口关闭 → 隐藏到托盘（程序保持运行）");
                    return;
                }

                // 用户取消了「关闭窗口时最小化到托盘」→ 点 X 等于退出：
                // 让 App 标记退出并释放托盘，随后走下面的 Session.Dispose 清理，窗口关闭后再 Shutdown。
                App.ShutdownFromWindowClose();
            }

            try
            {
                Session.ConnectionChanged -= _connectionHandler;
                Session.LiveStatusChanged -= _liveStatusHandler;
                if (Session.GoLive != null)
                    Session.GoLive.ObsConnectionChanged -= _obsStatusHandler;
                Session.LoginExpired -= _loginExpiredHandler;
                ConfigService.Save();
                DisconnectAll();
                Session.Dispose();
                Log.Info("UI", "===== LiveHelper 退出 =====");
                Log.Flush();
            }
            catch { }
        }

        private static LogLevel ParseLogLevel(string s) => s?.ToLowerInvariant() switch
        {
            "trace" => LogLevel.Trace,
            "debug" => LogLevel.Debug,
            "warn" => LogLevel.Warn,
            "error" => LogLevel.Error,
            _ => LogLevel.Info
        };

        private static ThemeService.ThemeMode ParseTheme(string s) => s?.ToLowerInvariant() switch
        {
            "light" => ThemeService.ThemeMode.Light,
            "dark" => ThemeService.ThemeMode.Dark,
            _ => ThemeService.ThemeMode.System
        };
    }
}

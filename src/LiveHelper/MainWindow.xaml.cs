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
                    Services.Notifier.ShowWarning(warn.Text, warn.Detail);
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

                    // 通知里带上「推流已停」或「需要手动停」
                    Services.Notifier.ShowBlocked(
                        block.Reason + "\n" + msg, block.Kind);

                    // 界面状态也跟着变：置为未开播，按钮恢复
                    try
                    {
                        ViewStream?.ResetLiveState(block.Reason);
                    }
                    catch (Exception ex2) { Log.Ignore("UI", "封禁后重置界面状态", ex2); }
                }
                catch (Exception ex) { Log.Ignore("UI", "显示封禁通知", ex); }
            }));


            _connectionHandler = (ok, msg) => Dispatcher.Invoke(() => OnConnectionChanged(ok, msg));
            Session.ConnectionChanged += _connectionHandler;

            _liveStatusHandler = live => Dispatcher.BeginInvoke(new Action(() => UpdateLivePill(live)));
            Session.LiveStatusChanged += _liveStatusHandler;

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
            SourceInitialized += (s, e) => ThemeService.ApplyTitleBarTheme(this);
            Closing += OnClosing;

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
                bool restored = await Session.TryRestoreLoginAsync();
                Log.Info("UI", $"登录恢复: {restored}");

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

        // ── 圣诞飘雪彩蛋（极轻量：28 片雪花，仅开启且主窗口可见时跑 30fps） ──
        private sealed class SnowFlake
        {
            public System.Windows.Shapes.Ellipse Dot;
            public double X, Y, Vy, Phase, Amp, Freq;
        }

        private System.Windows.Threading.DispatcherTimer _snowTimer;
        private readonly System.Collections.Generic.List<SnowFlake> _flakes = new();
        private readonly Random _snowRng = new();
        private bool _snowEnabled;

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
                double w = ActualWidth > 100 ? ActualWidth : 1080;
                double h = ActualHeight > 100 ? ActualHeight : 740;
                for (int i = 0; i < 28; i++)
                {
                    double size = 2.5 + _snowRng.NextDouble() * 3.5;
                    var dot = new System.Windows.Shapes.Ellipse
                    {
                        Width = size,
                        Height = size,
                        Fill = (i % 5 == 0)
                            ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(0xB0, 0xFB, 0x72, 0x99))
                            : System.Windows.Media.Brushes.White,
                        Opacity = 0.25 + _snowRng.NextDouble() * 0.45,
                        IsHitTestVisible = false
                    };
                    var f = new SnowFlake
                    {
                        Dot = dot,
                        X = _snowRng.NextDouble() * w,
                        Y = _snowRng.NextDouble() * h,
                        Vy = 0.7 + _snowRng.NextDouble() * 1.1,
                        Phase = _snowRng.NextDouble() * Math.PI * 2,
                        Amp = 0.35 + _snowRng.NextDouble() * 0.55,
                        Freq = 0.03 + _snowRng.NextDouble() * 0.03
                    };
                    Canvas.SetLeft(dot, f.X);
                    Canvas.SetTop(dot, f.Y);
                    SnowCanvas.Children.Add(dot);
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
            double w = ActualWidth > 100 ? ActualWidth : 1080;
            double h = ActualHeight > 100 ? ActualHeight : 740;
            foreach (var f in _flakes)
            {
                f.Y += f.Vy;
                f.Phase += f.Freq;
                f.X += Math.Sin(f.Phase) * f.Amp;
                if (f.Y > h + 6)
                {
                    f.Y = -6;
                    f.X = _snowRng.NextDouble() * w;
                }
                if (f.X < -6) f.X = w + 4;
                else if (f.X > w + 6) f.X = -4;

                Canvas.SetLeft(f.Dot, f.X);
                Canvas.SetTop(f.Dot, f.Y);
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
                    if (target.ActualHeight <= 0) return;
                    var pos = target.TranslatePoint(new Point(0, 0), TabStrip);
                    double targetH = 20;
                    double targetY = pos.Y + (target.ActualHeight - targetH) / 2.0;

                    TabIndicator.Opacity = 1;
                    if (!animate)
                    {
                        TabIndicatorShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
                        TabIndicatorShift.Y = targetY;
                        return;
                    }

                    var ease = new System.Windows.Media.Animation.ExponentialEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut,
                        Exponent = 4.5
                    };
                    var dur = new Duration(TimeSpan.FromMilliseconds(220));
                    TabIndicatorShift.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
                        new System.Windows.Media.Animation.DoubleAnimation { To = targetY, Duration = dur, EasingFunction = ease });
                }
                catch (Exception ex) { Log.Ignore("UI", "移动页签指示条", ex); }
            }

            if (target.ActualHeight > 0) Apply();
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
                PillRoom.SetResourceReference(Border.BorderBrushProperty, connected ? "SuccessBrush" : "BorderBrush");
                PillRoomDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, connected ? "SuccessBrush" : "SubTextBrush");
                PillRoomText.SetResourceReference(TextBlock.ForegroundProperty, connected ? "SuccessBrush" : "SubTextBrush");
                PillRoomText.Text = connected ? "已连接" : "未连接";
                PillRoom.ToolTip = connected
                    ? $"弹幕已连接{(string.IsNullOrEmpty(roomId) ? "" : $"（房间 {roomId}）")}"
                    : (string.IsNullOrEmpty(message) ? "弹幕未连接" : $"弹幕未连接：{message}");
                if (_lastRoomState.HasValue && _lastRoomState.Value != connected)
                    Services.UiMotion.Pop(PillRoom, 0.88, 220);
                _lastRoomState = connected;
            }
            catch (Exception ex) { Log.Ignore("UI", "更新房间状态胶囊", ex); }
        }

        private void UpdateObsPill(bool connected)
        {
            try
            {
                if (PillObs == null) return;
                PillObs.SetResourceReference(Border.BackgroundProperty, connected ? "SuccessTintBrush" : "PillBgBrush");
                PillObs.SetResourceReference(Border.BorderBrushProperty, connected ? "SuccessBrush" : "BorderBrush");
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
                PillLive.SetResourceReference(Border.BorderBrushProperty, live ? "DangerBrush" : "BorderBrush");
                PillLiveDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, live ? "DangerBrush" : "SubTextBrush");
                PillLiveText.SetResourceReference(TextBlock.ForegroundProperty, live ? "DangerBrush" : "SubTextBrush");
                PillLiveText.Text = live ? "直播中" : "未开播";
                PillLive.ToolTip = live ? "直播间正在开播" : "当前未开播";
                if (_lastLiveState.HasValue && _lastLiveState.Value != live)
                    Services.UiMotion.Pop(PillLive, 0.88, 220);
                _lastLiveState = live;
            }
            catch (Exception ex) { Log.Ignore("UI", "更新直播状态胶囊", ex); }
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

        private void DisconnectAll()
        {
            try
            {
                Session.StopViewerPolling();
                Session.Disconnect();
            }
            catch (Exception ex) { Log.Ignore("MainWindow.xaml", "忽略的异常", ex); }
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

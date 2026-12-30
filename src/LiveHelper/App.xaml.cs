using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using LiveHelper.Core;
using WinForms = System.Windows.Forms;

namespace LiveHelper
{
    public partial class App : Application
    {
        /// <summary>托盘图标</summary>
        private static WinForms.NotifyIcon _tray;

        /// <summary>主窗口（懒创建，第一次需要时才建）</summary>
        private static MainWindow _mainWindow;

        /// <summary>配置（启动时读，决定窗口怎么开）</summary>
        private static LiveHelper.Core.AppConfig _cfg;

        /// <summary>
        /// 全局的配置服务实例。
        /// ⚠ 保存配置必须用这个，不能用 new ConfigService() ——
        ///   新建实例里的 Current 是空配置，保存会把原配置覆盖掉。
        /// </summary>
        private static LiveHelper.Core.ConfigService _configService;

        // ── 单实例 ─────────────────────────────────────────
        // 关窗口后程序留在托盘；没有这个锁的话，再双击一次就会起第二个进程，
        // 两个实例各自连弹幕、开插件窗口，谁也没发现对方。
        private const string InstanceMutexName = "Local\\LiveHelper.SingleInstance";
        private const string ShowWindowEventName = "Local\\LiveHelper.SingleInstance.ShowMainWindow";
        private static Mutex _instanceMutex;
        private static EventWaitHandle _showWindowEvent;
        private static volatile bool _exiting;

        /// <summary>是否正在真正退出（托盘「退出」/系统关机）。窗口关闭不算法退出。</summary>
        public static bool IsExiting => _exiting;

        public App()
        {
            DispatcherUnhandledException += OnDispatcherException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainException;
            TaskScheduler.UnobservedTaskException += OnTaskException;
        }

        private void OnAppStartup(object sender, StartupEventArgs e)
        {
            // 先判单实例：第二个进程什么都不做，只通知已在运行的那个把窗口叫出来。
            if (!TryClaimSingleInstance())
            {
                SignalRunningInstance();
                Shutdown();
                return;
            }

            try
            {
                AppPaths.EnsureCreated();
                Log.Init(AppPaths.Root, LogLevel.Info, 7);
                Log.Info("App", "===== Application 启动 =====");
                Log.Info("App", $"数据目录: {AppPaths.Root}");

                // 先读配置：决定启动时窗口怎么开
                var svc = new ConfigService();
                svc.Load();
                _cfg = svc.Current;
                _configService = svc;      // 留着后面保存用
            }
            catch (Exception ex)
            {
                Log.Error("App", "初始化失败", ex);
            }

            // 关窗口不等于退出程序（托盘模式要一直活着）
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            // ── 免责声明确认 ──
            // 首次使用必须先同意。不同意就直接退出，连托盘都不创建。
            // 放在创建托盘之前，避免「不同意却还有托盘图标挂着」的尴尬状态。
            if (!EnsureDisclaimerAccepted())
            {
                Log.Info("App", "用户未同意免责声明，退出程序");
                Shutdown();
                return;
            }

            CreateTray();

            // 启动模式由设置决定，命令行可以覆盖
            bool forceShow = HasArg(e.Args, "--show");
            bool forceTray = HasArg(e.Args, "--tray") || HasArg(e.Args, "--min");

            bool startInTray = forceTray ||
                (!forceShow && _cfg?.StartInTray == true);

            // ⚠ 最重要的一条：正在全屏（打游戏 / 看全屏视频）时，
            //   绝对不创建窗口。哪怕窗口不激活，创建窗体的那一刻
            //   也会让全屏独占的游戏退出独占模式 —— 用户会看到游戏被顶掉。
            if (!forceShow && !startInTray && IsFullscreenNow())
            {
                startInTray = true;
                Log.Info("App", "检测到全屏应用正在运行 → 自动改为仅托盘启动（不打扰游戏）");
            }

            bool noFocus = _cfg?.NoFocusOnStartup != false;

            if (startInTray)
            {
                Log.Info("App", "启动模式：仅托盘（后台初始化，不显示窗口）");
                try
                {
                    // 不 Show()，但构造 MainWindow 并执行后台初始化：登录恢复、插件加载、
                    // 首次自动初始化照跑；否则“开机自启/后台静默待命”会什么都不启动。
                    _mainWindow = new MainWindow();
                    Current.MainWindow = _mainWindow;
                    _mainWindow.Closed += (s, e) =>
                    {
                        _mainWindow = null;
                        Log.Info("App", "主窗口已关闭，程序继续在托盘运行");
                    };
                    _ = _mainWindow.InitializeBackendInTrayAsync();
                }
                catch (Exception ex) { Log.Error("App", "托盘后台初始化失败", ex); }
                return;
            }

            if (!forceShow)
            {
                // 前面已经检测过当前不在全屏游戏中，直接立刻显示主窗口（不再白等 1 秒）
                Log.Info("App", noFocus
                    ? "启动模式：显示窗口但不抢前台"
                    : "启动模式：显示窗口（正常激活）");
                ShowMainWindow(noFocus);
                return;
            }

            Log.Info("App", "启动模式：显示窗口（命令行强制）");
            ShowMainWindow(false);

            if (HasArg(e.Args, "--test-ban"))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _mainWindow?.ShowBanBanner(
                        "直播已被切断（模拟预览）",
                        "模拟违规原因：画面内容存在违规信息 · 已自动停止 OBS 推流",
                        DateTime.Now.AddMinutes(48));
                }), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        /// <summary>
        /// 抢单实例名字。抢到返回 true；已有实例返回 false。
        /// 出错时按「继续启动」处理，不能因为这一层把程序卡死。
        /// </summary>
        private static bool TryClaimSingleInstance()
        {
            try
            {
                _instanceMutex = new Mutex(true, InstanceMutexName, out bool createdNew);
                if (!createdNew)
                {
                    try { _instanceMutex.Dispose(); } catch { }
                    _instanceMutex = null;
                    return false;
                }

                _showWindowEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowWindowEventName);
                ThreadPool.RegisterWaitForSingleObject(_showWindowEvent, (state, timedOut) =>
                {
                    if (timedOut) return;
                    try { Current?.Dispatcher?.BeginInvoke(new Action(() => ShowMainWindow())); }
                    catch { }
                }, null, Timeout.Infinite, false);
                return true;
            }
            catch (Exception ex)
            {
                try { Log.Warn("App", "单实例锁创建失败（按继续启动处理）: " + ex.Message); } catch { }
                return true;
            }
        }

        /// <summary>已有实例在跑：给它的「显示窗口」事件发个信号，然后自己退出。</summary>
        private static void SignalRunningInstance()
        {
            // 第一个进程可能刚抢到锁、还没来得及建事件对象，重试一小会儿。
            for (int i = 0; i < 60; i++)
            {
                try
                {
                    using (var ev = EventWaitHandle.OpenExisting(ShowWindowEventName))
                    {
                        ev.Set();
                        return;
                    }
                }
                catch (WaitHandleCannotBeOpenedException) { Thread.Sleep(50); }
                catch { return; }
            }
        }

        protected override void OnExit(ExitEventArgs e)
        {
            try { _showWindowEvent?.Dispose(); _showWindowEvent = null; } catch { }
            try
            {
                if (_instanceMutex != null)
                {
                    _instanceMutex.ReleaseMutex();
                    _instanceMutex.Dispose();
                    _instanceMutex = null;
                }
            }
            catch { }
            base.OnExit(e);
        }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            // 系统关机 / 注销时不能再拦着窗口不让关。
            _exiting = true;
            base.OnSessionEnding(e);
        }

        /// <summary>当前是否有全屏应用占着屏幕</summary>
        private static bool IsFullscreenNow()
        {
            try { return LiveHelper.Core.FullscreenDetector.IsFullscreen(); }
            catch { return false; }
        }

        // ── 托盘 ──────────────────────────────────

        /// <summary>
        /// 确保用户已同意免责声明。
        ///
        /// 已同意过 → 直接返回 true。
        /// 第一次用 → 弹确认窗口，点「同意并继续」才写配置并返回 true。
        ///
        /// ⚠ 出异常时宁可不让用，也不能假装用户同意了：
        ///   那种「兜底为 true」的写法会把免责声明变成摆设。
        /// </summary>
        private static bool EnsureDisclaimerAccepted()
        {
            try
            {
                if (_cfg?.DisclaimerAccepted == true)
                    return true;

                var win = new Views.DisclaimerWindow();
                win.ShowDialog();          // 阻塞，确保用户真做了选择

                if (!win.Accepted)
                    return false;

                if (_cfg != null)
                {
                    _cfg.DisclaimerAccepted = true;
                    _cfg.DisclaimerVersion = AppVersion.Number;

                    // ⚠ 必须用主窗口那个 ConfigService 实例来保存。
                    //   原来写的是 new ConfigService().Save() ——
                    //   新建的实例里 Current 是全新的空 AppConfig，
                    //   保存时把我们的修改整个覆盖掉了，
                    //   结果每次启动都还要求重新同意。
                    try
                    {
                        if (_configService != null)
                        {
                            _configService.Save();
                            Log.Info("App", "免责声明同意状态已保存");
                        }
                        else
                        {
                            Log.Warn("App", "拿不到 ConfigService，同意状态没法保存");
                        }
                    }
                    catch (Exception ex) { Log.Warn("App", "保存免责声明同意状态失败: " + ex.Message); }
                }

                Log.Info("App", $"用户已同意免责声明（v{AppVersion.Number}）");
                return true;
            }
            catch (Exception ex)
            {
                Log.Error("App", "显示免责声明窗口失败", ex);
                MessageBox.Show("无法显示使用条款窗口，程序将退出。\n\n" + ex.Message,
                    "LiveHelper", MessageBoxButton.OK, MessageBoxImage.Error);
                return false;
            }
        }

        private static void CreateTray()
        {
            try
            {
                _tray = new WinForms.NotifyIcon
                {
                    Icon = LoadTrayIcon(),
                    Text = "LiveHelper（双击打开）",
                    Visible = true
                };

                var menu = new WinForms.ContextMenuStrip();

                var openItem = new WinForms.ToolStripMenuItem("打开主窗口");
                openItem.Font = new System.Drawing.Font(openItem.Font, System.Drawing.FontStyle.Bold);
                openItem.Click += (s, e) => ShowMainWindow();
                menu.Items.Add(openItem);

                var togglePanelsItem = new WinForms.ToolStripMenuItem("显示 / 隐藏全部悬浮窗");
                togglePanelsItem.Click += (s, e) =>
                    Current?.Dispatcher?.BeginInvoke(new Action(Views.PluginsView.ToggleAllPluginWindows));
                menu.Items.Add(togglePanelsItem);

                var obsSceneMenu = new WinForms.ToolStripMenuItem("OBS 切换场景");
                obsSceneMenu.DropDownItems.Add(new WinForms.ToolStripMenuItem("未连接 OBS") { Enabled = false });
                menu.Items.Add(obsSceneMenu);

                menu.Opening += (s, e) =>
                {
                    var goLive = LiveHelper.MainWindow.Instance?.Session?.GoLive;
                    if (goLive == null || !goLive.ObsConnected)
                    {
                        obsSceneMenu.DropDownItems.Clear();
                        obsSceneMenu.DropDownItems.Add(new WinForms.ToolStripMenuItem("未连接 OBS") { Enabled = false });
                        return;
                    }
                    _ = System.Threading.Tasks.Task.Run(async () =>
                    {
                        var (cur, scenes) = await goLive.GetObsScenesAsync();
                        Current?.Dispatcher?.BeginInvoke(new Action(() =>
                        {
                            try
                            {
                                obsSceneMenu.DropDownItems.Clear();
                                if (scenes.Count == 0)
                                {
                                    obsSceneMenu.DropDownItems.Add(new WinForms.ToolStripMenuItem("无可用场景") { Enabled = false });
                                    return;
                                }
                                foreach (var sc in scenes)
                                {
                                    string target = sc;
                                    var item = new WinForms.ToolStripMenuItem(target) { Checked = target == cur };
                                    item.Click += (_, _) => _ = goLive.SwitchObsSceneAsync(target);
                                    obsSceneMenu.DropDownItems.Add(item);
                                }
                            }
                            catch { }
                        }));
                    });
                };

                var themeItem = new WinForms.ToolStripMenuItem("切换深色 / 浅色主题");
                themeItem.Click += (s, e) => Current?.Dispatcher?.BeginInvoke(new Action(() =>
                {
                    var mw = LiveHelper.MainWindow.Instance;
                    var next = Services.ThemeService.IsDark
                        ? Services.ThemeService.ThemeMode.Light
                        : Services.ThemeService.ThemeMode.Dark;
                    Services.ThemeService.Apply(next);
                    if (mw?.Session?.Config != null)
                    {
                        mw.Session.Config.Theme = next == Services.ThemeService.ThemeMode.Dark ? "dark" : "light";
                        mw.ConfigService?.Save();
                    }
                }));
                menu.Items.Add(themeItem);

                menu.Items.Add(new WinForms.ToolStripSeparator());

                var logItem = new WinForms.ToolStripMenuItem("打开日志目录");
                logItem.Click += (s, e) =>
                {
                    try
                    {
                        if (System.IO.Directory.Exists(AppPaths.LogsDir))
                            System.Diagnostics.Process.Start("explorer.exe", AppPaths.LogsDir);
                    }
                    catch { }
                };
                menu.Items.Add(logItem);

                // 自检：确认通知和声音都正常（B 站真发警告前先验一下）
                var testItem = new WinForms.ToolStripMenuItem("测试通知（弹一条警告）");
                testItem.Click += (s, e) => LiveHelper.Services.Notifier.Test();
                menu.Items.Add(testItem);

                menu.Items.Add(new WinForms.ToolStripSeparator());

                var exitItem = new WinForms.ToolStripMenuItem("退出");
                exitItem.Click += (s, e) => ExitApp();
                menu.Items.Add(exitItem);

                _tray.ContextMenuStrip = menu;
                _tray.DoubleClick += (s, e) => ShowMainWindow();

                // 让 Notifier 能用托盘发气泡通知（超管警告 / 直播间封禁）
                LiveHelper.Services.Notifier.Tray = _tray;

                Log.Info("App", "托盘图标已创建（程序在后台，不占用前台）");
            }
            catch (Exception ex)
            {
                Log.Error("App", "创建托盘失败", ex);
            }
        }

        /// <summary>更新右下角托盘图标的悬停状态文本（WinForms NotifyIcon.Text 限制 ≤ 63 字符）</summary>
        public static void UpdateTrayTooltip(string text)
        {
            try
            {
                if (_tray == null || string.IsNullOrWhiteSpace(text)) return;
                if (text.Length > 63) text = text.Substring(0, 62) + "…";
                _tray.Text = text;
            }
            catch { }
        }

        /// <summary>用程序自带的图标；没有就用系统默认的</summary>
        private static Icon LoadTrayIcon()
        {
            try
            {
                // 优先用 exe 自己的图标
                var exePath = System.Reflection.Assembly.GetExecutingAssembly().Location;
                if (!string.IsNullOrEmpty(exePath))
                {
                    var ico = Icon.ExtractAssociatedIcon(exePath);
                    if (ico != null) return ico;
                }
            }
            catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }

            // 兜底：系统信息图标
            return SystemIcons.Application;
        }

        // ── 主窗口 ────────────────────────────────

        /// <summary>
        /// 显示主窗口。
        /// noFocus=true 时显示窗口但不抢前台焦点。
        /// </summary>
        public static void ShowMainWindow(bool noFocus = false)
        {
            try
            {
                if (_mainWindow == null)
                {
                    _mainWindow = new MainWindow();
                    Current.MainWindow = _mainWindow;

                    // 用户关掉窗口只是隐藏，程序继续在托盘待命
                    _mainWindow.Closed += (s, e) =>
                    {
                        _mainWindow = null;
                        Log.Info("App", "主窗口已关闭，程序继续在托盘运行");
                    };
                }

                if (noFocus)
                    ShowWithoutFocus(_mainWindow);
                else
                {
                    _mainWindow.Show();
                    if (_mainWindow.WindowState == WindowState.Minimized)
                        _mainWindow.WindowState = WindowState.Normal;
                    _mainWindow.Activate();
                }

                CenterOnScreen(_mainWindow);

                Log.Info("App", noFocus
                    ? "主窗口已打开（不抢前台）"
                    : "主窗口已打开（已激活）");
            }
            catch (Exception ex)
            {
                Log.Error("App", "打开主窗口失败", ex);
                ShowErrorForeground("打开主窗口失败：\n\n" + ex.Message);
            }
        }

        /// <summary>
        /// 显示窗口，但不把前台从别的程序抢过来。
        ///
        /// 直接 Show() 一定会激活窗口，而 ShowActivated=false 在 WPF 里拦不住。
        /// Windows 还有「前台锁」：后台进程调 SetForegroundWindow 会失败。
        ///
        /// 这里用标准做法绕开：
        ///   1. 记住当前前台窗口
        ///   2. 用 ShowActivated=false + 不激活方式显示
        ///   3. 用 AttachThreadInput 把自己的线程挂到当前前台线程上，
        ///      这样就有资格调 SetForegroundWindow，把前台还给原窗口
        ///   4. 断开挂接
        /// </summary>
        private static void ShowWithoutFocus(Window win)
        {
            // ⚠ 不再记录/恢复「启动前的前台窗口」。
            //
            //   原来这里会 GetForegroundWindow() 记住 prev，
            //   显示后用 AttachThreadInput + SetForegroundWindow 把前台还回去。
            //   这套操作会搅乱 Windows 的前台队列，实际后果是
            //   用户的前台程序（游戏/启动器）被意外关闭或崩溃。
            //
            //   ShowActivated=false 本身已经能避免抢焦点，足够了。
            win.ShowActivated = false;
            win.WindowState = WindowState.Normal;
            win.Show();
        }

        /// <summary>真正退出程序（托盘菜单里的「退出」）</summary>
        private static void ExitApp()
        {
            _exiting = true;
            try
            {
                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                    _tray = null;
                }
            }
            catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }

            try { Log.Info("App", "用户从托盘退出程序"); Log.Flush(); } catch { }

            Current.Shutdown();
        }

        /// <summary>设置里取消「关闭窗口最小化到托盘」后，点 X 走真正退出（释放托盘、清 Session）。</summary>
        public static void ShutdownFromWindowClose()
        {
            _exiting = true;
            try
            {
                if (_tray != null)
                {
                    _tray.Visible = false;
                    _tray.Dispose();
                    _tray = null;
                }
            }
            catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }
            try { Dispatcher.CurrentDispatcher.BeginInvoke(new Action(() => Current.Shutdown())); } catch { }
        }

        private static void CenterOnScreen(Window win)
        {
            try
            {
                var area = SystemParameters.WorkArea;
                double w = win.Width > 0 ? win.Width : 980;
                double h = win.Height > 0 ? win.Height : 720;

                win.Left = area.Left + (area.Width - w) / 2;
                win.Top = area.Top + (area.Height - h) / 2;
            }
            catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }
        }

        /// <summary>
        /// 启动后短暂守护前台焦点。
        /// WPF 初始化期间可能又激活窗口，这里发现被抢就还回去。
        ///
        /// ⚠ 这里有个致命缺陷（已修）：
        ///   原来是「只要主窗口在前台就 ForceForeground(prev)」，
        ///   prev 是启动那一刻的前台窗口。
        ///   结果用户在 5 秒内自己切到主窗口，守卫看到「主窗口在前台」
        ///   就把焦点抢回启动前的窗口 —— 表现为「莫名抢焦点、切不回来」。
        ///
        ///   现在加了两个约束：
        ///   1. 只在「用户还没主动操作窗口」时生效（原有）
        ///   2. 只在前 1.5 秒生效（原 5 秒太长，把用户操作也当成抢焦点了）
        ///   3. prev 窗口必须还存在且可见（否则抢到个已关闭的窗口）
        /// </summary>
        private static void StartFocusGuard(Window win, IntPtr prev)
        {
            // ⚠ 这个「焦点守卫」已经彻底停用。
            //
            //   原来的逻辑：启动后 1.5 秒内每 100ms 检查一次，
            //   如果前台变成了我们自己的窗口，就 ForceForeground(prev)
            //   把前台强行还给「启动前的那个窗口」。
            //
            //   实测后果非常严重：
            //     · prev 句柄可能已被系统回收复用，指向别的窗口
            //     · AttachThreadInput + SetForegroundWindow 会搅乱前台队列
            //     · 用户的前台程序（游戏、启动器）被意外关闭或崩溃 ——
            //       这是不可接受的事故，不是「小瑕疵」。
            //
            //   现在只保留 ShowActivated=false + 一次性还原前台，
            //   不再做任何持续性的焦点干预。
            _ = win;
            _ = prev;
        }

        /// <summary>判断命令行里有没有某个参数</summary>
        private static bool HasArg(string[] args, string name)
        {
            if (args == null) return false;
            foreach (var a in args)
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // ── 异常处理 ──────────────────────────────

        private void OnDispatcherException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            try
            {
                Log.Error("UI", "界面线程未处理异常", e.Exception);
                Log.Flush();
            }
            catch { }

            // 错误必须让人看见 —— 强制切到前台。
            ShowErrorForeground(
                "程序遇到错误，已记录到日志。\n\n" + e.Exception.Message +
                "\n\n日志目录：" + Log.LogDirectory);

            e.Handled = true;
        }

        /// <summary>
        /// 显示错误框，并强制把它拉到前台。
        /// 用 Topmost + Activate + SetForegroundWindow 三连，
        /// 确保即使用户在全屏游戏里也能看到（错误不能静默吞掉）。
        /// </summary>
        private static void ShowErrorForeground(string message)
        {
            try
            {
                var box = new Window
                {
                    Title = "LiveHelper 出错了",
                    Width = 520,
                    SizeToContent = SizeToContent.Height,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen,
                    Topmost = true,
                    ShowActivated = true,
                    ResizeMode = ResizeMode.NoResize
                };

                var panel = new System.Windows.Controls.StackPanel
                {
                    Margin = new Thickness(20)
                };
                panel.Children.Add(new System.Windows.Controls.TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 13
                });

                var okBtn = new System.Windows.Controls.Button
                {
                    Content = "知道了",
                    Height = 32,
                    Margin = new Thickness(0, 16, 0, 0),
                    HorizontalAlignment = System.Windows.HorizontalAlignment.Right,
                    MinWidth = 90
                };
                okBtn.Click += (s, e) => box.Close();
                panel.Children.Add(okBtn);

                box.Content = panel;
                box.Show();
                box.Activate();

                try
                {
                    var h = new System.Windows.Interop.WindowInteropHelper(box).Handle;
                    NativeMethods.SetForegroundWindow(h);
                }
                catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }
            }
            catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }
        }

        private void OnDomainException(object sender, UnhandledExceptionEventArgs e)
        {
            try
            {
                Log.Error("App", "未捕获异常", e.ExceptionObject as Exception);
                Log.Flush();
            }
            catch { }

            string msg = (e.ExceptionObject as Exception)?.Message ?? "未知错误";
            ShowErrorForeground(
                "程序遇到无法恢复的错误，即将退出。\n\n" + msg +
                "\n\n日志目录：" + Log.LogDirectory);
        }

        private void OnTaskException(object sender, UnobservedTaskExceptionEventArgs e)
        {
            try { Log.Error("Task", "未观察的任务异常", e.Exception); } catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }
            e.SetObserved();
        }

        private static class NativeMethods
        {
            [System.Runtime.InteropServices.DllImport("user32.dll")]
            public static extern bool SetForegroundWindow(IntPtr hWnd);

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            public static extern IntPtr GetForegroundWindow();

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            public static extern bool IsWindow(IntPtr hWnd);

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            public static extern bool IsWindowVisible(IntPtr hWnd);

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            public static extern bool BringWindowToTop(IntPtr hWnd);

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

            [System.Runtime.InteropServices.DllImport("kernel32.dll")]
            public static extern uint GetCurrentThreadId();
        }
    }
}

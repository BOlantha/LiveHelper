using System;
using System.Drawing;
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

        public App()
        {
            DispatcherUnhandledException += OnDispatcherException;
            AppDomain.CurrentDomain.UnhandledException += OnDomainException;
            TaskScheduler.UnobservedTaskException += OnTaskException;
        }

        private void OnAppStartup(object sender, StartupEventArgs e)
        {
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
                Log.Info("App", "启动模式：仅托盘（不创建窗口）");
                return;
            }

            if (!forceShow)
            {
                // 开机自启场景：游戏可能还在加载中，等 1 秒再看一眼
                Log.Info("App", "等待 1 秒复检全屏状态…");
                DelayedFullscreenCheck(() =>
                {
                    Log.Info("App", noFocus
                        ? "启动模式：显示窗口但不抢前台"
                        : "启动模式：显示窗口（正常激活）");
                    ShowMainWindow(noFocus);
                });
                return;
            }

            Log.Info("App", "启动模式：显示窗口（命令行强制）");
            ShowMainWindow(false);
        }

        /// <summary>当前是否有全屏应用占着屏幕</summary>
        private static bool IsFullscreenNow()
        {
            try { return LiveHelper.Core.FullscreenDetector.IsFullscreen(); }
            catch { return false; }
        }

        /// <summary>
        /// 启动时等一小会儿再决定开不开窗口。
        ///
        /// 有些游戏启动比我们慢，开机自启时程序先起来、
        /// 游戏还在加载（此时检测不到全屏），等一会儿游戏全屏了，
        /// 我们再开窗口就把游戏顶了。所以延迟 1 秒复检一次。
        /// </summary>
        private static void DelayedFullscreenCheck(Action onSafe)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();

                if (IsFullscreenNow())
                {
                    Log.Info("App", "延迟检测发现全屏应用 → 不打开窗口，留在托盘");
                    return;
                }

                onSafe();
            };
            timer.Start();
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
                openItem.Click += (s, e) => ShowMainWindow();
                menu.Items.Add(openItem);

                menu.Items.Add(new WinForms.ToolStripSeparator());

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
            IntPtr prev = NativeMethods.GetForegroundWindow();

            win.ShowActivated = false;
            win.WindowState = WindowState.Normal;
            win.Show();

            if (prev == IntPtr.Zero) return;

            try
            {
                // 立刻把焦点还回去
                ForceForeground(prev);
            }
            catch (Exception ex)
            {
                Log.Warn("App", "还原前台失败: " + ex.Message);
            }

            // 初始化期间 WPF 可能又激活一次，再守一小会儿
            StartFocusGuard(win, prev);
        }

        /// <summary>
        /// 强制把前台切到指定窗口。
        /// 用 AttachThreadInput 绕过系统前台锁。
        /// </summary>
        private static void ForceForeground(IntPtr target)
        {
            if (target == IntPtr.Zero || !NativeMethods.IsWindow(target)) return;

            uint fgThread = NativeMethods.GetWindowThreadProcessId(
                NativeMethods.GetForegroundWindow(), out _);
            uint myThread = NativeMethods.GetCurrentThreadId();

            bool attached = false;
            try
            {
                if (fgThread != myThread && fgThread != 0)
                    attached = NativeMethods.AttachThreadInput(myThread, fgThread, true);

                NativeMethods.SetForegroundWindow(target);
                NativeMethods.BringWindowToTop(target);
            }
            finally
            {
                if (attached)
                {
                    try { NativeMethods.AttachThreadInput(myThread, fgThread, false); } catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }
                }
            }
        }

        /// <summary>真正退出程序（托盘菜单里的「退出」）</summary>
        private static void ExitApp()
        {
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
            if (prev == IntPtr.Zero) return;

            int elapsed = 0;
            bool userTookOver = false;

            win.PreviewMouseDown += (s, e) => userTookOver = true;
            win.PreviewKeyDown += (s, e) => userTookOver = true;

            // 用户点任务栏/切窗口时也算接管 —— 否则会被守卫抢走
            win.Activated += (s, e) =>
            {
                // 窗口被用户激活（不是我们程序主动激活的）就算接管
                // 这里不能直接判断「是谁触发的」，用时间兜底：
                // 1.5 秒之后一律不再守护
                if (elapsed > 1500) userTookOver = true;
            };

            var guard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
            guard.Tick += (s, e) =>
            {
                elapsed += 100;

                // ⚠ 1.5 秒就够了：WPF 初始化期间抢焦点基本都发生在最初几百毫秒，
                //   拉长到 5 秒反而会把用户自己的操作当成「抢焦点」处理掉，
                //   表现就是「莫名被抢走焦点」。
                if (userTookOver || elapsed >= 1500)
                {
                    guard.Stop();
                    return;
                }

                try
                {
                    IntPtr fg = NativeMethods.GetForegroundWindow();
                    IntPtr mine = new System.Windows.Interop.WindowInteropHelper(win).Handle;

                    if (fg != mine) return;

                    // prev 窗口必须还在，否则别抢回去（抢到一个已关闭的窗口没意义）
                    if (!NativeMethods.IsWindow(prev) || !NativeMethods.IsWindowVisible(prev))
                    {
                        guard.Stop();
                        return;
                    }

                    ForceForeground(prev);
                }
                catch (Exception ex) { Log.Ignore("App.xaml", "忽略的异常", ex); }
            };

            guard.Start();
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

            [System.Runtime.InteropServices.DllImport("user32.dll")]
            public static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
        }
    }
}

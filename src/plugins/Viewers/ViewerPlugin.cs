using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LiveHelper.PluginApi;

namespace Viewers
{
    /// <summary>
    /// 在线观众插件：独立窗口显示高能榜。
    ///
    /// 注意：这是「高能榜」不是全部观众 ——
    /// 只包含发过弹幕/投过心/送过礼的人，只听不动的不显示。
    /// </summary>
    public sealed class ViewerPlugin : IPlugin
    {
        public string Name => "在线观众";
        public string Version => "0.2.1";

        private IPluginContext _ctx;
        private ViewerConfig _config;
        private ViewersView _view;
        private readonly List<ViewersView> _views = new List<ViewersView>();

        internal IPluginContext Context => _ctx;
        internal ViewerConfig Config => _config;

        public void OnLoad(IPluginContext context)
        {
            _ctx = context;
            _instance = this;
            _config = _ctx.GetConfig<ViewerConfig>();
            _ctx.Log($"在线观众插件已加载（刷新间隔 {_config.RefreshSeconds}s）");
        }

        public void OnUnload()
        {
            foreach (var v in _views.ToArray())
                try { v.Detach(); } catch { }
            _views.Clear();
            _view = null;
            _ctx?.Log("在线观众插件已卸载");
        }

        public object CreateSettingsView() => new ViewerSettingsView(this);

        /// <summary>
        /// 每次打开都新建视图。
        ///
        /// ⚠ 以前是 `_view ??= new ViewersView(this)`（缓存复用），
        ///   结果改了配置（配色、透明度）重新打开窗口完全没变化 ——
        ///   因为构造函数只跑过一次，_pal 和背景色都是最初那次的。
        ///
        /// 现在每次重建，旧实例先 Detach 解绑事件再丢弃。
        /// </summary>
        public object CreateMainView()
        {
            // ⚠ 这里不能 Detach 旧实例！
            //
            //   之前的写法是「建新实例前先把旧的 Detach 掉」，本意是
            //   「重开窗口时配置能生效」。但主程序的弹幕页也会调
            //   CreateMainView() 来嵌入插件 —— 于是独立窗口那个实例
            //   被 Detach 了：定时器停了、事件退订了，面板就此卡死。
            //   而嵌入的新实例一切正常 —— 正好对应用户反馈的现象。
            //
            //   现在改成：谁创建谁负责关闭（见 ViewersView.OnUnloaded），
            //   这里只保证每次返回新实例。

            // 记住最后创建的实例，供 ApplyConfig / Stop 用。
            // （可能同时存在多个实例：独立窗口一个、弹幕页嵌入一个，
            //   这里只记最新的那个，配置刷新也主要影响它。）
            var view = new ViewersView(this);
            _views.Add(view);
            _view = view;
            return view;
        }

        internal void ForgetView(ViewersView view)
        {
            _views.Remove(view);
            if (ReferenceEquals(_view, view))
                _view = _views.Count > 0 ? _views[_views.Count - 1] : null;
        }

        internal void SaveConfig()
        {
            _ctx.SaveConfig(_config);
            _ctx.Log("配置已保存");
        }

        /// <summary>
        /// 按当前配置重建已打开的面板（配色、透明度立刻生效）。
        ///
        /// 视图缓存在 _view 里，主程序复用的是同一个窗口。
        /// 不主动刷新的话，用户改完设置保存，界面完全没反应。
        /// </summary>
        internal void RefreshOpenPanel()
        {
            foreach (var v in _views.ToArray())
            {
                try { v.ApplyConfig(); }
                catch (Exception ex)
                {
                    _ctx?.LogError("刷新面板失败: " + ex.Message);
                }
            }
        }

        /// <summary>同一个错误最多 30 秒记一次，避免头像加载失败刷屏</summary>
        private static DateTime _lastThrottledLog = DateTime.MinValue;

        internal static void LogThrottled(string message)
        {
            if ((DateTime.Now - _lastThrottledLog).TotalSeconds < 30) return;
            _lastThrottledLog = DateTime.Now;
            try { _instance?._ctx?.LogError(message); }
            catch (Exception ex) { _instance?._ctx?.LogIgnore("记录限流日志", ex); }
        }

        private static ViewerPlugin _instance;

        /// <summary>头像加载成功时记一次（只记第一条，方便确认功能是否正常）</summary>
        private static int _avatarOk;

        internal static void NotifyAvatarLoaded(string name)
        {
            if (System.Threading.Interlocked.Increment(ref _avatarOk) != 1) return;
            try { _instance?._ctx?.Log("头像加载成功，示例: " + name); }
            catch (Exception ex) { _instance?._ctx?.LogIgnore("记录头像加载日志", ex); }
        }
    }

    public sealed class ViewerConfig
    {
        /// <summary>刷新间隔（秒）</summary>
        public int RefreshSeconds { get; set; } = 10;

        /// <summary>每次拉多少条</summary>
        public int PageSize { get; set; } = 50;

        /// <summary>是否显示头像（关掉更省流量）</summary>
        public bool ShowAvatar { get; set; } = true;

        /// <summary>全屏时暂停刷新（用户在游戏里，看不到这个窗口）</summary>
        public bool PauseOnFullscreen { get; set; } = true;

        /// <summary>窗口固定在屏幕最前（Topmost），记住上次的选择</summary>
        public bool PinToTop { get; set; }

        /// <summary>窗口不透明度（0.3 ~ 1.0）。1.0 = 完全不透明</summary>
        public double Opacity { get; set; } = 1.0;

        /// <summary>
        /// 配色方案：auto / light / dark。
        /// auto = 跟随主程序主题。
        /// </summary>
        public string ColorScheme { get; set; } = "auto";

        /// <summary>背景不透明度（0.2 ~ 1.0），比整体不透明度更细的控制</summary>
        public double BackgroundOpacity { get; set; } = 1.0;

        // ── 窗口位置记忆 ──────────────────────
        //
        // 用 0 / 负值表示「还没记过」，不能用 NaN ——
        // System.Text.Json 遇到 NaN 会直接抛异常。
        // 实际窗口坐标允许负数（多显示器时副屏可能在负坐标），
        // 所以用 HasPosition 单独标记是否记过。

        /// <summary>是否已经记过窗口位置</summary>
        public bool HasPosition { get; set; }

        public double WindowLeft { get; set; }
        public double WindowTop { get; set; }
        public double WindowWidth { get; set; }
        public double WindowHeight { get; set; }

        /// <summary>
        /// 随主程序启动自动打开本插件窗口。
        ///
        /// 记的是「上次关闭时的状态」：窗口开着关主程序 → 下次自动开；
        /// 用户手动关掉窗口 → 下次就不自动开。
        /// </summary>
        public bool AutoOpen { get; set; }
    }
}

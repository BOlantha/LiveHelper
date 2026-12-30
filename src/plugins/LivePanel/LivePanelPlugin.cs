using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using LiveHelper.PluginApi;

namespace LivePanel
{
    /// <summary>
    /// 直播互动插件：弹幕流 + 发送框。
    ///
    /// 设计要点：
    ///   - 弹幕流复用主程序推送的消息（插件不自己连 B 站）
    ///   - 发送走 IPluginContext.Writer，限速和鉴权全在主程序里
    ///   - 插件本身不碰 Cookie、不发 HTTP，想滥用也做不到
    /// </summary>
    public sealed class LivePanelPlugin : IPlugin
    {
        public string Name => "直播互动";
        public string Version => "0.3.0";

        private IPluginContext _ctx;
        private PanelConfig _config;
        private LivePanelView _view;
        private readonly List<LivePanelView> _views = new List<LivePanelView>();

        /// <summary>供视图访问</summary>
        internal IPluginContext Context => _ctx;
        internal PanelConfig Config => _config;

        public void OnLoad(IPluginContext context)
        {
            _ctx = context;
            _config = _ctx.GetConfig<PanelConfig>();

            _ctx.Log($"直播互动插件已加载（发送功能: {(_config.EnableSend ? "开" : "关")}）");
        }

        public void OnUnload()
        {
            foreach (var v in _views.ToArray())
                try { v.Cleanup(); } catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
            _views.Clear();
            _view = null;
            _ctx?.Log("直播互动插件已卸载");
        }

        public object CreateSettingsView() => new PanelSettingsView(this);

        /// <summary>主界面 = 弹幕流 + 发送框</summary>
        public object CreateMainView() => CreatePanel();

        internal void SaveConfig()
        {
            _ctx.SaveConfig(_config);
            _ctx.Log("配置已保存");
        }

        /// <summary>创建主面板（主程序会把它放进窗口）</summary>
        internal LivePanelView CreatePanel()
        {
            // ⚠ 每次新建，不复用 _view。
            //
            //   复用会导致：弹幕页嵌入过一次后，这个实例永久带着
            //   「嵌入模式」状态 —— 之后单独打开窗口，配色永远跟随主程序，
            //   用户选的方案完全失效（用户反馈「改配色没反应」）。
            //
            //   新建实例、旧的自己 Detach，状态互不污染。
            _view = new LivePanelView(this);
            _views.Add(_view);
            return _view;
        }

        internal void ForgetView(LivePanelView view)
        {
            _views.Remove(view);
            if (ReferenceEquals(_view, view))
                _view = _views.Count > 0 ? _views[_views.Count - 1] : null;
        }

        /// <summary>
        /// 按最新配置刷新已打开的面板（设置里点保存时调用）。
        /// </summary>
        internal void RefreshOpenPanel()
        {
            foreach (var v in _views.ToArray())
            {
                try { v.ApplyConfig(); }
                catch (Exception ex) { _ctx?.LogError("刷新面板失败: " + ex.Message); }
            }
        }
    }

    /// <summary>插件配置</summary>
    public sealed class PanelConfig
    {
        /// <summary>配色方案：auto / dark / light（和在线观众插件保持一致）</summary>
        public string ColorScheme { get; set; } = "auto";

        /// <summary>是否允许发送弹幕（默认关闭，需用户主动开启）</summary>
        public bool EnableSend { get; set; } = false;

        /// <summary>弹幕最多保留多少条</summary>
        public int MaxLines { get; set; } = 500;

        /// <summary>重点关键词高亮（多个词用逗号、顿号、| 或换行分隔）</summary>
        public string HighlightKeywords { get; set; } = "";

        /// <summary>
        /// 背景不透明度（0 = 纯透明，1 = 完全不透明）。
        ///
        /// 和在线观众一致：只让背景变淡，文字始终不透明。
        /// 注意不是 Window.Opacity —— 那个会把字一起变淡。
        /// </summary>
        public double BackgroundOpacity { get; set; } = 1.0;

        // ── 窗口位置记忆（和在线观众一致）──
        //
        // 用 HasPosition 单独标记「是否记过」，
        // 不能只看 Left/Top 是否为 0 —— 0 也是合法坐标。

        public bool HasPosition { get; set; }

        /// <summary>窗口是否固定在最前（锁定 = 置顶 + 不可拖动）</summary>
        public bool PinToTop { get; set; }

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

        /// <summary>是否显示礼物</summary>
        public bool ShowGift { get; set; } = true;

        /// <summary>是否显示上舰</summary>
        public bool ShowGuard { get; set; } = true;

        /// <summary>是否显示醒目留言</summary>
        public bool ShowSuperChat { get; set; } = true;

        /// <summary>是否显示进房消息</summary>
        public bool ShowEnter { get; set; } = false;

        /// <summary>自动滚动</summary>
        public bool AutoScroll { get; set; } = true;

        /// <summary>快捷短语（用 | 分隔，留空不显示快捷栏）</summary>
        public string QuickPhrases { get; set; } = "稍等马上回来|感谢老板|上车发排队";
    }
}

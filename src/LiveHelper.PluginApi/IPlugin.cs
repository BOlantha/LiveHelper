using System;

namespace LiveHelper.PluginApi
{
    /// <summary>
    /// 插件契约。
    /// 插件只引用 LiveHelper.PluginApi，不引用主程序。
    /// </summary>
    public interface IPlugin
    {
        string Name { get; }
        string Version { get; }

        /// <summary>加载时调用，只做初始化，不要阻塞</summary>
        void OnLoad(IPluginContext context);

        /// <summary>卸载时调用，释放资源（定时器、线程等）</summary>
        void OnUnload();

        /// <summary>
        /// 插件自己的设置界面，返回 null 表示没有设置页。
        /// 主程序会把它套进统一的窗口壳里。
        /// </summary>
        object CreateSettingsView();

        /// <summary>
        /// 插件的主功能界面（比如直播互动面板、在线观众列表）。
        /// 返回 null 表示这个插件只有设置页，没有独立界面。
        /// 主程序会在插件列表里给个「打开」按钮来显示它。
        /// </summary>
        object CreateMainView();
    }

    /// <summary>
    /// 插件主界面可以实现的额外契约。
    /// 主程序在窗口关闭时会调用 OnWindowClosed，
    /// 插件在这里停定时器、断开事件，避免关窗后还在后台跑。
    /// </summary>
    public interface IPluginPanel
    {
        void OnWindowClosed();
    }

    /// <summary>
    /// 支持「嵌入模式」的插件。
    ///
    /// 主程序可以把插件嵌到自己的页面里（比如弹幕页右侧），
    /// 这时插件不该做那些"影响主程序"的事：
    ///   - 不要置顶 / 锁定窗口
    ///   - 不要记忆窗口位置
    ///   - 不要自己做无边框窗口外观
    ///   - 输入类功能可以砍掉（只读）
    /// </summary>
    public interface IEmbeddablePanel
    {
        /// <summary>
        /// 告诉插件：你现在被嵌进主程序了。
        /// 插件收到后应当关掉所有跟"独立窗口"相关的行为。
        /// </summary>
        void SetEmbeddedMode(bool embedded);
    }

    /// <summary>
    /// 插件主窗口的外观偏好。
    /// 插件实现了这个接口，主程序就按它的要求建窗口。
    /// </summary>
    public interface IPluginWindowStyle
    {
        /// <summary>窗口标题</summary>
        string WindowTitle { get; }

        /// <summary>初始宽度</summary>
        double WindowWidth { get; }

        /// <summary>初始高度</summary>
        double WindowHeight { get; }

        /// <summary>最小宽度（默认 320）</summary>
        double WindowMinWidth { get; }

        /// <summary>最小高度（默认 240）</summary>
        double WindowMinHeight { get; }

        /// <summary>
        /// 用无边框紧凑样式（自带标题栏和按钮）。
        /// true 时主程序不画系统标题栏，也不显示最小化/最大化。
        /// </summary>
        bool CompactChrome { get; }

        /// <summary>
        /// 窗口背景色（#AARRGGBB 或 主题资源名）。
        /// 留空用主题默认。用字符串是为了让 PluginApi 不依赖 WPF。
        /// </summary>
        string WindowBackground { get; }
    }

    /// <summary>
    /// 插件中需要「锁定窗口」能力的，实现这个方法。
    /// 主程序在窗口创建后注册回调，插件锁定时调用。
    /// </summary>
    public interface IWindowResizeControl
    {
        /// <summary>
        /// 注册「设置可否缩放」的回调。
        /// 主程序创建窗口时调用，把实现（改 WM_NCHITTEST 行为）交给插件。
        /// </summary>
        void BindResizeControl(Action<bool> setResizable);

        /// <summary>
        /// 窗口位置或大小改变后的通知。
        ///
        /// 拖动/缩放走的是 SetWindowPos，绕过了 WPF，
        /// 所以 LocationChanged / SizeChanged 不会触发 ——
        /// 插件得靠这个回调才知道该存位置了。
        /// </summary>
        void OnGeometryChanged();
    }

    /// <summary>主程序提供给插件的上下文</summary>
    public interface IPluginContext
    {
        event EventHandler<DanmakuMessage> DanmakuReceived;
        event EventHandler<GiftMessage> GiftReceived;
        event EventHandler<GuardMessage> GuardReceived;
        event EventHandler<SuperChatMessage> SuperChatReceived;
        event EventHandler<EnterMessage> EnterReceived;

        /// <summary>
        /// 在线榜更新。推送里带的是当前房间观众快照
        /// （昵称、头像、贡献值、粉丝牌），和网页「房间观众 → 在线榜」同源。
        /// 每次都是完整快照，直接整表替换即可。
        /// </summary>
        event EventHandler<System.Collections.Generic.List<OnlineViewerInfo>> OnlineRankUpdated;

        /// <summary>
        /// 房间人数变化（有人进或走）。
        /// B 站 不推退房事件，想知道「谁走了」只能靠这个信号去重新拉名单。
        /// </summary>
        event EventHandler WatchedCountChanged;

        /// <summary>
        /// 成功连上直播间时触发（参数是房间号）。
        /// 每次连接成功都会触发一次，断开重连也会。
        /// </summary>
        event EventHandler<long> RoomConnected;

        /// <summary>
        /// 直播间开播 / 下播状态变化（true = 开播）。
        ///
        /// 注意：只在状态**变化**时触发。
        /// 如果连上时直播间已经在播，不会补发 —— 需要的话自己看 IsLive。
        /// </summary>
        event EventHandler<bool> LiveStateChanged;

        /// <summary>当前直播间是否正在直播</summary>
        bool IsLive { get; }

        /// <summary>当前连着的房间号（没连上时为 0）</summary>
        long CurrentRoomId { get; }

        /// <summary>写日志，自动带插件名前缀</summary>
        void Log(string message);
        void LogError(string message, Exception ex = null);

        /// <summary>
        /// 记录「被忽略的异常」。
        ///
        /// 插件里很多 catch 是兜底：UI 细节出错不该让插件崩掉。
        /// 但完全不留痕迹的话，功能坏了查不出来。
        ///
        /// 走 Debug 级别：
        ///   · 正常用（Info）→ 不写日志
        ///   · 排查问题（切 Debug）→ 全部浮现
        ///
        /// 用法：catch (Exception ex) { ctx.LogIgnore("做什么", ex); }
        /// </summary>
        void LogIgnore(string doing, Exception ex = null);

        /// <summary>读插件自己的配置（按插件 id 隔离）</summary>
        T GetConfig<T>() where T : class, new();

        /// <summary>保存插件自己的配置</summary>
        void SaveConfig<T>(T config) where T : class;

        /// <summary>本插件的数据目录（%LOCALAPPDATA%\LiveHelper\plugins\<id>\）</summary>
        string DataDirectory { get; }

        /// <summary>主程序提供的媒体播放能力</summary>
        IPlayerService Player { get; }

        /// <summary>主程序提供的发弹幕能力（含限速保护）</summary>
        ILiveWriter Writer { get; }

        /// <summary>
        /// 房管能力（删弹幕、禁言）。需要主播/房管权限，失败会返回原因。
        /// </summary>
        ILiveModerator Moderator { get; }

        /// <summary>
        /// 主程序提供的在线观众查询能力（高能榜）。
        /// 插件不用自己拼接口，鉴权和缓存都在主程序。
        /// </summary>
        IViewerService Viewers { get; }

        /// <summary>弹幕里最新的一次在线人数（来自 B 站推送，可能为 0）</summary>
        int LastOnlineCount { get; }

        /// <summary>当前登录用户自己的 UID（未登录为 0）</summary>
        long SelfUid { get; }

        /// <summary>
        /// 按 UID 查用户头像地址（插件拿不到 Cookie，由主程序代查）。
        /// 查不到返回空字符串。
        /// </summary>
        System.Threading.Tasks.Task<string> GetUserFaceAsync(long uid);
    }

    /// <summary>在线观众查询（主程序实现）</summary>
    public interface IViewerService
    {
        /// <summary>拉一次在线榜（高能榜，非全部观众）</summary>
        System.Threading.Tasks.Task<OnlineSnapshotInfo> FetchAsync(int pageSize = 50);
    }

    /// <summary>在线观众快照</summary>
    public sealed class OnlineSnapshotInfo
    {
        /// <summary>直播间当前在线人数</summary>
        public int OnlineNum { get; set; }

        /// <summary>高能榜上的观众（按贡献降序）</summary>
        public System.Collections.Generic.List<OnlineViewerInfo> Viewers { get; set; }
            = new System.Collections.Generic.List<OnlineViewerInfo>();
    }

    /// <summary>在线观众条目</summary>
    public sealed class OnlineViewerInfo
    {
        public long Uid { get; set; }
        public string Name { get; set; } = "";
        public string Face { get; set; } = "";
        /// <summary>贡献值</summary>
        public long Score { get; set; }
        /// <summary>大航海等级：0 无 1 总督 2 提督 3 舰长</summary>
        public int GuardLevel { get; set; }
        /// <summary>粉丝牌等级</summary>
        public int MedalLevel { get; set; }
        /// <summary>粉丝牌名字</summary>
        public string MedalName { get; set; } = "";

        /// <summary>粉丝牌主色（十进制 RGB，0 表示接口没给）</summary>
        public int MedalColor { get; set; }
        /// <summary>粉丝牌渐变起始色</summary>
        public int MedalColorStart { get; set; }
        /// <summary>粉丝牌渐变结束色</summary>
        public int MedalColorEnd { get; set; }
        /// <summary>粉丝牌边框色</summary>
        public int MedalBorderColor { get; set; }

        public int Rank { get; set; }
        /// <summary>财富等级</summary>
        public int WealthLevel { get; set; }

        /// <summary>舰队称号</summary>
        public string GuardText => GuardLevel switch
        {
            1 => "总督",
            2 => "提督",
            3 => "舰长",
            _ => ""
        };
    }

    /// <summary>
    /// 发弹幕能力。
    /// 插件不碰 Cookie、不发 HTTP，只调这个接口 —— 限速和鉴权全在主程序。
    /// </summary>
    public interface ILiveWriter
    {
        /// <summary>当前是否已登录且可发</summary>
        bool CanWrite { get; }

        /// <summary>距离下次可发送还需多少秒（0 表示可以发）</summary>
        int CooldownSeconds { get; }

        /// <summary>
        /// 发送一条弹幕。失败抛异常，异常消息里带 B 站返回码含义。
        /// </summary>
        System.Threading.Tasks.Task SendDanmakuAsync(string text);
    }

    /// <summary>
    /// 房管能力。
    ///
    /// ⚠ 这些操作有破坏性（删弹幕不可恢复、禁言影响观众），
    ///   调用前请自己确认，别做成一键误触。
    ///   需要当前账号是主播或房管，否则返回失败。
    /// </summary>
    public interface ILiveModerator
    {
        /// <summary>删除一条弹幕</summary>
        System.Threading.Tasks.Task<(bool Ok, string Message)> DeleteDanmakuAsync(
            string danmakuId);

        /// <summary>禁言用户</summary>
        /// <param name="hours">1~720；传 0 表示永久禁言</param>
        System.Threading.Tasks.Task<(bool Ok, string Message)> SilenceUserAsync(
            long uid, int hours);

        /// <summary>解除禁言</summary>
        System.Threading.Tasks.Task<(bool Ok, string Message)> UnsilenceUserAsync(long uid);
    }

    /// <summary>播放服务（主程序实现，插件调用）</summary>
    public interface IPlayerService
    {
        /// <summary>排队播放一个音频文件，返回是否成功入队</summary>
        bool Enqueue(string filePath);

        /// <summary>立刻播放，打断当前</summary>
        void PlayNow(string filePath);

        /// <summary>清空队列并停止</summary>
        void StopAll();

        /// <summary>音量 0~100</summary>
        int Volume { get; set; }

        /// <summary>队列长度</summary>
        int QueueCount { get; }
    }
}

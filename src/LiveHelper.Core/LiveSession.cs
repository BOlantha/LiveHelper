using System;
using System.Threading;
using System.Threading.Tasks;
using LiveHelper.PluginApi;

namespace LiveHelper.Core
{
    /// <summary>
    /// 直播会话：把登录、弹幕、推流、观众、播放串在一起。
    /// UI 只跟这个类打交道。
    /// </summary>
    public sealed class LiveSession : IDisposable
    {
        private readonly ConfigService _config;
        private volatile bool _disposed;
        private readonly AudioPlayer _player;
        private LiveWriter _writer;
        private BiliApi _api;
        private DanmakuClient _danmaku;
        private StreamService _stream;
        private ViewerService _viewers;
        private PluginHost _plugins;
        private CancellationTokenSource _viewerCts;
        private string _connectedRoom = "";   // 当前已连接的房间号，用于防重复连接

        public AppConfig Config => _config.Current;
        public BiliApi Api => _api;
        public StreamService Stream => _stream;
        public ViewerService Viewers => _viewers;
        public PluginHost Plugins => _plugins;
        public IPlayerService Player => _player;
        public ILiveWriter Writer => _writer;

        public bool IsLoggedIn => _api?.IsLoggedIn ?? false;
        public string UserName => _api?.UserName ?? "";
        public long Uid => _api?.Uid ?? 0;
        public bool IsConnected => _danmaku?.IsConnected ?? false;

        // ── 事件（UI 订阅这些）──────────────
        public event Action<string> RawJsonReceived;
        public event Action<DanmakuMessage> DanmakuReceived;
        public event Action<GiftMessage> GiftReceived;
        public event Action<GuardMessage> GuardReceived;
        public event Action<SuperChatMessage> SuperChatReceived;
        public event Action<EnterMessage> EnterReceived;

        /// <summary>
        /// 最近进房记录（uid → 时间）。
        ///
        /// B 站一次进房会推 INTERACT_WORD_V2 + ENTRY_EFFECT 两条，
        /// 用它去重，避免同一个人的进房播报/显示出现两遍。
        /// </summary>
        private readonly System.Collections.Generic.Dictionary<long, DateTime> _recentEnters = new();

        /// <summary>在线榜更新（实时观众名单，来自 ONLINE_RANK_V2/V3）</summary>
        public event Action<System.Collections.Generic.List<LiveHelper.PluginApi.OnlineViewerInfo>> OnlineRankUpdated;

        /// <summary>
        /// 房间人数变化（WATCHED_CHANGE / ONLINE_RANK_COUNT）。
        /// B 站 不推退房事件，这是推断「有人走了」的唯一信号。
        /// </summary>
        public event Action WatchedChanged;

        /// <summary>收到超管警告（内容有违规，还有救）</summary>
        public event Action<LiveAlertParser.WarningInfo> LiveWarning;

        /// <summary>直播间被封禁或切断（推流已失去意义）</summary>
        public event Action<LiveAlertParser.BlockInfo> LiveBlocked;
        public event Action<bool, string> ConnectionChanged;
        /// <summary>后台复验确认登录态真的失效（不是网络异常）时触发；UI 应回到登录页。</summary>
        public event Action LoginExpired;

        /// <summary>成功连上直播间（参数为真实房间号），断开重连也会触发</summary>
        public event Action<long> RoomConnected;

        /// <summary>当前连着的真实房间号（未连接为 0）</summary>
        public long ConnectedRoomId => _connectedRoomId;

        private long _connectedRoomId;
        public event Action<OnlineSnapshot> ViewersUpdated;

        /// <summary>最近一次已知的在线人数（0 表示未知）</summary>
        public int LastOnlineCount { get; private set; }

        /// <summary>直播状态变化（来自弹幕推送，实时）</summary>
        public event Action<bool> LiveStatusChanged;

        /// <summary>
        /// 当前是否在直播。
        ///
        /// 来源：B 站弹幕推送里的 LIVE 消息。
        /// 注意这个是「直播间状态」，不是「OBS 有没有在推流」——
        /// 两者不等价（开了播但 OBS 没推，也是 live）。
        /// 弹幕页顶栏那个状态条就是读这个。
        /// </summary>
        public bool IsLive { get; private set; }
        private int _liveStateGeneration;

        /// <summary>
        /// 本地已确认下播（StopAllAsync 成功）时清掉会话级直播状态并通知订阅者。
        /// 否则下次进入推流页会凭缓存的 IsLive=true 又把看门狗 ExpectLive 置回 true。
        /// </summary>
        public void MarkLiveStopped()
        {
            _liveStateGeneration++;   // 让在途 RefreshLiveStatusAsync 的旧 live=true 响应作废
            if (!IsLive) return;
            IsLive = false;
            try { LiveStatusChanged?.Invoke(false); } catch (Exception ex) { Log.Ignore("Session", "广播下播状态", ex); }
        }

        /// <summary>
        /// 主动查一次直播间的真实开播状态。
        ///
        /// 弹幕 WS 只在状态「变化」时推送，连上时如果已经开播就收不到。
        /// 连上房间后调这个做一次校准。
        /// </summary>
        public async System.Threading.Tasks.Task RefreshLiveStatusAsync(long roomId)
        {
            if (roomId <= 0) return;

            try
            {
                int gen = _liveStateGeneration;
                var info = await _api.GetRoomInfoAsync(roomId);
                // ⚠ 请求失败时 GetRoomInfoAsync 返回的对象 LiveStatus 也是默认 0；
                //   必须看 Success，否则会把“查询失败”当“未开播”，误停直播状态/看门狗。
                if (info == null || !info.Success) return;
                if (gen != _liveStateGeneration) return;   // 期间本地已下播：旧响应不能把状态改回直播中

                bool live = info.IsLive;

                if (live != IsLive)
                {
                    Log.Info("Session", $"主动查询到直播状态: {(live ? "开播中" : "未开播")}（校准）");
                    IsLive = live;
                    LiveStatusChanged?.Invoke(live);
                }
                else
                {
                    Log.Info("Session", $"主动查询直播状态: {(live ? "开播中" : "未开播")}（与当前一致）");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Session", "主动查询直播状态失败: " + ex.Message);
            }
        }

        public LiveSession(ConfigService config)
        {
            _config = config ?? throw new ArgumentNullException(nameof(config));
            _player = new AudioPlayer();
            _api = new BiliApi();
            _writer = new LiveWriter(_api);
            _stream = new StreamService(_api);
            _viewers = new ViewerService(_api);
            GoLive = new GoLiveService(_stream)
            {
                ShouldAutoRecord = () => Config?.AutoRecordWithStream == true
            };
            Watchdog = new StreamWatchdog(GoLive);
        }

        /// <summary>一键开播（开播 + 写码 + 让 OBS 推流）</summary>
        public GoLiveService GoLive { get; }

        /// <summary>推流看门狗（状态监控 + 断线自动重连）</summary>
        public StreamWatchdog Watchdog { get; }

        // ── 登录 ────────────────────────────────

        public async Task<bool> TryRestoreLoginAsync()
        {
            var login = new LoginService().Load();
            if (login == null) return false;

            // 先把本地保存的 UID/昵称一起装进 API：
            //  - 校验成功时 VerifyLoginAsync 会用服务器数据覆盖；
            //  - 校验遇到网络异常时还能维持已登录状态，不能当成“掉登录”。
            _api.SetAuth(login.SessData, login.BiliJct, login.Uid, login.UserName);
            bool ok = await _api.VerifyLoginAsync();
            if (!ok)
            {
                // 校验期间用户已登出/换了新账号：别动当前登录态，返回它此刻真实的登录状态
                if (_api.LastVerifyStale) return _api.IsLoggedIn;
                if (_api.LastVerifyError != null && login.Uid > 0)
                {
                    // ⚠ 网络/TLS 异常 ≠ 登录态失效。之前这里直接 return false，
                    //   19:59 一次 SSL 握手失败把用户踢回了扫码登录页。
                    Log.Warn("Session", "登录校验遇到网络异常，先用本地保存的登录态继续运行");
                    // 再确认一次没有被用户改过登录态，才恢复旧快照
                    if (!string.Equals(_api.SESSDATA, login.SessData)) return _api.IsLoggedIn;
                    _api.SetAuth(login.SessData, login.BiliJct, login.Uid, login.UserName);
                    StartLoginRecheck();
                    return true;
                }

                // 服务器明确返回未登录/凭据失效：清掉内存里的登录状态（本地凭据保留，重新扫码后可覆盖）
                Log.Warn("Session", "本地登录态已失效");
                _api.SetAuth("", "");
                return false;
            }

            _config.Current.LastUserName = _api.UserName;
            _config.Save();
            return true;
        }

        private int _loginRechecking;

        /// <summary>
        /// 网络异常时先用本地登录态启动了，过一会儿在后台复验：
        ///  - 网络恢复了且登录有效 → 补记用户名即可；
        ///  - 服务器明确说已失效 → 清掉内存登录态并通知 UI 回登录页；
        ///  - 仍是网络异常 → 继续用本地登录态（不误踢）。
        /// </summary>
        private void StartLoginRecheck()
        {
            if (Interlocked.Exchange(ref _loginRechecking, 1) == 1) return;
            _ = RecheckLoginAfterNetworkErrorAsync();
        }

        private async Task RecheckLoginAfterNetworkErrorAsync()
        {
            try
            {
                int[] delays = { 5, 10, 20 };
                foreach (int seconds in delays)
                {
                    string authSnapshot = _api.SESSDATA;
                    await Task.Delay(TimeSpan.FromSeconds(seconds));
                    if (_disposed || !_api.IsLoggedIn ||
                        !string.Equals(authSnapshot, _api.SESSDATA)) return;   // 已释放 / 退出 / 切了账号

                    bool ok = await _api.VerifyLoginAsync();
                    if (_disposed) return;
                    if (_api.LastVerifyStale ||
                        !string.Equals(authSnapshot, _api.SESSDATA)) return;   // 期间换了登录态，结果作废
                    if (ok)
                    {
                        _config.Current.LastUserName = _api.UserName;
                        _config.Save();
                        Log.Info("Session", "后台复验：登录态有效");
                        return;
                    }

                    if (_api.LastVerifyError == null)
                    {
                        // 服务器明确返回未登录：这次是真的失效了
                        _api.SetAuth("", "");
                        Log.Warn("Session", "后台复验确认登录态已失效，切回登录页");
                        try { LoginExpired?.Invoke(); } catch { }
                        return;
                    }
                }
                Log.Warn("Session", "后台复验仍遇网络异常，继续使用本地登录态");
            }
            catch (Exception ex) { Log.Ignore("Session", "后台复验登录态异常", ex); }
            finally { Interlocked.Exchange(ref _loginRechecking, 0); }
        }

        public void ApplyLogin(string sessData, string biliJct, string userName = "", long uid = 0)
        {
            // ⚠ 扫码成功后必须把 UID 一起写进 BiliApi。
            //   原来这里只 SetAuth(会话, csrf)，_uid 仍是 0 → IsLoggedIn 一直是 false：
            //   自动初始化不跑、弹幕按匿名身份连、弹幕发送 CanWrite 为 false，
            //   必须退出程序重新校验登录才正常（用户反馈过的“扫码后获取东西特别慢”）。
            _api.SetAuth(sessData, biliJct, uid, userName ?? "");
            if (!string.IsNullOrEmpty(userName)) _config.Current.LastUserName = userName;
            _config.Save();
        }

        public void Logout()
        {
            _connectGeneration++;
            new LoginService().Clear();
            _api.SetAuth("", "");
            _config.Current.LastUserName = "";
            _config.Save();
            Log.Info("Session", "已退出登录");
        }

        // ── 弹幕 ────────────────────────────────

        private int _connecting;   // 防重入：0=空闲 1=正在连接
        private int _connectGeneration;

        /// <summary>
        /// 连接弹幕服务器。
        /// force=false 时如果已经连着同一房间会直接跳过（自动流程用）；
        /// force=true 时强制断开重连（用户手动点「连接」按钮用）。
        /// </summary>
        public async Task<bool> ConnectAsync(string roomId = null, bool force = false)
        {
            roomId ??= _config.Current.RoomId;
            if (string.IsNullOrWhiteSpace(roomId))
            {
                Log.Warn("Session", "没有房间号");
                return false;
            }

            // 已经连着同一个房间 → 直接返回，不要重复建连接
            // （但用户手动点按钮时 force=true，要真的重连）
            if (!force && IsConnected && _connectedRoom == roomId)
            {
                Log.Info("Session", $"已经连接到房间 {roomId}，跳过重复连接");
                return true;
            }

            // 防止并发调用（多个入口同时连 → 会建出多条 WebSocket，弹幕就会重复）
            if (System.Threading.Interlocked.CompareExchange(ref _connecting, 1, 0) != 0)
            {
                Log.Warn("Session", "已有连接正在进行，跳过重复请求");
                return IsConnected;
            }

            int gen = 0;
            try
            {
                // 这次连接的代次：Disconnect/Logout 会自增，旧代次在 await 返回后必须立刻退出
                gen = ++_connectGeneration;
                // 连别的房间前先把旧连接关掉
                if (_danmaku != null)
                {
                    Log.Info("Session", "关闭已有弹幕连接，准备重连");
                    try { _danmaku.Stop(); _danmaku.Dispose(); } catch { }
                    _danmaku = null;
                }

                _autoReconnect = true;
                _reconnectAttempts = 0;

                // 发弹幕要用真实房间号
                var (realRoom, _) = await _api.GetRealRoomAsync(roomId);
                if (gen != _connectGeneration) { Log.Info("Session", "连接请求已被登出/断开取消"); return false; }
                _config.Current.RoomId = roomId;
                _config.Save();
                _writer.SetRoom(realRoom);
                _connectedRoom = roomId;

                var client = new DanmakuClient(_api);
                client.JsonReceived += OnJson;
                client.ConnectionChanged += (ok, msg) =>
                {
                    if (gen != _connectGeneration) return;   // 登出/断开后旧连接的回调不算数
                    ConnectionChanged?.Invoke(ok, msg);
                    if (ok)
                    {
                        _config.Save();

                        // 首次连上时通知插件（断线重连也会再触发）
                        _connectedRoomId = realRoom;
                        _autoReconnect = true;   // 连上了，恢复自动重连
                        _reconnectAttempts = 0;
                        try { RoomConnected?.Invoke(realRoom); }
                        catch (Exception ex) { Log.Error("Session", "通知插件连上房间失败", ex); }

                        // ⚠ 主动查一次真实直播状态。
                        //
                        //   弹幕 WS 只在「状态发生变化」时推 LIVE 消息。
                        //   如果直播间已经开播、而我们是开播之后才连上的，
                        //   就永远收不到那条推送 —— IsLive 会一直停在 false，
                        //   界面上一直显示「未开播」（用户踩过）。
                        //
                        //   所以连上之后立刻查一次 room_info 的 live_status。
                        _ = RefreshLiveStatusAsync(realRoom);
                    }
                    else
                    {
                        _connectedRoomId = 0;

                        // 意外断开 → 自动重连（B 站会把长时间没互动的连接踢掉）
                        ScheduleReconnect(roomId);
                    }
                };

                _danmaku = client;
                await client.StartAsync(roomId);
                if (gen != _connectGeneration)
                {
                    Log.Info("Session", "连接在启动期间已被取消，丢弃刚建立的连接");
                    try { client.Stop(); client.Dispose(); } catch { }
                    if (ReferenceEquals(_danmaku, client)) _danmaku = null;
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                if (_disposed || gen != _connectGeneration) return false;   // 登出/断开引起的 Dispose 异常不算连接失败
                Log.Error("Session", "连接失败", ex);
                ConnectionChanged?.Invoke(false, ex.Message);
                return false;
            }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _connecting, 0);
            }
        }

        public void Disconnect()
        {
            _connectGeneration++;   // 使在途 ConnectAsync 的 await 返回后失效
            // 主动断开时不自动重连
            _autoReconnect = false;
            try { _reconnectCts?.Cancel(); } catch { }
            _reconnectCts = null;

            _danmaku?.Stop();
            _danmaku?.Dispose();
            _danmaku = null;
            _connectedRoom = "";
            _connectedRoomId = 0;
            Log.Info("Session", "已断开弹幕连接");
        }

        // ── 断线自动重连 ──────────────────────────

        private bool _autoReconnect = true;
        private CancellationTokenSource _reconnectCts;
        private int _reconnectAttempts;

        /// <summary>
        /// 意外断开后自动重连。
        /// B 站会不定期踢掉连接（尤其长时间没弹幕时），
        /// 不重连的话界面就一直卡在「未连接」。
        /// </summary>
        private void ScheduleReconnect(string roomId)
        {
            if (!_autoReconnect) return;
            if (string.IsNullOrWhiteSpace(roomId)) return;

            // 已经有重连任务在跑就不再叠加
            if (_reconnectCts != null && !_reconnectCts.IsCancellationRequested) return;

            _reconnectCts = new CancellationTokenSource();
            var ct = _reconnectCts.Token;

            _ = Task.Run(async () =>
            {
                // 指数退避：2, 4, 8, 16, 最多 30 秒
                while (!ct.IsCancellationRequested)
                {
                    _reconnectAttempts++;
                    int delay = Math.Min(30, (int)Math.Pow(2, Math.Min(5, _reconnectAttempts)));

                    Log.Info("Session", $"{delay} 秒后尝试第 {_reconnectAttempts} 次重连弹幕");

                    try { await Task.Delay(TimeSpan.FromSeconds(delay), ct); }
                    catch (OperationCanceledException) { return; }

                    if (ct.IsCancellationRequested) return;
                    if (IsConnected) return;

                    try
                    {
                        bool ok = await ConnectAsync(roomId);
                        if (ok)
                        {
                            Log.Info("Session", $"弹幕重连成功（第 {_reconnectAttempts} 次）");
                            _reconnectAttempts = 0;
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Session", "重连异常: " + ex.Message);
                    }

                    // 连续失败 8 次就别再试了，免得一直刷
                    if (_reconnectAttempts >= 8)
                    {
                        Log.Warn("Session", "弹幕重连多次失败，停止自动重连");
                        return;
                    }
                }
            });
        }

        private void OnJson(string json)
        {
            RawJsonReceived?.Invoke(json);

            // 统计收到的 cmd 类型，排查「某种消息收不到」用
            TrackCmd(json);

            // ⚠ 最先检查「警告 / 封禁」—— 这是直播事故，优先级高于一切。
            //   放在最前面是因为这两类消息一旦出现就该立刻通知，
            //   哪怕下面的普通解析失败也不能漏掉。
            CheckLiveAlert(json);

            var parsed = MessageParser.Parse(json);
            if (parsed == null)
            {
                // 进房相关但没解析出来 → 记原始数据，便于排查
                if (json.Contains("INTERACT_WORD") || json.Contains("ENTRY_EFFECT"))
                {
                    string head = json.Length > 400 ? json.Substring(0, 400) : json;
                    Log.Warn("Parser", "进房消息解析失败，原始数据: " + head);
                }
                return;
            }

            // 插件通过各自的 PluginContext 订阅，这里只抛宿主事件
            if (parsed.Danmaku != null) DanmakuReceived?.Invoke(parsed.Danmaku);
            else if (parsed.Gifts != null && parsed.Gifts.Count > 0)
            {
                // SEND_GIFT_V2 一条消息可带多个 GiftItem（盲盒/批量）；逐个抛给界面/TTS/统计。
                foreach (var gift in parsed.Gifts) GiftReceived?.Invoke(gift);
            }
            else if (parsed.Gift != null) GiftReceived?.Invoke(parsed.Gift);
            else if (parsed.Guard != null) GuardReceived?.Invoke(parsed.Guard);
            else if (parsed.SuperChat != null) SuperChatReceived?.Invoke(parsed.SuperChat);
            if (parsed.Enter != null)
            {
                // ⚠ 一次进房 B 站会推两条消息：
                //     INTERACT_WORD_V2（互动消息）
                //     ENTRY_EFFECT（进房特效，数据更全）
                //   两条都会进这里，不去重的话同一个人的进房消息会显示两遍。
                //
                //   去重策略：同一个 uid 在 3 秒内只认一次。
                //   用时间窗而不是永久记录 —— 用户真的退出再进来还是要播报的。
                bool isDuplicate = false;
                try
                {
                    long uid = parsed.Enter.UserId;
                    if (uid > 0)
                    {
                        var now = DateTime.Now;
                        if (_recentEnters.TryGetValue(uid, out var last) &&
                            (now - last).TotalSeconds < 3)
                        {
                            isDuplicate = true;
                        }
                        else
                        {
                            _recentEnters[uid] = now;

                            // 顺手清理过期记录，避免字典无限增长
                            if (_recentEnters.Count > 200)
                            {
                                var now2 = DateTime.Now;
                                var expired = new System.Collections.Generic.List<long>();
                                foreach (var kv in _recentEnters)
                                {
                                    if ((now2 - kv.Value).TotalSeconds > 30)
                                        expired.Add(kv.Key);
                                }
                                foreach (var k in expired) _recentEnters.Remove(k);
                            }
                        }
                    }
                }
                catch (Exception ex) { Log.Ignore("Session", "忽略的异常", ex); }

                if (isDuplicate)
                {
                    // 重复的直接跳过，不写日志（消息密集时日志本身就是负担）
                }
                else
                {
                    EnterReceived?.Invoke(parsed.Enter);
                }
            }

            if (parsed.WatchedChanged)
            {
                // 人数变了 = 有人进来或走了，通知插件去拉一次名单
                WatchedChanged?.Invoke();
            }

            if (parsed.OnlineRank != null)
            {
                // 在线榜 = 网页「房间观众」的实时快照，整表替换
                OnlineRankUpdated?.Invoke(parsed.OnlineRank);
            }

            if (parsed.LiveStatusChanged.HasValue)
            {
                Log.Info("Session", parsed.LiveStatusChanged.Value ? "收到开播信号" : "收到下播信号");

                // 新的一次开播周期：允许下一次封禁/切断再次触发应急停推流与通知。
                // 之前 _blockNotified 整个进程只置 true 不复位，第二次封禁就完全被吞掉了。
                if (parsed.LiveStatusChanged.Value) _blockNotified = false;

                // 先更新状态，再通知订阅者 ——
                // 订阅者拿到事件后可能会读 IsLive，读了得是新值。
                IsLive = parsed.LiveStatusChanged.Value;

                LiveStatusChanged?.Invoke(parsed.LiveStatusChanged.Value);
            }
        }

        // ── 直播事故告警 ────────────────────────

        /// <summary>警告去重：同一条内容 30 秒内只通知一次，避免刷屏</summary>
        private readonly System.Collections.Generic.Dictionary<string, DateTime> _recentAlerts = new();

        /// <summary>已经报过封禁就不再重复报</summary>
        private bool _blockNotified;

        /// <summary>
        /// 检查这条消息是不是「超管警告」或「直播间封禁」，是就发系统通知。
        ///
        /// 这两件事的意义：
        ///   · 警告：还有救，赶紧改内容
        ///   · 封禁/切断：推流已经没意义了，继续推是白费电
        ///
        /// 通知走托盘气泡，不弹窗、不抢焦点 —— 用户可能在玩游戏。
        /// </summary>
        private void CheckLiveAlert(string json)
        {
            try
            {
                var (warn, block) = LiveAlertParser.Detect(json);

                if (warn != null)
                {
                    string key = "w:" + warn.Text;
                    var now = DateTime.Now;

                    // 30 秒内同样内容不重复报
                    if (_recentAlerts.TryGetValue(key, out var last) &&
                        (now - last).TotalSeconds < 30)
                        return;

                    _recentAlerts[key] = now;

                    // 清理过期记录，别让字典无限长
                    if (_recentAlerts.Count > 50)
                    {
                        var dead = new System.Collections.Generic.List<string>();
                        foreach (var kv in _recentAlerts)
                            if ((now - kv.Value).TotalSeconds > 300) dead.Add(kv.Key);
                        foreach (var k in dead) _recentAlerts.Remove(k);
                    }

                    string rawPreview = json.Length > 400 ? json.Substring(0, 400) + "…" : json;
                    Log.Warn("Alert", $"收到违规/超管告警 [{warn.Cmd}]: {warn.Text}" +
                        (string.IsNullOrEmpty(warn.Detail) ? "" : " / " + warn.Detail) +
                        $" | raw={rawPreview}");

                    LiveWarning?.Invoke(warn);
                }

                if (block != null && !_blockNotified)
                {
                    _blockNotified = true;

                    string rawPreview = json.Length > 400 ? json.Substring(0, 400) + "…" : json;
                    Log.Error("Alert", $"直播间{(block.Kind == "cut" ? "被切断" : "被封禁")} [{block.Cmd}]: {block.Reason}" +
                        (string.IsNullOrEmpty(block.LockSummary) ? "" : " | " + block.LockSummary) +
                        $" | raw={rawPreview}");

                    LiveBlocked?.Invoke(block);
                }
            }
            catch (Exception ex)
            {
                Log.Ignore("Alert", "检查直播事故消息", ex);
            }
        }

        // ── 插件 ────────────────────────────────

        // cmd 统计（只在内存里，每分钟落一次日志）
        private readonly System.Collections.Generic.Dictionary<string, int> _cmdStats = new();
        private DateTime _lastCmdReport = DateTime.MinValue;

        private void TrackCmd(string json)
        {
            try
            {
                int i = json.IndexOf("\"cmd\"", StringComparison.Ordinal);
                if (i < 0) return;

                int q1 = json.IndexOf('"', i + 5);
                if (q1 < 0) return;
                int q2 = json.IndexOf('"', q1 + 1);
                if (q2 < 0) return;

                string cmd = json.Substring(q1 + 1, q2 - q1 - 1);
                int colon = cmd.IndexOf(':');
                if (colon > 0) cmd = cmd.Substring(0, colon);

                lock (_cmdStats)
                {
                    _cmdStats.TryGetValue(cmd, out int n);
                    _cmdStats[cmd] = n + 1;

                    if ((DateTime.Now - _lastCmdReport).TotalSeconds >= 60)
                    {
                        _lastCmdReport = DateTime.Now;
                        var sb = new System.Text.StringBuilder("收到的消息类型: ");
                        foreach (var kv in _cmdStats)
                            sb.Append($"{kv.Key}={kv.Value} ");
                        Log.Info("Session", sb.ToString());
                        _cmdStats.Clear();
                    }
                }
            }
            catch (Exception ex) { Log.Ignore("Session", "忽略的异常", ex); }
        }
        public void LoadPlugins()
        {
            // 重新扫描时先卸载旧 host，退订旧 PluginContext 的转发事件，
            // 否则会叠加：重复的弹幕朗读/统计/窗口回调。
            try { _plugins?.UnloadAll(); } catch { }
            _plugins = new PluginHost(id => new PluginContext(id, this))
            {
                ConfigService = _config      // 让启用状态能落盘
            };
            _plugins.LoadAll();
            _plugins.InitializeAll();

            // 按上次保存的状态恢复「停用」的插件。
            // 必须在 InitializeAll 之后：初始化时插件还没被暂停，
            // 该拿到的配置都已经拿到了；之后再暂停才不影响它内部逻辑。
            _plugins.RestoreEnabledStates();
        }

        // ── 观众列表轮询 ────────────────────────

        public void StartViewerPolling(long roomId)
        {
            StopViewerPolling();
            _viewerCts = new CancellationTokenSource();
            var ct = _viewerCts.Token;

            _ = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        // 全屏时暂停（用户看不到，省请求）
                        bool skip = _config.Current.PauseViewersOnFullscreen && FullscreenDetector.IsFullscreen();

                        if (!skip)
                        {
                            var snap = await _viewers.FetchAsync(roomId);
                            if (!ct.IsCancellationRequested)
                            {
                                LastOnlineCount = snap.OnlineNum;
                                ViewersUpdated?.Invoke(snap);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Session", "轮询观众失败: " + ex.Message);
                    }

                    try { await Task.Delay(TimeSpan.FromSeconds(_config.Current.ViewerRefreshSeconds), ct); }
                    catch (OperationCanceledException) { break; }
                }
            }, ct);
        }

        public void StopViewerPolling()
        {
            try { _viewerCts?.Cancel(); } catch { }
            _viewerCts = null;
        }

        // ── 生命周期 ────────────────────────────

        public void Dispose()
        {
            _disposed = true;
            try { Watchdog.ExpectLive = false; Watchdog.Stop(); } catch { }
            try { GoLive?.Dispose(); } catch { }
            StopViewerPolling();
            Disconnect();
            _plugins?.UnloadAll();
            _player?.Dispose();
            _api?.Dispose();
        }
    }
}

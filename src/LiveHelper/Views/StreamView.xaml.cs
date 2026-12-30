using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using LiveHelper.Core;
using Microsoft.Win32;

namespace LiveHelper.Views
{
    public partial class StreamView : UserControl
    {
        private List<LiveArea> _areas;
        private List<AreaItem> _allAreaItems = new();
        private System.Windows.Threading.DispatcherTimer _statusTimer;
        private DateTime? _liveStartTime;
        private bool _subscribedLiveStatus;
        private AreaItem _selectedArea;

        /// <summary>
        /// 房间当前的分区 id（从房间信息拿到）。
        /// 分区列表还没加载完时先存着，加载完再自动选中 ——
        /// 否则启动那一刻列表是空的，永远选不上。
        /// </summary>
        private int _pendingAreaId;
        private byte[] _coverBytes;
        private string _uploadedCoverUrl;
        private long _roomId;
        private bool _busy;

        public StreamView()
        {
            InitializeComponent();

            // 占位提示按初始内容决定显隐
            AreaPlaceholder.Visibility = string.IsNullOrEmpty(AreaSearchBox.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;

            // 弹层 StaysOpen=true（否则刚展开就被系统关掉），
            // 所以点页面其他任何地方时手动关。
            PreviewMouseDown += (s, e) =>
            {
                if (!AreaPopup.IsOpen) return;

                // 点在弹层内部 → 交给列表处理
                if (AreaPopup.Child is System.Windows.FrameworkElement popChild)
                {
                    var pos = e.GetPosition(popChild);
                    if (pos.X >= 0 && pos.Y >= 0 &&
                        pos.X <= popChild.ActualWidth && pos.Y <= popChild.ActualHeight)
                        return;
                }

                // 点在输入框自己身上 → 也别关
                var boxPos = e.GetPosition(AreaSearchBox);
                if (boxPos.X >= 0 && boxPos.Y >= 0 &&
                    boxPos.X <= AreaSearchBox.ActualWidth &&
                    boxPos.Y <= AreaSearchBox.ActualHeight)
                    return;

                AreaPopup.IsOpen = false;
            };
        }

        private void AreaPopup_Opened(object sender, EventArgs e)
        {
            // 展开后把焦点留在输入框，方便直接打字搜索
            AreaSearchBox.Focus();
        }

        private bool _autoLoaded;
        private bool _autoInitInProgress;
        private int _autoInitGeneration;
        private int _liveStateGeneration;
        private DateTime _lastLiveSyncUtc = DateTime.MinValue;

        /// <summary>登出/重新登录时调用：下一次进入推流页重新跑完整的自动初始化。</summary>
        public void ResetAutoInit()
        {
            _autoInitGeneration++;
            _autoLoaded = false;
            _autoInitRetries = 0;
            _autoInitInProgress = false;
            _autoInitRetryScheduled = false;

            // ⚠ 换账号/登出：清掉上一个账号派生出来的房间/推流码/标题等 UI，
            //   否则新账号会沿用旧账号的 RoomIdBox（非空且 _roomId>0 会跳过 FillOwnRoom）、
            //   旧 CodeBox（非空会跳过取流码）→ 操作的是旧账号直播间。
            _liveStateGeneration++;
            _isLive = false;
            _liveStartTime = null;
            _roomId = 0;
            _selectedArea = null;
            _pendingAreaId = 0;
            RoomIdBox.Text = "";
            AddressBox.Text = "";
            _rawStreamCode = "";
            _showStreamCode = false;
            ApplyStreamCodeDisplay();
            TitleBox.Text = "";
            try { if (CoverPreview != null) CoverPreview.Source = null; } catch { }
            _coverBytes = null;
            _uploadedCoverUrl = null;
            try { MainWindow.Instance?.Session?.MarkLiveStopped(); } catch { }
        }

        private void KeyExpandToggle_Checked(object sender, RoutedEventArgs e)
        {
            Services.UiMotion.RevealExpand(CredDetailCard, offsetY: -8, ms: 200);
        }

        public void OnEnter()
        {
            Services.UiMotion.StaggerIn(new UIElement[] { HeroStageCard, LeftConfigCol, RightControlCol },
                offsetY: 10, ms: 220, stepDelayMs: 48);
            RefreshPresetBox();
            var mw = MainWindow.Instance;
            if (mw == null) return;

            if (string.IsNullOrEmpty(RoomIdBox.Text))
                RoomIdBox.Text = mw.Session.Config.RoomId ?? "";

            // ⚠ 加载失败时 GetAreasAsync 会返回空列表（不是 null）。
            //   只看 null 的话，一次网络异常后分区列表永远是 0 个，要重启才恢复。
            if (_areas == null || _areas.Count == 0) _ = LoadAreasAsync();

            SubscribeLiveStatus();
            SubscribeWatchdog();
            SubscribeObsStatus();
            StartStatusPolling();
            _ = RefreshObsScenesAsync();

            // 控制台模式：开播按钮直接禁用，避免误点
            ApplyConsoleModeUi(mw);

            // 进页面时按真实直播状态刷新一次按钮文字
            UpdateLiveLabelText();

            // ⚠ 不要无条件把推流监控停掉。
            //
            //   原来这里是「if (!_isLive) 就 Stop()」——
            //   _isLive 只是内存标记，切页签再回来就丢了，
            //   结果正在推流时切一下页面，监控就被停、按钮变回「开播」，
            //   用户会以为推流断了，反复点开播反而真的打断推流。
            //
            //   现在按「真实状态」判断：
            //     · 监控本来就在跑 → 不动它
            //     · 直播间确实在播 → 恢复监控
            //     · 确实没在播 → 才收起状态卡片
            bool realLive = mw.Session?.IsLive == true;
            var wd0 = mw.Session?.Watchdog;

            if (realLive)
            {
                // 直播间在播：确保监控是活的（哪怕用户从没在本机点过开播，
                // 比如另一台电脑在推、或者本程序重启过）
                if (wd0 != null)
                {
                    wd0.ExpectLive = true;
                    if (!wd0.Running) wd0.Start();
                }

                _isLive = true;

                SetLiveButtonState(true);
            }
            else if (wd0 != null && !wd0.Running)
            {
                // 确实没在播，且监控没在跑 —— 保持收起

                SetLiveButtonState(false);
            }

            // 首次进入跑完整初始化（它内部会连接）；之后每次进入只补连接
            if (!_autoLoaded && mw.Session.IsLoggedIn)
            {
                _autoLoaded = true;
                _ = AutoInitAsync();

                // 首次进入也要校准一次：程序重启后如果直播间还在播
                //（比如另一台设备在推、或者本程序刚重启），
                // 不能等到用户点开播才启动监控 —— 那样状态条永远不出现。
                _ = SyncLiveStateAsync();
            }
            else
            {
                // 不是第一次进来 → 只确保弹幕连着、校准状态。
                // ⚠ 首次 AutoInitAsync 还在跑时别抢 Connect：ConnectAsync 的并发保护
                //   会直接返回 IsConnected(false)，EnsureConnectedAsync 会短暂误报“连接失败”。
                if (!_autoInitInProgress)
                {
                    _ = EnsureConnectedAsync();
                    _ = SyncLiveStateAsync();
                }
            }
        }

        /// <summary>
        /// 主动查一次直播间的真实开播状态，并同步界面。
        ///
        /// 用途：切回推流页时校准按钮 —— 不能只靠内存里的 _isLive，
        /// 那玩意儿切页签就丢了，也不反映「别的设备在播」这种情况。
        /// </summary>
        private async Task SyncLiveStateAsync()
        {
            int gen = _liveStateGeneration;
            try
            {
                // 用户快速来回切页签时 OnEnter 每次都发一次 room_info；5 秒内只校准一次。
                // 之后每 10 秒的 _statusTimer 仍会持续刷新，不影响状态及时性。
                if ((DateTime.UtcNow - _lastLiveSyncUtc).TotalMilliseconds < 5000) return;
                _lastLiveSyncUtc = DateTime.UtcNow;
                var mw = MainWindow.Instance;
                if (mw?.Session == null) return;

                // _roomId 可能是 0（首次进入还没初始化完），用配置里的房间号兜底
                long room = _roomId;
                if (room <= 0)
                {
                    var cfg = mw.Session.Config?.RoomId;
                    if (!string.IsNullOrWhiteSpace(cfg) &&
                        long.TryParse(cfg.Trim(), out long parsed) && parsed > 0)
                        room = parsed;
                }
                if (room <= 0) return;

                // 用 room（已含兜底值），不能传 _roomId —— 首次进入时它还是 0
                await mw.Session.RefreshLiveStatusAsync(room);
                if (gen != _liveStateGeneration) return;   // 请求期间用户已点下播：旧结果丢弃

                bool realLive = mw.Session.IsLive;

                if (realLive)
                {
                    // 校准后确实在播：保持「关闭直播」+ 监控跑着
                    _isLive = true;

                    var wd = mw.Session.Watchdog;
                    if (wd != null)
                    {
                        wd.ExpectLive = true;
                        if (!wd.Running) wd.Start();
                    }

                    SetLiveButtonState(true);
                }
                else if (!_isLive)
                {
                    // 确实没播，而且用户也没在本机点过开播

                    SetLiveButtonState(false);
                }

                UpdateLiveLabelText();
            }
            catch (Exception ex)
            {
                Log.Ignore("UI", "校准直播状态", ex);
            }
        }

        /// <summary>
        /// 确保弹幕连接是活的。每次进推流页都会调，
        /// 已经连着就不动，断了就自动重连。
        ///
        /// 这样不管是刚启动、闪退重开、还是断过线，
        /// 进页面都能自动接上，弹幕页不会“没连接到直播间”。
        /// </summary>
        private async Task EnsureConnectedAsync()
        {
            var mw = MainWindow.Instance;
            if (mw == null || !mw.Session.IsLoggedIn) return;

            // 已经连着就不用管（顺手清掉可能残留的旧失败红字）
            if (mw.Session.IsConnected)
            {
                if (StatusLabel?.Text != null && StatusLabel.Text.Contains("连接失败"))
                    SetStatus($"已连接房间 {mw.Session.ConnectedRoomId}", false);
                return;
            }

            string room = RoomIdBox.Text?.Trim();
            if (string.IsNullOrEmpty(room))
                room = mw.Session.Config.RoomId;

            if (string.IsNullOrWhiteSpace(room))
                return;

            try
            {
                Log.Info("UI", $"弹幕未连接，自动连接房间 {room}");
                SetStatus("正在连接弹幕…");

                var (realRoom, _) = await mw.Session.Api.GetRealRoomAsync(room);
                if (realRoom > 0) _roomId = realRoom;

                bool ok = await mw.Session.ConnectAsync(room);
                if (ok || mw.Session.IsConnected)
                {
                    if (ok) mw.Session.StartViewerPolling(realRoom);
                    SetStatus($"已连接房间 {(realRoom > 0 ? realRoom : mw.Session.ConnectedRoomId)}", false);
                    Log.Info("UI", "弹幕自动连接成功");
                }
                else
                {
                    SetStatus("弹幕连接失败，可以点「连接」重试", true);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "自动连接弹幕失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 登录后自动完成：填房间号 → 连接 → 拉取标题/分区/封面。
        /// </summary>
        private async Task AutoInitAsync()
        {
            var mw = MainWindow.Instance;
            if (mw == null) { _autoLoaded = false; return; }
            int gen = _autoInitGeneration;
            _autoInitInProgress = true;

            bool completed = false;
            try
            {
                SetStatus("正在初始化直播间…");

                // 分区列表与房间号互不依赖：第一时间后台并行拉取，不再阻塞标题和封面显示
                Task areasTask = (_areas == null || _areas.Count == 0)
                    ? LoadAreasAsync()
                    : Task.CompletedTask;

                // 1) 拿到自己的房间号
                if (string.IsNullOrWhiteSpace(RoomIdBox.Text) || _roomId <= 0)
                {
                    await FillOwnRoomAsync(gen);
                    if (gen != _autoInitGeneration) return;
                }

                string room = RoomIdBox.Text?.Trim();
                if (string.IsNullOrEmpty(room))
                {
                    SetStatus("未找到你的直播间，请手动填写房间号", true);
                    _autoLoaded = false;
                    return;
                }

                // 2) 查真实房间号 → 立刻拉取标题/封面并上屏（不等分区列表下完）
                var (realRoom, _) = await mw.Session.Api.GetRealRoomAsync(room);
                if (gen != _autoInitGeneration) return;
                _roomId = realRoom;

                var infoTask = mw.Session.Api.GetRoomInfoAsync(realRoom);
                var lockTask = mw.Session.Api.GetRoomLockStatusAsync(realRoom);
                // 3) 弹幕连接与推流码获取互不依赖，和房间信息一起并行跑
                Task<bool> connectTask = !mw.Session.IsConnected
                    ? mw.Session.ConnectAsync(room)
                    : Task.FromResult(false);
                Task<bool> keyTask = FetchStreamKeyAsync(false, gen);

                var info = await infoTask;
                var lockInfo = await lockTask;
                if (gen != _autoInitGeneration) return;

                if (lockInfo != null && lockInfo.IsLocked)
                {
                    string summary = lockInfo.Summary;
                    mw.ShowBanBanner("直播间封禁中", $"房间 {realRoom} 当前处于封禁状态，封禁期间无法开播", lockInfo.UnlockTime);
                    SetStatus("直播间封禁中 · " + summary, true);
                }

                // 等分区列表就绪后再整体 ApplyRoomInfo（若已先下完则 0ms 等待）
                // 先把标题填上，让用户第一时间看到标题
                if (info != null && !string.IsNullOrEmpty(info.Title))
                    TitleBox.Text = info.Title;

                await areasTask;
                if (gen != _autoInitGeneration) return;
                ApplyRoomInfo(info);

                bool connectedNow = await connectTask;
                if (gen != _autoInitGeneration) return;
                if (connectedNow) mw.Session.StartViewerPolling(realRoom);

                await keyTask;
                if (gen != _autoInitGeneration) return;

                SetStatus($"已就绪：{info.Title}", false);
                Log.Info("UI", $"自动初始化完成: 房间={realRoom} 标题={info.Title}");
                completed = true;
                _autoInitRetries = 0;
            }
            catch (Exception ex)
            {
                if (gen != _autoInitGeneration) return;   // 已登出/换账号：旧任务失败别改新状态
                Log.Error("UI", "自动初始化失败", ex);
                SetStatus("初始化失败: " + ex.Message, true);
            }
            finally
            {
                if (gen == _autoInitGeneration)
                {
                    _autoInitInProgress = false;
                    if (!completed)
                    {
                        // 失败后允许重试：原来 _autoLoaded 已置 true，切回推流页只走
                        // EnsureConnected，不会重新初始化；网络恢复也得重启，像卡死一样。
                        _autoLoaded = false;
                        if (_autoInitRetries < 2)
                        {
                            _autoInitRetries++;
                            _ = ScheduleAutoInitRetryAsync();
                        }
                    }
                }
            }
        }

        private bool _autoInitRetryScheduled;
        private int _autoInitRetries;

        /// <summary>自动初始化失败（常见于网络抖动）后隔几秒自动重试，最多两次。</summary>
        private async Task ScheduleAutoInitRetryAsync()
        {
            if (_autoInitRetryScheduled) return;
            int gen = _autoInitGeneration;
            _autoInitRetryScheduled = true;
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(4));
                if (gen != _autoInitGeneration) return;
                var mw = MainWindow.Instance;
                if (!_autoLoaded && mw?.Session?.IsLoggedIn == true)
                {
                    _autoLoaded = true;
                    _ = AutoInitAsync();
                }
            }
            finally { if (gen == _autoInitGeneration) _autoInitRetryScheduled = false; }
        }

        /// <summary>把接口拿到的信息填进界面</summary>
        private void ApplyRoomInfo(BiliApi.RoomInfo info)
        {
            if (info == null) return;

            // 标题
            if (!string.IsNullOrEmpty(info.Title))
                TitleBox.Text = info.Title;

            // 分区：找到对应的子分区并选中
            if (info.AreaId > 0)
            {
                var match = _allAreaItems?.FirstOrDefault(a => a.Id == info.AreaId);

                if (match != null)
                {
                    SelectArea(match);
                }
                else
                {
                    // 分区列表还没加载好（或这张表里没有这个 id）：
                    // 先把「当前是什么分区」显示出来，等列表加载完再自动选中。
                    _pendingAreaId = info.AreaId;

                    string shown = string.IsNullOrEmpty(info.AreaName)
                        ? $"分区 id={info.AreaId}"
                        : (string.IsNullOrEmpty(info.ParentAreaName)
                            ? info.AreaName
                            : $"{info.ParentAreaName} / {info.AreaName}");

                    AreaSelectedLabel.Visibility = Visibility.Visible;
                    AreaSelectedLabel.Text = "当前：" + shown + "（列表加载后自动选中）";
                    AreaSelectedLabel.Foreground = (System.Windows.Media.Brush)FindResource("TextBrush");

                    Log.Info("UI", $"分区未在列表中匹配到: id={info.AreaId} ({shown})，等待列表加载");
                }
            }
            else
            {
                Log.Warn("UI", "房间信息里没有分区 id，无法自动选中分区");
            }

            // 封面预览（走本地直连 + 重试，避免 WPF UriSource 走系统代理导致偶发空白）
            if (!string.IsNullOrEmpty(info.UserCover))
            {
                _ = LoadCoverFromUrlAsync(info.UserCover);
            }

            // 开播状态
            UpdateLiveStatus(info);
        }

        private static readonly System.Net.Http.HttpClient CoverHttp = new System.Net.Http.HttpClient(
            new System.Net.Http.SocketsHttpHandler
            {
                UseProxy = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(5)
            }) { Timeout = TimeSpan.FromSeconds(10) };

        private async System.Threading.Tasks.Task LoadCoverFromUrlAsync(string url)
        {
            for (int attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    var bytes = await CoverHttp.GetByteArrayAsync(url).ConfigureAwait(false);
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = new MemoryStream(bytes);
                    bmp.EndInit();
                    bmp.Freeze();

                    await Dispatcher.InvokeAsync(() =>
                    {
                        CoverPreview.Source = bmp;
                        CoverHint.Visibility = Visibility.Collapsed;
                    });
                    return;
                }
                catch (Exception ex)
                {
                    if (attempt == 3)
                        Log.Warn("UI", "加载封面失败: " + ex.Message);
                    else
                        await System.Threading.Tasks.Task.Delay(350 * attempt).ConfigureAwait(false);
                }
            }
        }

        /// <summary>自动填入自己账号的直播间号</summary>
        private async Task FillOwnRoomAsync(int gen = -1)
        {
            var mw = MainWindow.Instance;
            if (mw == null || mw.Session.Uid <= 0) return;

            try
            {
                string json = await mw.Session.Api.GetStringAsync(
                    $"https://api.live.bilibili.com/room/v1/Room/getRoomInfoOld?mid={mw.Session.Uid}");
                if (gen >= 0 && gen != _autoInitGeneration) return;   // 旧账号任务：结果作废，不写控件/配置

                using var doc = System.Text.Json.JsonDocument.Parse(json);
                if (doc.RootElement.GetProperty("code").GetInt32() != 0) return;

                var d = doc.RootElement.GetProperty("data");
                if (d.TryGetProperty("roomid", out var rid) && rid.ValueKind == System.Text.Json.JsonValueKind.Number)
                {
                    long room = rid.GetInt64();
                    if (room > 0)
                    {
                        RoomIdBox.Text = room.ToString();
                        mw.Session.Config.RoomId = room.ToString();
                        mw.ConfigService.Save();
                        Log.Info("UI", $"自动填入本房间号: {room}");
                    }
                }
            }
            catch (Exception ex)
            {
                if (gen < 0 || gen == _autoInitGeneration) Log.Warn("UI", "自动获取房间号失败: " + ex.Message);
            }
        }

        private bool _loadingAreas;

        /// <summary>
        /// 正在「程序自己」改分区输入框的文字。
        /// 选中分区后要把名字填进框里，这会让 TextChanged 以为用户在搜索，
        /// 从而过滤列表并自动弹出下拉 —— 用这个标记挡住。
        /// </summary>
        private bool _suppressAreaSearch;


        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw == null || _busy) return;

            string room = RoomIdBox.Text?.Trim();
            if (string.IsNullOrEmpty(room))
            {
                SetStatus("请填写房间号", true);
                return;
            }

            _busy = true;
            try
            {
                SetStatus("连接中…");

                // 点「连接」= 用户想重连，强制断开现有连接再连
                // （否则连着同一房间会被判为重复而直接跳过，按钮看起来像没反应）
                bool wasConnected = mw.Session.IsConnected;
                if (wasConnected)
                    Log.Info("UI", "用户手动重连，强制断开旧连接");

                var (realRoom, _) = await mw.Session.Api.GetRealRoomAsync(room);
                _roomId = realRoom;

                mw.Session.Config.RoomId = room;
                mw.ConfigService.Save();

                bool ok = await mw.Session.ConnectAsync(room, force: true);
                if (ok)
                {
                    SetStatus($"已连接房间 {realRoom}", false);
                    mw.Session.StartViewerPolling(realRoom);
                }
                else
                {
                    SetStatus("连接失败，详见日志", true);
                }
            }
            catch (Exception ex)
            {
                Log.Error("UI", "连接失败", ex);
                SetStatus("连接失败: " + ex.Message, true);
            }
            finally { _busy = false; }
        }

        /// <summary>
        /// 获取推流码（自动流程和按钮共用）。
        /// force=false：如果已经有推流码显示着，就不重新查询
        ///              —— 每查一次 trid 都会变，OBS 里的码就作废了。
        /// force=true ：用户明确点「重新获取」时用。
        /// 返回是否成功。
        /// </summary>
        private async Task<bool> FetchStreamKeyAsync(bool force = false, int gen = -1)
        {
            var mw = MainWindow.Instance;
            if (mw == null || _roomId <= 0) return false;

            // 界面上已经有码，且不是强制刷新 → 保持不动
            if (!force && !string.IsNullOrWhiteSpace(_rawStreamCode))
            {
                Log.Info("UI", "已有推流码，跳过自动刷新（避免 trid 变化）");
                return true;
            }

            try
            {
                SetStatus("查询推流码…");
                var key = await mw.Session.Stream.GetStreamKeyAsync(_roomId, force);
                if (gen >= 0 && gen != _autoInitGeneration) return false;   // 旧账号任务：不写推流码/状态

                if (key.Success)
                {
                    FillStreamInfo(key.Address, key.Code);
                    SetStatus("推流码已获取，请整串复制到 OBS", false);
                    Log.Info("UI", "推流码已填入");
                    return true;
                }

                // 不是自己的房间或接口限制，给个说明但不要报错吓用户
                SetStatus(key.Message, true);
                return false;
            }
            catch (Exception ex)
            {
                if (gen >= 0 && gen != _autoInitGeneration) return false;
                Log.Error("UI", "获取推流码异常", ex);
                SetStatus("获取推流码失败: " + ex.Message, true);
                return false;
            }
        }

        /// <summary>
        /// 尝试真正开播（startLive）。
        /// 返回 true = 已拿到推流地址；false = 失败（可能已弹人脸认证窗口）。
        ///
        /// ⚠ 重要：OBS 单纯推流并不会让 B 站开播，
        ///    必须先调 startLive 拿到带 live_key 的推流码才行。
        /// </summary>
        /// <summary>
        /// 把推流码写进 OBS 配置文件，返回一句给用户看的提示。
        ///
        /// 用途：OBS 的 WebSocket 没开（或者没装 obs-websocket）时没法用 API 推送。
        /// 这时候直接把配置写进去，用户打开 OBS 点「开始推流」就行 ——
        /// 不用手动复制那串带 &amp; 和 ? 的推流码，那个极容易漏字符。
        ///
        /// 用户要求：不再单独提供「写入 OBS」按钮，开播时自动做掉。
        /// </summary>
        private string TryWriteToObs(string server, string key)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(key))
                    return "推流码为空，请手动复制";

                bool running = LiveHelper.Core.ObsConfigWriter.IsObsRunning();

                // ① 先确保 WebSocket 是开的 —— 这是「下次能自动推流」的前提
                var ws = LiveHelper.Core.ObsConfigWriter.EnsureWebSocketEnabled();

                // ② 再把推流码写进配置档
                var r = LiveHelper.Core.ObsConfigWriter.Write(server, key);

                if (r.Ok)
                {
                    Log.Info("UI", $"推流码已写入 OBS 配置档「{r.ProfileUsed}」（OBS 运行中={running}）");

                    string tail = running
                        ? "重启 OBS 后生效"
                        : "打开 OBS 点「开始推流」即可";

                    return $"推流码已写入 OBS（配置档 {r.ProfileUsed}），{tail}。" + ws.Message;
                }

                Log.Warn("UI", "写入 OBS 失败: " + r.Message);
                return "请手动复制推流码（写入 OBS 失败：" + r.Message + "）";
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "写入 OBS 异常: " + ex.Message);
                return "请手动复制推流码";
            }
        }

        private async Task<bool> TryStartLiveAsync()
        {
            var mw = MainWindow.Instance;
            if (mw == null || _roomId <= 0) return false;

            var area = _selectedArea;
            int areaId = area?.Id ?? 0;
            if (areaId <= 0)
            {
                SetStatus("请先选择直播分区", true);
                return false;
            }

            string title = TitleBox.Text?.Trim();

            try
            {
                SetStatus("正在向 B 站申请开播…");
                var res = await mw.Session.Stream.StartLiveAsync(_roomId, areaId, title);

                if (res.Success)
                {
                    _isLive = true;
                    _liveStartTime = DateTime.Now;
                    FillStreamInfo(res.Address, res.Code);
                    SetLiveButtonState(true);
                    ApplyLiveMode(true);
                    SetStatus("已开播，请把推流码填进 OBS 并开始推流", false);
                    Log.Info("UI", $"开播成功，推流地址: {res.Address}");
                    return true;
                }

                // 60024 需要人脸认证：直接弹窗，不多问
                if (res.NeedFaceAuth)
                {
                    SetStatus("B 站要求人脸认证，请扫码完成", true);
                    Log.Warn("UI", "B 站要求人脸认证: " + res.FaceAuthUrl);
                    OpenFaceAuth(res.FaceAuthUrl);
                    return false;
                }

                SetStatus(res.Message, true);
                return false;
            }
            catch (Exception ex)
            {
                Log.Error("UI", "开播异常", ex);
                SetStatus("开播失败: " + ex.Message, true);
                return false;
            }
        }

        private async void FetchKey_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw == null || _busy) return;

            if (_isLive && !string.IsNullOrWhiteSpace(_rawStreamCode))
            {
                var r = MessageBox.Show(
                    "你现在正在直播。\n\n" +
                    "重新获取推流码会生成新的码，OBS 里现在填的那个会立刻失效，画面会中断。\n\n" +
                    "确定要重新获取吗？",
                    "重新获取推流码",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning);

                if (r != MessageBoxResult.Yes) return;
            }

            _busy = true;
            try
            {
                // 没连过就自动连一次
                if (_roomId <= 0)
                {
                    string room = RoomIdBox.Text?.Trim();
                    if (string.IsNullOrEmpty(room))
                    {
                        SetStatus("请先填写房间号", true);
                        return;
                    }

                    SetStatus("正在连接直播间…");
                    var (realRoom, _) = await mw.Session.Api.GetRealRoomAsync(room);
                    _roomId = realRoom;
                    mw.Session.Config.RoomId = room;
                    mw.ConfigService.Save();

                    bool ok = await mw.Session.ConnectAsync(room);
                    if (!ok)
                    {
                        SetStatus("连接失败，详见日志", true);
                        return;
                    }
                    mw.Session.StartViewerPolling(realRoom);
                }

                // 用户明确要求刷新 → 强制重新查询
                await FetchStreamKeyAsync(force: true);

                // 手动刷新时，如果正开着播，把新码同步提示给用户
                if (_isLive)
                    SetStatus("推流码已更新，请立刻把新码填进 OBS 并重新开始推流", true);
            }
            finally { _busy = false; }
        }

        /// <summary>
        /// 状态按钮：
        ///   未开播 → 灰底「未开播」，可点（点了走开播流程，含人脸认证检查）
        ///   直播中 → 红底白字「关闭直播」，点击下播
        /// </summary>
        private void SetLiveButtonState(bool live)
        {
            if (LiveStateBtn == null) return;

            if (live)
            {
                LiveStateBtn.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "DangerBrush");
                LiveStateBtn.Foreground = System.Windows.Media.Brushes.White;
                LiveStateBtn.ToolTip = "点击结束直播";
                if (ObsDot != null) ObsDot.Visibility = Visibility.Collapsed;
            }
            else
            {
                LiveStateBtn.SetResourceReference(System.Windows.Controls.Control.BackgroundProperty, "PrimaryBtnBgBrush");
                LiveStateBtn.SetResourceReference(System.Windows.Controls.Control.ForegroundProperty, "PrimaryBtnFgBrush");
                LiveStateBtn.ToolTip = "点击开播（会先检查是否需要人脸认证）";
                UpdateObsDotOnButton();
            }

            LiveStateBtn.IsEnabled = true;
            LiveStateBtn.Cursor = System.Windows.Input.Cursors.Hand;

            UpdateLiveLabelText();
        }

        /// <summary>
        /// 按钮上的文字：跟「直播间真实状态」走。
        ///
        /// ⚠ 和按钮颜色是两回事：
        ///   颜色看「本程序有没有在推流」（决定点了是开播还是下播）
        ///   文字看「这个直播间在 B 站上开没开播」（真实状态）
        ///
        ///   这样在另一台电脑开播时，这边也能看到「直播中」。
        /// </summary>
        private void UpdateLiveLabelText()
        {
            try
            {
                if (LiveStateText == null) return;

                var mw = MainWindow.Instance;
                bool realLive = mw?.Session?.IsLive == true;

                if (_isLive)
                {
                    // 本程序正在推 → 按钮是「关闭直播」
                    LiveStateText.Text = "关闭直播";
                }
                else if (realLive)
                {
                    // 本程序没推，但直播间确实开着（比如另一台电脑在播）
                    LiveStateText.Text = "开播";   // 按钮动作还是「开播」
                    LiveStateBtn.ToolTip =
                        "直播间当前正在直播（可能是别的设备）。点击会在这台重新开播。";
                }
                else
                {
                    LiveStateText.Text = "开播";
                }
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>
        /// 更新开播按钮上的 OBS 状态点。
        ///
        /// 这么做的目的：把「OBS 连没连上」这个信息挤进开播按钮，
        /// 不用单独占一个卡片。
        ///   绿点 = 已连接（能自动推流）
        ///   灰点 = 未连接（只能手动推）
        /// </summary>
        private void UpdateObsDotOnButton()
        {
            try
            {
                if (ObsDot == null) return;

                var goLive = MainWindow.Instance?.Session?.GoLive;
                bool connected = goLive?.ObsConnected == true;

                // 仅在 OBS 已连上时显示精致绿点，未连接时保持主按钮干净利落
                ObsDot.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
                ObsDot.Fill = (System.Windows.Media.Brush)FindResource("SuccessBrush");

                LiveStateBtn.ToolTip = connected
                    ? "点击开播（OBS 已连接，会自动推流）"
                    : "点击开播（OBS 未连接，需要手动在 OBS 里推流）";
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>
        /// 一键开播：开播 + 把推流码写进 OBS + 让 OBS 开始推流。
        /// 用户只需要点一次按钮，不用改 OBS 设置、不用重启 OBS。
        /// </summary>
        private async Task OneClickGoLiveAsync()
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            var area = _selectedArea;
            int areaId = area?.Id ?? 0;
            if (areaId <= 0)
            {
                SetStatus("请先选择直播分区", true);
                return;
            }

            _busy = true;
            LiveStateBtn.IsEnabled = false;
            try
            {
                SetStatus("正在开播…");
                // ⚠ 只改文字，不能覆盖 Content —— Content 是包含 ObsDot + LiveStateText
                //   的 StackPanel；覆盖成字符串后 LiveStateText 脱离可视树，之后
                //   SetLiveButtonState 再改 LiveStateText 也不会显示，按钮永远停在开播中。
                if (LiveStateText != null) LiveStateText.Text = "开播中…";

                var res = await mw.Session.GoLive.GoLiveAsync(
                    _roomId, areaId, TitleBox.Text?.Trim(), autoPush: true);

                // 需要人脸认证 → 弹二维码
                if (res.NeedFaceAuth)
                {
                    SetStatus("B 站要求人脸认证，请扫码完成", true);
                    Log.Warn("UI", "B 站要求人脸认证，直接弹窗");

                    // 不多问，直接弹认证窗口 —— 反正不做认证就开不了播，
                    // 再问一句「要去做吗」纯属浪费一次点击。
                    OpenFaceAuth(res.FaceAuthUrl);
                    return;
                }

                if (!res.Success)
                {
                    SetStatus(res.Message, true);
                    return;
                }

                // 开播成功
                // 开播成功 —— 必须先置位 _isLive，否则 finally 里 SetLiveButtonState
                // 会拿旧值把按钮又变回「未开播」（这就是按钮打架的根源）
                _isLive = true;
                _liveStartTime = DateTime.Now;

                FillStreamInfo(res.StreamAddress, res.StreamKey);
                Log.Info("UI", $"一键开播成功: ObsStarted={res.ObsStarted} ObsConnected={res.ObsConnected}");

                SetLiveButtonState(true);
                ApplyLiveMode(true);

                // 启动推流监控（时长 / 码率 / 断线自动重推）
                var wd = mw.Session.Watchdog;
                wd.ExpectLive = true;
                if (!wd.Running) wd.Start();

                if (res.ObsStarted)
                {
                    SetStatus("已开播，OBS 正在推流", false);
                }
                else if (!res.ObsConnected)
                {
                    // OBS 没连上（多半是 WebSocket 没开）。
                    // 直接把推流码写进 OBS 配置文件，用户打开 OBS 点「开始推流」即可 ——
                    // 不用手动复制那串带 & 和 ? 的推流码。
                    string hint = TryWriteToObs(res.StreamAddress, res.StreamKey);

                    SetStatus("已开播。OBS 未连上 WebSocket，" + hint, true);
                }
                else
                {
                    // 连上了但 StartStream 失败，也顺手写进配置兜底
                    TryWriteToObs(res.StreamAddress, res.StreamKey);
                    SetStatus("已开播，但自动推流失败，已把推流码写入 OBS，请手动点开始推流", true);
                }
            }
            catch (Exception ex)
            {
                Log.Error("UI", "一键开播异常", ex);
                SetStatus("开播失败: " + ex.Message, true);
            }
            finally
            {
                _busy = false;
                if (LiveStateBtn != null) SetLiveButtonState(_isLive);
            }
        }

        private async void LiveState_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw == null || _busy || _roomId <= 0) return;

            // 控制台模式：只提示，不阻止
            if (!_isLive && !ConfirmGoLiveInConsoleMode(mw)) return;

            if (!_isLive)
            {
                // 点「未开播」= 一键开播：申请开播 → 写码进 OBS → 让 OBS 推流
                await OneClickGoLiveAsync();
                return;
            }

            if (MessageBox.Show("确定关闭直播吗？\n\n关闭后 OBS 需要停止推流。",
                    "LiveHelper", MessageBoxButton.YesNo, MessageBoxImage.Warning)
                != MessageBoxResult.Yes)
                return;

            _busy = true;
            LiveStateBtn.IsEnabled = false;
            // ⚠ 必须在发停止请求之前就让看门狗「不再期望直播」并停止。
            //   否则 StopAllAsync 等 B 站 stopLive（最长 10s）期间，看门狗 tick
            //   发现 OBS 已停但 ExpectLive 仍为 true → 调 RestartStreamAsync 又把 OBS 推起来。
            var wd = mw.Session.Watchdog;
            bool wasExpecting = wd != null && wd.ExpectLive;
            if (wd != null)
            {
                wd.ExpectLive = false;
                if (wd.Running) wd.Stop();
            }
            try
            {
                var (ok, obsStopped, msg) = await mw.Session.GoLive.StopAllAsync(_roomId);
                SetStatus(msg, !ok || !obsStopped);

                if (ok)
                {
                    _liveStateGeneration++;
                    mw.Session.MarkLiveStopped();
                    _isLive = false;
                    _liveStartTime = null;

                    SetLiveButtonState(false);
                    ApplyLiveMode(false);
                }
                else if (wasExpecting && wd != null)
                {
                    // 下播失败：恢复看门狗
                    wd.ExpectLive = true;
                    if (!wd.Running) wd.Start();
                }
            }
            catch (Exception ex)
            {
                Log.Error("UI", "关闭直播失败", ex);
                SetStatus("关闭失败: " + ex.Message, true);
                // 下播失败：恢复看门狗（刚才为防重推已经停了）
                if (wasExpecting && wd != null)
                {
                    wd.ExpectLive = true;
                    if (!wd.Running) wd.Start();
                }
            }
            finally
            {
                _busy = false;
                if (_isLive) LiveStateBtn.IsEnabled = true;
            }
        }

        /// <summary>
        /// 直播中：标题和封面锁住（改不了），但分区仍可调整。
        /// </summary>
        /// <summary>
        /// 直播间被封禁/切断后，从外部重置「开播中」状态。
        ///
        /// 由 MainWindow 在收到封禁事件时调用 ——
        /// 这时候直播已经结束，界面不能还停在「已开播」。
        /// </summary>
        public void ResetLiveState(string reason)
        {
            try
            {
                _isLive = false;
                _liveStartTime = null;

                ApplyLiveMode(false);
                SetLiveButtonState(false);

                SetStatus("直播已结束：" + reason, true);

                // 推流监控也停掉，不然它会一直尝试重推
                try
                {
                    var wd = MainWindow.Instance?.Session?.Watchdog;
                    if (wd != null)
                    {
                        wd.ExpectLive = false;
                        wd.Stop();
                    }
                }
                catch (Exception ex) { Log.Ignore("UI", "停止推流监控", ex); }

                Log.Warn("UI", $"界面已重置为未开播：{reason}");
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "重置开播状态失败: " + ex.Message);
            }
        }

        private void ApplyLiveMode(bool live)
        {
            bool wasLive = _isLive;
            _isLive = live;

            // 从「直播中」变成「未开播」→ 推流码已经作废，解锁，下次开播重新取
            if (wasLive && !live)
            {
                MainWindow.Instance?.Session.Stream.UnlockKey();
                Log.Info("UI", "已下播，推流码解锁");
            }

            TitleBox.IsEnabled = !live;
            PickCoverBtn.IsEnabled = !live;
            AreaSearchBox.IsEnabled = true;      // 分区始终可改

            InfoLockHint.Visibility = live ? Visibility.Visible : Visibility.Collapsed;
            InfoLockHint.Text = "直播中：标题和封面已锁定，分区仍可调整";

            SaveInfoBtn.IsEnabled = true;        // 保存按钮始终可用
            SaveInfoBtn.Content = live ? "保存分区" : "保存开播信息";
        }

        private bool _isLive;

        private async void SaveInfo_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw == null || _busy) return;
            if (_roomId <= 0) { SetStatus("请先连接直播间", true); return; }

            _busy = true;
            SaveInfoBtn.IsEnabled = false;
            try
            {
                SetStatus("保存中…");

                int? areaId = (_selectedArea != null && _selectedArea.Id > 0) ? _selectedArea.Id : (int?)null;

                // 直播中：只改分区，不碰标题和封面（B 站直播中不接受这两项变更）
                if (_isLive)
                {
                    if (!areaId.HasValue)
                    {
                        SetStatus("请先选择分区", true);
                        return;
                    }

                    var liveRes = await mw.Session.Stream.UpdateRoomInfoAsync(
                        _roomId, null, areaId);

                    SetStatus(liveRes.Ok ? "分区已更新" : liveRes.Message, !liveRes.Ok);
                    if (liveRes.Ok)
                    {
                        mw.Session.Config.LastAreaId = areaId.Value;
                        mw.ConfigService.Save();
                    }
                    return;
                }

                // 未开播：封面 → 标题 + 分区
                if (_coverBytes != null && _uploadedCoverUrl == null)
                {
                    var up = await mw.Session.Stream.UploadCoverAsync(_coverBytes);
                    if (!up.Ok) { SetStatus("封面上传失败: " + up.Message, true); return; }
                    _uploadedCoverUrl = up.Url;
                }

                if (!string.IsNullOrEmpty(_uploadedCoverUrl))
                {
                    var r = await mw.Session.Stream.UpdateCoverAsync(_uploadedCoverUrl, TitleBox.Text?.Trim());
                    if (!r.Ok) { SetStatus("封面更新失败: " + r.Message, true); return; }
                }

                var res = await mw.Session.Stream.UpdateRoomInfoAsync(
                    _roomId, TitleBox.Text?.Trim(), areaId);

                SetStatus(res.Message, !res.Ok);

                if (res.Ok)
                {
                    mw.Session.Config.LastTitle = TitleBox.Text?.Trim();
                    if (areaId.HasValue) mw.Session.Config.LastAreaId = areaId.Value;
                    mw.ConfigService.Save();
                    _uploadedCoverUrl = null;
                    _coverBytes = null;
                }
            }
            catch (Exception ex)
            {
                Log.Error("UI", "保存开播信息失败", ex);
                SetStatus("保存失败: " + ex.Message, true);
            }
            finally
            {
                _busy = false;
                SaveInfoBtn.IsEnabled = true;
            }
        }

        private bool _updatingPresets;

        private static string DerivePresetName(string areaDisplay, string title)
        {
            string trimmedArea = (areaDisplay ?? "").Trim();
            if (!string.IsNullOrEmpty(trimmedArea))
            {
                var parts = trimmedArea.Split(new[] { ' ', '\t', '(', '（' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length > 0) return parts[0];
            }
            string trimmedTitle = (title ?? "").Trim();
            if (!string.IsNullOrEmpty(trimmedTitle))
                return trimmedTitle.Length > 12 ? trimmedTitle.Substring(0, 12) : trimmedTitle;
            return "未命名预设";
        }

        private void RefreshPresetBox(string selectName = null)
        {
            if (PresetBox == null) return;
            var mw = MainWindow.Instance;
            var presets = mw?.Session?.Config?.StreamPresets;
            _updatingPresets = true;
            try
            {
                PresetBox.Items.Clear();
                if (presets != null)
                {
                    bool repaired = false;
                    foreach (var p in presets)
                    {
                        if (string.IsNullOrWhiteSpace(p.Name))
                        {
                            p.Name = DerivePresetName(p.AreaDisplay, p.Title);
                            repaired = true;
                        }
                        var item = new ComboBoxItem { Content = p.Name, Tag = p };
                        PresetBox.Items.Add(item);
                        if (!string.IsNullOrEmpty(selectName) && p.Name == selectName)
                            PresetBox.SelectedItem = item;
                    }
                    if (repaired) mw.ConfigService?.Save();
                }
            }
            finally { _updatingPresets = false; }
        }

        private void PresetBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingPresets) return;
            if (PresetBox?.SelectedItem is not ComboBoxItem item || item.Tag is not AppConfig.StreamPreset p) return;

            if (!string.IsNullOrWhiteSpace(p.Title))
                TitleBox.Text = p.Title;

            if (p.AreaId > 0 && _areas != null)
            {
                var match = _areas.FirstOrDefault(a => a.Id == p.AreaId);
                if (match != null)
                {
                    SelectArea(new AreaItem
                    {
                        Id = match.Id,
                        Display = $"{match.Name}   ({match.ParentName})"
                    });
                }
            }

            SetStatus($"已套用预设「{p.Name}」（点保存生效）", false);
        }

        private void SavePreset_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw?.Session?.Config == null) return;

            string title = TitleBox?.Text?.Trim() ?? "";
            int areaId = _selectedArea?.Id ?? 0;
            string areaDisplay = _selectedArea?.Display ?? "";

            if (areaId <= 0 && string.IsNullOrEmpty(title))
            {
                SetStatus("请先选择分区或填写标题再存预设", true);
                return;
            }

            string name = DerivePresetName(areaDisplay, title);

            var list = mw.Session.Config.StreamPresets ??= new System.Collections.Generic.List<AppConfig.StreamPreset>();
            var existing = list.FirstOrDefault(x => x.Name == name);
            if (existing != null)
            {
                existing.AreaId = areaId;
                existing.AreaDisplay = areaDisplay;
                existing.Title = title;
            }
            else
            {
                list.Add(new AppConfig.StreamPreset
                {
                    Name = name,
                    AreaId = areaId,
                    AreaDisplay = areaDisplay,
                    Title = title
                });
            }

            mw.ConfigService?.Save();
            RefreshPresetBox(name);
            SetStatus($"已保存预设「{name}」", false);
        }

        private void DeletePreset_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw?.Session?.Config?.StreamPresets == null) return;
            if (PresetBox?.SelectedItem is not ComboBoxItem item || item.Tag is not AppConfig.StreamPreset p)
            {
                SetStatus("请先在下拉框选中要删除的预设", true);
                return;
            }

            mw.Session.Config.StreamPresets.Remove(p);
            mw.ConfigService?.Save();
            RefreshPresetBox();
            SetStatus($"已删除预设「{p.Name}」", false);
        }

        private void PickCover_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new OpenFileDialog
            {
                Title = "选择封面图片",
                Filter = "图片|*.jpg;*.jpeg;*.png;*.bmp;*.webp"
            };
            if (dlg.ShowDialog() != true) return;

            try
            {
                // 一律走裁剪窗口。
                //
                // 之前是「超过 5MB 直接拒绝」，用户得自己找工具压缩，
                // 很别扭。现在无论多大都打开裁剪窗口：
                //   1. 让用户选想要的部分
                //   2. 按 1146×717 裁出来并自动压到 4MB 以内
                var crop = new CoverCropWindow(dlg.FileName)
                {
                    Owner = Window.GetWindow(this)
                };

                if (crop.ShowDialog() != true) return;

                var bytes = crop.ResultBytes;
                if (bytes == null || bytes.Length == 0)
                {
                    SetStatus("裁剪失败，请重试", true);
                    return;
                }

                _coverBytes = bytes;
                _uploadedCoverUrl = null;

                // 预览
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.StreamSource = new MemoryStream(bytes);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();

                CoverPreview.Source = bmp;
                CoverHint.Visibility = Visibility.Collapsed;

                SetStatus($"封面已就绪（{bmp.PixelWidth}×{bmp.PixelHeight}，" +
                          $"{bytes.Length / 1024} KB），点「保存开播信息」上传");
            }
            catch (Exception ex)
            {
                SetStatus("读取图片失败: " + ex.Message, true);
            }
        }

        private void TitleBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            TitleCount.Text = $"{(TitleBox.Text?.Length ?? 0)}/40";
        }

        /// <summary>
        /// 人脸认证：
        ///   B 站对新设备/异地开播会要求先认证（startLive 返回 60024）。
        ///   认证必须用摄像头，只能在 B 站手机 App 里做，
        ///   所以这里把接口给的认证码渲染成二维码，用户用手机扫码完成。
        /// </summary>
        private void FaceAuth_Click(object sender, RoutedEventArgs e)
        {
            OpenFaceAuth(null);
        }

        private async void OpenFaceAuth(string qrContent)
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            // 没有现成的 qr（用户主动点按钮）→ 先打一次 startLive 拿本次的认证码
            if (string.IsNullOrEmpty(qrContent))
            {
                var areaId = _selectedArea?.Id ?? 0;
                if (areaId <= 0)
                {
                    SetStatus("请先选择直播分区，再做人脸认证", true);
                    return;
                }

                SetStatus("正在获取认证二维码…");
                var probe = await mw.Session.Stream.StartLiveAsync(
                    _roomId, areaId, TitleBox.Text?.Trim());

                if (probe.Success)
                {
                    // 居然直接成功了（可能之前已经认证过）
                    FillStreamInfo(probe.Address, probe.Code);
                    _isLive = true;
                    _liveStartTime = DateTime.Now;
                    SetLiveButtonState(true);
                    ApplyLiveMode(true);
                    var wd0 = mw.Session.Watchdog;
                    wd0.ExpectLive = true;
                    if (!wd0.Running) wd0.Start();
                    Log.Info("UI", "人脸认证探测直接开播成功：已同步本机直播状态并启动看门狗");
                    SetStatus("已开播，请把推流码填进 OBS", false);
                    return;
                }

                if (!probe.NeedFaceAuth)
                {
                    SetStatus(probe.Message, true);
                    return;
                }

                qrContent = probe.FaceAuthUrl;
            }

            try
            {
                var win = new FaceAuthWindow(qrContent, async () =>
                {
                    // 认证完成后直接走完整开播流程（开播 + 写码进 OBS + 开始推流）
                    var areaId = _selectedArea?.Id ?? 0;
                    if (areaId <= 0) return false;

                    var res = await mw.Session.GoLive.GoLiveAsync(
                        _roomId, areaId, TitleBox.Text?.Trim(), autoPush: true);

                    if (!res.Success) return false;

                    _isLive = true;
                    _liveStartTime = DateTime.Now;
                    FillStreamInfo(res.StreamAddress, res.StreamKey);
                    SetLiveButtonState(true);
                    ApplyLiveMode(true);

                    var wd = mw.Session.Watchdog;
                    wd.ExpectLive = true;
                    if (!wd.Running) wd.Start();

                    SetStatus(res.ObsStarted ? "认证完成，已开播并开始推流" : "认证完成，已开播", false);
                    Log.Info("UI", $"人脸认证后开播: ObsStarted={res.ObsStarted}");
                    return true;
                })
                { Owner = mw };

                win.ShowDialog();
            }
            catch (Exception ex)
            {
                Log.Error("UI", "打开人脸认证窗口失败", ex);
                MessageBox.Show("打开认证窗口失败：" + ex.Message,
                    "LiveHelper", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private string _rawStreamCode = "";
        private bool _showStreamCode;

        private void ApplyStreamCodeDisplay()
        {
            if (CodeBox == null) return;
            if (string.IsNullOrEmpty(_rawStreamCode))
            {
                CodeBox.Text = "";
                CodeBox.ToolTip = null;
                if (CodeLenLabel != null) CodeLenLabel.Text = "";
            }
            else if (_showStreamCode)
            {
                CodeBox.Text = _rawStreamCode;
                CodeBox.ToolTip = _rawStreamCode;
                if (CodeLenLabel != null) CodeLenLabel.Text = $"{_rawStreamCode.Length} 字符";
            }
            else
            {
                CodeBox.Text = "••••••••••••••••••••••••••••";
                CodeBox.ToolTip = "推流码已打码隐藏防误露；点「复制」直接复制完整推流码，或点「显示」查看";
                if (CodeLenLabel != null) CodeLenLabel.Text = $"已隐藏 · {_rawStreamCode.Length} 字符";
            }

            if (ToggleCodeMaskBtn != null)
                ToggleCodeMaskBtn.Content = _showStreamCode ? "隐藏" : "显示";
        }

        private void ToggleCodeMask_Click(object sender, RoutedEventArgs e)
        {
            _showStreamCode = !_showStreamCode;
            ApplyStreamCodeDisplay();
        }

        /// <summary>填充推流信息并显示长度</summary>
        private void FillStreamInfo(string address, string code)
        {
            // 绝不用空值覆盖已有的推流码（否则 OBS 里填的码就没了）
            if (!string.IsNullOrEmpty(address)) AddressBox.Text = address;
            if (!string.IsNullOrEmpty(code))
            {
                _rawStreamCode = code;
                ApplyStreamCodeDisplay();
            }
            if (!string.IsNullOrEmpty(address)) AddressBox.ToolTip = address;
        }

        private void CopyAddress_Click(object sender, RoutedEventArgs e) => CopyText(AddressBox.Text);
        private void CopyCode_Click(object sender, RoutedEventArgs e) => CopyText(_rawStreamCode);

        private void CopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            try
            {
                Clipboard.SetText(text);
                SetStatus("已复制到剪贴板", false);
            }
            catch (Exception ex)
            {
                SetStatus("复制失败: " + ex.Message, true);
            }
        }

        /// <summary>更新直播状态（只操作状态按钮）</summary>
        private void UpdateLiveStatus(BiliApi.RoomInfo info)
        {
            if (info == null) return;

            _liveStartTime = info.LiveTime;

            // ⚠ 重要：不要把服务器状态直接当成「本次会话在直播」。
            //
            // 程序重启（或闪退重开）时，B 站那边可能还残留着上次的直播状态，
            // 但此时 OBS 并没有在推流。如果照搬 info.IsLive，
            // 按钮会显示红色「关闭直播」，watchdog 也会认为「直播中却没推流」
            // 而拼命自动重连 —— 这就是之前「自动重连了个寂寞」的原因。
            //
            // 所以：只有用户自己点了开播按钮，才认为进入直播状态。
            // 服务器残留的直播状态只在界面上做个提示，不改按钮。
            bool serverSaysLive = info.IsLive;

            ApplyLiveMode(_isLive);
            SetLiveButtonState(_isLive);

            if (serverSaysLive && !_isLive)
            {
                // 服务器还挂着上次的直播，但本程序没在推流
                SetStatus("B 站显示你在直播中（可能是上次没正常关闭），点「未开播」可重新开播", true);
                Log.Warn("UI", "服务器状态为直播中，但本程序未开播，按未开播处理");
            }
        }

        /// <summary>刷新已播时长</summary>
        /// <summary>
        /// 订阅弹幕推送的直播状态。
        /// OBS 一推流，B 站会立刻推 LIVE 消息，比轮询快得多。
        /// </summary>
        private void SubscribeLiveStatus()
        {
            if (_subscribedLiveStatus) return;

            var mw = MainWindow.Instance;
            if (mw == null) return;

            mw.Session.LiveStatusChanged += isLive => Dispatcher.Invoke(() =>
            {
                Log.Info("UI", $"收到直播状态变化: {(isLive ? "开播" : "下播")}");

                // 弹幕页可能正在看别人的房间：它的 live=false 不代表「我家直播下播了」。
                // 本机正在直播时，只接受来自自家房间的状态事件，别把自家看门狗停掉/解锁。
                if (_isLive && _roomId > 0 && mw.Session.ConnectedRoomId != _roomId)
                {
                    Log.Info("UI", $"忽略非本房间({mw.Session.ConnectedRoomId})的直播状态事件（本房间 {_roomId}）");
                    return;
                }

                // 按钮上的文字跟着「直播间真实状态」走，
                // 这样即使是在另一台电脑开的播，这边也能看到「直播中」。
                UpdateLiveLabelText();

                // ⚠ 只处理「结束直播」信号来停 watchdog，不因「开播」信号启动它。
                //
                // 原因：程序刚启动时，B 站可能推一条残留的「开播」消息，
                // 如果照它启动 watchdog，
                // 就会变成「直播中但 OBS 没推流」→ 疯狂自动重连，纯属空转。
                if (isLive) return;

                if (!_isLive)
                    return;   // 本来就没在播，重复的下播信号直接忽略

                _isLive = false;
                _liveStartTime = null;

                var wd = mw.Session.Watchdog;
                wd.ExpectLive = false;
                wd.Stop();

                SetLiveButtonState(false);
                ApplyLiveMode(false);
                SetStatus("直播已结束", false);
            });

            _subscribedLiveStatus = true;
        }

        private bool _subscribedWatchdog;

        /// <summary>订阅推流监控：时长、码率、健康度、自动重连</summary>
        private void SubscribeWatchdog()
        {
            if (_subscribedWatchdog) return;

            var mw = MainWindow.Instance;
            if (mw == null) return;

            var wd = mw.Session.Watchdog;

            wd.Updated += h => Dispatcher.Invoke(() =>
            {
                // 推流状态条显示在弹幕页，转过去
                try
                {
                    MainWindow.Instance?.ViewDanmaku?.ApplyStreamHealth(h);
                }
                catch (Exception ex) { Log.Ignore("UI", "转发推流状态", ex); }
            });

            // 停止推流时把弹幕页的状态条收起来
            wd.Stopped += () => Dispatcher.Invoke(() =>
            {
                try
                {
                    MainWindow.Instance?.ViewDanmaku?.ApplyStreamHealth(null);
                }
                catch (Exception ex) { Log.Ignore("UI", "隐藏推流状态条", ex); }
            });

            wd.AutoReconnected += msg => Dispatcher.Invoke(() =>
            {
                SetStatus(msg, true);
                Log.Warn("UI", msg);
            });

            _subscribedWatchdog = true;
        }

        /// <summary>补拉一次房间信息（获取准确开播时间等）</summary>
        private async Task RefreshRoomInfoAsync()
        {
            var mw = MainWindow.Instance;
            if (mw == null || _roomId <= 0) return;

            try
            {
                var info = await mw.Session.Api.GetRoomInfoAsync(_roomId);
                if (info != null) _liveStartTime = info.LiveTime;
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

                /// <summary>开始轮询直播状态（每 15 秒）</summary>
        private void StartStatusPolling()
        {
            if (_statusTimer != null)
            {
                if (!_statusTimer.IsEnabled) _statusTimer.Start();
                return;
            }

            _statusTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(10)
            };
            _statusTimer.Tick += async (s, e) =>
            {
                if (_roomId <= 0) return;

                try
                {
                    var mw = MainWindow.Instance;
                    if (mw == null) return;
                    var info = await mw.Session.Api.GetRoomInfoAsync(_roomId);
                    UpdateLiveStatus(info);
                }
                catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            };
            _statusTimer.Start();
        }

        /// <summary>离开推流页：停掉 10 秒一次的直播状态轮询（回来 OnEnter 会重新启动）。</summary>
        public void OnLeave()
        {
            try { _statusTimer?.Stop(); } catch { }
        }


        private async System.Threading.Tasks.Task RefreshObsScenesAsync()
        {
            if (ObsSceneBox == null) return;
            var goLive = MainWindow.Instance?.Session?.GoLive;
            if (goLive == null || !goLive.ObsConnected)
            {
                ObsSceneBox.ItemsSource = null;
                return;
            }
            try
            {
                var (cur, scenes) = await goLive.GetObsScenesAsync();
                ObsSceneBox.ItemsSource = scenes;
                if (!string.IsNullOrEmpty(cur) && scenes.Contains(cur))
                    ObsSceneBox.SelectedItem = cur;
                else if (scenes.Count > 0)
                    ObsSceneBox.SelectedIndex = 0;
            }
            catch { }
        }

        private async void RefreshObsScene_Click(object sender, RoutedEventArgs e)
        {
            await RefreshObsScenesAsync();
            SetStatus("已刷新 OBS 场景列表");
        }

        private async void SwitchObsScene_Click(object sender, RoutedEventArgs e)
        {
            var scene = ObsSceneBox?.SelectedItem as string;
            if (string.IsNullOrWhiteSpace(scene)) return;
            var goLive = MainWindow.Instance?.Session?.GoLive;
            if (goLive == null || !goLive.ObsConnected)
            {
                SetStatus("OBS 未连接，无法切换场景", isError: true);
                return;
            }
            bool ok = await goLive.SwitchObsSceneAsync(scene);
            SetStatus(ok ? $"已切换 OBS 场景：{scene}" : "切换 OBS 场景失败", isError: !ok);
        }

        private void SetStatus(string text, bool isError = false)
        {
            StatusLabel.Text = text;
            StatusLabel.Foreground = (System.Windows.Media.Brush)FindResource(
                isError ? "DangerBrush" : "SuccessBrush");
        }


        private bool _obsSubscribed;

        private void SubscribeObsStatus()
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            var goLive = mw.Session.GoLive;
            if (goLive == null) return;

            if (!_obsSubscribed)
            {
                goLive.ObsConnectionChanged += OnObsConnectionChanged;
                _obsSubscribed = true;
            }

            UpdateObsDotOnButton();

            if (!goLive.ObsConnected)
                _ = goLive.EnsureObsAsync();
        }

        private void OnObsConnectionChanged(bool connected)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isLive) UpdateObsDotOnButton();
                if (connected) _ = RefreshObsScenesAsync();
                Log.Info("UI", "OBS connected: " + connected);
            }));
        }

        /// <summary>
        /// 控制台模式下开机播按钮的提示。
        ///
        /// ⚠ 只提示，不禁用。
        ///
        ///   原因：多机同时运行本来就是支持的 —— 一台推流、一台看弹幕互不影响。
        ///   之前把按钮禁掉是过度设计，反而妨碍用户临时想切过来开播。
        ///   这里只做一件事：开播前提醒一句，避免在「另一台正在播」时误操作。
        /// </summary>
        private void ApplyConsoleModeUi(MainWindow mw)
        {
            try
            {
                bool console = mw?.Session?.Config?.ConsoleMode == true;

                if (LiveStateBtn != null)
                    LiveStateBtn.ToolTip = console
                        ? "点击开播（当前是控制台模式，开播前会再确认一次）"
                        : LiveStateBtn.ToolTip;

                if (console)
                    Log.Info("UI", "控制台模式：开播前会提示确认（功能不受限）");
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>控制台模式下开播前的确认</summary>
        private bool ConfirmGoLiveInConsoleMode(MainWindow mw)
        {
            if (mw?.Session?.Config?.ConsoleMode != true) return true;

            var r = MessageBox.Show(
                "当前是「控制台模式」，通常用来在另一台电脑看弹幕。\n\n" +
                "在这台点开播会：\n" +
                "  · 生成新的推流码\n" +
                "  · 如果另一台正在推流，那边会立刻断掉\n\n" +
                "确定要在这台开播吗？",
                "控制台模式",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);

            return r == MessageBoxResult.Yes;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LiveHelper.Core
{
    /// <summary>
    /// B 站 HTTP 通用连接池 + 瞬时网络/SSL 重试处理器。
    /// 限制连接寿命防止复用失效 TLS 连接；仅对幂等 GET 请求自动重试。
    /// </summary>
    internal sealed class BiliResilientHandler : DelegatingHandler
    {
        public BiliResilientHandler() : base(new SocketsHttpHandler
        {
            // B 站接口必须走本地宽带直连：走系统代理会导致出口 IP 跳变（触发 60024 人脸认证）、
            // 频繁 SSL 握手失败以及连接变慢。
            UseProxy = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
            ConnectTimeout = TimeSpan.FromSeconds(5)
        }) { }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            bool canRetry = request.Method == HttpMethod.Get && request.Content == null;
            int maxAttempts = canRetry ? 3 : 1;

            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (attempt < maxAttempts &&
                    (ex is HttpRequestException || ex is IOException))
                {
                    await Task.Delay(attempt * 400, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
    /// <summary>
    /// B 站 HTTP 接口封装。
    /// 统一处理 Cookie、UA、Referer，以及返回码解释。
    /// </summary>
    public sealed class BiliApi : IDisposable
    {
        private readonly HttpClient _http;
        private string _sessdata = "";
        private string _csrf = "";
        private long _uid;
        private string _userName = "";

        public BiliApi(string sessdata = "", string csrf = "")
        {
            _sessdata = sessdata ?? "";
            _csrf = csrf ?? "";

            // ⚠ 默认 HttpClient 超时是 100 秒，网络一抖动就会卡住整个界面响应。
            //   10 秒足够（正常 API 都在 1 秒内返回），超时就快速失败；
            //   内层用 BiliResilientHandler 限制 TLS 连接寿命并对瞬时 SSL 抖动自动重试。
            _http = new HttpClient(new BiliResilientHandler()) { Timeout = TimeSpan.FromSeconds(10) };

            // 复用长连接，避免每次请求都重新握手（拉榜每 10 秒一次，很频繁）
            _http.DefaultRequestHeaders.ConnectionClose = false;

            _http.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            _http.DefaultRequestHeaders.Add("Referer", "https://live.bilibili.com/");
        }

        public string SESSDATA => _sessdata;
        public string CSRF => _csrf;
        public long Uid => _uid;
        public string UserName => _userName;
        public bool IsLoggedIn => !string.IsNullOrEmpty(_sessdata) && _uid > 0;

        /// <summary>
        /// 最近一次 VerifyLoginAsync 是否因网络/TLS 等异常失败（null = 服务器明确返回了未登录）。
        /// 调用方据此区分「登录失效」和「网络不好」。
        /// </summary>
        public Exception LastVerifyError { get; private set; }
        /// <summary>校验请求发出后登录态被用户换过（扫码/登出），本次结果已过期、不得写回。</summary>
        public bool LastVerifyStale { get; private set; }

        public void SetAuth(string sessdata, string csrf, long uid = 0, string userName = "")
        {
            _sessdata = sessdata ?? "";
            _csrf = csrf ?? "";
            _uid = uid;
            _userName = userName ?? "";
        }

        private void ApplyCookie(System.Net.Http.HttpRequestMessage req)
        {
            if (string.IsNullOrEmpty(_sessdata)) return;
            var cookie = "SESSDATA=" + _sessdata;
            if (!string.IsNullOrEmpty(_csrf)) cookie += "; bili_jct=" + _csrf;
            req.Headers.TryAddWithoutValidation("Cookie", cookie);
        }

        /// <summary>
        /// 拼给 WebSocket 用的完整 Cookie 头。
        /// 弹幕连接必须带它，否则 B 站当成匿名旁观，只推系统广播不推弹幕。
        /// </summary>
        public string BuildCookieHeader()
        {
            if (string.IsNullOrEmpty(_sessdata)) return "";

            var sb = new System.Text.StringBuilder();
            sb.Append("SESSDATA=").Append(_sessdata);

            if (!string.IsNullOrEmpty(_csrf))
                sb.Append("; bili_jct=").Append(_csrf);

            if (_uid > 0)
                sb.Append("; DedeUserID=").Append(_uid);

            sb.Append("; buvid3=0; CURRENT_QUALITY=80; LIVE_BUVID=ok");
            return sb.ToString();
        }

        public async Task<string> GetStringAsync(string url, bool withCookie = true)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            if (withCookie) ApplyCookie(req);
            using var resp = await _http.SendAsync(req);
            return await resp.Content.ReadAsStringAsync();
        }

        public async Task<string> PostFormAsync(string url, params (string Key, string Value)[] form)
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            ApplyCookie(req);
            req.Content = new System.Net.Http.FormUrlEncodedContent(
                System.Linq.Enumerable.Select(form, x => new System.Collections.Generic.KeyValuePair<string, string>(x.Key, x.Value)));
            using var resp = await _http.SendAsync(req);
            return await resp.Content.ReadAsStringAsync();
        }

        // ── 房管操作 ─────────────────────────────
        //
        // 都需要主播/房管权限。返回 (成功?, 提示文字)。

        /// <summary>删除一条弹幕</summary>
        public async Task<(bool Ok, string Message)> DeleteDanmakuAsync(
            long roomId, string danmakuId)
        {
            if (string.IsNullOrEmpty(danmakuId))
                return (false, "缺少弹幕 ID，无法删除");

            try
            {
                var json = await PostFormAsync(
                    "https://api.live.bilibili.com/xlive/web-ucenter/v1/banned/RecallDanmaku",
                    ("id", danmakuId),
                    ("room_id", roomId.ToString()),
                    ("csrf", _csrf),
                    ("csrf_token", _csrf));

                return ParseModResult(json, "已删除该弹幕");
            }
            catch (Exception ex)
            {
                Log.Warn("Api", "删除弹幕失败: " + ex.Message);
                return (false, "删除失败: " + ex.Message);
            }
        }

        /// <summary>禁言用户</summary>
        /// <param name="hours">禁言时长（小时），0=永久</param>
        public async Task<(bool Ok, string Message)> SilenceUserAsync(
            long roomId, long uid, int hours)
        {
            if (uid <= 0) return (false, "无效的用户 ID");

            try
            {
                // 有小时数 = 禁言，无 = 永久封禁
                if (hours > 0)
                {
                    var json = await PostFormAsync(
                        "https://api.live.bilibili.com/xlive/web-ucenter/v1/banned/AddSilentUser",
                        ("room_id", roomId.ToString()),
                        ("tuid", uid.ToString()),
                        ("mobile_app", "web"),
                        ("silent_time", hours.ToString()),
                        ("csrf", _csrf),
                        ("csrf_token", _csrf));

                    return ParseModResult(json, $"已禁言 {hours} 小时");
                }

                return await BanUserAsync(roomId, uid);
            }
            catch (Exception ex)
            {
                Log.Warn("Api", "禁言失败: " + ex.Message);
                return (false, "禁言失败: " + ex.Message);
            }
        }

        /// <summary>永久封禁</summary>
        public async Task<(bool Ok, string Message)> BanUserAsync(long roomId, long uid)
        {
            if (uid <= 0) return (false, "无效的用户 ID");

            try
            {
                var json = await PostFormAsync(
                    "https://api.live.bilibili.com/xlive/web-ucenter/v1/banned/AddSilentUser",
                    ("room_id", roomId.ToString()),
                    ("tuid", uid.ToString()),
                    ("mobile_app", "web"),
                    ("csrf", _csrf),
                    ("csrf_token", _csrf));

                return ParseModResult(json, "已永久禁言");
            }
            catch (Exception ex)
            {
                Log.Warn("Api", "封禁失败: " + ex.Message);
                return (false, "封禁失败: " + ex.Message);
            }
        }

        /// <summary>直播间被禁言观众条目</summary>
        public sealed class SilentUserItem
        {
            public long Id { get; set; }
            public long Uid { get; set; }
            public string UserName { get; set; } = "";
            public string AdminName { get; set; } = "";
            public string CreatedAt { get; set; } = "";
            public string EndTimeRaw { get; set; } = "";
            public DateTime? EndTime { get; set; }

            /// <summary>格式化剩余时长（例如「剩余 45 分钟」「永久禁言」）</summary>
            public string DurationLabel
            {
                get
                {
                    if (!EndTime.HasValue)
                    {
                        if (!string.IsNullOrEmpty(EndTimeRaw) && EndTimeRaw.Contains("永"))
                            return "永久禁言";
                        return string.IsNullOrEmpty(EndTimeRaw) ? "永久禁言" : EndTimeRaw;
                    }
                    var dt = EndTime.Value;
                    var now = DateTime.Now;
                    if (dt.Year >= 2099 || (dt - now).TotalDays > 3650)
                        return "永久禁言";
                    var rem = dt - now;
                    if (rem <= TimeSpan.Zero)
                        return "即将解禁";
                    if (rem.TotalDays >= 1)
                    {
                        int d = (int)rem.TotalDays;
                        return rem.Hours > 0 ? $"剩余 {d} 天 {rem.Hours} 小时" : $"剩余 {d} 天";
                    }
                    if (rem.TotalHours >= 1)
                    {
                        int h = (int)rem.TotalHours;
                        return rem.Minutes > 0 ? $"剩余 {h} 小时 {rem.Minutes} 分钟" : $"剩余 {h} 小时";
                    }
                    if (rem.TotalMinutes >= 1)
                        return $"剩余 {(int)Math.Ceiling(rem.TotalMinutes)} 分钟";
                    return $"剩余 {Math.Max(1, (int)rem.TotalSeconds)} 秒";
                }
            }

            /// <summary>解禁时间展示</summary>
            public string EndTimeDisplay
            {
                get
                {
                    if (!EndTime.HasValue) return string.IsNullOrEmpty(EndTimeRaw) ? "永久" : EndTimeRaw;
                    if (EndTime.Value.Year >= 2099) return "永久";
                    return EndTime.Value.Date == DateTime.Now.Date
                        ? EndTime.Value.ToString("今天 HH:mm")
                        : EndTime.Value.ToString("MM-dd HH:mm");
                }
            }
        }

        /// <summary>获取直播间禁言观众列表（需主播或房管权限）</summary>
        public async Task<(bool Ok, string Message, List<SilentUserItem> Items, int TotalPage)> GetSilentUserListAsync(
            long roomId, int page = 1)
        {
            var items = new List<SilentUserItem>();
            if (roomId <= 0) return (false, "无效的房间号", items, 0);

            try
            {
                var json = await PostFormAsync(
                    "https://api.live.bilibili.com/xlive/web-ucenter/v1/banned/GetSilentUserList",
                    ("room_id", roomId.ToString()),
                    ("ps", Math.Max(1, page).ToString()),
                    ("visit_id", ""),
                    ("csrf", _csrf),
                    ("csrf_token", _csrf));

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                int code = root.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number
                    ? c.GetInt32() : -1;
                if (code != 0)
                    return (false, $"获取禁言列表失败({code}): {Msg(root)}", items, 0);

                int totalPage = 1;
                if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                {
                    totalPage = (int)Math.Max(1, GetLong(data, "total_page"));
                    if (data.TryGetProperty("data", out var arr) && arr.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var el in arr.EnumerateArray())
                        {
                            if (el.ValueKind != JsonValueKind.Object) continue;
                            var it = new SilentUserItem
                            {
                                Id = GetLong(el, "id"),
                                Uid = GetLong(el, "tuid"),
                                UserName = GetStr(el, "tname"),
                                AdminName = GetStr(el, "name"),
                                CreatedAt = GetStr(el, "ctime"),
                                EndTimeRaw = GetStr(el, "block_end_time")
                            };
                            if (string.IsNullOrEmpty(it.UserName))
                                it.UserName = $"UID {it.Uid}";
                            if (!string.IsNullOrEmpty(it.EndTimeRaw) &&
                                DateTime.TryParse(it.EndTimeRaw, out var dt) && dt.Year > 2000)
                                it.EndTime = dt;
                            items.Add(it);
                        }
                    }
                }
                return (true, "ok", items, totalPage);
            }
            catch (Exception ex)
            {
                Log.Warn("Api", "获取禁言列表异常: " + ex.Message);
                return (false, "获取禁言列表异常: " + ex.Message, items, 0);
            }
        }

        /// <summary>解除禁言</summary>
        public async Task<(bool Ok, string Message)> UnsilenceUserAsync(
            long roomId, long uid)
        {
            if (uid <= 0) return (false, "无效的用户 ID");

            try
            {
                var json = await PostFormAsync(
                    "https://api.live.bilibili.com/xlive/web-ucenter/v1/banned/DelSilentUser",
                    ("room_id", roomId.ToString()),
                    ("tuid", uid.ToString()),
                    ("csrf", _csrf),
                    ("csrf_token", _csrf));

                return ParseModResult(json, "已解除禁言");
            }
            catch (Exception ex)
            {
                Log.Warn("Api", "解除禁言失败: " + ex.Message);
                return (false, "解除禁言失败: " + ex.Message);
            }
        }

        /// <summary>解析房管接口的返回（B 站统一用 code/message）</summary>
        private (bool Ok, string Message) ParseModResult(string json, string successText)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                int code = 0;
                if (root.TryGetProperty("code", out var c) &&
                    c.ValueKind == JsonValueKind.Number)
                    code = c.GetInt32();

                if (code == 0) return (true, successText);

                string msg = "";
                if (root.TryGetProperty("message", out var m) &&
                    m.ValueKind == JsonValueKind.String)
                    msg = m.GetString() ?? "";

                // 常见错误码翻译
                string hint = code switch
                {
                    1003 => "没有房管权限",
                    1002 => "参数不对（可能弹幕已过期）",
                    4 => "请求过于频繁",
                    _ => msg
                };

                return (false, hint);
            }
            catch
            {
                return (false, "接口返回无法解析");
            }
        }

        /// <summary>
        /// 校验登录态并拿到自己的 UID（弹幕认证必须用这个，不能用主播 UID）
        /// </summary>
        public async Task<bool> VerifyLoginAsync()
        {
            LastVerifyError = null;
            LastVerifyStale = false;
            string authAtStart = _sessdata;
            try
            {
                var json = await GetStringAsync("https://api.bilibili.com/x/web-interface/nav");
                if (!string.Equals(authAtStart, _sessdata))
                {
                    LastVerifyStale = true;
                    Log.Info("Login", "登录校验结果已过期（登录态已变化），忽略");
                    return false;
                }
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                int code = root.GetProperty("code").GetInt32();
                if (code != 0)
                {
                    // -352 风控 / -412 限流 / -509 过载 等是服务端临时异常，不能当“凭据失效”；
                    // 只有 code==0 && isLogin=false 才是明确未登录。
                    LastVerifyError = new InvalidOperationException("nav 接口返回 code=" + code);
                    Log.Warn("Login", $"校验登录暂时不可判定: nav code={code}");
                    return false;
                }

                var data = root.GetProperty("data");
                if (!data.TryGetProperty("isLogin", out var il) || il.ValueKind != JsonValueKind.True)
                    return false;

                _uid = data.GetProperty("mid").GetInt64();
                _userName = data.TryGetProperty("uname", out var un) ? un.GetString() ?? "" : "";
                Log.Info("Login", $"登录有效: {_userName} (uid={_uid})");
                return true;
            }
            catch (Exception ex)
            {
                // 请求期间用户登出/换了账号：异常结果同样作废（否则会把旧快照写回去）
                if (!string.Equals(authAtStart, _sessdata)) LastVerifyStale = true;
                LastVerifyError = ex;
                Log.Error("Login", "校验登录失败", ex);
                return false;
            }
        }

        /// <summary>直播间当前信息（标题、封面、分区、开播状态）</summary>
        public sealed class RoomInfo
        {
            /// <summary>是否真的拿到了服务器的房间信息；失败/异常时保持 false（LiveStatus 的 0 不能当“未开播”）</summary>
            public bool Success { get; set; }
            public long RoomId { get; set; }
            public long Uid { get; set; }
            public string Title { get; set; } = "";
            public string UserCover { get; set; } = "";
            public string Keyframe { get; set; } = "";
            public int AreaId { get; set; }
            public string AreaName { get; set; } = "";
            public int ParentAreaId { get; set; }
            public string ParentAreaName { get; set; } = "";
            /// <summary>0=未开播 1=直播中 2=轮播</summary>
            public int LiveStatus { get; set; }
            public string Description { get; set; } = "";

            /// <summary>开播时间，未开播为 0000-00-00</summary>
            public DateTime? LiveTime { get; set; }

            /// <summary>允许改分区的剩余秒数（>0 表示现在能改）</summary>
            public int AllowChangeAreaTime { get; set; }

            /// <summary>是否正在直播</summary>
            public bool IsLive => LiveStatus == 1;
        }

        /// <summary>
        /// 获取直播间信息。
        /// 用 room/v1/Room/get_info，一次拿到标题/封面/分区/状态。
        /// </summary>
        public async Task<RoomInfo> GetRoomInfoAsync(long roomId)
        {
            var info = new RoomInfo { RoomId = roomId };
            try
            {
                var json = await GetStringAsync(
                    $"https://api.live.bilibili.com/room/v1/Room/get_info?room_id={roomId}");

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.GetProperty("code").GetInt32() != 0)
                {
                    Log.Warn("Api", "获取房间信息失败");
                    return info;
                }

                var d = root.GetProperty("data");
                info.Success = true;
                info.Uid = GetLong(d, "uid");
                info.Title = GetStr(d, "title");
                info.UserCover = GetStr(d, "user_cover");
                info.Keyframe = GetStr(d, "keyframe");
                info.AreaId = (int)GetLong(d, "area_id");
                info.AreaName = GetStr(d, "area_name");
                info.ParentAreaId = (int)GetLong(d, "parent_area_id");
                info.ParentAreaName = GetStr(d, "parent_area_name");
                info.LiveStatus = (int)GetLong(d, "live_status");
                info.Description = GetStr(d, "description");
                info.AllowChangeAreaTime = (int)GetLong(d, "allow_change_area_time");

                string liveTimeStr = GetStr(d, "live_time");
                if (!string.IsNullOrEmpty(liveTimeStr) &&
                    DateTime.TryParse(liveTimeStr, out var lt) &&
                    lt.Year > 2000)
                {
                    info.LiveTime = lt;
                }

                Log.Info("Api", $"房间信息: {info.Title} / {info.ParentAreaName}-{info.AreaName} / " +
                                 $"状态={info.LiveStatus}");
            }
            catch (Exception ex)
            {
                Log.Error("Api", "获取房间信息异常", ex);
            }
            return info;
        }

        private static string GetStr(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";

        private static long GetLong(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
                ? v.GetInt64() : 0;

        /// <summary>直播间封禁/隐藏状态（来自 room/v1/Room/room_init）</summary>
        public sealed class RoomLockInfo
        {
            public bool IsLocked { get; set; }
            public long LockTillUnix { get; set; }
            public DateTime? UnlockTime { get; set; }
            public bool IsHidden { get; set; }
            public DateTime? HiddenUntil { get; set; }

            public string Summary => UnlockTime.HasValue
                ? LiveAlertParser.FormatLockTime(UnlockTime.Value)
                : (IsLocked ? "封禁中（平台未返回具体时长）" : "");
        }

        /// <summary>查询直播间封禁状态与解封时间（room/v1/Room/room_init 返回 is_locked / lock_till）</summary>
        public async Task<RoomLockInfo> GetRoomLockStatusAsync(long roomId)
        {
            var res = new RoomLockInfo();
            if (roomId <= 0) return res;
            try
            {
                var json = await GetStringAsync(
                    $"https://api.live.bilibili.com/room/v1/Room/room_init?id={roomId}");
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.GetProperty("code").GetInt32() != 0) return res;

                var d = root.GetProperty("data");
                bool isLocked = d.TryGetProperty("is_locked", out var lk) && lk.ValueKind == JsonValueKind.True;
                long lockTill = GetLong(d, "lock_till");
                bool isHidden = d.TryGetProperty("is_hidden", out var hd) && hd.ValueKind == JsonValueKind.True;
                long hiddenTill = GetLong(d, "hidden_till");

                long nowUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                res.LockTillUnix = lockTill;
                if (lockTill > 0)
                {
                    try { res.UnlockTime = DateTimeOffset.FromUnixTimeSeconds(lockTill).LocalDateTime; } catch { }
                }
                res.IsLocked = isLocked || lockTill > nowUnix;

                res.IsHidden = isHidden || hiddenTill > nowUnix;
                if (hiddenTill > 0)
                {
                    try { res.HiddenUntil = DateTimeOffset.FromUnixTimeSeconds(hiddenTill).LocalDateTime; } catch { }
                }

                if (res.IsLocked)
                    Log.Warn("Api", $"检测到房间 {roomId} 处于封禁状态: {res.Summary} (lock_till={lockTill})");
            }
            catch (Exception ex)
            {
                Log.Ignore("Api", "查询房间封禁状态", ex);
            }
            return res;
        }

        /// <summary>真实房间号</summary>
        public async Task<(long RoomId, long AnchorUid)> GetRealRoomAsync(string inputRoom)
        {
            var json = await GetStringAsync(
                $"https://api.live.bilibili.com/room/v1/Room/room_init?id={inputRoom}");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            int code = root.GetProperty("code").GetInt32();
            if (code != 0)
                throw new InvalidOperationException(
                    $"房间查询失败 code={code}: {Msg(root)}");

            var d = root.GetProperty("data");
            return (d.GetProperty("room_id").GetInt64(), d.GetProperty("uid").GetInt64());
        }

        /// <summary>
        /// 拿弹幕服务器 + token。
        /// ⚠ 实测：xlive/web-room/v1/index/getDanmuInfo 已返回 -352（风控），
        ///   老的 room/v1/Danmu/getConf 仍可用且返回一样的数据。
        /// </summary>
        /// <summary>
        /// 按 UID 查头像地址。
        /// 弹幕的进房/发言推送里没有头像，插件需要头像时调这个。
        /// 注意：不带 Cookie 时接口会返回 code=0 但 face 为空，所以必须带着登录态。
        /// </summary>
        public async Task<string> GetUserFaceAsync(long uid)
        {
            if (uid <= 0) return "";

            var json = await GetStringAsync(
                $"https://api.live.bilibili.com/live_user/v1/Master/info?uid={uid}");

            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            if (root.TryGetProperty("code", out var c) && c.GetInt32() != 0) return "";
            if (!root.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object) return "";

            if (d.TryGetProperty("face", out var f) && f.ValueKind == JsonValueKind.String)
                return f.GetString() ?? "";

            if (d.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object &&
                info.TryGetProperty("face", out var f2) && f2.ValueKind == JsonValueKind.String)
                return f2.GetString() ?? "";

            return "";
        }

        /// <summary>
        /// 按 uid 查这个人的直播间号。
        ///
        /// 用途：登录后自动填自己的直播间号，用户不用去翻。
        /// 上传者没有直播间时返回 0。
        /// </summary>
        public async Task<long> GetRoomIdByUidAsync(long uid)
        {
            if (uid <= 0) return 0;

            try
            {
                var json = await GetStringAsync(
                    $"https://api.live.bilibili.com/live_user/v1/Master/info?uid={uid}");

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("code", out var c) && c.GetInt32() != 0) return 0;
                if (!root.TryGetProperty("data", out var d) || d.ValueKind != JsonValueKind.Object)
                    return 0;

                // room_id 可能在 data 下，也可能在 data.info 下
                if (d.TryGetProperty("room_id", out var r) && r.TryGetInt64(out long id1) && id1 > 0)
                    return id1;

                if (d.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object &&
                    info.TryGetProperty("room_id", out var r2) && r2.TryGetInt64(out long id2) && id2 > 0)
                    return id2;
            }
            catch (Exception ex)
            {
                Log.Warn("Api", "按 uid 查直播间失败: " + ex.Message);
            }

            return 0;
        }

        /// <summary>获取弹幕 WebSocket 服务器和认证 token</summary>
        public async Task<(string Host, string Token)> GetDanmakuServerAsync(long roomId)
        {
            var json = await GetStringAsync(
                $"https://api.live.bilibili.com/room/v1/Danmu/getConf?room_id={roomId}&platform=pc&player=web");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            int code = root.GetProperty("code").GetInt32();
            if (code != 0)
                throw new InvalidOperationException(
                    $"获取弹幕服务器失败 code={code}: {Msg(root)}");

            var d = root.GetProperty("data");
            return (d.GetProperty("host").GetString(), d.GetProperty("token").GetString());
        }

        private static string Msg(JsonElement root)
            => root.TryGetProperty("message", out var m) ? m.GetString() ?? "" : "";

        public void Dispose() => _http?.Dispose();
    }
}

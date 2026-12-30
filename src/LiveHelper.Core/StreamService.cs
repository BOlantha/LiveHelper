using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading.Tasks;
using LiveHelper.Core;

namespace LiveHelper.Core
{
    public sealed class StreamKeyInfo
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";
        /// <summary>rtmp://... 或 srt://...</summary>
        public string Address { get; set; } = "";
        /// <summary>推流码（不要写日志！）</summary>
        public string Code { get; set; } = "";
        public string LiveKey { get; set; } = "";

        /// <summary>需要人脸认证（code=60024）</summary>
        public bool NeedFaceAuth { get; set; }
        /// <summary>人脸认证页面地址</summary>
        public string FaceAuthUrl { get; set; } = "";
        /// <summary>B 站返回的原始错误码</summary>
        public int ApiCode { get; set; }
    }

    public sealed class LiveArea
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public int ParentId { get; set; }
        public string ParentName { get; set; } = "";
    }

    /// <summary>
    /// 推流码 + 开播信息（标题 / 分区 / 封面）。
    ///
    /// 所有写操作都需要 SESSDATA + bili_jct(csrf)。
    /// </summary>
    public sealed class StreamService
    {
        private readonly BiliApi _api;

        /// <summary>
        /// 锁定中的推流码。
        ///
        /// 为什么需要它：
        ///   get_stream_by_roomId 每调一次，返回的 trid 都会变。
        ///   如果开播后还在后台自动查，OBS 里填的码就会失配 → 推流被踢。
        ///   所以一旦开播成功就锁住，只有用户明确要求刷新才更新。
        /// </summary>
        private StreamKeyInfo _locked;

        public StreamService(BiliApi api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        /// <summary>当前是否有锁定的推流码</summary>
        public bool HasLockedKey => _locked != null && _locked.Success;

        /// <summary>锁定中的推流码（没有则 null）</summary>
        public StreamKeyInfo LockedKey => _locked;

        /// <summary>锁住一份推流码（开播成功时调用）</summary>
        public void LockKey(StreamKeyInfo key)
        {
            if (key == null || !key.Success) return;
            _locked = key;
            Log.Info("Stream", "推流码已锁定，后续不会自动刷新");
        }

        /// <summary>解锁（下播或换房间时调用）</summary>
        public void UnlockKey()
        {
            if (_locked != null) Log.Info("Stream", "推流码已解锁");
            _locked = null;
        }

        // ── 推流码 ────────────────────────────────

        /// <summary>
        /// 只查询推流地址，不改变开播状态。
        /// force=false 时若已有锁定推流码，直接返回锁定的那份（不发请求，trid 就不会变）。
        /// </summary>
        public async Task<StreamKeyInfo> GetStreamKeyAsync(long roomId, bool force = false)
        {
            // 已有锁定且不强制刷新 → 直接返回，绝不发请求
            if (!force && HasLockedKey)
            {
                Log.Info("Stream", "使用已锁定的推流码（不重新查询）");
                return _locked;
            }

            var result = new StreamKeyInfo();
            try
            {
                var json = await _api.GetStringAsync(
                    $"https://api.live.bilibili.com/live_stream/v1/StreamList/get_stream_by_roomId?room_id={roomId}");

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                int code = root.GetProperty("code").GetInt32();

                if (code != 0)
                {
                    result.Message = code switch
                    {
                        -400 => "推流码只能查询自己的直播间（请先确认房间号是你本人的）",
                        -101 => "未登录",
                        _ => $"查询失败 code={code}"
                    };
                    Log.Warn("Stream", result.Message);
                    return result;
                }

                var d = root.GetProperty("data");

                // 优先取 rtmp，其次 srt
                if (d.TryGetProperty("rtmp", out var rtmp) && rtmp.ValueKind == JsonValueKind.Object)
                {
                    result.Address = GetStr(rtmp, "addr");
                    result.Code = GetStr(rtmp, "code");
                }
                else if (d.TryGetProperty("srt", out var srt) && srt.ValueKind == JsonValueKind.Object)
                {
                    result.Address = GetStr(srt, "addr");
                    result.Code = GetStr(srt, "code");
                }

                result.LiveKey = GetStr(d, "live_key");
                result.Success = !string.IsNullOrEmpty(result.Address);

                // ⚠ 推流码不能写进日志
                Log.Info("Stream", result.Success
                    ? $"已获取推流地址: {result.Address}（推流码已隐藏）"
                    : "未获取到推流地址");
                return result;
            }
            catch (Exception ex)
            {
                result.Message = ex.Message;
                Log.Error("Stream", "获取推流码异常", ex);
                return result;
            }
        }

        /// <summary>
        /// 真开播（会改变直播间状态）。
        /// areaId 是子分区 ID。
        /// </summary>
        public async Task<StreamKeyInfo> StartLiveAsync(long roomId, int areaId,
            string title = null, string version = null, string build = null,
            string appKey = null, string sign = null)
        {
            var result = new StreamKeyInfo();

            if (string.IsNullOrEmpty(_api.CSRF))
            {
                result.Message = "缺少 csrf（bili_jct），无法开播";
                return result;
            }

            try
            {
                var form = new List<(string, string)>
                {
                    ("room_id", roomId.ToString()),
                    ("area_v2", areaId.ToString()),
                    ("platform", "pc_link"),
                    ("csrf", _api.CSRF),
                    ("csrf_token", _api.CSRF)
                };
                if (!string.IsNullOrEmpty(title)) form.Add(("title", title));
                if (!string.IsNullOrEmpty(version)) form.Add(("version", version));
                if (!string.IsNullOrEmpty(build)) form.Add(("build", build));
                if (!string.IsNullOrEmpty(appKey)) form.Add(("appkey", appKey));
                if (!string.IsNullOrEmpty(sign)) form.Add(("sign", sign));

                var json = await _api.PostFormAsync(
                    "https://api.live.bilibili.com/room/v1/Room/startLive", form.ToArray());

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                int code = root.GetProperty("code").GetInt32();
                result.ApiCode = code;

                Log.Info("Stream", $"开播返回 code={code}");

                var dataEl = root.TryGetProperty("data", out var d0) ? d0 : default;

                // 60024：目标分区需要人脸认证（新设备/异地开播常见）
                if (code == 60024)
                {
                    result.NeedFaceAuth = true;
                    result.Message = "开播前需要先完成人脸认证";

                    if (dataEl.ValueKind == JsonValueKind.Object)
                    {
                        // ⚠ data.qr 是「本次开播被拒」的认证码，
                        //    必须原样交给用户用 B 站 App 扫码，不能当网页打开。
                        //    （人脸认证需要摄像头，桌面端无法完成）
                        if (dataEl.TryGetProperty("qr", out var qrEl) &&
                            qrEl.ValueKind == JsonValueKind.String)
                            result.FaceAuthUrl = qrEl.GetString() ?? "";

                        if (string.IsNullOrEmpty(result.FaceAuthUrl) &&
                            dataEl.TryGetProperty("face_auth_url", out var fa) &&
                            fa.ValueKind == JsonValueKind.String)
                            result.FaceAuthUrl = fa.GetString() ?? "";
                    }

                    // 兜底：用 uid 拼的通用认证入口（只能在 B 站 App 里扫）
                    if (string.IsNullOrEmpty(result.FaceAuthUrl))
                        result.FaceAuthUrl =
                            $"https://www.bilibili.com/blackboard/live/face-auth-middle.html?source_event=400&mid={_api.Uid}";

                    Log.Warn("Stream", "需要人脸认证: " + result.FaceAuthUrl);
                    return result;
                }

                if (code != 0)
                {
                    string rawMsg = GetStr(root, "message");
                    result.Message = code switch
                    {
                        60034 => "系统维护中，仅支持直播姬开播",
                        60043 => "该分区暂不支持开播",
                        _ => $"开播失败 code={code}: {rawMsg}"
                    };

                    // 若返回涉及封禁/切断，顺手查一次 room_init 补全解封时间与剩余时长
                    if (code == 60013 || code == 60027 ||
                        rawMsg.Contains("封") || rawMsg.Contains("禁") || rawMsg.Contains("切断"))
                    {
                        var lockInfo = await _api.GetRoomLockStatusAsync(roomId);
                        if (lockInfo.IsLocked && !string.IsNullOrEmpty(lockInfo.Summary))
                            result.Message += "\n" + lockInfo.Summary;
                    }
                    return result;
                }

                var d = root.GetProperty("data");
                result.LiveKey = GetStr(d, "live_key");

                if (d.TryGetProperty("rtmp", out var rtmp))
                {
                    result.Address = GetStr(rtmp, "addr");
                    result.Code = GetStr(rtmp, "code");
                }

                result.Success = !string.IsNullOrEmpty(result.Address);
                if (result.Success)
                {
                    // 开播成功 → 立刻锁定这份推流码，之后任何自动查询都不会再改变它
                    LockKey(result);
                    Log.Info("Stream", $"开播成功: {result.Address}（推流码已隐藏）");
                }
                else
                {
                    result.Message = "开播成功但未返回推流地址";
                }

                return result;
            }
            catch (Exception ex)
            {
                result.Message = ex.Message;
                Log.Error("Stream", "开播异常", ex);
                return result;
            }
        }

        /// <summary>结束直播</summary>
        public async Task<(bool Ok, string Message)> StopLiveAsync(long roomId)
        {
            try
            {
                var json = await _api.PostFormAsync(
                    "https://api.live.bilibili.com/room/v1/Room/stopLive",
                    ("room_id", roomId.ToString()),
                    ("platform", "pc_link"),
                    ("csrf", _api.CSRF),
                    ("csrf_token", _api.CSRF));

                using var doc = JsonDocument.Parse(json);
                int code = doc.RootElement.GetProperty("code").GetInt32();
                Log.Info("Stream", $"下播返回 code={code}");

                if (code == 0)
                {
                    // 下播后推流码失效，解锁，下次开播重新取
                    UnlockKey();
                }

                return code == 0
                    ? (true, "已结束直播")
                    : (false, $"失败 code={code}: {GetStr(doc.RootElement, "message")}");
            }
            catch (Exception ex)
            {
                Log.Error("Stream", "下播异常", ex);
                return (false, ex.Message);
            }
        }

        // ── 标题 / 分区 ───────────────────────────

        /// <summary>
        /// 更新标题和/或分区。
        /// 返回 (成功, 消息)。注意 code=-1 表示操作太频繁。
        /// </summary>
        public async Task<(bool Ok, string Message)> UpdateRoomInfoAsync(
            long roomId, string title = null, int? areaId = null)
        {
            try
            {
                var form = new List<(string, string)>
                {
                    ("room_id", roomId.ToString()),
                    ("csrf", _api.CSRF),
                    ("csrf_token", _api.CSRF)
                };
                if (!string.IsNullOrEmpty(title)) form.Add(("title", title));
                if (areaId.HasValue) form.Add(("area_id", areaId.Value.ToString()));

                var json = await _api.PostFormAsync(
                    "https://api.live.bilibili.com/room/v1/Room/update", form.ToArray());

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                int code = root.GetProperty("code").GetInt32();

                string msg = code switch
                {
                    0 => "已保存",
                    -1 => "操作太频繁，请稍后再试",
                    60009 => "该分区已下线",
                    65530 => "登录已失效，请重新扫码",
                    3 => "未登录或鉴权失败",
                    _ => $"失败 code={code}"
                };

                Log.Info("Stream", $"更新开播信息: {msg}");
                return (code == 0, msg);
            }
            catch (Exception ex)
            {
                Log.Error("Stream", "更新开播信息异常", ex);
                return (false, ex.Message);
            }
        }

        // ── 封面 ──────────────────────────────────

        /// <summary>
        /// 上传封面图到 B 站图床，返回 .hdslb.com 的 URL。
        /// 图片限制：JPEG/PNG，≤5MB，建议 ≥1146x717。
        /// </summary>
        public async Task<(bool Ok, string Url, string Message)> UploadCoverAsync(byte[] imageBytes)
        {
            try
            {
                if (imageBytes == null || imageBytes.Length == 0)
                    return (false, null, "图片为空");
                if (imageBytes.Length > 5 * 1024 * 1024)
                    return (false, null, "图片超过 5MB");

                string b64 = "data:image/jpeg;base64," + Convert.ToBase64String(imageBytes);

                var json = await _api.PostFormAsync(
                    "https://member.bilibili.com/x/vu/web/cover/up",
                    ("csrf", _api.CSRF),
                    ("cover", b64));

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                int code = root.GetProperty("code").GetInt32();

                if (code != 0)
                    return (false, null, $"上传失败 code={code}");

                var url = GetStr(root.GetProperty("data"), "url");
                Log.Info("Stream", "封面已上传: " + url);
                return (true, url, "上传成功");
            }
            catch (Exception ex)
            {
                Log.Error("Stream", "上传封面异常", ex);
                return (false, null, ex.Message);
            }
        }

        /// <summary>把已上传的封面 URL 提交给直播间（可同时改标题）</summary>
        public async Task<(bool Ok, string Message)> UpdateCoverAsync(
            string coverUrl, string title = null)
        {
            try
            {
                if (string.IsNullOrEmpty(coverUrl) || !coverUrl.Contains("hdslb.com"))
                    return (false, "封面地址必须在 .hdslb.com 域名下");

                var form = new List<(string, string)>
                {
                    ("csrf", _api.CSRF),
                    ("csrf_token", _api.CSRF),
                    ("platform", "web"),
                    ("build", "1"),
                    ("cover", coverUrl)
                };
                if (!string.IsNullOrEmpty(title)) form.Add(("title", title));

                var json = await _api.PostFormAsync(
                    "https://api.live.bilibili.com/xlive/app-blink/v1/preLive/UpdatePreLiveInfo",
                    form.ToArray());

                using var doc = JsonDocument.Parse(json);
                int code = doc.RootElement.GetProperty("code").GetInt32();
                string msg = code == 0 ? "封面已更新" : $"失败 code={code}";
                Log.Info("Stream", msg);
                return (code == 0, msg);
            }
            catch (Exception ex)
            {
                Log.Error("Stream", "更新封面异常", ex);
                return (false, ex.Message);
            }
        }

        // ── 分区列表 ──────────────────────────────

        /// <summary>分区列表缓存（很少变，不必每次都拉）</summary>
        private static List<LiveArea> _areaCache;

        /// <summary>
        /// 拉取分区列表（两级树）。结果扁平化成 LiveArea 列表。
        /// </summary>
        public async Task<List<LiveArea>> GetAreasAsync()
        {
            // 分区列表基本不变，缓存住，避免每次进页面都请求
            if (_areaCache != null && _areaCache.Count > 0)
                return _areaCache;

            var list = new List<LiveArea>();
            try
            {
                // ⚠ 这个接口不能带 Cookie！
                //   实测带 Cookie 时服务器会挂住不返回（32 秒都没响应），
                //   不带 Cookie 只要 0.5 秒。分区是公开数据，不需要登录态。
                var json = await _api.GetStringAsync(
                    "https://api.live.bilibili.com/room/v1/Area/getList?need_entrance=1&parent_id=0",
                    withCookie: false);

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                if (root.GetProperty("code").GetInt32() != 0) return list;

                // ⚠ 注意：分区接口的 id / parent_id 是「字符串」，不是数字
                foreach (var parent in root.GetProperty("data").EnumerateArray())
                {
                    int pid = (int)GetNumFlexible(parent, "id");
                    string pname = GetStr(parent, "name");

                    if (!parent.TryGetProperty("list", out var subs) || subs.ValueKind != JsonValueKind.Array)
                        continue;

                    foreach (var sub in subs.EnumerateArray())
                    {
                        int sid = (int)GetNumFlexible(sub, "id");
                        if (sid <= 0) continue;   // id=0 是「全部xx」，不是真分区

                        list.Add(new LiveArea
                        {
                            Id = sid,
                            Name = GetStr(sub, "name"),
                            ParentId = pid,
                            ParentName = pname
                        });
                    }
                }

                Log.Info("Stream", $"分区列表已获取: {list.Count} 个子分区");
                if (list.Count > 0) _areaCache = list;
            }
            catch (Exception ex)
            {
                Log.Error("Stream", "获取分区列表异常", ex);
                // 失败时把上次的缓存交回去，界面不至于空着
                if (_areaCache != null) return _areaCache;
            }
            return list;
        }

        /// <summary>兼容数字和字符串两种 JSON 类型</summary>
        private static long GetNumFlexible(JsonElement e, string name)
        {
            if (!e.TryGetProperty(name, out var v)) return 0;
            if (v.ValueKind == JsonValueKind.Number) return v.GetInt64();
            if (v.ValueKind == JsonValueKind.String && long.TryParse(v.GetString(), out long r)) return r;
            return 0;
        }

        private static string GetStr(JsonElement e, string name)
            => e.ValueKind == JsonValueKind.Object &&
               e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? "" : "";
    }
}

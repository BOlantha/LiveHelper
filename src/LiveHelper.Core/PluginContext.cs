using System;
using System.IO;
using System.Text.Json;
using LiveHelper.PluginApi;

namespace LiveHelper.Core
{
    /// <summary>
    /// 每个插件独享的上下文。
    /// 事件只转发给订阅了它的插件，配置按插件 id 隔离。
    /// </summary>
    internal sealed class PluginContext : IPluginContext
    {
        private readonly string _pluginId;
        private readonly LiveSession _session;
        private readonly string _dataDir;
        private Action<DanmakuMessage> _hDanmaku;
        private Action<GiftMessage> _hGift;
        private Action<GuardMessage> _hGuard;
        private Action<SuperChatMessage> _hSuperChat;
        private Action<EnterMessage> _hEnter;
        private Action<System.Collections.Generic.List<OnlineViewerInfo>> _hRank;
        private Action _hWatched;
        private Action<long> _hRoomConnected;
        private Action<bool> _hLiveStatus;
        private bool _detached;

        public PluginContext(string pluginId, LiveSession session)
        {
            _pluginId = pluginId;
            _session = session;
            _dataDir = Path.Combine(AppPaths.PluginsDir, pluginId);
            try { Directory.CreateDirectory(_dataDir); }
            catch (Exception ex) { LiveHelper.Core.Log.Ignore("Core", "创建插件数据目录", ex); }

            // 宿主事件 → 插件事件
            _hDanmaku = m => Safe(DanmakuReceived, m);
            _hGift = m => Safe(GiftReceived, m);
            _hGuard = m => Safe(GuardReceived, m);
            _hSuperChat = m => Safe(SuperChatReceived, m);
            _hEnter = m => Safe(EnterReceived, m);
            _hRank = list => Safe(OnlineRankUpdated, list);
            _hWatched = () =>
            {
                if (IsPaused) return;
                try { WatchedCountChanged?.Invoke(this, EventArgs.Empty); }
                catch (Exception ex) { LiveHelper.Core.Log.Warn("Plugin", "人数变化通知插件失败: " + ex.Message); }
            };
            _hRoomConnected = room => Safe(RoomConnected, room);

            // 开播 / 下播
            _hLiveStatus = live => Safe(LiveStateChanged, live);

            _session.DanmakuReceived += _hDanmaku;
            _session.GiftReceived += _hGift;
            _session.GuardReceived += _hGuard;
            _session.SuperChatReceived += _hSuperChat;
            _session.EnterReceived += _hEnter;
            _session.OnlineRankUpdated += _hRank;
            _session.WatchedChanged += _hWatched;
            _session.RoomConnected += _hRoomConnected;
            _session.LiveStatusChanged += _hLiveStatus;
        }

        /// <summary>卸载时从 LiveSession 上解绑这个插件上下文的转发委托（幂等）。</summary>
        public void Detach()
        {
            if (_detached) return;
            _detached = true;
            try
            {
                _session.DanmakuReceived -= _hDanmaku;
                _session.GiftReceived -= _hGift;
                _session.GuardReceived -= _hGuard;
                _session.SuperChatReceived -= _hSuperChat;
                _session.EnterReceived -= _hEnter;
                _session.OnlineRankUpdated -= _hRank;
                _session.WatchedChanged -= _hWatched;
                _session.RoomConnected -= _hRoomConnected;
                _session.LiveStatusChanged -= _hLiveStatus;
            }
            catch (Exception ex) { LiveHelper.Core.Log.Ignore("Core", "插件上下文退订失败", ex); }
        }

        public event EventHandler<DanmakuMessage> DanmakuReceived;
        public event EventHandler<GiftMessage> GiftReceived;
        public event EventHandler<GuardMessage> GuardReceived;
        public event EventHandler<SuperChatMessage> SuperChatReceived;
        public event EventHandler<EnterMessage> EnterReceived;
        public event EventHandler<System.Collections.Generic.List<OnlineViewerInfo>> OnlineRankUpdated;
        public event EventHandler WatchedCountChanged;
        public event EventHandler<long> RoomConnected;
        public event EventHandler<bool> LiveStateChanged;

        /// <summary>当前是否在直播</summary>
        public bool IsLive
        {
            get
            {
                try { return _session.IsLive; }
                catch { return false; }
            }
        }

        public long CurrentRoomId
        {
            get
            {
                try { return _session.ConnectedRoomId; }
                catch { return 0; }
            }
        }

        public string DataDirectory => _dataDir;

        public IPlayerService Player => _session.Player;

        public ILiveWriter Writer => _session.Writer;

        private ModeratorAdapter _moderator;

        /// <summary>房管能力（删弹幕、禁言）</summary>
        public ILiveModerator Moderator => _moderator ??= new ModeratorAdapter(_session);

        public IViewerService Viewers => _viewerService ??= new ViewerServiceAdapter(_session);

        public int LastOnlineCount => _session.LastOnlineCount;

        public long SelfUid
        {
            get { try { return _session.Uid; } catch { return 0; } }
        }

        /// <summary>按 UID 查头像（插件拿不到 Cookie，这里代查并缓存）</summary>
        public async System.Threading.Tasks.Task<string> GetUserFaceAsync(long uid)
        {
            if (uid <= 0) return "";

            lock (_faceCache)
            {
                if (_faceCache.TryGetValue(uid, out var cached))
                    return cached;
            }

            try
            {
                string face = await _session.Api.GetUserFaceAsync(uid);

                lock (_faceCache)
                {
                    if (_faceCache.Count > 500) _faceCache.Clear();
                    _faceCache[uid] = face;
                }

                return face;
            }
            catch
            {
                return "";
            }
        }

        private static readonly System.Collections.Generic.Dictionary<long, string> _faceCache = new();

        private ViewerServiceAdapter _viewerService;

        /// <summary>把主程序的 ViewerService 包一层给插件用</summary>
        private sealed class ViewerServiceAdapter : IViewerService
        {
            private readonly LiveSession _session;

            public ViewerServiceAdapter(LiveSession session) => _session = session;

            public async System.Threading.Tasks.Task<OnlineSnapshotInfo> FetchAsync(int pageSize = 50)
            {
                var result = new OnlineSnapshotInfo();

                long room = _session.ConnectedRoomId;
                if (room <= 0 && long.TryParse(_session.Config.RoomId, out long r)) room = r;
                if (room <= 0) return result;

                var snap = await _session.Viewers.FetchAsync(room, pageSize);
                if (snap == null) return result;

                result.OnlineNum = snap.OnlineNum;

                foreach (var v in snap.Viewers)
                {
                    result.Viewers.Add(new OnlineViewerInfo
                    {
                        Uid = v.Uid,
                        Name = v.Name,
                        Face = v.Face,
                        Score = v.Score,
                        GuardLevel = v.GuardLevel,
                        MedalLevel = v.MedalLevel,
                        MedalName = v.MedalName,
                        Rank = v.Rank,
                        WealthLevel = v.WealthLevel
                    });
                }

                return result;
            }
        }

        /// <summary>
        /// 暂停中：不向插件转发任何消息事件。
        ///
        /// 插件列表里取消勾选「启用」时设这个 —— 插件还在内存里，
        /// 但不再收到弹幕/礼物，相当于停工。
        ///
        /// 为什么不用卸载：AssemblyLoadContext 卸载容易留引用导致内存泄漏，
        /// 而且插件重建成本高。暂停分发已经满足「停用」的实际需求。
        /// </summary>
        public bool IsPaused { get; set; }

        private void Safe<T>(EventHandler<T> handler, T payload)
        {
            if (IsPaused) return;
            if (handler == null) return;
            try { handler(this, payload); }
            catch (Exception ex) { Core.Log.Error("Plugin", $"[{_pluginId}] 事件处理异常", ex); }
        }

        public void Log(string message)
            => Core.Log.Info("Plugin:" + _pluginId, message);

        public void LogError(string message, Exception ex = null)
            => Core.Log.Error("Plugin:" + _pluginId, message, ex);

        /// <summary>插件里被忽略的异常（Debug 级别才写）</summary>
        public void LogIgnore(string doing, Exception ex = null)
            => Core.Log.Ignore("Plugin:" + _pluginId, doing, ex);

        /// <summary>房管适配器：把 LiveSession 的 API 转成插件接口</summary>
        private sealed class ModeratorAdapter : ILiveModerator
        {
            private readonly LiveSession _session;

            public ModeratorAdapter(LiveSession session) => _session = session;

            private long RoomId
            {
                get
                {
                    try
                    {
                        long r = _session.ConnectedRoomId;
                        if (r > 0) return r;
                        long.TryParse(_session.Config?.RoomId, out r);
                        return r;
                    }
                    catch { return 0; }
                }
            }

            public async System.Threading.Tasks.Task<(bool Ok, string Message)>
                DeleteDanmakuAsync(string danmakuId)
            {
                long room = RoomId;
                if (room <= 0) return (false, "还没连上直播间");

                var api = _session.Api;
                if (api == null) return (false, "接口未就绪");

                return await api.DeleteDanmakuAsync(room, danmakuId);
            }

            public async System.Threading.Tasks.Task<(bool Ok, string Message)>
                SilenceUserAsync(long uid, int hours)
            {
                long room = RoomId;
                if (room <= 0) return (false, "还没连上直播间");

                var api = _session.Api;
                if (api == null) return (false, "接口未就绪");

                return await api.SilenceUserAsync(room, uid, hours);
            }

            public async System.Threading.Tasks.Task<(bool Ok, string Message)>
                UnsilenceUserAsync(long uid)
            {
                long room = RoomId;
                if (room <= 0) return (false, "还没连上直播间");

                var api = _session.Api;
                if (api == null) return (false, "接口未就绪");

                return await api.UnsilenceUserAsync(room, uid);
            }
        }

        // ── 配置（按插件 id 隔离）────────────

        private string ConfigPath => Path.Combine(_dataDir, "config.json");

        public T GetConfig<T>() where T : class, new()
        {
            try
            {
                if (!File.Exists(ConfigPath)) return new T();
                string json = File.ReadAllText(ConfigPath, System.Text.Encoding.UTF8);
                return JsonSerializer.Deserialize<T>(json) ?? new T();
            }
            catch (Exception ex)
            {
                Core.Log.Warn("Plugin", $"[{_pluginId}] 读取配置失败: {ex.Message}");
                return new T();
            }
        }

        public void SaveConfig<T>(T config) where T : class
        {
            try
            {
                string json = JsonSerializer.Serialize(config, new JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
                });
                File.WriteAllText(ConfigPath, json, System.Text.Encoding.UTF8);
            }
            catch (Exception ex)
            {
                Core.Log.Error("Plugin", $"[{_pluginId}] 保存配置失败", ex);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiveHelper.PluginApi;
using DanmakuTts.Tts;

namespace DanmakuTts
{
    public sealed class TtsPlugin : IPlugin
    {
        public string Name => "弹幕朗读";
        public string Version => "0.4.0";

        private IPluginContext _ctx;
        private TtsConfig _config;
        private readonly List<ITtsEngine> _engines = new();
        /// <summary>
        /// 朗读队列。
        ///
        /// 用 List 而不是 Queue：需要按优先级取出，不是先进先出。
        /// 队列通常只有几条，线性扫描找最小优先级完全够快。
        /// </summary>
        private readonly List<SpeakTask> _queue = new();
        private readonly object _lock = new();
        private readonly Dictionary<long, DateTime> _lastSpeakByUser = new();
        private Timer _worker;

        private string _cacheDir;

        public void OnLoad(IPluginContext context)
        {
            _ctx = context;
            _config = _ctx.GetConfig<TtsConfig>();

            _cacheDir = Path.Combine(_ctx.DataDirectory, "cache");
            _ = Task.Run(() => CleanupOldCache(_cacheDir));
            Directory.CreateDirectory(_cacheDir);

            // 注册引擎：微软 Edge 神经语音（首选）→ 百度免费（在线备选）→ Windows 本地语音（离线兜底）
            _engines.Add(new Tts.EdgeTtsEngine());
            _engines.Add(new Tts.BaiduFreeEngine());
            _engines.Add(new Tts.SapiEngine());

            _ctx.Log($"已加载 {_engines.Count} 个语音引擎，缓存目录: {_cacheDir}");

            foreach (var e in _engines)
                _ctx.Log($"  - {e.Name}: {(e.IsAvailable ? "可用" : "不可用(" + e.UnavailableReason + ")")}");

            // 订阅消息
            _ctx.DanmakuReceived += OnDanmaku;
            _ctx.GiftReceived += OnGift;
            _ctx.GuardReceived += OnGuard;
            _ctx.SuperChatReceived += OnSuperChat;
            _ctx.EnterReceived += OnEnter;
            _ctx.RoomConnected += OnRoomConnected;

            // 后台播放线程
            _worker = new Timer(_ => ProcessQueue(), null, 200, 150);

            _ctx.Log("弹幕朗读插件已启动");
        }

        public void OnUnload()
        {
            // 插件卸载必须退订全部事件，否则 PluginContext 还拿着 OnDanmaku 等委托，
            // 卸载后照样往已清空的队列加内容。
            try
            {
                _ctx.DanmakuReceived -= OnDanmaku;
                _ctx.GiftReceived -= OnGift;
            lock (_giftComboLock)
            {
                foreach (var pg in _pendingGifts.Values)
                    try { pg.Timer?.Dispose(); } catch { }
                _pendingGifts.Clear();
            }
                _ctx.GuardReceived -= OnGuard;
                _ctx.SuperChatReceived -= OnSuperChat;
                _ctx.EnterReceived -= OnEnter;
                _ctx.RoomConnected -= OnRoomConnected;
            }
            catch (Exception ex) { _ctx?.LogIgnore("退订弹幕朗读事件", ex); }

            try { _worker?.Dispose(); } catch { }

            lock (_lock) _queue.Clear();

            try
            {
                if (Directory.Exists(_cacheDir))
                    foreach (var f in Directory.GetFiles(_cacheDir))
                        try { File.Delete(f); } catch { }
            }
            catch { }

            _ctx?.Log("弹幕朗读插件已停止");
        }

        public object CreateSettingsView() => new TtsSettingsView(this);

        /// <summary>朗读插件没有独立主界面，只有设置页</summary>
        public object CreateMainView() => null;

        // ── 供设置界面调用 ──────────────────
        public IReadOnlyList<ITtsEngine> Engines => _engines;
        public TtsConfig Config => _config;

        public void SaveConfig()
        {
            _ctx.SaveConfig(_config);
            ApplyVolume();
            _ctx.Log("配置已保存");
        }

        /// <summary>把当前音量应用到播放器（立即生效，不用等下一句）</summary>
        public void ApplyVolume()
        {
            try
            {
                var player = _ctx?.Player;
                if (player != null) player.Volume = _config.Volume;
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>测试发音</summary>
        public Task TestSpeakAsync(string text)
        {
            Enqueue(text, "test", force: true);
            return Task.CompletedTask;
        }

        /// <summary>当前待朗读队列条数</summary>
        public int PendingQueueCount
        {
            get { lock (_lock) return _queue.Count; }
        }

        /// <summary>立刻打断当前正在播的语音，并清空所有待朗读队列</summary>
        public int SkipAndClearQueue()
        {
            int cleared;
            lock (_lock)
            {
                cleared = _queue.Count;
                _queue.Clear();
            }
            try { _ctx?.Player?.StopAll(); }
            catch (Exception ex) { _ctx?.LogIgnore("停止当前语音播放", ex); }
            _ctx?.Log($"已跳过当前语音并清空队列（移除 {cleared} 条）");
            return cleared;
        }

        // ── 消息处理 ────────────────────────

        private void OnDanmaku(object s, DanmakuMessage m)
        {
            if (!_config.Enabled || !_config.ReadDanmaku) return;
            if (!PassFilter(m.UserName, m.Text)) return;
            if (!PassCooldown(m.UserId, "danmaku", _config.DanmakuCooldown)) return;

            string cleanDm = SanitizeForSpeech(m.Text);
            if (string.IsNullOrWhiteSpace(cleanDm)) return;

            string text = Build(cleanDm, new()
            {
                ["USER"] = m.UserName,
                ["DM"] = cleanDm,
                ["MEDAL"] = m.FanMedalName,
                ["LEVEL"] = m.FanMedalLevel.ToString()
            }, "danmaku");

            Enqueue(text, "danmaku");
        }

        /// <summary>
        /// 净化朗读文本：去掉 [dog]/[热词_xxx] 等表情括号占位，
        /// 并把连续重复 4 次以上的字符压缩成 3 次（如「哈哈哈哈哈哈」→「哈哈哈」）。
        /// </summary>
        private static string SanitizeForSpeech(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return "";
            // 去掉 [表情名]
            string s = System.Text.RegularExpressions.Regex.Replace(raw, @"\[[^\]]{1,16}\]", "");
            // 压缩连续重复字符（4 次及以上压成 3 次）
            s = System.Text.RegularExpressions.Regex.Replace(s, @"(.)\1{3,}", "$1$1$1");
            return s.Trim();
        }

        private static void CleanupOldCache(string dir)
        {
            try
            {
                if (!Directory.Exists(dir)) return;
                var cutoff = DateTime.UtcNow.AddDays(-1);
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    try
                    {
                        if (File.GetLastWriteTimeUtc(f) < cutoff)
                            File.Delete(f);
                    }
                    catch { }
                }
            }
            catch { }
        }

        private sealed class PendingGift
        {
            public string UserName;
            public string GiftName;
            public int Count;
            public long TotalPrice;
            public System.Threading.Timer Timer;
        }

        private readonly object _giftComboLock = new();
        private readonly Dictionary<string, PendingGift> _pendingGifts = new();
        private DateTime _lastBlockFileWriteUtc;

        private void OnGift(object s, GiftMessage m)
        {
            if (!_config.Enabled || !_config.ReadGift) return;
            if (!PassFilter(m.UserName, null)) return;

            int windowMs = Math.Clamp(_config.GiftComboWindowMs, 0, 15000);
            if (windowMs <= 0)
            {
                string immediateText = Build(m.GiftName, new()
                {
                    ["USER"] = m.UserName,
                    ["GIFT"] = m.GiftName,
                    ["NUM"] = Math.Max(1, m.Count).ToString(),
                    ["PRICE"] = (m.Price / 1000.0).ToString("0.##")
                }, "gift");
                Enqueue(immediateText, "gift");
                return;
            }

            // 连击合并窗口：同一人连续送同种礼物合并成一句播报，不刷屏
            string key = $"{m.UserName}\0{m.GiftName}";
            lock (_giftComboLock)
            {
                if (_pendingGifts.TryGetValue(key, out var pg))
                {
                    pg.Count += Math.Max(1, m.Count);
                    pg.TotalPrice += m.Price;
                    pg.Timer?.Change(windowMs, Timeout.Infinite);
                }
                else
                {
                    var created = new PendingGift
                    {
                        UserName = m.UserName,
                        GiftName = m.GiftName,
                        Count = Math.Max(1, m.Count),
                        TotalPrice = m.Price
                    };
                    created.Timer = new System.Threading.Timer(_ => FlushGiftCombo(key), null, windowMs, Timeout.Infinite);
                    _pendingGifts[key] = created;
                }
            }
        }

        private void FlushGiftCombo(string key)
        {
            PendingGift pg;
            lock (_giftComboLock)
            {
                if (!_pendingGifts.TryGetValue(key, out pg)) return;
                _pendingGifts.Remove(key);
            }
            try { pg.Timer?.Dispose(); } catch { }

            string text = Build(pg.GiftName, new()
            {
                ["USER"] = pg.UserName,
                ["GIFT"] = pg.GiftName,
                ["NUM"] = pg.Count.ToString(),
                ["PRICE"] = (pg.TotalPrice / 1000.0).ToString("0.##")
            }, "gift");

            Enqueue(text, "gift");
        }

        private void OnGuard(object s, GuardMessage m)
        {
            if (!_config.Enabled || !_config.ReadGuard) return;
            if (!PassFilter(m.UserName, null)) return;

            string text = Build(m.GuardName, new()
            {
                ["USER"] = m.UserName,
                ["GUARD"] = m.GuardName,
                ["NUM"] = m.Count.ToString()
            }, "guard");

            Enqueue(text, "guard");
        }

        private void OnSuperChat(object s, SuperChatMessage m)
        {
            if (!_config.Enabled || !_config.ReadSuperChat) return;
            if (!PassFilter(m.UserName, m.Text)) return;

            string text = Build(m.Text, new()
            {
                ["USER"] = m.UserName,
                ["DM"] = m.Text,
                ["PRICE"] = m.Price.ToString()
            }, "superchat");

            Enqueue(text, "superchat");
        }

        /// <summary>上一次进房播报的时间，用来做全局节流</summary>
        private DateTime _lastEnterAnnounce = DateTime.MinValue;

        private void OnEnter(object s, EnterMessage m)
        {
            if (!_config.Enabled || !_config.ReadEnter) return;
            if (string.IsNullOrWhiteSpace(m.UserName))
            {
                _ctx.Log($"进房跳过：名字为空 uid={m.UserId}");
                return;
            }
            if (!PassFilter(m.UserName, null))
            {
                _ctx.Log($"进房跳过：被黑名单/长度过滤 name={m.UserName}");
                return;
            }

            // 只念粉丝/舰长（可选，默认关）
            if (_config.EnterOnlyFans &&
                string.IsNullOrEmpty(m.FanMedalName) && m.GuardLevel <= 0)
            {
                _ctx.Log($"进房跳过：只念粉丝，{m.UserName} 没有粉丝牌");
                return;
            }

            // 同一人冷却，防止反复进出刷屏（0 = 不限制）
            if (!PassCooldown(m.UserId, "enter", _config.EnterCooldown))
            {
                _ctx.Log($"进房跳过：{m.UserName} 冷却中（{_config.EnterCooldown}秒）");
                return;
            }

            // 全局节流：房间人多时进房消息很密，
            // 不加这个会一直念「欢迎某某」，把正常弹幕全盖了。
            int minInterval = Math.Max(0, _config.EnterMinInterval);
            if (minInterval > 0 &&
                _lastEnterAnnounce != DateTime.MinValue &&
                (DateTime.Now - _lastEnterAnnounce).TotalSeconds < minInterval)
            {
                _ctx.Log($"进房播报过于频繁，跳过: {m.UserName}");
                return;
            }

            string text = Build(m.UserName, new()
            {
                ["USER"] = m.UserName,
                ["MEDAL"] = m.FanMedalName,
                ["LEVEL"] = m.FanMedalLevel.ToString()
            }, "enter");

            _lastEnterAnnounce = DateTime.Now;
            Enqueue(text, "enter");
        }

        /// <summary>
        /// 连上直播间时播报一句「已成功连接至房间 xxx」。
        /// 断开重连也会触发，正好能当做重连提醒。
        /// </summary>
        /// <summary>已经播报过连接的房间号（避免重连时反复念同一句）</summary>
        private long _announcedRoom;

        private void OnRoomConnected(object s, long roomId)
        {
            if (!_config.Enabled || !_config.AnnounceConnect) return;
            if (roomId <= 0) return;

            // 同一个房间只念一次。
            // 断线重连很频繁（网络抖动、B站踢人），每次都念会烦死人。
            if (_announcedRoom == roomId)
            {
                _ctx.Log($"已播报过房间 {roomId}，重连不再重复念");
                return;
            }

            string text = Build($"已成功连接至房间 {roomId}", new()
            {
                ["ROOM"] = roomId.ToString()
            }, "connect");

            _ctx.Log($"连接成功播报: {roomId}");
            _announcedRoom = roomId;

            // force=true：不受队列上限影响，确保一定能念出来
            Enqueue(text, "connect", force: true);
        }

        // ── 过滤 ────────────────────────────

        private bool PassFilter(string user, string content)
        {
            if (!string.IsNullOrWhiteSpace(content))
            {
                int len = content.Length;
                if (len < _config.MinLength || len > _config.MaxLength) return false;
            }

            // 若主窗口右键刚往 config.json 写了新黑名单，自动热重载（免重启生效）
            TryHotReloadBlockUsers();

            if (!string.IsNullOrWhiteSpace(_config.BlockUsers))
            {
                foreach (var u in _config.BlockUsers.Split('\n'))
                {
                    var t = u.Trim();
                    if (t.Length > 0 && user.Contains(t, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
            }

            if (!string.IsNullOrWhiteSpace(content) && !string.IsNullOrWhiteSpace(_config.BlockKeywords))
            {
                foreach (var k in _config.BlockKeywords.Split('\n'))
                {
                    var t = k.Trim();
                    if (t.Length > 0 && content.Contains(t, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
            }

            if (_config.ReadChance < 100)
            {
                if (Random.Shared.Next(100) >= _config.ReadChance) return false;
            }

            return true;
        }

        /// <summary>同一用户冷却检查</summary>
        private bool PassCooldown(long uid, string kind, int seconds)
        {
            if (seconds <= 0) return true;

            string key = kind + ":" + uid;
            long hash = key.GetHashCode();

            lock (_lock)
            {
                if (_lastSpeakByUser.TryGetValue(hash, out var last))
                {
                    if ((DateTime.Now - last).TotalSeconds < seconds) return false;
                }
                _lastSpeakByUser[hash] = DateTime.Now;

                // 清理太旧的记录
                if (_lastSpeakByUser.Count > 500)
                {
                    var cutoff = DateTime.Now.AddMinutes(-5);
                    foreach (var k in _lastSpeakByUser.Where(x => x.Value < cutoff).Select(x => x.Key).ToList())
                        _lastSpeakByUser.Remove(k);
                }
            }
            return true;
        }

        private string Build(string fallback, Dictionary<string, string> vars, string kind)
        {
            string tpl = _config.GetTemplate(kind);
            if (string.IsNullOrWhiteSpace(tpl)) tpl = fallback;

            string result = tpl;
            foreach (var kv in vars)
                result = result.Replace("$" + kv.Key, kv.Value ?? "");

            return result;
        }

        // ── 队列与播放 ──────────────────────

        private sealed class SpeakTask
        {
            public string Text;
            public string Kind;
            public bool Force;

            /// <summary>
            /// 优先级，数字越小越先念。
            ///
            /// 关键设计：**付了钱的事件必须优先**。
            /// 弹幕刷屏时如果按先来后到，礼物消息会排在几十条弹幕后面，
            /// 谢礼物延迟半分钟 —— 观众会觉得被无视。
            ///
            ///   0 = 醒目留言 / 大额礼物（最贵，最不能等）
            ///   1 = 礼物 / 上舰
            ///   2 = 普通弹幕
            ///   3 = 进房 / 其他（最不重要）
            /// </summary>
            public int Priority;

            /// <summary>入队时间，同一优先级按先来后到</summary>
            public DateTime EnqueuedAt = DateTime.Now;

            /// <summary>是不是付费事件（付费的不受队列上限限制，永远不丢）</summary>
            public bool IsPaid => Priority <= 1 || Force;
        }

        /// <summary>
        /// 按类型分配优先级。数字越小越先念。
        /// </summary>
        private static int PriorityOf(string kind, bool force)
        {
            if (force) return 0;          // 测试/连接提示：立刻念

            return kind switch
            {
                "superchat" => 0,         // 醒目留言：付了钱，最优先
                "gift" => 1,              // 礼物
                "guard" => 1,             // 上舰
                "danmaku" => 2,           // 普通弹幕
                "enter" => 3,             // 进房
                _ => 2
            };
        }

        private void Enqueue(string text, string kind, bool force = false)
        {
            if (string.IsNullOrWhiteSpace(text)) return;

            lock (_lock)
            {
                int prio = PriorityOf(kind, force);

                // 弹幕太多时丢最旧的弹幕，但付费事件永远不丢。
                //
                // 这是最关键的一条：队列满的时候，
                // 宁可少念几条弹幕，也不能把礼物消息丢掉。
                int danmakuCount = _queue.Count(t => t.Priority >= 2);

                if (!force && prio >= 2 && danmakuCount >= _config.MaxQueue)
                {
                    // 踢掉队列里最旧的一条非付费消息（弹幕或进房）
                    var oldest = _queue
                        .Where(t => !t.IsPaid)
                        .OrderBy(t => t.EnqueuedAt)
                        .FirstOrDefault();

                    if (oldest != null)
                    {
                        _queue.Remove(oldest);
                        _ctx.Log($"队列已满，丢弃旧消息: {Trim(oldest.Text)}");
                    }
                }

                _queue.Add(new SpeakTask
                {
                    Text = text,
                    Kind = kind,
                    Force = force,
                    Priority = prio
                });
            }
        }

        /// <summary>
        /// 取队列里最该念的一条：优先级最高的，同优先级取最早入队的。
        /// 返回 null 表示队列空了。
        /// </summary>
        private SpeakTask DequeueBest()
        {
            if (_queue.Count == 0) return null;

            var best = _queue
                .OrderBy(t => t.Priority)
                .ThenBy(t => t.EnqueuedAt)
                .First();

            _queue.Remove(best);
            return best;
        }

        private async void ProcessQueue()
        {
            // ⚠ 一次只处理一条。
            //
            //   定时器每 150ms 触发一次，而合成 + 入播放队列可能要更久。
            //   不加这个锁的话，几次触发会并发取走好几条任务，
            //   优先级排序就白做了（谁先合成完谁先播）。
            if (Interlocked.CompareExchange(ref _processing, 1, 0) != 0) return;

            try
            {
                await ProcessOneAsync();
            }
            catch (Exception ex)
            {
                _ctx?.LogError("朗读处理异常", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _processing, 0);
            }
        }

        /// <summary>1 = 正在处理一条任务</summary>
        private int _processing;

        private async Task ProcessOneAsync()
        {
            SpeakTask task = null;
            lock (_lock)
            {
                task = DequeueBest();
            }
            if (task == null) return;

            string file = null;
            try
            {
                var engine = FindEngine(_config.EngineId);

                // 配置的引擎不可用时，自动退到能用的那个。
                // 直接 return 的话用户完全不知道发生了什么，只看到没声音。
                if (engine == null || !engine.IsAvailable)
                {
                    var reason = engine?.UnavailableReason ?? "引擎不存在";
                    _ctx.Log($"[警告] 配置的引擎「{_config.EngineId}」不可用：{reason}");

                    var fallback = _engines.FirstOrDefault(x => x.IsAvailable);
                    if (fallback == null)
                    {
                        _ctx.LogError("没有任何可用的语音引擎，无法朗读。" + reason);
                        return;
                    }

                    _ctx.Log($"[警告] 自动改用可用引擎：{fallback.Name}");
                    engine = fallback;
                }

                // 音量由播放器控制（TTS 引擎多数不支持音量参数）
                _ctx.Player.Volume = _config.Volume;
                _ctx.Log($"设置播放音量 = {_config.Volume}");

                var opts = new Tts.TtsOptions
                {
                    Voice = _config.VoiceId,
                    Volume = _config.Volume,
                    Speed = _config.Speed,
                    Pitch = _config.Pitch
                };

                _ctx.Log($"合成({engine.Name}): {Trim(task.Text)}");
                try
                {
                    file = await engine.SynthesizeAsync(task.Text, opts, _cacheDir, CancellationToken.None);
                }
                catch (Exception exSyn)
                {
                    _ctx.Log($"[警告] 引擎 {engine.Name} 合成失败：{exSyn.Message}");

                    // 若首选是 Edge 神经语音失败，先无缝回退到百度免费在线语音（依然自然流畅）
                    if (engine.Id == "edge-tts")
                    {
                        var baidu = _engines.FirstOrDefault(x => x.Id == "baidu-free" && x.IsAvailable);
                        if (baidu != null)
                        {
                            try
                            {
                                _ctx.Log($"[警告] 自动回退到备用在线引擎：{baidu.Name}");
                                file = await baidu.SynthesizeAsync(task.Text, opts, _cacheDir, CancellationToken.None);
                            }
                            catch (Exception exBaidu)
                            {
                                _ctx.Log($"[警告] 备用引擎 {baidu.Name} 也失败：{exBaidu.Message}");
                                file = null;
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(file))
                    {
                        // 默认不退到 Windows 本地语音（用户嫌难听，突然换声音很出戏）
                        if (!_config.FallbackToLocal)
                        {
                            _ctx.Log("[警告] 未开启「失败时用系统语音兜底」，这条跳过");
                            return;
                        }

                        var local = _engines.FirstOrDefault(x => x.Id == "sapi" && x.IsAvailable)
                                    ?? _engines.FirstOrDefault(x => x.Id != engine.Id && x.IsAvailable);
                        if (local == null)
                        {
                            _ctx.LogError("没有可用的备用引擎，这条弹幕跳过");
                            return;
                        }

                        _ctx.Log($"[警告] 改用本地兜底引擎：{local.Name}");
                        file = await local.SynthesizeAsync(task.Text, opts, _cacheDir, CancellationToken.None);
                    }
                }

                if (!File.Exists(file))
                {
                    _ctx.LogError("合成失败，文件不存在");
                    return;
                }

                bool ok = _ctx.Player.Enqueue(file);
                if (!ok)
                {
                    _ctx.LogError("入队播放失败");
                    try { File.Delete(file); } catch { }
                }
            }
            catch (Exception ex)
            {
                _ctx.LogError($"朗读失败: {ex.Message}", ex);
                if (file != null)
                    try { File.Delete(file); } catch { }
            }
        }

        private ITtsEngine FindEngine(string id)
            => _engines.FirstOrDefault(e => e.Id == id) ?? _engines.FirstOrDefault(e => e.IsAvailable);

        private void TryHotReloadBlockUsers()
        {
            try
            {
                string path = Path.Combine(_ctx.DataDirectory, "config.json");
                if (!File.Exists(path)) return;
                var mtime = File.GetLastWriteTimeUtc(path);
                if (mtime <= _lastBlockFileWriteUtc) return;
                _lastBlockFileWriteUtc = mtime;
                var fresh = System.Text.Json.JsonSerializer.Deserialize<TtsConfig>(File.ReadAllText(path));
                if (fresh != null) _config.BlockUsers = fresh.BlockUsers ?? "";
            }
            catch { }
        }

        private static string Trim(string s)
            => string.IsNullOrEmpty(s) ? "" : (s.Length <= 30 ? s : s.Substring(0, 30) + "…");
    }
}

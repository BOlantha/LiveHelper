using System;
using System.Collections.Generic;
using System.Linq;
using LiveHelper.PluginApi;

namespace AutoReply
{
    /// <summary>
    /// 关键词提醒 / 自动回复。
    ///
    /// 用途：观众问「配置在哪」「什么时候播」这类高频问题，
    ///       命中关键词后自动回一条，或者只在面板上提醒主播。
    ///
    /// 默认「只提醒不发」—— 自动发弹幕有被系统判为刷屏的风险，
    /// 要不要真发由用户自己在设置里开。
    /// </summary>
    public sealed class AutoReplyPlugin : IPlugin
    {
        public string Name => "关键词提醒";
        public string Version => "0.2.0";

        private IPluginContext _ctx;
        private AutoReplyConfig _config;

        /// <summary>每条规则的冷却记录：规则索引 → 上次触发时间</summary>
        private readonly Dictionary<int, DateTime> _lastFire = new();

        /// <summary>发送冷却（B 站限制 5 秒一条，这里再保守一点）</summary>
        private DateTime _lastSend = DateTime.MinValue;
        private const int MinSendGapSeconds = 6;

        /// <summary>命中记录（面板显示用）</summary>
        private readonly List<HitRecord> _hits = new();
        private readonly object _hitLock = new();

        /// <summary>定时公告定时器（每分钟检查一次）</summary>
        private System.Threading.Timer _announceTimer;
        private DateTime _lastAnnounce = DateTime.MinValue;
        private int _announceIndex;
        private DateTime _lastThankAt = DateTime.MinValue;

        public AutoReplyConfig Config => _config;

        internal IPluginContext Context => _ctx;

        public void OnLoad(IPluginContext context)
        {
            _ctx = context;
            _config = _ctx.GetConfig<AutoReplyConfig>();

            // 首次运行给几条示例规则，让用户知道怎么用
            if (_config.Rules.Count == 0)
            {
                _config.Rules.Add(new ReplyRule
                {
                    Keywords = "配置|怎么设置|在哪设置",
                    Reply = "配置在直播间顶部的「插件」页里～",
                    CooldownSeconds = 60
                });
                _config.Rules.Add(new ReplyRule
                {
                    Keywords = "什么时候播|几点播|开播时间",
                    Reply = "开播时间看动态通知哦～",
                    CooldownSeconds = 120
                });
                try { _ctx.SaveConfig(_config); } catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
            }

            _ctx.DanmakuReceived += OnDanmaku;
            _ctx.GiftReceived += OnGift;
            _ctx.GuardReceived += OnGuard;
            _announceTimer = new System.Threading.Timer(_ => TrySendAnnounce(), null,
                TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));

            _ctx.Log($"关键词提醒已加载，{_config.Rules.Count} 条规则，" +
                     $"模式={(_config.RemindOnly ? "只提醒" : "自动回复")}");
        }

        public void OnUnload()
        {
            try { _announceTimer?.Dispose(); } catch { }
            _announceTimer = null;
            try { _ctx.DanmakuReceived -= OnDanmaku; } catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
            try { _ctx.GiftReceived -= OnGift; } catch { }
            try { _ctx.GuardReceived -= OnGuard; } catch { }
        }

        private async void TrySendAnnounce()
        {
            try
            {
                if (_config == null || !_config.Enabled || !_config.AnnounceEnabled) return;
                var lines = (_config.AnnounceText ?? "")
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Where(s => !string.IsNullOrEmpty(s))
                    .ToArray();
                if (lines.Length == 0) return;

                var w = _ctx?.Writer;
                if (w == null || !w.CanWrite || !_ctx.IsLive) return;

                int gapMin = Math.Max(3, _config.AnnounceIntervalMinutes);
                var now = DateTime.Now;
                if (_lastAnnounce != DateTime.MinValue && (now - _lastAnnounce).TotalMinutes < gapMin)
                    return;

                string text = lines[_announceIndex % lines.Length];
                _announceIndex = (_announceIndex + 1) % lines.Length;
                _lastAnnounce = now;
                await w.SendDanmakuAsync(text);
                _ctx.Log($"[定时公告] 已发送({lines.Length}条轮播): {text}");
            }
            catch (Exception ex) { _ctx?.LogIgnore("定时公告异常", ex); }
        }

        private void OnGift(object sender, GiftMessage g)
        {
            if (g == null || _config == null || !_config.Enabled || !_config.ThankGiftEnabled) return;
            if (!g.IsPaid) return;
            double yuan = (g.Price / 1000.0) * Math.Max(1, g.Count);
            if (yuan < Math.Max(0, _config.ThankGiftMinPrice)) return;

            string tpl = string.IsNullOrWhiteSpace(_config.ThankGiftTemplate)
                ? "感谢 $USER 送的 $GIFT！"
                : _config.ThankGiftTemplate;
            string msg = tpl
                .Replace("$USER", g.UserName ?? "老板")
                .Replace("$GIFT", g.GiftName ?? "礼物")
                .Replace("$NUM", Math.Max(1, g.Count).ToString());
            TrySendThank(msg);
        }

        private void OnGuard(object sender, GuardMessage g)
        {
            if (g == null || _config == null || !_config.Enabled || !_config.ThankGiftEnabled) return;
            string tpl = string.IsNullOrWhiteSpace(_config.ThankGuardTemplate)
                ? "感谢 $USER 上舰 $GUARD！"
                : _config.ThankGuardTemplate;
            string msg = tpl
                .Replace("$USER", g.UserName ?? "老板")
                .Replace("$GUARD", g.GuardName ?? "舰长");
            TrySendThank(msg, bypassCooldown: true);
        }

        private void TrySendThank(string msg, bool bypassCooldown = false)
        {
            if (string.IsNullOrWhiteSpace(msg)) return;
            var w = _ctx?.Writer;
            if (w == null || !w.CanWrite || !_ctx.IsLive) return;

            var now = DateTime.UtcNow;
            int cd = Math.Max(5, _config.ThankGiftCooldownSeconds);
            if (!bypassCooldown && (now - _lastThankAt).TotalSeconds < cd) return;
            _lastThankAt = now;

            _ = System.Threading.Tasks.Task.Run(async () =>
            {
                try
                {
                    await w.SendDanmakuAsync(msg);
                    _ctx?.Log($"[自动答谢] 已发送: {msg}");
                }
                catch (Exception ex) { _ctx?.LogIgnore("自动答谢发送失败", ex); }
            });
        }

        /// <summary>命中记录（面板读它）</summary>
        public IReadOnlyList<HitRecord> Hits
        {
            get { lock (_hitLock) return _hits.ToList(); }
        }

        /// <summary>最近的命中（面板订阅这个）</summary>
        public event Action<HitRecord> Hit;

        private void OnDanmaku(object sender, DanmakuMessage m)
        {
            if (!_config.Enabled) return;
            if (m == null || string.IsNullOrWhiteSpace(m.Text)) return;

            try
            {
                var text = m.Text.Trim();
                var now = DateTime.Now;

                for (int i = 0; i < _config.Rules.Count; i++)
                {
                    var rule = _config.Rules[i];
                    if (rule == null || !rule.Enabled) continue;
                    if (string.IsNullOrWhiteSpace(rule.Keywords)) continue;

                    // 冷却中跳过
                    if (_lastFire.TryGetValue(i, out var last) &&
                        (now - last).TotalSeconds < Math.Max(1, rule.CooldownSeconds))
                        continue;

                    string matched = MatchKeyword(text, rule.Keywords);
                    if (matched == null) continue;

                    _lastFire[i] = now;

                    var hit = new HitRecord
                    {
                        Time = now,
                        UserName = m.UserName,
                        UserId = m.UserId,
                        DanmakuText = text,
                        MatchedKeyword = matched,
                        Reply = rule.Reply ?? ""
                    };

                    // 记到面板
                    lock (_hitLock)
                    {
                        _hits.Add(hit);
                        if (_hits.Count > 200) _hits.RemoveAt(0);
                    }

                    try { Hit?.Invoke(hit); } catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

                    _ctx.Log($"关键词命中: [{matched}] {m.UserName}: {text}");

                    // 自动回复（RemindOnly 时不做）
                    if (!_config.RemindOnly && !string.IsNullOrWhiteSpace(rule.Reply))
                        TryReply(rule.Reply);

                    break;   // 一条弹幕只命中第一条规则
                }
            }
            catch (Exception ex)
            {
                _ctx?.LogError("关键词匹配失败", ex);
            }
        }

        /// <summary>在弹幕里找关键词，命中返回那个词，否则 null</summary>
        private static string MatchKeyword(string text, string keywords)
        {
            foreach (var raw in keywords.Split(new[] { '|', '｜', ',' },
                         StringSplitOptions.RemoveEmptyEntries))
            {
                var kw = raw.Trim();
                if (kw.Length == 0) continue;

                if (text.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return kw;
            }
            return null;
        }

        private async void TryReply(string reply)
        {
            try
            {
                var w = _ctx.Writer;
                if (w == null || !w.CanWrite) return;
                if (string.IsNullOrWhiteSpace(reply)) return;
                if (reply.Length > 40)
                {
                    reply = reply.Substring(0, 40);
                    _ctx?.Log("自动回复超过 40 字，已截断后发送");
                }

                // B 站最少 5 秒一条，这里再保守 1 秒，避免撞上限
                if ((DateTime.Now - _lastSend).TotalSeconds < MinSendGapSeconds) return;

                _lastSend = DateTime.Now;
                await w.SendDanmakuAsync(reply);
            }
            catch (Exception ex)
            {
                _lastSend = DateTime.MinValue;   // 发送失败不要把 6 秒间隔也占掉
                _ctx?.LogError("自动回复发送失败", ex);
            }
        }

        /// <summary>清空命中记录（面板上用）</summary>
        public void ClearHits()
        {
            lock (_hitLock) _hits.Clear();
        }

        public object CreateSettingsView() => new AutoReplySettingsView(this);

        public object CreateMainView() => new AutoReplyPanelView(this);
    }

    /// <summary>一次命中</summary>
    public sealed class HitRecord
    {
        public DateTime Time { get; set; }
        public string UserName { get; set; } = "";
        public long UserId { get; set; }
        public string DanmakuText { get; set; } = "";
        public string MatchedKeyword { get; set; } = "";
        public string Reply { get; set; } = "";

        public string TimeText => Time.ToString("HH:mm:ss");
    }
}

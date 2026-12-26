using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Threading;
using LiveHelper.PluginApi;

namespace Stats
{
    /// <summary>
    /// 开播统计：按分钟记弹幕/礼物/在线人数，下播后生成小结。
    ///
    /// 用途：复盘这场直播「哪个时段观众最活跃」「谁贡献最多」，
    ///       而不是只看结束时一个总数。
    /// </summary>
    public sealed class StatsPlugin : IPlugin
    {
        public string Name => "开播统计";
        public string Version => "0.1.1";

        private IPluginContext _ctx;
        private StatsConfig _config;

        private SessionStat _session;
        private readonly object _lock = new();
        private DispatcherTimer _onlineTimer;

        /// <summary>当前这一分钟正在累积的数据</summary>
        private MinuteStat _current;

        /// <summary>最近一场结束的小结（面板显示）</summary>
        private SessionStat _lastSession;

        public StatsConfig Config => _config;
        internal IPluginContext Context => _ctx;

        /// <summary>当前进行中的统计（可能为 null）</summary>
        public SessionStat Current
        {
            get { lock (_lock) return _session; }
        }

        /// <summary>上一场的小结</summary>
        public SessionStat Last
        {
            get { lock (_lock) return _lastSession; }
        }

        /// <summary>统计数据更新（面板订阅）</summary>
        public event Action Changed;

        public void OnLoad(IPluginContext context)
        {
            _ctx = context;
            _config = _ctx.GetConfig<StatsConfig>();

            _ctx.DanmakuReceived += OnDanmaku;
            _ctx.GiftReceived += OnGift;
            _ctx.SuperChatReceived += OnSuperChat;
            _ctx.EnterReceived += OnEnter;
            _ctx.RoomConnected += OnRoomConnected;
            _ctx.LiveStateChanged += OnLiveStateChanged;

            // 之前 NoteOnline 全仓没人调用，PeakOnline 永远 0。插件自己定时采样在线人数。
            _onlineTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
            _onlineTimer.Tick += OnOnlineTick;
            _onlineTimer.Start();

            _ctx.Log($"开播统计已加载（存文件={_config.SaveToFile}）");
        }

        /// <summary>
        /// 下播时收尾并弹出总结窗口。
        ///
        /// 这是「下播闭环」的关键：不弹窗口的话，
        /// 小结只写进日志，用户根本不会去看。
        /// </summary>
        private void OnLiveStateChanged(object sender, bool live)
        {
            if (live) return;          // 开播不处理
            if (!_config.Enabled) return;

            try
            {
                if (_session == null) return;

                // 先结算（内部会把 _lastSession 设好）
                EndSession();

                // 在 UI 线程弹窗
                var stat = _lastSession;
                if (stat == null || stat.TotalDanmaku + stat.TotalGifts == 0) return;

                System.Windows.Application.Current?.Dispatcher.BeginInvoke(
                    new Action(() =>
                    {
                        try
                        {
                            var win = new SummaryWindow(stat, ChooseSummaryPalette());
                            win.Show();
                        }
                        catch (Exception ex)
                        {
                            _ctx?.LogError("弹出总结窗口失败", ex);
                        }
                    }));
            }
            catch (Exception ex)
            {
                _ctx?.LogError("下播处理失败", ex);
            }
        }

        public void OnUnload()
        {
            try { if (_onlineTimer != null) { _onlineTimer.Stop(); _onlineTimer.Tick -= OnOnlineTick; } } catch { }
            _onlineTimer = null;
            try
            {
                _ctx.DanmakuReceived -= OnDanmaku;
                _ctx.GiftReceived -= OnGift;
                _ctx.SuperChatReceived -= OnSuperChat;
                _ctx.EnterReceived -= OnEnter;
                _ctx.RoomConnected -= OnRoomConnected;
                _ctx.LiveStateChanged -= OnLiveStateChanged;
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

            // 退出前把没结束的场次存一下
            EndSession();
        }

        // ── 事件 ─────────────────────────────

        private void OnOnlineTick(object sender, EventArgs e)
        {
            try
            {
                if (_ctx == null || !_config.Enabled) return;
                if (!_ctx.IsLive && _session == null) return;
                NoteOnline(_ctx.LastOnlineCount);
            }
            catch (Exception ex) { _ctx?.LogIgnore("采样在线人数", ex); }
        }

        private void OnRoomConnected(object sender, long roomId)
        {
            if (!_config.Enabled) return;

            // 刚连上（或重连）时开始新的一场 —— 已有进行中的场次就沿用，
            // 断线重连不应该把统计切断。
            lock (_lock)
            {
                if (_session == null)
                    StartSession();
            }
        }

        private void OnDanmaku(object sender, DanmakuMessage m)
        {
            if (!_config.Enabled) return;

            lock (_lock)
            {
                EnsureSession();
                RollMinute();

                _current.Danmaku++;
                _session.TotalDanmaku++;

                if (!string.IsNullOrEmpty(m.UserName))
                {
                    _session.TopTalkers.TryGetValue(m.UserName, out int n);
                    _session.TopTalkers[m.UserName] = n + 1;
                }
            }
        }

        private void OnGift(object sender, GiftMessage m)
        {
            if (!_config.Enabled) return;

            lock (_lock)
            {
                EnsureSession();
                RollMinute();

                // 金瓜子 → 元（1000 金瓜子 = 1 元）
                double yuan = (m.Price / 1000.0) * Math.Max(1, m.Count);

                _current.Gifts++;
                _current.GiftValue += yuan;

                _session.TotalGifts++;
                _session.TotalGiftValue += yuan;

                if (!string.IsNullOrEmpty(m.UserName) && m.IsPaid)
                {
                    _session.TopGifters.TryGetValue(m.UserName, out double v);
                    _session.TopGifters[m.UserName] = v + yuan;
                }
            }
        }

        private void OnSuperChat(object sender, SuperChatMessage m)
        {
            if (!_config.Enabled) return;

            lock (_lock)
            {
                EnsureSession();
                RollMinute();

                _current.SuperChats++;
                _session.TotalSuperChats++;

                _session.TotalGiftValue += m.Price;
                if (!string.IsNullOrEmpty(m.UserName))
                {
                    _session.TopGifters.TryGetValue(m.UserName, out double v);
                    _session.TopGifters[m.UserName] = v + m.Price;
                }
            }
        }

        private void OnEnter(object sender, EnterMessage m)
        {
            if (!_config.Enabled) return;

            lock (_lock)
            {
                EnsureSession();
                RollMinute();

                _current.Enters++;
                _session.TotalEnters++;
            }
        }

        /// <summary>在线人数变化（面板定时调，用来补峰值）</summary>
        public void NoteOnline(int count)
        {
            if (!_config.Enabled || count <= 0) return;

            lock (_lock)
            {
                EnsureSession();
                RollMinute();

                if (count > _current.PeakOnline) _current.PeakOnline = count;
                if (count > _session.PeakOnline) _session.PeakOnline = count;
            }
        }

        /// <summary>记录一个高能切片时间点（返回相对开播时长 HH:mm:ss）</summary>
        public string AddHighlight(string note = "高能打点")
        {
            string stamp;
            lock (_lock)
            {
                EnsureSession();
                var elapsed = DateTime.Now - _session.StartedAt;
                if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
                stamp = $"{(int)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
                _session.Highlights.Add($"{stamp} ({note})");
            }
            _ctx?.Log($"[高能打点] {stamp}");
            Raise();
            return stamp;
        }

        /// <summary>生成高能切片时间轴文本（手动打点 + 弹幕最活跃 Top 3）</summary>
        public string FormatHighlightTimeline(SessionStat stat)
        {
            if (stat == null) return "";
            var sb = new StringBuilder();
            if (stat.Highlights != null && stat.Highlights.Count > 0)
            {
                sb.AppendLine("手动打点：" + string.Join("、", stat.Highlights));
            }
            if (stat.Minutes != null && stat.Minutes.Count > 0)
            {
                var peaks = stat.Minutes
                    .Where(m => m.Danmaku > 0)
                    .OrderByDescending(m => m.Danmaku)
                    .Take(3)
                    .Select(m =>
                    {
                        var rel = m.Time - stat.StartedAt;
                        if (rel < TimeSpan.Zero) rel = TimeSpan.Zero;
                        return $"{(int)rel.TotalHours:D2}:{rel.Minutes:D2}({m.Danmaku}条/分)";
                    })
                    .ToArray();
                if (peaks.Length > 0)
                    sb.AppendLine("弹幕高能峰：" + string.Join("、", peaks));
            }
            return sb.ToString().TrimEnd();
        }

        // ── 场次与分钟滚动 ────────────────────

        private void StartSession()
        {
            _session = new SessionStat
            {
                StartedAt = DateTime.Now,
                EndedAt = DateTime.Now
            };
            _current = NewMinute(DateTime.Now);
            _session.Minutes.Add(_current);

            _ctx?.Log("开始新的统计场次");
            Raise();
        }

        private void EnsureSession()
        {
            if (_session == null) StartSession();
        }

        private static MinuteStat NewMinute(DateTime t) => new MinuteStat
        {
            Time = new DateTime(t.Year, t.Month, t.Day, t.Hour, t.Minute, 0)
        };

        /// <summary>跨分钟就换一个新的分钟桶</summary>
        private void RollMinute()
        {
            var now = DateTime.Now;
            var bucket = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, 0);

            if (_current == null || _current.Time != bucket)
            {
                _current = NewMinute(now);
                _session.Minutes.Add(_current);

                // 太长的场次只留最近 720 分钟（12 小时）
                while (_session.Minutes.Count > 720)
                    _session.Minutes.RemoveAt(0);
            }

            _session.EndedAt = now;
        }

        private LiveHelper.PluginApi.PluginPalette ChooseSummaryPalette()
        {
            try
            {
                // 主程序是深色主题就用深色，否则浅色
                var res = System.Windows.Application.Current?
                    .TryFindResource("TextBrush");

                if (res is System.Windows.Media.SolidColorBrush b)
                {
                    // 文字偏亮 = 深色主题
                    bool dark = (0.299 * b.Color.R + 0.587 * b.Color.G + 0.114 * b.Color.B) > 140;
                    return dark
                        ? LiveHelper.PluginApi.PluginPalette.DarkTheme()
                        : LiveHelper.PluginApi.PluginPalette.LightTheme();
                }
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

            return LiveHelper.PluginApi.PluginPalette.DarkTheme();
        }

        /// <summary>结束当前场次，生成小结并存盘</summary>
        public void EndSession()
        {
            SessionStat done = null;

            lock (_lock)
            {
                if (_session == null) return;

                _session.EndedAt = DateTime.Now;
                done = _session;

                _lastSession = _session;
                _session = null;
                _current = null;
            }

            try
            {
                if (_config.LogSummary)
                    _ctx?.Log(BuildSummaryText(done));

                if (_config.SaveToFile)
                    SaveToFile(done);
            }
            catch (Exception ex)
            {
                _ctx?.LogError("保存统计失败", ex);
            }

            Raise();
        }

        // ── 输出 ─────────────────────────────

        /// <summary>一段可读的小结文字</summary>
        public static string BuildSummaryText(SessionStat s)
        {
            if (s == null) return "";

            var sb = new StringBuilder();
            sb.AppendLine("═══ 本场直播小结 ═══");
            sb.AppendLine($"时长: {s.DurationText}");
            sb.AppendLine($"弹幕: {s.TotalDanmaku} 条");
            sb.AppendLine($"礼物: {s.TotalGifts} 次，共 ¥{s.TotalGiftValue:F1}");
            sb.AppendLine($"醒目留言: {s.TotalSuperChats} 条");
            sb.AppendLine($"进场: {s.TotalEnters} 人次");
            sb.AppendLine($"在线峰值: {s.PeakOnline} 人");

            var top = TopOf(s.TopTalkers, 5);
            if (top.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("发言最多:");
                foreach (var kv in top)
                    sb.AppendLine($"  {kv.Key} — {kv.Value} 条");
            }

            var rich = TopOfDouble(s.TopGifters, 5);
            if (rich.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("送礼最多:");
                foreach (var kv in rich)
                    sb.AppendLine($"  {kv.Key} — ¥{kv.Value:F1}");
            }

            var busiest = s.Minutes.OrderByDescending(m => m.Danmaku).FirstOrDefault();
            if (busiest != null && busiest.Danmaku > 0)
            {
                sb.AppendLine();
                sb.AppendLine($"最活跃时段: {busiest.TimeText}（{busiest.Danmaku} 条弹幕）");
            }

            return sb.ToString();
        }

        private static List<KeyValuePair<string, int>> TopOf(
            Dictionary<string, int> d, int n)
            => d.OrderByDescending(kv => kv.Value).Take(n).ToList();

        private static List<KeyValuePair<string, double>> TopOfDouble(
            Dictionary<string, double> d, int n)
            => d.OrderByDescending(kv => kv.Value).Take(n).ToList();

        private void SaveToFile(SessionStat s)
        {
            try
            {
                var dir = Path.Combine(_ctx.DataDirectory, "sessions");
                Directory.CreateDirectory(dir);

                var file = Path.Combine(dir,
                    s.StartedAt.ToString("yyyy-MM-dd_HHmmss") + ".txt");

                File.WriteAllText(file, BuildSummaryText(s), Encoding.UTF8);
                _ctx?.Log("统计已保存: " + file);
            }
            catch (Exception ex)
            {
                _ctx?.LogError("写统计文件失败", ex);
            }
        }

        private void Raise()
        {
            try { Changed?.Invoke(); } catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        public object CreateSettingsView() => new StatsSettingsView(this);

        public object CreateMainView() => new StatsPanelView(this);
    }
}

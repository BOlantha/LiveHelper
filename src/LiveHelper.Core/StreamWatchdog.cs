using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiveHelper.Core
{
    /// <summary>一次推流状态快照</summary>
    public sealed class StreamHealth
    {
        public bool Active { get; set; }
        public bool Reconnecting { get; set; }

        /// <summary>已推时长（毫秒）</summary>
        public long DurationMs { get; set; }
        /// <summary>已推字节</summary>
        public long Bytes { get; set; }
        /// <summary>当前码率（kbps，由两次采样差值估算）</summary>
        public int Kbps { get; set; }
        /// <summary>累计丢帧</summary>
        public long SkippedFrames { get; set; }
        /// <summary>网络拥塞度 0.0 ~ 1.0</summary>
        public double Congestion { get; set; }
        /// <summary>总帧数</summary>
        public long TotalFrames { get; set; }

        /// <summary>健康度 0~100：码率达标 + 没丢帧 + 没拥塞</summary>
        public int QualityScore { get; set; } = 100;
        /// <summary>预估目标码率（kbps）</summary>
        public int TargetKbps { get; set; }
    }

    /// <summary>
    /// 推流看门狗：
    ///   1) 定时查询 OBS 推流状态，算实时码率、丢帧、健康度
    ///   2) 检测到「正在直播但 OBS 没推了」→ 自动重推
    ///
    /// 为什么需要自动重推：
    ///   校园网、Wi-Fi 抖动都会让 OBS 掉流，
    ///   而 B 站这时仍在直播中，只是没画面。
    ///   不自动重推的话，观众就一直看到黑屏。
    /// </summary>
    public sealed class StreamWatchdog : IDisposable
    {
        private readonly GoLiveService _goLive;
        private CancellationTokenSource _cts;
        private Task _loop;

        // 上次采样，用来算码率
        private long _lastBytes;
        private long _lastTicks;

        // 重连节流，避免疯狂重连
        private DateTime _lastReconnect = DateTime.MinValue;
        private int _reconnectCount;

        // OBS 连接重试节流（连不上时别每 2 秒刷一条日志）
        private DateTime _lastObsRetry = DateTime.MinValue;
        private int _obsRetryDelay = 3;   // 秒，失败后翻倍，最大 30

        /// <summary>启动后先跳过几次检查，等 OBS 推流真正开始</summary>
        private int _warmupTicks;

        /// <summary>推流状态更新（每 2 秒一次）</summary>
        public event Action<StreamHealth> Updated;

        /// <summary>发生时自动重连了一次</summary>
        public event Action<string> AutoReconnected;

        /// <summary>监控停止（推流结束）—— 界面据此收起状态条</summary>
        public event Action Stopped;

        /// <summary>目标码率，用于计算健康度</summary>
        public int TargetKbps { get; set; } = 6000;

        /// <summary>是否正在监控</summary>
        public bool Running => _cts != null && !_cts.IsCancellationRequested;

        /// <summary>
        /// 期望处于直播中（由 UI 在用户点开播后设置）。
        /// 默认 false：程序刚启动时不能假设在直播，
        /// 否则会「直播中却没推流」→ 空转重连。
        /// </summary>
        public bool ExpectLive { get; set; } = false;

        public StreamWatchdog(GoLiveService goLive)
        {
            _goLive = goLive ?? throw new ArgumentNullException(nameof(goLive));
        }

        public void Start()
        {
            if (Running) return;

            _cts = new CancellationTokenSource();
            var ct = _cts.Token;
            _lastBytes = 0;
            _lastTicks = 0;
            _reconnectCount = 0;

            // 刚开播时 OBS 还在建立推流，前几次采样必然是「未在推」，
            // 这时候触发重连纯属多余（还会把刚起来的推流打断）。
            // 先空转 3 次（约 6 秒）再开始判断。
            _warmupTicks = 3;

            _loop = Task.Run(async () =>
            {
                while (!ct.IsCancellationRequested)
                {
                    try
                    {
                        await TickAsync(ct);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Watchdog", "监控异常: " + ex.Message);
                    }

                    try { await Task.Delay(2000, ct); }
                    catch (OperationCanceledException) { break; }
                }
            });

            Log.Info("Watchdog", "推流监控已启动");
        }

        public void Stop()
        {
            try { _cts?.Cancel(); } catch { }
            _cts = null;
            _loop = null;
            Log.Info("Watchdog", "推流监控已停止");

            // 通知界面收起状态条（弹幕页那条）
            try { Stopped?.Invoke(); } catch (Exception ex) { Log.Ignore("Watchdog", "触发 Stopped", ex); }
        }

        private async Task TickAsync(CancellationToken ct)
        {
            // 没连 OBS 就只重试连接，不报错（带退避，避免日志刷屏）
            if (!_goLive.ObsConnected)
            {
                if (!ExpectLive) return;

                if ((DateTime.Now - _lastObsRetry).TotalSeconds < _obsRetryDelay) return;

                _lastObsRetry = DateTime.Now;

                var ok = await _goLive.EnsureObsAsync();
                if (ok)
                {
                    Log.Info("Watchdog", "OBS 已重新连接");
                    _obsRetryDelay = 3;
                }
                else
                {
                    // 指数退避，最多 30 秒试一次
                    _obsRetryDelay = Math.Min(30, _obsRetryDelay * 2);
                    Log.Warn("Watchdog", $"OBS 未连接，{_obsRetryDelay} 秒后重试");
                }
                return;
            }

            // 连着就重置退避
            _obsRetryDelay = 3;

            var (active, durationMs, bytes, congestion, skipped, totalFrames, reconnecting)
                = await _goLive.QueryHealthAsync();

            var h = new StreamHealth
            {
                Active = active,
                Reconnecting = reconnecting,
                DurationMs = durationMs,
                Bytes = bytes,
                SkippedFrames = skipped,
                TotalFrames = totalFrames,
                Congestion = congestion,
                TargetKbps = TargetKbps
            };

            // 算实时码率
            long now = DateTime.Now.Ticks;
            if (_lastTicks > 0 && active && bytes > _lastBytes)
            {
                double sec = (now - _lastTicks) / 1e7;
                if (sec > 0.3)
                    h.Kbps = (int)((bytes - _lastBytes) * 8 / sec / 1000);
            }
            if (active)
            {
                _lastBytes = bytes;
                _lastTicks = now;
            }

            h.QualityScore = Score(h);

            Updated?.Invoke(h);

            // 预热期（刚启动/刚开播）：只上报状态，不判断「中断」，
            // 否则会把正在建立的推流当成断了而去重连。
            if (_warmupTicks > 0)
            {
                _warmupTicks--;
                if (h.Active) _warmupTicks = 0;   // 已经开始推了，直接结束预热
                return;
            }

            // 该直播却没在推 → 自动重推
            if (ExpectLive && !active)
            {
                await TryReconnectAsync(ct);
            }
        }

        private async Task TryReconnectAsync(CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            if (!ExpectLive) return;

            // 至少间隔 10 秒才重连一次，避免刷屏
            if ((DateTime.Now - _lastReconnect).TotalSeconds < 10) return;

            _lastReconnect = DateTime.Now;

            // 再确认一次：可能是采样抖动，实际上还在推
            var (stillActive, _, _, _, _, _, _) = await _goLive.QueryHealthAsync();
            // await 期间用户可能已经点了「关闭直播」并 Stop 了看门狗；旧 tick 不能再把 OBS 推起来
            ct.ThrowIfCancellationRequested();
            if (!ExpectLive) return;
            if (stillActive)
            {
                Log.Info("Watchdog", "复检发现仍在推流，忽略本次误判");
                return;
            }

            _reconnectCount++;
            Log.Warn("Watchdog", $"确认推流中断，正在自动重连（第 {_reconnectCount} 次）");

            try
            {
                ct.ThrowIfCancellationRequested();
                if (!ExpectLive) return;
                await _goLive.RestartStreamAsync(ct);
                if (ct.IsCancellationRequested || !ExpectLive) return;
                AutoReconnected?.Invoke("推流已自动恢复");
                _reconnectCount = 0;     // 成功了就重置计数
            }
            catch (OperationCanceledException)
            {
                return;   // 用户下播/看门狗停止：不算重连失败
            }
            catch (System.Net.WebSockets.WebSocketException)
            {
                // 这类错误是 OBS 连接断了，EnsureObsAsync 会在下个周期重连，
                // 不算重连失败，避免日志刷屏
                Log.Warn("Watchdog", "OBS 连接已断开，等待重新连接");
            }
            catch (Exception ex)
            {
                Log.Warn("Watchdog", "自动重连未成功: " + ex.Message);
                if (_reconnectCount >= 5)
                {
                    AutoReconnected?.Invoke("多次自动重连失败，请检查 OBS 是否在运行");
                    _reconnectCount = 0;
                }
            }
        }

        /// <summary>健康度评分</summary>
        private static int Score(StreamHealth h)
        {
            if (!h.Active) return 0;

            int score = 100;

            // 丢帧扣分：超过 1% 开始扣
            if (h.TotalFrames > 0)
            {
                double dropRate = (double)h.SkippedFrames / h.TotalFrames;
                if (dropRate > 0.01)
                    score -= Math.Min(60, (int)(dropRate * 200));
            }

            // 拥塞扣分
            if (h.Congestion > 0.1)
                score -= Math.Min(30, (int)(h.Congestion * 50));

            // 码率明显低于目标扣分
            if (h.TargetKbps > 0 && h.Kbps > 0)
            {
                double ratio = (double)h.Kbps / h.TargetKbps;
                if (ratio < 0.6) score -= 25;
                else if (ratio < 0.8) score -= 10;
            }

            // 重连中直接判低分
            if (h.Reconnecting) score = Math.Min(score, 20);

            return Math.Max(0, Math.Min(100, score));
        }

        public void Dispose() => Stop();
    }
}

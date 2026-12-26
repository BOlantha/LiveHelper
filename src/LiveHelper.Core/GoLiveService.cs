using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiveHelper.Core
{
    /// <summary>一键开播的每一步结果</summary>
    public sealed class GoLiveResult
    {
        public bool Success { get; set; }
        public string Message { get; set; } = "";

        /// <summary>是否需要人脸认证</summary>
        public bool NeedFaceAuth { get; set; }
        public string FaceAuthUrl { get; set; } = "";

        /// <summary>是否已经让 OBS 开始推流</summary>
        public bool ObsStarted { get; set; }

        /// <summary>OBS 是否连上了（没连上就只开播，不自动推流）</summary>
        public bool ObsConnected { get; set; }

        public string StreamAddress { get; set; } = "";
        public string StreamKey { get; set; } = "";
    }

    /// <summary>
    /// 一键开播：申请开播 → 拿推流码 → 写进 OBS → 让 OBS 开始推流。
    ///
    /// 这样用户只需要点一次按钮，不用手动改 OBS 配置、也不用重启 OBS。
    /// </summary>
    public sealed class GoLiveService : IDisposable
    {
        private readonly StreamService _stream;
        private ObsWebSocket _obs;
        private readonly SemaphoreSlim _streamGate = new SemaphoreSlim(1, 1);

        /// <summary>用户手动断开过（这种情况下不再自动重连）</summary>
        private bool _userDisconnected;

        /// <summary>自动重连定时器</summary>
        private System.Timers.Timer _reconnectTimer;

        /// <summary>OBS 连接状态变化（true=已连接）</summary>
        public event Action<bool> ObsConnectionChanged;

        /// <summary>开播/停播时是否同步开始/停止 OBS 本地录制（由外部注入实时读配置）</summary>
        public Func<bool> ShouldAutoRecord { get; set; }

        /// <summary>
        /// OBS 连接设置。
        ///
        /// 为空时用「本机 + 自动读 OBS 配置」的旧路径；
        /// 用户填了 IP / 端口 / 密码就用填的（可以是局域网另一台机器）。
        /// </summary>
        public sealed class ObsEndpoint
        {
            /// <summary>留空 = 本机自动探测</summary>
            public string Host { get; set; } = "";
            public int Port { get; set; } = 4455;
            public string Password { get; set; } = "";

            public bool IsManual => !string.IsNullOrWhiteSpace(Host);

            public override string ToString() =>
                IsManual ? $"{Host}:{Port}" : "本机（自动探测）";
        }

        /// <summary>当前使用的 OBS 连接设置</summary>
        public ObsEndpoint Endpoint { get; } = new ObsEndpoint();

        public GoLiveService(StreamService stream)
        {
            _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        }

        /// <summary>Session.Dispose 时停掉 OBS 重连定时器并释放 OBS WebSocket。</summary>
        public void Dispose()
        {
            try { _reconnectTimer?.Stop(); _reconnectTimer?.Dispose(); } catch { }
            _reconnectTimer = null;
            try { _obs?.DisposeAsync().AsTask().Wait(500); } catch { }
            _obs = null;
        }

        /// <summary>OBS 是否已连接</summary>
        public bool ObsConnected => _obs != null && _obs.IsConnected;

        /// <summary>尝试连接本机 OBS（连不上不抛异常）</summary>
        public async Task<bool> EnsureObsAsync()
        {
            // 手动断开后如果用户又调这个（比如点了「连接」），
            // 说明他想重连，清掉手动标志
            _userDisconnected = false;

            if (ObsConnected) return true;

            // 连接断了就丢掉旧的，重新建
            if (_obs != null)
            {
                try { await _obs.DisposeAsync(); } catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
                _obs = null;
            }

            try
            {
                if (Endpoint.IsManual)
                {
                    // 用户填了地址（可能是局域网另一台机器）——直接用
                    Log.Info("GoLive", $"连接指定 OBS: {Endpoint}");
                    _obs = await ObsWebSocket.ConnectToAsync(
                        Endpoint.Host, Endpoint.Port, Endpoint.Password);
                }
                else
                {
                    // 本机：先确认 OBS 有没有开 WebSocket
                    var (_, _, enabled) = ObsWebSocket.ReadConfig();

                    if (!enabled)
                    {
                        // 没开就自动打开 —— 用户不用去 OBS 里翻「工具 → WebSocket 服务器设置」。
                        // 改完配置 OBS 若正在运行需要重启才生效，这里如实告诉用户。
                        var ws = ObsConfigWriter.EnsureWebSocketEnabled();

                        if (!ws.Enabled)
                        {
                            Log.Warn("GoLive", "自动启用 OBS WebSocket 失败: " + ws.Message);
                            return false;
                        }

                        Log.Info("GoLive", "已启用 OBS WebSocket: " + ws.Message);

                        // 尝试再读一次（如果 OBS 没在运行，配置已经改好，下次启动就生效）
                        var (_, _, nowEnabled) = ObsWebSocket.ReadConfig();
                        if (!nowEnabled)
                        {
                            Log.Warn("GoLive", "WebSocket 配置已改但尚未生效（OBS 需重启）");
                            return false;
                        }
                    }

                    _obs = await ObsWebSocket.ConnectAsync();
                }

                Log.Info("GoLive", $"已连接到 OBS（{Endpoint}）");

                _userDisconnected = false;
                ObsConnectionChanged?.Invoke(true);
                StartReconnectWatch();

                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("GoLive", "连接 OBS 失败: " + ex.Message);
                _obs = null;
                ObsConnectionChanged?.Invoke(false);
                return false;
            }
        }

        /// <summary>
        /// 用户手动断开 OBS。
        ///
        /// 断开后**不再自动重连** —— 用户主动断的，就别自作聪明连回去。
        /// 要恢复的话调 EnsureObsAsync 或再点一次连接。
        /// </summary>
        public async Task DisconnectObsAsync()
        {
            _userDisconnected = true;
            StopReconnectWatch();

            if (_obs != null)
            {
                try { await _obs.DisposeAsync(); } catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
                _obs = null;
            }

            Log.Info("GoLive", "已手动断开 OBS 连接");
            ObsConnectionChanged?.Invoke(false);
        }

        /// <summary>
        /// 开始监视连接。断了就自动重连。
        ///
        /// 时机：OBS 可能中途重启、崩溃、或者用户改了设置，
        /// 这些情况下连接都会断。不自动重连的话，等用户点开播时才发现
        /// 「OBS 未连接」，那时候已经晚了。
        /// </summary>
        private void StartReconnectWatch()
        {
            StopReconnectWatch();

            _reconnectTimer = new System.Timers.Timer(5000) { AutoReset = true };
            _reconnectTimer.Elapsed += async (s, e) =>
            {
                try
                {
                    // 用户主动断开的，不自动连
                    if (_userDisconnected) return;

                    // 还连着，什么都不做
                    if (ObsConnected) return;

                    Log.Info("GoLive", "检测到 OBS 连接断开，尝试重连…");

                    // EnsureObsAsync 内部会重建连接
                    bool ok = await EnsureObsAsync();
                    if (ok)
                    {
                        Log.Info("GoLive", "OBS 自动重连成功");
                    }
                }
                catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
            };
            _reconnectTimer.Start();
        }

        private void StopReconnectWatch()
        {
            try
            {
                _reconnectTimer?.Stop();
                _reconnectTimer?.Dispose();
            }
            catch { }
            _reconnectTimer = null;
        }

        /// <summary>
        /// 完整开播流程。
        /// autoPush=true 时会自动让 OBS 开始推流。
        /// </summary>
        public async Task<GoLiveResult> GoLiveAsync(
            long roomId, int areaId, string title, bool autoPush = true)
        {
            var result = new GoLiveResult();

            // ⚠ 先检查 OBS，再申请推流码。
            //
            //   原因：startLive 每调用一次都会生成**新的** trid，旧的立刻失效。
            //   如果先申请了推流码、才发现 OBS 没连上，这个码既写不进 OBS、
            //   也不会被使用 —— 白白浪费一次，用户还得多点一次重新获取。
            //
            //   autoPush=true 表示「要自动推流」，那 OBS 必须在；
            //   autoPush=false 是「只要码」，直接申请。
            bool obsReady = false;
            if (autoPush)
            {
                obsReady = await EnsureObsAsync();
                result.ObsConnected = obsReady;

                if (!obsReady)
                {
                    // ⚠ 连不上不等于什么都不做。
                    //
                    //   WebSocket 没启用时上面已经自动把配置改好了，
                    //   只是 OBS 正在运行、没法热生效而已。
                    //   这种情况照样申请推流码，然后写进 OBS 配置文件 ——
                    //   用户重启 OBS 点「开始推流」就能用，码没有浪费。
                    var ws = ObsConfigWriter.EnsureWebSocketEnabled();

                    if (ws.Enabled)
                    {
                        Log.Info("GoLive", "OBS WebSocket 配置就绪但暂时连不上（可能需要重启 OBS），" +
                            "继续申请推流码并写入配置");
                    }
                    else
                    {
                        // 连配置都改不了（没装 OBS / 版本太老）—— 这时才真的拦下来
                        result.Success = false;
                        result.Message =
                            "OBS 没有连接，也没法自动配置 WebSocket。" + ws.Message + "\n\n" +
                            "如果只想拿码、自己手动填进 OBS，请关掉「自动推流」再试。";
                        Log.Warn("GoLive", "OBS 完全不可用，拒绝申请推流码（避免浪费）");
                        return result;
                    }
                }
            }

            // 1) 申请开播（内部会拿到推流码并锁定）
            Log.Info("GoLive", "开始一键开播");
            var key = await _stream.StartLiveAsync(roomId, areaId, title);

            result.StreamAddress = key.Address;
            result.StreamKey = key.Code;

            if (key.NeedFaceAuth)
            {
                result.NeedFaceAuth = true;
                result.FaceAuthUrl = key.FaceAuthUrl;
                result.Message = "需要人脸认证";
                Log.Warn("GoLive", "开播被拦：需要人脸认证");
                return result;
            }

            if (!key.Success)
            {
                result.Message = key.Message;
                Log.Warn("GoLive", "开播失败: " + key.Message);
                return result;
            }

            result.Success = true;
            result.Message = "已开播";

            // 2) 有 OBS 就自动写码并推流
            if (!autoPush) return result;

            // OBS 在开头已经检查过并连上了，这里直接用
            if (!obsReady) return result;

            try
            {
                // ⚠ OBS 在推流中不允许修改推流设置（会报
                //   "You cannot change stream service settings while streaming."）
                // 所以必须先停掉旧的推流，再写码，最后重新开始。
                var (active, _) = await _obs.GetStreamStatusAsync();
                if (active)
                {
                    Log.Info("GoLive", "OBS 正在推流，先停止以便写入新的推流码");
                    await _obs.StopStreamAsync();

                    // 等 OBS 真正停下来，否则紧接着写设置还是会被拒
                    for (int i = 0; i < 10; i++)
                    {
                        await Task.Delay(400);
                        var (still, _) = await _obs.GetStreamStatusAsync();
                        if (!still) break;
                    }
                }

                // 推流码刚拿到，写进 OBS
                try
                {
                    await _obs.SetStreamKeyAsync(key.Address, key.Code);
                }
                catch (Exception ex)
                {
                    // 万一还是写不进去（OBS 停得慢），记录但不中断，
                    // 至少要把推流启动起来，用户还能手动改码
                    Log.Warn("GoLive", "写入推流码失败（OBS 可能还在推流）: " + ex.Message);
                }

                await _obs.StartStreamAsync();
                result.ObsStarted = true;
                if (ShouldAutoRecord?.Invoke() == true)
                    await _obs.StartRecordAsync();
                result.Message = "已开播并开始推流";
                Log.Info("GoLive", "一键开播完成：已让 OBS 开始推流");
            }
            catch (Exception ex)
            {
                Log.Error("GoLive", "自动推流失败", ex);
                result.Message = "已开播，但让 OBS 自动推流失败：" + ex.Message;
            }

            return result;
        }

        /// <summary>停止推流并下播</summary>
        public async Task<(bool Ok, bool ObsStopped, string Message)> StopAllAsync(long roomId)
        {
            // 与 RestartStreamAsync 共用同一把门：如果看门狗正在自动重推，
            // 下播必须等它彻底退出后再执行，不能在它后面被 StartStream 重新推起来。
            await _streamGate.WaitAsync();
            try
            {
                bool obsStopped = false;
                if (ObsConnected)
                {
                    try
                    {
                        await _obs.StopStreamAsync();
                        if (ShouldAutoRecord?.Invoke() == true)
                            await _obs.StopRecordAsync();
                        await Task.Delay(300);
                        var (still, _) = await _obs.GetStreamStatusAsync();
                        obsStopped = !still;
                        if (!obsStopped) Log.Warn("GoLive", "下播时 OBS 仍在推流");
                    }
                    catch (Exception ex) { Log.Warn("GoLive", "停止 OBS 推流失败: " + ex.Message); }
                }
                else
                {
                    Log.Warn("GoLive", "下播时 OBS 未连接，无法确认本地推流已停止");
                }

                var (ok, msg) = await _stream.StopLiveAsync(roomId);
                if (ok && !obsStopped)
                    msg = "已下播；但 OBS 推流未确认停止（可能还在推）——请在 OBS 里手动点「停止推流」";
                return (ok, obsStopped, msg);
            }
            finally { _streamGate.Release(); }
        }

        /// <summary>获取 OBS 场景列表与当前场景</summary>
        public async Task<(string Current, System.Collections.Generic.List<string> Scenes)> GetObsScenesAsync()
        {
            if (_obs == null || !_obs.IsConnected)
                return ("", new System.Collections.Generic.List<string>());
            return await _obs.GetSceneListAsync();
        }

        /// <summary>切换 OBS 场景</summary>
        public async Task<bool> SwitchObsSceneAsync(string sceneName)
        {
            if (_obs == null || !_obs.IsConnected) return false;
            return await _obs.SetCurrentSceneAsync(sceneName);
        }

        /// <summary>
        /// 直播间被封禁/切断时的应急处理：立刻停掉 OBS 推流。
        ///
        /// 为什么不直接用 StopAllAsync：
        ///   1. 这时候 B 站那边已经不会正常响应 stopLive 了（房间都没了），
        ///      调它多半失败，但**本地 OBS 必须停** —— 继续推是白费带宽和电。
        ///   2. OBS 可能没连 WebSocket（用户没重启 OBS），连不上就停不了，
        ///      这时候要如实告诉用户手动处理，别让他以为已经停了。
        ///
        /// 返回 (是否真的停了, 给用户看的说明)。
        /// </summary>
        public async Task<(bool Stopped, string Message)> EmergencyStopStreamAsync()
        {
            // 与 RestartStreamAsync/StopAllAsync 共用门：不能在自动重连写入 StartStream 的同时停流
            await _streamGate.WaitAsync();
            try
            {
            // ① 优先：通过 WebSocket 让 OBS 停
            if (ObsConnected)
            {
                try
                {
                    await _obs.StopStreamAsync();
                    await Task.Delay(500);

                    var (still, _) = await _obs.GetStreamStatusAsync();
                    if (!still)
                    {
                        Log.Info("GoLive", "直播间被切断，已自动停止 OBS 推流");
                        return (true, "已自动停止 OBS 推流");
                    }

                    Log.Warn("GoLive", "应急停止推流后 OBS 仍在推流");
                    return (false, "OBS 仍在推流，请手动点「停止推流」");
                }
                catch (Exception ex)
                {
                    Log.Warn("GoLive", "应急停止推流失败: " + ex.Message);
                    return (false, "停止 OBS 推流失败，请手动点「停止推流」");
                }
            }

            // ② WebSocket 没连上：没法远程停，只能提示
            //    （不尝试改配置文件 —— OBS 运行时改配置不会立即生效）
            Log.Warn("GoLive", "直播间被切断，但 OBS 未连接，无法自动停止推流");

            bool obsRunning = ObsConfigWriter.IsObsRunning();
            return (false, obsRunning
                ? "OBS 未连接 WebSocket，无法自动停止 —— 请手动点 OBS 的「停止推流」"
                : "OBS 未运行，无需处理");
            }
            finally { _streamGate.Release(); }
        }
        /// <summary>
        /// 查询推流健康度（给看门狗用）。
        /// 返回 (是否在推, 时长ms, 字节数, 拥塞度, 丢帧, 总帧, 是否重连中)
        /// </summary>
        public async Task<(bool Active, long DurationMs, long Bytes, double Congestion,
            long SkippedFrames, long TotalFrames, bool Reconnecting)> QueryHealthAsync()
        {
            if (!ObsConnected)
                return (false, 0, 0, 0, 0, 0, false);

            try
            {
                var d = await _obs.RequestAsync("GetStreamStatus");
                if (d.ValueKind != System.Text.Json.JsonValueKind.Object)
                    return (false, 0, 0, 0, 0, 0, false);

                bool active = d.TryGetProperty("outputActive", out var a) && a.ValueKind == System.Text.Json.JsonValueKind.True;
                bool reconn = d.TryGetProperty("outputReconnecting", out var rc) && rc.ValueKind == System.Text.Json.JsonValueKind.True;

                long dur = d.TryGetProperty("outputDuration", out var t) ? t.GetInt64() : 0;
                long bytes = d.TryGetProperty("outputBytes", out var b) ? b.GetInt64() : 0;
                long skipped = d.TryGetProperty("outputSkippedFrames", out var sk) ? sk.GetInt64() : 0;
                long total = d.TryGetProperty("outputTotalFrames", out var tf) ? tf.GetInt64() : 0;

                double cong = 0;
                if (d.TryGetProperty("outputCongestion", out var cg) &&
                    cg.ValueKind == System.Text.Json.JsonValueKind.Number)
                    cong = cg.GetDouble();

                return (active, dur, bytes, cong, skipped, total, reconn);
            }
            catch (Exception ex) when (IsConnectionError(ex))
            {
                // OBS 连接断了，属于常见情况，安静返回，由 EnsureObsAsync 去重连
                return (false, 0, 0, 0, 0, 0, false);
            }
            catch (Exception ex)
            {
                Log.Warn("GoLive", "查询推流状态失败: " + ex.Message);
                return (false, 0, 0, 0, 0, 0, false);
            }
        }

        /// <summary>是不是连接层错误（OBS 断了/重启了）</summary>
        private static bool IsConnectionError(Exception ex)
        {
            for (var e = ex; e != null; e = e.InnerException)
            {
                if (e is System.Net.WebSockets.WebSocketException) return true;
                if (e is System.IO.IOException) return true;
                if (e is System.Net.Sockets.SocketException) return true;
                if (e is ObjectDisposedException) return true;
            }
            return false;
        }

        /// <summary>重新开始推流（断线恢复用）</summary>
        public async Task RestartStreamAsync(CancellationToken ct = default)
        {
            await _streamGate.WaitAsync(ct);
            try
            {
                ct.ThrowIfCancellationRequested();
                if (!await EnsureObsAsync())
                    throw new InvalidOperationException("OBS 未连接");
                ct.ThrowIfCancellationRequested();

                var (active, _) = await _obs.GetStreamStatusAsync();
                ct.ThrowIfCancellationRequested();
                if (active)
                {
                    await _obs.StopStreamAsync();
                    ct.ThrowIfCancellationRequested();

                    // 等真的停下来，再继续
                    for (int i = 0; i < 10; i++)
                    {
                        await Task.Delay(400, ct);
                        ct.ThrowIfCancellationRequested();
                        var (still, _) = await _obs.GetStreamStatusAsync();
                        if (!still) break;
                    }
                }

                // 真正开始推之前最后确认没被取消（用户点了下播）
                ct.ThrowIfCancellationRequested();
                await _obs.StartStreamAsync();
                Log.Info("GoLive", "已重新开始推流");
            }
            finally { _streamGate.Release(); }
        }
    }
}

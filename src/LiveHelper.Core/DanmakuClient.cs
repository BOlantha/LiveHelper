using System;
using System.Net.WebSockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LiveHelper.Core
{
    /// <summary>
    /// 弹幕 WebSocket 客户端。
    ///
    /// 关键点（M0 实测）：
    ///  1. 认证包里的 uid 必须是「登录用户自己的 UID」，不是主播 UID，传错会直接断开
    ///  2. 每 30 秒发一次心跳
    ///  3. 断线自动重连（指数退避）
    /// </summary>
    public sealed class DanmakuClient : IDisposable
    {
        private readonly BiliApi _api;
        private ClientWebSocket _ws;
        private CancellationTokenSource _cts;
        private Task _receiveTask;
        private Task _heartbeatTask;
        private long _roomId;
        private volatile bool _running;

        public event Action<string> JsonReceived;

        /// <summary>连接状态变化</summary>
        public event Action<bool, string> ConnectionChanged;

        public bool IsConnected => _ws != null && _ws.State == WebSocketState.Open;

        public DanmakuClient(BiliApi api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        public async Task StartAsync(string inputRoom)
        {
            if (_running) return;
            _running = true;
            _cts = new CancellationTokenSource();

            var (roomId, anchorUid) = await _api.GetRealRoomAsync(inputRoom);
            _roomId = roomId;
            Log.Info("Danmaku", $"真实房间号={roomId} 主播UID={anchorUid}");

            _receiveTask = Task.Run(() => ConnectLoopAsync(_cts.Token));
        }

        private async Task ConnectLoopAsync(CancellationToken ct)
        {
            int retry = 0;

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await ConnectOnceAsync(ct);
                    retry = 0;
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Log.Warn("Danmaku", "连接中断: " + ex.Message);
                }
                finally
                {
                    SafeClose();
                    if (_running)
                        ConnectionChanged?.Invoke(false, "连接已断开");
                }

                if (ct.IsCancellationRequested) break;

                // 指数退避：2,4,8,16,30,30...
                retry++;
                int delay = Math.Min(2 << Math.Min(retry - 1, 4), 30);
                Log.Info("Danmaku", $"{delay} 秒后重连（第 {retry} 次）");
                try { await Task.Delay(delay * 1000, ct); }
                catch (OperationCanceledException) { break; }
            }
        }

        private async Task ConnectOnceAsync(CancellationToken ct)
        {
            var (host, token) = await _api.GetDanmakuServerAsync(_roomId);
            Log.Info("Danmaku", $"服务器={host}");

            _ws = new ClientWebSocket();
            _ws.Options.Proxy = null;   // 弹幕长连接同样走本地直连，避免系统代理导致断流
            _ws.Options.SetRequestHeader("Origin", "https://live.bilibili.com");
            _ws.Options.SetRequestHeader("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120 Safari/537.36");

            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                timeout.CancelAfter(TimeSpan.FromSeconds(20));
                await _ws.ConnectAsync(new Uri($"wss://{host}/sub"), timeout.Token);
            }

            Log.Info("Danmaku", "WebSocket 已连接");

            // 认证包
            // protover = 3（brotli）。实测 3 能正常收到弹幕；
            // 改成 2 反而收不到，别乱动。
            var auth = new
            {
                uid = _api.IsLoggedIn ? _api.Uid : 0,
                roomid = _roomId,
                protover = 3,
                platform = "web",
                type = 2,
                key = token
            };
            await SendAsync(DanmakuProtocol.Build(DanmakuProtocol.OpAuth,
                JsonSerializer.Serialize(auth)), ct);

            _disconnectNotified = false;
            _lastHeartbeatOk = DateTime.Now;
            _lastDataReceived = DateTime.Now;

            ConnectionChanged?.Invoke(true, "已连接");

            _heartbeatTask = HeartbeatLoopAsync(ct);
            await ReceiveLoopAsync(ct);
        }

        private async Task HeartbeatLoopAsync(CancellationToken ct)
        {
            try
            {
                while (!ct.IsCancellationRequested && IsConnected)
                {
                    try
                    {
                        await SendAsync(DanmakuProtocol.Build(DanmakuProtocol.OpHeartbeat, ""), ct);
                        _lastHeartbeatOk = DateTime.Now;
                    }
                    catch (Exception ex)
                    {
                        // 心跳发不出去说明连接已经废了 —— 必须报断开，
                        // 否则界面会一直显示「已连接」，实际收不到任何弹幕。
                        Log.Warn("Danmaku", "心跳发送失败，判定连接已断开: " + ex.Message);
                        MarkDisconnected("心跳失败，连接已断开");
                        break;
                    }

                    // 兼容性保护：三次心跳都没收到任何回应（服务端会回 popularity 包）
                    // 说明这条连接已经死了，只是 TCP 层还没报错。
                    if ((DateTime.Now - _lastDataReceived).TotalSeconds > 100)
                    {
                        Log.Warn("Danmaku", "超过 100 秒没收到任何数据，判定连接已断开");
                        MarkDisconnected("长时间无数据，连接已断开");
                        break;
                    }

                    await Task.Delay(30_000, ct);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Log.Warn("Danmaku", "心跳异常: " + ex.Message); }
        }

        private async Task ReceiveLoopAsync(CancellationToken ct)
        {
            var buffer = new byte[65536];
            var frame = new System.IO.MemoryStream();

            try
            {
                while (!ct.IsCancellationRequested && IsConnected)
                {
                    frame.SetLength(0);
                    WebSocketReceiveResult result;
                    do
                    {
                        result = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                        if (result.Count > 0) frame.Write(buffer, 0, result.Count);
                    }
                    while (!result.EndOfMessage);

                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        Log.Warn("Danmaku", "服务器主动关闭了连接");
                        MarkDisconnected("服务器关闭了连接");
                        break;
                    }

                    _lastDataReceived = DateTime.Now;
                    DanmakuProtocol.Parse(frame.ToArray(), OnJson);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                // 连接异常中断（网络抖动、被踢等）
                if (!ct.IsCancellationRequested)
                {
                    Log.Warn("Danmaku", "接收循环异常: " + ex.Message);
                    MarkDisconnected("连接异常断开");
                }
            }
        }

        /// <summary>
        /// 标记连接已断开。
        /// 关键：WebSocket 在服务端断开时 State 不一定变成 Closed，
        /// 所以必须主动 Abort + 置空，否则界面会一直误以为连着。
        /// </summary>
        private void MarkDisconnected(string reason)
        {
            if (_disconnectNotified) return;
            _disconnectNotified = true;

            try { _ws?.Abort(); } catch { }
            try { _ws?.Dispose(); } catch { }
            _ws = null;

            Log.Info("Danmaku", reason);
            ConnectionChanged?.Invoke(false, reason);
        }

        private bool _disconnectNotified;
        private DateTime _lastHeartbeatOk = DateTime.Now;

        /// <summary>最后一次收到服务端数据的时间，用来判断连接是否还活着</summary>
        private DateTime _lastDataReceived = DateTime.Now;

        private void OnJson(string json)
        {
            try { JsonReceived?.Invoke(json); }
            catch (Exception ex) { Log.Error("Danmaku", "消息处理异常", ex); }
        }

        private async Task SendAsync(byte[] packet, CancellationToken ct)
        {
            if (_ws == null || _ws.State != WebSocketState.Open) return;
            await _ws.SendAsync(new ArraySegment<byte>(packet), WebSocketMessageType.Binary, true, ct);
        }

        public void Stop()
        {
            _running = false;
            try { _cts?.Cancel(); } catch { }
            SafeClose();
        }

        private void SafeClose()
        {
            try
            {
                // ⚠ 不能在调用线程（可能是 WPF UI 线程）同步等 CloseAsync 握手：
                //   服务器不回 close 时会卡最多 1 秒（用户反馈登出/重连“卡一下”）。
                //   直接 Abort 立即切掉，Dispose 负责释放。
                if (_ws != null) _ws.Abort();
            }
            catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
            finally
            {
                try { _ws?.Dispose(); } catch { }
                _ws = null;
            }
        }

        public void Dispose()
        {
            Stop();
            try { _cts?.Dispose(); } catch { }
        }
    }
}

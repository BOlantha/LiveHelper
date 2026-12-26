using System;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LiveHelper.Core
{
    /// <summary>
    /// OBS WebSocket 客户端（obs-websocket 5.x，RPC v1）。
    ///
    /// 用来遥控 OBS：
    ///   - 设置推流地址和推流码（SetStreamServiceSettings）
    ///   - 开始/停止推流（StartStream / StopStream）
    ///   - 查询推流状态（GetStreamStatus）
    ///
    /// 这样用户就不用手动改配置、不用重启 OBS，
    /// 一个按钮就能「开播 + 把码写进 OBS + 开始推流」。
    /// </summary>
    public sealed class ObsWebSocket : IAsyncDisposable
    {
        private ClientWebSocket _ws;
        private int _msgId;
        private readonly string _host;
        private readonly int _port;
        private readonly string _password;
        private readonly SemaphoreSlim _lock = new(1, 1);
        private bool _identified;

        public ObsWebSocket(string host = "127.0.0.1", int port = 4455, string password = null)
        {
            _host = host;
            _port = port;
            _password = password;
        }

        public bool IsConnected =>
            _ws != null && _ws.State == WebSocketState.Open && _identified;

        /// <summary>连接已死（断开或认证失效），需要重连</summary>
        public bool IsDead =>
            _ws == null || _ws.State != WebSocketState.Open || !_identified;

        /// <summary>
        /// 一键启用本机 OBS 的 WebSocket，并设一个密码。
        ///
        /// 省掉用户去 OBS 里翻「工具 → WebSocket 服务器设置」的步骤。
        /// 做法：直接改 OBS 的配置文件（和 OBS 自己写的是同一个文件）。
        ///
        /// ⚠ OBS 正在运行时不能改 —— 它退出时会用内存里的设置覆盖回去。
        ///   所以要求 OBS 关闭，或者改完提示用户重启 OBS。
        /// </summary>
        public static (bool Ok, string Message, int Port, string Password) EnableLocal(
            string password = null)
        {
            try
            {
                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string dir = Path.Combine(roaming, "obs-studio", "plugin_config", "obs-websocket");
                string file = Path.Combine(dir, "config.json");

                Directory.CreateDirectory(dir);

                // 生成一个随机密码（用户不用想）
                string pwd = password;
                if (string.IsNullOrWhiteSpace(pwd))
                    pwd = Guid.NewGuid().ToString("N").Substring(0, 16);

                const int port = 4455;

                if (File.Exists(file))
                {
                    // 改现有配置：只动这三个字段，其它保持原样
                    var text = File.ReadAllText(file);

                    using var doc = JsonDocument.Parse(text);
                    var dict = new System.Collections.Generic.Dictionary<string, object>();

                    foreach (var p in doc.RootElement.EnumerateObject())
                    {
                        dict[p.Name] = p.Value.ValueKind switch
                        {
                            JsonValueKind.True => true,
                            JsonValueKind.False => false,
                            JsonValueKind.Number => p.Value.TryGetInt32(out int i) ? i : p.Value.GetDouble(),
                            JsonValueKind.String => p.Value.GetString(),
                            _ => null
                        };
                    }

                    dict["server_enabled"] = true;
                    dict["server_port"] = port;
                    dict["server_password"] = pwd;
                    dict["auth_required"] = true;

                    var json = System.Text.Json.JsonSerializer.Serialize(dict,
                        new JsonSerializerOptions { WriteIndented = true });

                    File.WriteAllText(file, json);
                }
                else
                {
                    // 没有配置就新建一份最小的
                    var obj = new
                    {
                        server_enabled = true,
                        server_port = port,
                        server_password = pwd,
                        auth_required = true,
                        first_load = false
                    };

                    File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(
                        obj, new JsonSerializerOptions { WriteIndented = true }));
                }

                Log.Info("OBS", $"已启用本机 OBS WebSocket，端口 {port}");

                return (true,
                    $"已启用。端口 {port}，密码 {pwd}\n" +
                    "OBS 正在运行的话，需要重启 OBS 才会生效。",
                    port, pwd);
            }
            catch (Exception ex)
            {
                Log.Warn("OBS", "启用 WebSocket 失败: " + ex.Message);
                return (false, "启用失败：" + ex.Message, 4455, null);
            }
        }

        /// <summary>从 OBS 配置文件读出端口和密码</summary>
        public static (int Port, string Password, bool Enabled) ReadConfig()
        {
            try
            {
                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string file = Path.Combine(roaming, "obs-studio", "plugin_config", "obs-websocket", "config.json");
                if (!File.Exists(file)) return (4455, null, false);

                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                var root = doc.RootElement;

                int port = root.TryGetProperty("server_port", out var p) ? p.GetInt32() : 4455;
                string pwd = root.TryGetProperty("server_password", out var pw) ? pw.GetString() : null;
                bool en = root.TryGetProperty("server_enabled", out var e) && e.ValueKind == JsonValueKind.True;

                return (port, pwd, en);
            }
            catch
            {
                return (4455, null, false);
            }
        }

        /// <summary>自动探测并连接本机 OBS</summary>
        public static async Task<ObsWebSocket> ConnectAsync()
        {
            var (port, pwd, enabled) = ReadConfig();
            var client = new ObsWebSocket("127.0.0.1", port, pwd);
            await client.ConnectInternalAsync();
            return client;
        }

        /// <summary>
        /// 连到指定的 OBS（可以是局域网里另一台机器）。
        ///
        /// 用途：OBS 跑在别的电脑上时，用户手动填 IP / 端口 / 密码。
        /// 连上之后照样可以通过 WebSocket 把推流码写进去、启动推流。
        /// </summary>
        public static async Task<ObsWebSocket> ConnectToAsync(
            string host, int port, string password)
        {
            if (string.IsNullOrWhiteSpace(host))
                throw new ArgumentException("OBS 地址不能为空", nameof(host));

            var client = new ObsWebSocket(host.Trim(), port, password);
            await client.ConnectInternalAsync();
            return client;
        }

        /// <summary>连接目标（用于界面显示）</summary>
        public string Endpoint => $"{_host}:{_port}";

        private async Task ConnectInternalAsync()
        {
            _ws = new ClientWebSocket();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            await _ws.ConnectAsync(new Uri($"ws://{_host}:{_port}"), cts.Token);

            // 第一条消息必须是 Hello
            var hello = await ReceiveJsonAsync(cts.Token);
            int rpcVersion = 1;

            JsonElement? auth = null;
            if (hello.TryGetProperty("d", out var d))
            {
                if (d.TryGetProperty("rpcVersion", out var rv)) rpcVersion = rv.GetInt32();
                if (d.TryGetProperty("authentication", out var a)) auth = a;
            }

            var identify = new
            {
                op = 1,
                d = new
                {
                    rpcVersion,
                    authentication = BuildAuth(auth)
                }
            };

            await SendJsonAsync(identify, cts.Token);

            // 等 Identified
            var resp = await ReceiveJsonAsync(cts.Token);
            int op = resp.TryGetProperty("op", out var o) ? o.GetInt32() : -1;
            if (op != 2)
            {
                string err = resp.TryGetProperty("d", out var dd) && dd.TryGetProperty("error", out var er)
                    ? er.GetString() : "未知错误";
                throw new InvalidOperationException("OBS 认证失败: " + err);
            }

            _identified = true;
            Log.Info("Obs", $"已连接到 OBS WebSocket (端口 {_port})");
        }

        /// <summary>obs-websocket 5.x 的认证串：base64(sha256(password + salt)) + challenge</summary>
        private string BuildAuth(JsonElement? auth)
        {
            if (auth == null || string.IsNullOrEmpty(_password)) return null;

            string salt = auth.Value.TryGetProperty("salt", out var s) ? s.GetString() : "";
            string challenge = auth.Value.TryGetProperty("challenge", out var c) ? c.GetString() : "";

            string secret = Sha256Base64(_password + salt);
            return Sha256Base64(secret + challenge);
        }

        private static string Sha256Base64(string input)
        {
            using var sha = SHA256.Create();
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(input));
            return Convert.ToBase64String(hash);
        }

        /// <summary>调用一个 OBS 请求，返回 d.responseData（连接断了会自动重连一次）</summary>
        public async Task<JsonElement> RequestAsync(string requestType, object requestData = null)
        {
            // 连接已死 → 先重连
            if (IsDead)
            {
                Log.Info("Obs", "连接已断开，正在重连…");
                await ReconnectAsync();
            }

            try
            {
                return await RequestCoreAsync(requestType, requestData);
            }
            catch (Exception ex) when (IsSocketError(ex))
            {
                // 发请求时才发现断了 → 重连后重试一次
                Log.Warn("Obs", $"请求 {requestType} 时连接中断，重连后重试");
                await ReconnectAsync();
                return await RequestCoreAsync(requestType, requestData);
            }
        }

        /// <summary>是不是 WebSocket/Socket 层的错误（这类错误重连就能恢复）</summary>
        private static bool IsSocketError(Exception ex)
        {
            for (var e = ex; e != null; e = e.InnerException)
            {
                if (e is WebSocketException) return true;
                if (e is System.IO.IOException) return true;
                if (e is System.Net.Sockets.SocketException) return true;
                if (e is ObjectDisposedException) return true;
            }
            return false;
        }

        /// <summary>重新建立连接（先清理旧连接）</summary>
        private async Task ReconnectAsync()
        {
            await _lock.WaitAsync();
            try
            {
                // 清理旧 socket
                try { _ws?.Dispose(); } catch { }
                _ws = null;
                _identified = false;

                // 短暂退避，避免打爆 OBS
                await Task.Delay(400);

                await ConnectInternalAsync();
            }
            finally
            {
                _lock.Release();
            }
        }

        /// <summary>真正的请求逻辑</summary>
        private async Task<JsonElement> RequestCoreAsync(string requestType, object requestData)
        {
            if (_ws == null || _ws.State != WebSocketState.Open)
                throw new InvalidOperationException("OBS 未连接");

            await _lock.WaitAsync();
            try
            {
                int id = Interlocked.Increment(ref _msgId);

                var payload = new
                {
                    op = 6,
                    d = new
                    {
                        requestType,
                        requestId = id.ToString(),
                        requestData = requestData ?? new { }
                    }
                };

                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                await SendJsonAsync(payload, cts.Token);

                // 收到对应 requestId 的响应
                while (true)
                {
                    var msg = await ReceiveJsonAsync(cts.Token);

                    int op = msg.TryGetProperty("op", out var o) ? o.GetInt32() : -1;
                    if (op != 7) continue;          // 不是 RequestResponse，跳过事件

                    if (!msg.TryGetProperty("d", out var d)) continue;

                    string rid = d.TryGetProperty("requestId", out var r) ? r.GetString() : "";
                    if (rid != id.ToString()) continue;

                    bool ok = d.TryGetProperty("requestStatus", out var st) &&
                              st.TryGetProperty("result", out var res) && res.ValueKind == JsonValueKind.True;

                    if (!ok)
                    {
                        string comment = st.TryGetProperty("comment", out var cm) ? cm.GetString() : "";
                        throw new InvalidOperationException($"{requestType} 失败: {comment}");
                    }

                    if (d.TryGetProperty("responseData", out var rd)) return rd;
                    return default;
                }
            }
            finally
            {
                _lock.Release();
            }
        }

        // ── 高层操作 ─────────────────────────────

        /// <summary>设置推流地址 + 推流码（不需要重启 OBS）</summary>
        public async Task SetStreamKeyAsync(string server, string key)
        {
            var data = new
            {
                streamServiceType = "rtmp_custom",
                streamServiceSettings = new
                {
                    server = server,
                    key = key,
                    use_auth = false
                }
            };

            await RequestAsync("SetStreamServiceSettings", data);
            Log.Info("Obs", "已把推流地址和推流码写进 OBS");
        }

        /// <summary>开始推流</summary>
        public async Task StartStreamAsync()
        {
            await RequestAsync("StartStream");
            Log.Info("Obs", "已通知 OBS 开始推流");
        }

        /// <summary>停止推流</summary>
        public async Task StopStreamAsync()
        {
            try { await RequestAsync("StopStream"); }
            catch (Exception ex) { Log.Warn("Obs", "停止推流失败: " + ex.Message); }
        }

        /// <summary>查询是否正在推流</summary>
        public async Task<(bool Active, int TimecodeMs)> GetStreamStatusAsync()
        {
            try
            {
                var d = await RequestAsync("GetStreamStatus");
                bool active = d.TryGetProperty("outputActive", out var a) && a.ValueKind == JsonValueKind.True;
                int ms = d.TryGetProperty("outputDuration", out var t) ? (int)t.GetInt64() : 0;
                return (active, ms);
            }
            catch
            {
                return (false, 0);
            }
        }

        /// <summary>获取 OBS 场景列表与当前场景名</summary>
        public async Task<(string Current, System.Collections.Generic.List<string> Scenes)> GetSceneListAsync()
        {
            var list = new System.Collections.Generic.List<string>();
            string current = "";
            try
            {
                var d = await RequestAsync("GetSceneList");
                if (d.TryGetProperty("currentProgramSceneName", out var c) && c.ValueKind == JsonValueKind.String)
                    current = c.GetString() ?? "";
                if (d.TryGetProperty("scenes", out var arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in arr.EnumerateArray())
                    {
                        if (item.TryGetProperty("sceneName", out var sn) && sn.ValueKind == JsonValueKind.String)
                        {
                            var name = sn.GetString();
                            if (!string.IsNullOrEmpty(name)) list.Add(name);
                        }
                    }
                    // OBS 返回顺序通常是自下而上，翻转一下更符合 OBS 界面从上到下的习惯
                    list.Reverse();
                }
            }
            catch (Exception ex) { Log.Ignore("Obs", "获取 OBS 场景列表失败", ex); }
            return (current, list);
        }

        /// <summary>切换 OBS 当前场景</summary>
        public async Task<bool> SetCurrentSceneAsync(string sceneName)
        {
            if (string.IsNullOrWhiteSpace(sceneName)) return false;
            try
            {
                await RequestAsync("SetCurrentProgramScene", new { sceneName });
                Log.Info("Obs", $"已切换 OBS 场景: {sceneName}");
                return true;
            }
            catch (Exception ex)
            {
                Log.Warn("Obs", $"切换 OBS 场景失败({sceneName}): {ex.Message}");
                return false;
            }
        }

        /// <summary>开始 OBS 本地录制</summary>
        public async Task StartRecordAsync()
        {
            try
            {
                await RequestAsync("StartRecord");
                Log.Info("Obs", "已通知 OBS 开始录制");
            }
            catch (Exception ex) { Log.Warn("Obs", "开始录制失败: " + ex.Message); }
        }

        /// <summary>停止 OBS 本地录制</summary>
        public async Task StopRecordAsync()
        {
            try
            {
                await RequestAsync("StopRecord");
                Log.Info("Obs", "已通知 OBS 停止录制");
            }
            catch (Exception ex) { Log.Warn("Obs", "停止录制失败: " + ex.Message); }
        }

        private async Task SendJsonAsync(object obj, CancellationToken ct)
        {
            string json = JsonSerializer.Serialize(obj);
            byte[] bytes = Encoding.UTF8.GetBytes(json);
            await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
        }

        private async Task<JsonElement> ReceiveJsonAsync(CancellationToken ct)
        {
            var buffer = new byte[16384];
            using var ms = new MemoryStream();

            while (true)
            {
                var res = await _ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);

                if (res.MessageType == WebSocketMessageType.Close)
                {
                    // 标记为已死，让上层触发重连
                    _identified = false;
                    try { _ws.Abort(); } catch { }
                    throw new WebSocketException("OBS 关闭了 WebSocket 连接");
                }

                ms.Write(buffer, 0, res.Count);
                if (res.EndOfMessage) break;
            }

            ms.Position = 0;
            using var doc = JsonDocument.Parse(ms.ToArray());
            return doc.RootElement.Clone();
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (_ws != null && _ws.State == WebSocketState.Open)
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                    await _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", cts.Token);
                }
            }
            catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
            finally
            {
                _ws?.Dispose();
                _ws = null;
                _identified = false;
            }
        }
    }
}

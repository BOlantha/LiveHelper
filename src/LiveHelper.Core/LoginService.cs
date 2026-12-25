using System;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LiveHelper.Core
{
    public enum QrLoginState
    {
        Waiting,        // 等待扫码
        Scanned,        // 已扫码，待确认
        Expired,        // 二维码过期
        Success,        // 登录成功
        Failed          // 出错
    }

    public sealed class QrLoginResult
    {
        public QrLoginState State { get; set; }
        public string Message { get; set; } = "";
        public string SessData { get; set; } = "";
        public string BiliJct { get; set; } = "";
        public long Uid { get; set; }
        public string UserName { get; set; } = "";
    }

    /// <summary>
    /// B 站扫码登录。
    ///
    /// 流程：
    ///  1. GET qrcode/generate → url + qrcode_key
    ///  2. 把 url 转成二维码图片显示给用户
    ///  3. 每 2 秒 poll，直到 Success
    ///  4. 从 Set-Cookie 抓 SESSDATA / bili_jct / DedeUserID
    /// </summary>
    public sealed class LoginService
    {
        // 多个 LoginService 实例共用同一个 HttpClient，避免每次 new 留下未释放的 handler/socket
        private static readonly HttpClient SharedHttp = CreateSharedHttp();
        private readonly HttpClient _http;
        private readonly string _cookieFile;

        private static HttpClient CreateSharedHttp()
        {
            var http = new HttpClient(new BiliResilientHandler()) { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            http.DefaultRequestHeaders.Add("Referer", "https://www.bilibili.com/");
            return http;
        }

        // 轮询状态码
        private const int CodeSuccess = 0;
        private const int CodeNotScanned = 86101;   // 未扫码
        private const int CodeScanned = 86090;      // 已扫码未确认
        private const int CodeExpired = 86038;      // 二维码失效

        public LoginService(string cookieFile = null)
        {
            _http = SharedHttp;
            _cookieFile = cookieFile ?? AppPaths.CookieFile;
        }

        /// <summary>生成二维码，返回 (url, qrcodeKey)</summary>
        public async Task<(string Url, string Key)> GenerateQrAsync()
        {
            var json = await _http.GetStringAsync(
                "https://passport.bilibili.com/x/passport-login/web/qrcode/generate");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            int code = root.GetProperty("code").GetInt32();
            if (code != 0)
                throw new InvalidOperationException($"生成二维码失败 code={code}");

            var d = root.GetProperty("data");
            string url = d.GetProperty("url").GetString();
            string key = d.GetProperty("qrcode_key").GetString();

            Log.Info("Login", "二维码已生成");
            return (url, key);
        }

        /// <summary>轮询一次</summary>
        public async Task<QrLoginResult> PollAsync(string qrcodeKey)
        {
            var req = new HttpRequestMessage(HttpMethod.Get,
                $"https://passport.bilibili.com/x/passport-login/web/qrcode/poll?qrcode_key={qrcodeKey}");
            using var resp = await _http.SendAsync(req);
            string json = await resp.Content.ReadAsStringAsync();

            var result = new QrLoginResult();

            using (var doc = JsonDocument.Parse(json))
            {
                var root = doc.RootElement;
                int code = root.GetProperty("code").GetInt32();
                if (code != 0)
                {
                    result.State = QrLoginState.Failed;
                    result.Message = $"接口错误 code={code}";
                    return result;
                }

                var d = root.GetProperty("data");
                int inner = d.TryGetProperty("code", out var c) ? c.GetInt32() : -1;

                switch (inner)
                {
                    case CodeSuccess:
                        result.State = QrLoginState.Success;
                        result.Message = "登录成功";
                        break;
                    case CodeNotScanned:
                        result.State = QrLoginState.Waiting;
                        result.Message = "等待扫码";
                        return result;
                    case CodeScanned:
                        result.State = QrLoginState.Scanned;
                        result.Message = "已扫码，请在手机上确认";
                        return result;
                    case CodeExpired:
                        result.State = QrLoginState.Expired;
                        result.Message = "二维码已过期";
                        return result;
                    default:
                        result.State = QrLoginState.Failed;
                        result.Message = d.TryGetProperty("message", out var m) ? m.GetString() : $"未知状态 {inner}";
                        return result;
                }
            }

            // 成功：从 Set-Cookie 抓凭据
            ExtractCookies(resp, result);
            if (string.IsNullOrEmpty(result.SessData))
            {
                result.State = QrLoginState.Failed;
                result.Message = "未拿到 SESSDATA";
                return result;
            }

            await VerifyAndFillUserAsync(result);
            Log.Info("Login", $"登录成功: {result.UserName} (uid={result.Uid})");
            return result;
        }

        /// <summary>轮询直到成功/过期/取消</summary>
        public async Task<QrLoginResult> WaitForLoginAsync(string qrcodeKey,
            Action<QrLoginResult> onProgress = null, CancellationToken ct = default)
        {
            int ticks = 0;
            var last = new QrLoginResult { State = QrLoginState.Waiting };

            while (!ct.IsCancellationRequested)
            {
                try
                {
                    last = await PollAsync(qrcodeKey);
                }
                catch (Exception ex)
                {
                    Log.Warn("Login", "轮询异常: " + ex.Message);
                }

                // await 期间被取消（登出/登录失效/重新生成二维码）：在途的成功响应也不作数
                if (ct.IsCancellationRequested) break;

                onProgress?.Invoke(last);

                if (last.State == QrLoginState.Success ||
                    last.State == QrLoginState.Expired ||
                    last.State == QrLoginState.Failed)
                    return last;

                // 最多轮询 3 分钟
                if (++ticks > 90)
                {
                    last.State = QrLoginState.Expired;
                    last.Message = "超时";
                    return last;
                }

                try { await Task.Delay(2000, ct); }
                catch (OperationCanceledException) { break; }
            }

            last.State = QrLoginState.Failed;
            last.Message = "已取消";
            return last;
        }

        private static void ExtractCookies(HttpResponseMessage resp, QrLoginResult result)
        {
            if (!resp.Headers.TryGetValues("Set-Cookie", out var values)) return;

            foreach (var raw in values)
            {
                foreach (var part in raw.Split(';'))
                {
                    var kv = part.Trim();
                    int eq = kv.IndexOf('=');
                    if (eq <= 0) continue;
                    string name = kv.Substring(0, eq);
                    string val = kv.Substring(eq + 1);

                    switch (name)
                    {
                        case "SESSDATA": result.SessData = val; break;
                        case "bili_jct": result.BiliJct = val; break;
                        case "DedeUserID":
                            long.TryParse(val, out long uid);
                            result.Uid = uid;
                            break;
                    }
                }
            }
        }

        private async Task VerifyAndFillUserAsync(QrLoginResult result)
        {
            try
            {
                var req = new HttpRequestMessage(HttpMethod.Get,
                    "https://api.bilibili.com/x/web-interface/nav");
                req.Headers.TryAddWithoutValidation("Cookie",
                    $"SESSDATA={result.SessData}; bili_jct={result.BiliJct}");

                using var resp = await _http.SendAsync(req);
                var json = await resp.Content.ReadAsStringAsync();

                using var doc = JsonDocument.Parse(json);
                if (doc.RootElement.GetProperty("code").GetInt32() != 0) return;

                var d = doc.RootElement.GetProperty("data");
                if (d.TryGetProperty("isLogin", out var il) && il.ValueKind == JsonValueKind.True)
                {
                    if (d.TryGetProperty("mid", out var mid)) result.Uid = mid.GetInt64();
                    if (d.TryGetProperty("uname", out var un)) result.UserName = un.GetString() ?? "";
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Login", "获取用户信息失败: " + ex.Message);
            }
        }

        // ── 本地持久化 ────────────────────────────

        public sealed class SavedLogin
        {
            public string SessData { get; set; } = "";
            public string BiliJct { get; set; } = "";
            public long Uid { get; set; }
            public string UserName { get; set; } = "";
        }

        /// <summary>保存登录态（简单混淆，不是强加密）</summary>
        public void Save(SavedLogin login)
        {
            try
            {
                var json = JsonSerializer.Serialize(login);
                byte[] raw = System.Text.Encoding.UTF8.GetBytes(json);
                byte[] enc = ProtectedData(raw);
                Directory.CreateDirectory(Path.GetDirectoryName(_cookieFile));
                File.WriteAllBytes(_cookieFile, enc);
                Log.Info("Login", "登录态已保存");
            }
            catch (Exception ex)
            {
                Log.Error("Login", "保存登录态失败", ex);
            }
        }

        /// <summary>读取登录态，没有则返回 null</summary>
        public SavedLogin Load()
        {
            try
            {
                if (!File.Exists(_cookieFile)) return null;
                byte[] enc = File.ReadAllBytes(_cookieFile);
                byte[] raw = UnprotectData(enc);
                if (raw == null) return null;
                var json = System.Text.Encoding.UTF8.GetString(raw);
                var login = JsonSerializer.Deserialize<SavedLogin>(json);
                if (login != null && !string.IsNullOrEmpty(login.SessData))
                {
                    Log.Info("Login", $"已加载本地登录态: {login.UserName}");
                    return login;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Login", "读取登录态失败: " + ex.Message);
            }
            return null;
        }

        public void Clear()
        {
            try { if (File.Exists(_cookieFile)) File.Delete(_cookieFile); } catch { }
        }

        // 简单对称混淆（避免明文存凭据；不是强加密，仅防肉眼直接读）
        private static readonly byte[] Key = System.Text.Encoding.UTF8.GetBytes("LiveHelper-2024-cookie-key");

        private static byte[] ProtectedData(byte[] raw)
        {
            try
            {
                var outBytes = new byte[raw.Length];
                for (int i = 0; i < raw.Length; i++)
                    outBytes[i] = (byte)(raw[i] ^ Key[i % Key.Length]);
                return outBytes;
            }
            catch
            {
                return raw;
            }
        }

        private static byte[] UnprotectData(byte[] enc)
        {
            try
            {
                var outBytes = new byte[enc.Length];
                for (int i = 0; i < enc.Length; i++)
                    outBytes[i] = (byte)(enc[i] ^ Key[i % Key.Length]);
                return outBytes;
            }
            catch
            {
                return enc;
            }
        }
    }
}

using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace DanmakuTts.Tts
{
    /// <summary>
    /// 百度翻译的免费 TTS。
    /// 免费接口只有 4 种语言，各一种音色，没有 per 参数。
    /// </summary>
    public sealed class BaiduFreeEngine : ITtsEngine
    {
        public string Id => "baidu-free";
        public string Name => "百度免费";

        /// <summary>最多尝试次数（含首次）</summary>
        private const int MaxAttempts = 4;

        /// <summary>单次请求超时：宁可快速失败再重试，也不要一次卡 15 秒</summary>
        private static readonly TimeSpan PerAttemptTimeout = TimeSpan.FromSeconds(6);

        private static readonly HttpClient Http = CreateHttp();

        private static HttpClient CreateHttp()
        {
            // ⚠ 用 SocketsHttpHandler 并限制连接寿命：
            //   直播几个小时后，连接池里的旧 TLS 连接被服务端/中间网络掐掉，
            //   复用时就会报「The SSL connection could not be established」。
            //   之前一报错就退到 Windows 本地语音（用户嫌难听）。
            var handler = new SocketsHttpHandler
            {
                UseProxy = false,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                ConnectTimeout = TimeSpan.FromSeconds(5)
            };
            var h = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            h.DefaultRequestHeaders.Add("User-Agent",
                "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36");
            h.DefaultRequestHeaders.Add("Referer", "https://fanyi.baidu.com/");
            return h;
        }

        public bool IsAvailable => true;
        public string UnavailableReason => "";

        public TtsVoice[] GetVoices() => new[]
        {
            new TtsVoice { Id = "zh", Display = "中文（女声）", Note = "免费" },
            new TtsVoice { Id = "en", Display = "英文", Note = "免费" },
            new TtsVoice { Id = "jp", Display = "日文", Note = "免费" },
            new TtsVoice { Id = "kor", Display = "韩文", Note = "免费" },
        };

        public async Task<string> SynthesizeAsync(string text, TtsOptions options,
            string outputDir, CancellationToken ct)
        {
            Directory.CreateDirectory(outputDir);
            string file = Path.Combine(outputDir, "baidu_" + Guid.NewGuid().ToString("N") + ".mp3");

            string lang = string.IsNullOrEmpty(options.Voice) ? "zh" : options.Voice;
            // 音色 id 不是百度认识的（例如之前选过 Windows 语音），回到中文
            if (lang != "zh" && lang != "en" && lang != "jp" && lang != "kor") lang = "zh";

            // 语速 1~7 有效（实测 0/8/9 返回空）
            int spd = 5;
            if (options.Speed != 0)
            {
                int delta = options.Speed / 12;          // -50~50 → -4~4
                spd = Math.Clamp(5 + delta, 1, 7);
            }

            string url = "https://fanyi.baidu.com/gettts" +
                         $"?lan={Uri.EscapeDataString(lang)}" +
                         $"&text={Uri.EscapeDataString(text)}" +
                         $"&spd={spd}&source=web";

            // 百度免费接口偶尔 503 / 返回空包 / TLS 握手失败 / 超时，
            // 这些都是瞬时问题，退避重试几次基本都能成功。
            Exception last = null;
            for (int attempt = 1; attempt <= MaxAttempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                if (attempt > 1)
                    await Task.Delay(300 * (attempt - 1) * (attempt - 1) + 200, ct); // 500 / 1400 / 2900ms

                using var attemptCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                attemptCts.CancelAfter(PerAttemptTimeout);
                try
                {
                    using var resp = await Http.GetAsync(url, attemptCts.Token);
                    if (!resp.IsSuccessStatusCode)
                    {
                        last = new InvalidOperationException(
                            $"百度 TTS 返回 {(int)resp.StatusCode} {resp.StatusCode}");
                        // 4xx（除 429 限流）重试也没用
                        int code = (int)resp.StatusCode;
                        if (code < 500 && code != 429) break;
                        continue;
                    }

                    byte[] data = await resp.Content.ReadAsByteArrayAsync(attemptCts.Token);
                    if (data.Length < 800)
                    {
                        last = new InvalidOperationException($"返回内容过短（{data.Length} 字节），可能被限流");
                        continue;
                    }

                    await File.WriteAllBytesAsync(file, data, ct);
                    return file;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    last = new TimeoutException($"百度 TTS 请求超时（{PerAttemptTimeout.TotalSeconds:0}s）");
                }
                catch (HttpRequestException ex)
                {
                    last = ex;   // SSL 握手失败、连接被重置、DNS 抖动等
                }
                catch (IOException ex)
                {
                    last = ex;
                }
            }

            throw new InvalidOperationException(
                $"{last?.Message ?? "未知错误"}（已重试 {MaxAttempts} 次）", last);
        }
    }
}

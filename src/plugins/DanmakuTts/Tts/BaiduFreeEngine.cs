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

        private static readonly HttpClient Http = CreateHttp();

        private static HttpClient CreateHttp()
        {
            var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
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

            // 百度这个免费接口偶尔返回 503（服务端临时不可用），
            // 重试一次通常就好了。不重试的话那句话就直接丢了。
            byte[] data = null;
            for (int attempt = 1; attempt <= 2; attempt++)
            {
                using var resp = await Http.GetAsync(url, ct);

                if (!resp.IsSuccessStatusCode)
                {
                    if (attempt < 2 && (int)resp.StatusCode >= 500)
                    {
                        await Task.Delay(500, ct);
                        continue;
                    }

                    throw new InvalidOperationException(
                        $"百度 TTS 返回 {(int)resp.StatusCode} {resp.StatusCode}（重试后仍失败）");
                }

                data = await resp.Content.ReadAsByteArrayAsync();

                if (data.Length < 800)
                {
                    if (attempt < 2)
                    {
                        await Task.Delay(500, ct);
                        continue;
                    }
                    throw new InvalidOperationException(
                        $"返回内容过短（{data.Length} 字节），可能被限流");
                }

                break;
            }

            await File.WriteAllBytesAsync(file, data, ct);
            return file;
        }
    }
}

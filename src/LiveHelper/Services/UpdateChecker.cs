using System;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using LiveHelper.Core;

namespace LiveHelper.Services
{
    /// <summary>轻量 GitHub Release 更新检查器</summary>
    public static class UpdateChecker
    {
        private const string LatestReleaseApi = "https://api.github.com/repos/BOlantha/LiveHelper/releases/latest";
        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("LiveHelper-Updater/1.0");
            c.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            return c;
        }

        public sealed class UpdateResult
        {
            public bool Ok { get; set; }
            public bool HasUpdate { get; set; }
            public string CurrentVersion { get; set; } = "";
            public string LatestTag { get; set; } = "";
            public string ReleaseUrl { get; set; } = "";
            public string Summary { get; set; } = "";
            public string Error { get; set; } = "";
        }

        public static string GetCurrentVersionText()
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v != null ? $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}" : "0.3.1";
        }

        public static async Task<UpdateResult> CheckAsync()
        {
            string curText = GetCurrentVersionText();
            var res = new UpdateResult { CurrentVersion = curText };
            try
            {
                using var resp = await Http.GetAsync(LatestReleaseApi);
                if (!resp.IsSuccessStatusCode)
                {
                    res.Error = $"GitHub 接口返回 {(int)resp.StatusCode}";
                    return res;
                }

                string json = await resp.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                string tag = root.TryGetProperty("tag_name", out var t) ? (t.GetString() ?? "").Trim() : "";
                string url = root.TryGetProperty("html_url", out var u) ? (u.GetString() ?? "").Trim() : "";
                string body = root.TryGetProperty("body", out var b) ? (b.GetString() ?? "").Trim() : "";

                if (string.IsNullOrEmpty(tag))
                {
                    res.Error = "未解析到最新版本号";
                    return res;
                }

                res.Ok = true;
                res.LatestTag = tag;
                res.ReleaseUrl = string.IsNullOrEmpty(url)
                    ? "https://github.com/BOlantha/LiveHelper/releases"
                    : url;
                res.Summary = body.Length > 240 ? body.Substring(0, 240) + "…" : body;

                if (Version.TryParse(tag.TrimStart('v', 'V'), out var latestVer) &&
                    Version.TryParse(curText, out var curVer))
                {
                    res.HasUpdate = latestVer > curVer;
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Update", "检查更新失败: " + ex.Message);
                res.Error = "网络连接失败，请稍后重试";
            }
            return res;
        }
    }
}

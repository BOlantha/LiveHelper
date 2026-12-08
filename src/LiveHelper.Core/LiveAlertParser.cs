using System;
using System.Text.Json;

namespace LiveHelper.Core
{
    /// <summary>
    /// 直播间「异常状态」检测：超管警告、直播间被封禁。
    ///
    /// 为什么要单独做：
    ///   这两个是**直播事故**，错过了后果很严重 ——
    ///   警告不理会被升级成封禁，封禁了还在推流就是白推。
    ///   用户可能在玩游戏、看别的东西，光靠界面上显示一条消息根本看不到。
    ///
    /// 所以这里的处理原则是：
    ///   · 用 Windows 系统通知（托盘气泡），不弹窗打断
    ///   · 警告 → 普通通知；封禁 → 更紧急的通知 + 可选声音
    ///   · 同时写日志（事后能查）
    /// </summary>
    public static class LiveAlertParser
    {
        /// <summary>超管警告</summary>
        public sealed class WarningInfo
        {
            /// <summary>警告内容，例如「请勿展示违规内容」</summary>
            public string Text { get; set; } = "";

            /// <summary>具体违规项，可能为空</summary>
            public string Detail { get; set; } = "";

            /// <summary>原始 cmd</summary>
            public string Cmd { get; set; } = "";
        }

        /// <summary>直播间被封禁/切断</summary>
        public sealed class BlockInfo
        {
            /// <summary>封禁原因</summary>
            public string Reason { get; set; } = "";

            /// <summary>封禁类型：cut（切断）/ block（封禁）</summary>
            public string Kind { get; set; } = "";

            public string Cmd { get; set; } = "";
        }

        /// <summary>
        /// 从一条原始消息里提取警告或封禁信息。都不匹配返回 null。
        ///
        /// B站相关 cmd（实测 + 社区记录）：
        ///   WARNING            超管警告
        ///   ROOM_BLOCK_MSG     直播间被封锁
        ///   CUT_OFF            直播被切断
        ///   LIVE_CUT_OFF       （新版本，同上）
        ///   注意这些消息的字段名随版本变化，这里做宽松解析。
        /// </summary>
        public static (WarningInfo Warn, BlockInfo Block) Detect(string json)
        {
            if (string.IsNullOrEmpty(json)) return (null, null);

            try
            {
                // 先粗略判断，避免对每条弹幕都做完整 JSON 解析
                bool maybeWarn = json.Contains("WARNING");
                bool maybeBlock = json.Contains("ROOM_BLOCK") ||
                                  json.Contains("CUT_OFF") ||
                                  json.Contains("CUT_OFF_MSG");

                if (!maybeWarn && !maybeBlock) return (null, null);

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (!root.TryGetProperty("cmd", out var cmdEl)) return (null, null);
                string cmd = cmdEl.GetString() ?? "";

                // ── 超管警告 ──
                if (cmd.StartsWith("WARNING", StringComparison.OrdinalIgnoreCase))
                {
                    var w = new WarningInfo { Cmd = cmd };

                    // 常见字段：msg / warning / content
                    w.Text = FirstString(root, "msg", "warning", "content", "message");

                    // 有的版本把详情放在 data 里
                    if (root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object)
                    {
                        w.Detail = FirstString(d, "detail", "reason", "title", "msg");
                        if (string.IsNullOrEmpty(w.Text))
                            w.Text = w.Detail;
                    }

                    if (string.IsNullOrEmpty(w.Text))
                        w.Text = "收到超管警告";

                    return (w, null);
                }

                // ── 封禁 / 切断 ──
                if (cmd.Contains("ROOM_BLOCK", StringComparison.OrdinalIgnoreCase) ||
                    cmd.Contains("CUT_OFF", StringComparison.OrdinalIgnoreCase))
                {
                    var b = new BlockInfo { Cmd = cmd };

                    b.Kind = cmd.Contains("CUT_OFF", StringComparison.OrdinalIgnoreCase)
                        ? "cut" : "block";

                    b.Reason = FirstString(root, "msg", "reason", "content", "message");

                    if (root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object)
                    {
                        if (string.IsNullOrEmpty(b.Reason))
                            b.Reason = FirstString(d, "reason", "msg", "content", "title");

                        // 有的版本用 1/0 标记
                        if (d.TryGetProperty("cut_off", out var cut) && cut.ValueKind == JsonValueKind.True)
                            b.Kind = "cut";
                    }

                    if (string.IsNullOrEmpty(b.Reason))
                        b.Reason = b.Kind == "cut" ? "直播被切断" : "直播间被封锁";

                    return (null, b);
                }

                return (null, null);
            }
            catch (Exception ex)
            {
                Log.Ignore("Alert", "解析警告/封禁消息", ex);
                return (null, null);
            }
        }

        /// <summary>按顺序取第一个非空字符串字段</summary>
        private static string FirstString(JsonElement el, params string[] names)
        {
            foreach (var n in names)
            {
                try
                {
                    if (el.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String)
                    {
                        string s = v.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) return s;
                    }
                }
                catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
            }
            return "";
        }
    }
}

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
        /// <summary>超管警告 / 违规弹窗 / 全屏遮罩</summary>
        public sealed class WarningInfo
        {
            /// <summary>警告内容，例如「请勿展示违规内容」</summary>
            public string Text { get; set; } = "";

            /// <summary>具体违规项，可能为空</summary>
            public string Detail { get; set; } = "";

            /// <summary>原始 cmd</summary>
            public string Cmd { get; set; } = "";

            /// <summary>是否紧急（如全屏遮罩 FULL_SCREEN_MASK_OPEN，需双响紧急提示音但不自动停流）</summary>
            public bool IsUrgent { get; set; }
        }

        /// <summary>直播间被封禁/切断</summary>
        public sealed class BlockInfo
        {
            /// <summary>封禁原因</summary>
            public string Reason { get; set; } = "";

            /// <summary>封禁类型：cut（切断）/ block（封禁）</summary>
            public string Kind { get; set; } = "";

            public string Cmd { get; set; } = "";

            /// <summary>解封时间（本地时间；若推送包未带时长则为 null，需查 room_init 补全）</summary>
            public DateTime? UnlockTime { get; set; }

            /// <summary>格式化后的封禁时长说明（例如「封禁至 03:15（剩余 48 分钟）」或「永久封禁」）</summary>
            public string LockSummary => UnlockTime.HasValue ? FormatLockTime(UnlockTime.Value) : "";
        }

        /// <summary>将解封时间格式化为人类可读的截止时间 + 剩余时长</summary>
        public static string FormatLockTime(DateTime unlockAt)
        {
            var now = DateTime.Now;
            if (unlockAt.Year >= 2099 || (unlockAt - now).TotalDays > 3650)
                return "永久封禁";

            string timeStr = unlockAt.Year != now.Year
                ? unlockAt.ToString("yyyy-MM-dd HH:mm")
                : (unlockAt.Date == now.Date ? unlockAt.ToString("HH:mm") : unlockAt.ToString("MM-dd HH:mm"));

            var rem = unlockAt - now;
            if (rem <= TimeSpan.Zero)
                return $"封禁至 {timeStr}（已到期，可尝试开播）";

            string remText;
            if (rem.TotalDays >= 1)
            {
                int days = (int)rem.TotalDays;
                remText = rem.Hours > 0 ? $"{days} 天 {rem.Hours} 小时" : $"{days} 天";
            }
            else if (rem.TotalHours >= 1)
            {
                int hrs = (int)rem.TotalHours;
                remText = rem.Minutes > 0 ? $"{hrs} 小时 {rem.Minutes} 分钟" : $"{hrs} 小时";
            }
            else if (rem.TotalMinutes >= 1)
            {
                remText = $"{(int)Math.Ceiling(rem.TotalMinutes)} 分钟";
            }
            else
            {
                remText = $"{Math.Max(1, (int)rem.TotalSeconds)} 秒";
            }

            return $"封禁至 {timeStr}（剩余 {remText}）";
        }

        /// <summary>
        /// 从一条原始消息里提取警告或封禁信息。都不匹配返回 null。
        ///
        /// B站相关 cmd（实测 + 社区记录）：
        ///   WARNING                       超管警告
        ///   ANCHOR_ECOLOGY_LIVING_DIALOG  新版主播生态/违规弹窗（2026-12-27 实测）
        ///   FULL_SCREEN_MASK_OPEN         新版全屏遮罩/违规屏蔽（2026-12-27 实测）
        ///   ROOM_BLOCK_MSG / ROOM_LOCK    直播间被封锁
        ///   CUT_OFF / CUT_OFF_V2          直播被切断
        ///   LIVE_CUT_OFF                  （新版本，同上）
        ///   注意这些消息的字段名随版本变化，这里做宽松解析。
        /// </summary>
        public static (WarningInfo Warn, BlockInfo Block) Detect(string json)
        {
            if (string.IsNullOrEmpty(json)) return (null, null);

            try
            {
                // 先粗略判断，避免对每条弹幕都做完整 JSON 解析
                bool maybeWarn = json.Contains("WARNING") ||
                                 json.Contains("LIVING_DIALOG") ||
                                 json.Contains("VIOLATION") ||
                                 json.Contains("MASK_OPEN");
                bool maybeBlock = json.Contains("ROOM_BLOCK") ||
                                  json.Contains("ROOM_LOCK") ||
                                  json.Contains("CUT_OFF");

                if (!maybeWarn && !maybeBlock) return (null, null);

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (!root.TryGetProperty("cmd", out var cmdEl)) return (null, null);
                string cmd = cmdEl.GetString() ?? "";

                // ── 新版全屏遮罩（直播间画面已被违规遮罩，紧急告警但不强行停推流） ──
                if (cmd.Contains("MASK_OPEN", StringComparison.OrdinalIgnoreCase))
                {
                    var w = new WarningInfo { Cmd = cmd, IsUrgent = true };
                    w.Text = ExtractDialogText(root);
                    if (string.IsNullOrEmpty(w.Text))
                        w.Text = "当前直播间涉及违规，画面已被全屏遮罩！请立即排查画面内容";
                    return (w, null);
                }

                // ── 超管警告 / 新版主播生态违规弹窗 ──
                if (cmd.StartsWith("WARNING", StringComparison.OrdinalIgnoreCase) ||
                    cmd.Contains("LIVING_DIALOG", StringComparison.OrdinalIgnoreCase) ||
                    cmd.Contains("VIOLATION", StringComparison.OrdinalIgnoreCase))
                {
                    var w = new WarningInfo
                    {
                        Cmd = cmd,
                        IsUrgent = cmd.Contains("LIVING_DIALOG", StringComparison.OrdinalIgnoreCase)
                    };

                    // 常见字段：msg / warning / content / dialog_title
                    w.Text = FirstString(root, "msg", "warning", "content", "message", "title");

                    if (root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object)
                    {
                        string title = FirstString(d, "dialog_title", "title", "msg", "warning");
                        string detail = ExtractDialogText(d);
                        if (string.IsNullOrEmpty(w.Text)) w.Text = !string.IsNullOrEmpty(title) ? title : detail;
                        w.Detail = (!string.IsNullOrEmpty(detail) && detail != w.Text)
                            ? detail
                            : FirstString(d, "detail", "reason", "tip", "content");
                    }

                    if (string.IsNullOrEmpty(w.Text))
                        w.Text = "收到直播间违规提醒，请立即检查画面或标题";

                    return (w, null);
                }

                // ── 封禁 / 切断 ──
                if (cmd.Contains("ROOM_BLOCK", StringComparison.OrdinalIgnoreCase) ||
                    cmd.Contains("ROOM_LOCK", StringComparison.OrdinalIgnoreCase) ||
                    cmd.Contains("CUT_OFF", StringComparison.OrdinalIgnoreCase))
                {
                    var b = new BlockInfo { Cmd = cmd };

                    b.Kind = cmd.Contains("CUT_OFF", StringComparison.OrdinalIgnoreCase)
                        ? "cut" : "block";

                    b.Reason = FirstString(root, "msg", "reason", "content", "message");
                    b.UnlockTime = TryParseUnlockTime(root);

                    if (root.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object)
                    {
                        if (string.IsNullOrEmpty(b.Reason))
                            b.Reason = FirstString(d, "reason", "msg", "content", "title");

                        if (!b.UnlockTime.HasValue)
                            b.UnlockTime = TryParseUnlockTime(d);

                        if (!b.UnlockTime.HasValue &&
                            d.TryGetProperty("cut_off_data", out var cod) &&
                            cod.ValueKind == JsonValueKind.Object)
                        {
                            b.UnlockTime = TryParseUnlockTime(cod);
                            if (string.IsNullOrEmpty(b.Reason))
                                b.Reason = FirstString(cod, "cut_off_reason", "reason", "msg", "title");
                        }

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

        /// <summary>尝试从 ROOM_LOCK / CUT_OFF 等对象中解析解封时间（兼容时间戳和日期字符串）</summary>
        private static DateTime? TryParseUnlockTime(JsonElement el)
        {
            if (el.ValueKind != JsonValueKind.Object) return null;
            string[] keys = { "expire", "lock_till", "lock_time", "unlock_time", "end_time", "ban_end_time" };
            foreach (var k in keys)
            {
                if (!el.TryGetProperty(k, out var v)) continue;
                if (v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long ts) && ts > 1_500_000_000)
                {
                    if (ts > 10_000_000_000) ts /= 1000; // 毫秒转秒
                    try { return DateTimeOffset.FromUnixTimeSeconds(ts).LocalDateTime; } catch { }
                }
                else if (v.ValueKind == JsonValueKind.String)
                {
                    string s = (v.GetString() ?? "").Trim();
                    if (string.IsNullOrEmpty(s)) continue;
                    if (long.TryParse(s, out long ts2) && ts2 > 1_500_000_000)
                    {
                        if (ts2 > 10_000_000_000) ts2 /= 1000;
                        try { return DateTimeOffset.FromUnixTimeSeconds(ts2).LocalDateTime; } catch { }
                    }
                    if (DateTime.TryParse(s, out var dt) && dt.Year > 2000)
                        return dt;
                }
            }
            return null;
        }

        /// <summary>提取新版生态弹窗/遮罩中的可读文本（兼容 dialog_message_list 等嵌套数组）</summary>
        private static string ExtractDialogText(JsonElement el)
        {
            try
            {
                if (el.ValueKind == JsonValueKind.Object)
                {
                    string direct = FirstString(el, "msg", "content", "reason", "tip", "dialog_title", "title", "message");
                    if (el.TryGetProperty("dialog_message_list", out var list) && list.ValueKind == JsonValueKind.Array)
                    {
                        var sb = new System.Text.StringBuilder();
                        foreach (var item in list.EnumerateArray())
                        {
                            if (item.ValueKind != JsonValueKind.Object) continue;
                            string label = FirstString(item, "label", "title");
                            string content = FirstString(item, "content", "msg", "text");
                            if (!string.IsNullOrEmpty(content))
                            {
                                if (sb.Length > 0) sb.Append("；");
                                sb.Append(string.IsNullOrEmpty(label) ? content : $"{label}{content}");
                            }
                        }
                        if (sb.Length > 0) return sb.ToString();
                    }
                    if (!string.IsNullOrEmpty(direct)) return direct;
                    if (el.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                        return ExtractDialogText(data);
                }
            }
            catch { }
            return "";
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

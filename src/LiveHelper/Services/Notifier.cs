using System;
using System.Windows.Forms;

namespace LiveHelper.Services
{
    /// <summary>
    /// 系统通知：用托盘气泡，不弹任何窗口。
    ///
    /// 为什么不用 MessageBox：
    ///   超管警告和封禁是「必须马上知道、但不需要停下来处理」的事。
    ///   MessageBox 会抢焦点、打断游戏，反而让人恼火。
    ///   托盘气泡不抢焦点，Windows 自己会在通知中心留一条记录。
    ///
    /// 为什么不用 Windows 10/11 的原生 Toast：
    ///   原生 Toast 需要 AppUserModelID + 快捷方式注册，没签名的程序经常发不出来。
    ///   托盘气泡基于 NotifyIcon，稳定、零配置，对这类工具够用了。
    /// </summary>
    public static class Notifier
    {
        /// <summary>托盘图标（由 App 注入）</summary>
        public static NotifyIcon Tray { get; set; }

        /// <summary>
        /// 弹一条通知。
        /// kind: Info / Warn / Error，决定图标和停留时长。
        /// </summary>
        public static void Show(string title, string text, ToolTipIcon kind = ToolTipIcon.Info)
        {
            try
            {
                if (Tray == null) return;

                // 托盘气泡正文有长度限制（约 255 字符），超出会被截断，先自己截
                if (text != null && text.Length > 200)
                    text = text.Substring(0, 200) + "…";

                // 严重问题停留久一点，免得没看见就消失了
                int timeout = kind == ToolTipIcon.Error ? 15000
                            : kind == ToolTipIcon.Warning ? 10000
                            : 6000;

                Tray.ShowBalloonTip(timeout, title, text ?? "", kind);

                Core.Log.Info("Notify", $"[{kind}] {title}: {text}");
            }
            catch (Exception ex)
            {
                Core.Log.Ignore("Notify", "弹托盘通知", ex);
            }
        }

        /// <summary>超管警告</summary>
        public static void ShowWarning(string text, string detail = "")
        {
            string body = text ?? "";
            if (!string.IsNullOrWhiteSpace(detail) && detail != text)
                body += "\n" + detail;

            Show("⚠ 收到超管警告", body + "\n请尽快处理，否则可能被封禁", ToolTipIcon.Warning);
        }

        /// <summary>直播间被封禁 / 切断</summary>
        public static void ShowBlocked(string reason, string kind)
        {
            string title = kind == "cut" ? "🛑 直播已被切断" : "🛑 直播间已被封禁";

            Show(title,
                (reason ?? "") + "\n推流已失去意义，请到 B 站后台查看处理",
                ToolTipIcon.Error);
        }
    }
}

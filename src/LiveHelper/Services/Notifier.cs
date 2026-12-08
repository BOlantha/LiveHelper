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

                // ⚠ 托盘气泡的提示音由 Windows 决定，很多人关掉了「通知声音」，
                //   或者系统设置里气泡本来就不出声。
                //   这里是「直播事故」通知，没声音等于没提醒 —— 主动播一次。
                PlayAlertSound(kind);

                Core.Log.Info("Notify", $"[{kind}] {title}: {text}");
            }
            catch (Exception ex)
            {
                Core.Log.Ignore("Notify", "弹托盘通知", ex);
            }
        }

        /// <summary>
        /// 主动播放系统提示音。
        ///
        /// 用 SystemSounds 而不是 WAV 文件：不依赖任何资源，走系统声音方案，
        /// 用户把系统音关了自然就没声（这是他的选择，不该硬绕）。
        ///
        /// ⚠ 必须在 UI 线程外播放或异步播放，否则会卡住界面几百毫秒。
        /// </summary>
        private static void PlayAlertSound(ToolTipIcon kind)
        {
            try
            {
                System.Threading.Tasks.Task.Run(() =>
                {
                    try
                    {
                        switch (kind)
                        {
                            case ToolTipIcon.Error:
                                // 封禁：用「严重停止」那种连续音，更急
                                System.Media.SystemSounds.Hand.Play();
                                System.Threading.Thread.Sleep(320);
                                System.Media.SystemSounds.Hand.Play();
                                break;

                            case ToolTipIcon.Warning:
                                // 警告：标准警示音
                                System.Media.SystemSounds.Exclamation.Play();
                                break;

                            default:
                                System.Media.SystemSounds.Asterisk.Play();
                                break;
                        }
                    }
                    catch (Exception ex) { Core.Log.Ignore("Notify", "播放提示音", ex); }
                });
            }
            catch (Exception ex) { Core.Log.Ignore("Notify", "调度提示音", ex); }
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

        /// <summary>
        /// 自检：弹一条警告样式通知（含声音）。
        /// 从托盘菜单「测试通知」调用，确认通知和声音都正常。
        /// </summary>
        public static void Test()
        {
            ShowWarning("你的直播间画面疑似包含违规内容", "测试用，非真实警告");
        }

    }
}

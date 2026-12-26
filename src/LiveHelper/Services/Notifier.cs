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
        /// 主动播放提示音。
        ///
        /// ⚠ 不能用 System.Media.SystemSounds：
        ///   它播放的是「系统声音方案」里配的音效。
        ///   用户的方案如果设成了「无声」（.None），调它完全没声音 ——
        ///   实测当前机器就是这种情况，警告通知一直静音。
        ///
        /// 改成直接播放 WAV 文件（PlaySound + SND_FILENAME），
        /// 绕过声音方案，只要系统没整体静音就一定能听到。
        ///
        /// 优先用 C:\Windows\Media 下的系统音效；找不到就用内置合成音兜底。
        /// </summary>
        private static void PlayAlertSound(ToolTipIcon kind)
        {
            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    switch (kind)
                    {
                        case ToolTipIcon.Error:
                            // 封禁：严重错误音连播两次，更急
                            PlayWav(CriticalStopWav);
                            System.Threading.Thread.Sleep(600);
                            PlayWav(CriticalStopWav);
                            break;

                        case ToolTipIcon.Warning:
                            PlayWav(ExclamationWav);
                            break;

                        default:
                            PlayWav(NotifyWav);
                            break;
                    }
                }
                catch (Exception ex) { Core.Log.Ignore("Notify", "播放提示音", ex); }
            });
        }

        // ⚠ 这里原来写成 @"C:\\Windows\\Media\\xxx.wav" ——
        //   在逐字字符串里 \\ 就是两个反斜杠，路径根本不存在，
        //   FirstExisting 一路回退到 Alarm01/Ring01，
        //   播放出来的是滑稽的警报音（用户反馈「太搞笑了」）。
        //   改用 Path.Combine 拼接，不受转义影响。
        private static readonly string MediaDir = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media");

        private static readonly string ExclamationWav =
            System.IO.Path.Combine(MediaDir, "Windows Exclamation.wav");

        private static readonly string CriticalStopWav =
            System.IO.Path.Combine(MediaDir, "Windows Critical Stop.wav");

        private static readonly string NotifyWav =
            System.IO.Path.Combine(MediaDir, "Windows Notify.wav");

        /// <summary>异步播放一个 WAV（不阻塞）</summary>
        private static void PlayWav(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path)) return;
                NativePlaySound(path, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
            }
            catch (Exception ex) { Core.Log.Ignore("Notify", "播放 WAV", ex); }
        }

        [System.Runtime.InteropServices.DllImport("winmm.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern bool NativePlaySound(string snd, IntPtr hmod, uint flags);

        private const uint SND_FILENAME = 0x00020000;
        private const uint SND_ASYNC = 0x0001;
        private const uint SND_NODEFAULT = 0x0002;   // 找不到文件就静音，别播默认音

        /// <summary>
        /// 紧急语音播报（走本地 System.Speech，全屏游戏/专注助手屏蔽气泡时也能听清内容）。
        /// 带 8 秒同文案防抖，避免短时间连发多条告警叠音。
        /// </summary>
        private static readonly object _speakLock = new object();
        private static DateTime _lastSpeakAt = DateTime.MinValue;
        private static string _lastSpeakText = "";

        public static void SpeakUrgent(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            lock (_speakLock)
            {
                var now = DateTime.UtcNow;
                if (text == _lastSpeakText && (now - _lastSpeakAt).TotalSeconds < 8)
                    return;
                _lastSpeakAt = now;
                _lastSpeakText = text;
            }

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    // 稍微错开 450ms，避免和双响系统提示音撞在一起听不清
                    System.Threading.Thread.Sleep(450);
                    using var synth = new System.Speech.Synthesis.SpeechSynthesizer();
                    synth.Volume = 100;
                    synth.Rate = 1;
                    synth.Speak(text);
                }
                catch (Exception ex) { Core.Log.Ignore("Notify", "紧急语音播报", ex); }
            });
        }

        /// <summary>超管警告</summary>
        public static void ShowWarning(string text, string detail = "")
        {
            string body = text ?? "";
            if (!string.IsNullOrWhiteSpace(detail) && detail != text)
                body += "\n" + detail;

            Show("⚠ 收到超管警告", body + "\n请尽快处理，否则可能被封禁", ToolTipIcon.Warning);
            SpeakUrgent("注意，直播间收到超管警告，请立即查看");
        }

        /// <summary>直播间被封禁 / 切断</summary>
        public static void ShowBlocked(string reason, string kind)
        {
            string title = kind == "cut" ? "🛑 直播已被切断" : "🛑 直播间已被封禁";

            Show(title,
                (reason ?? "") + "\n推流已失去意义，请到 B 站后台查看处理",
                ToolTipIcon.Error);
            SpeakUrgent(kind == "cut" ? "警告，直播已被切断，请立即查看" : "警告，直播间已被封禁，请立即查看");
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

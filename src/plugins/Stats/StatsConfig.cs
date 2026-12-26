using System;
using System.Collections.Generic;

namespace Stats
{
    /// <summary>一分钟的统计快照</summary>
    public sealed class MinuteStat
    {
        public DateTime Time { get; set; }
        public int Danmaku { get; set; }
        public int Gifts { get; set; }

        /// <summary>礼物总价值（元）</summary>
        public double GiftValue { get; set; }

        public int SuperChats { get; set; }

        /// <summary>这段时间内的在线人数峰值</summary>
        public int PeakOnline { get; set; }

        /// <summary>新进场人数</summary>
        public int Enters { get; set; }

        public string TimeText => Time.ToString("HH:mm");
    }

    /// <summary>一场直播的完整统计</summary>
    public sealed class SessionStat
    {
        public DateTime StartedAt { get; set; }
        public DateTime EndedAt { get; set; }

        public int TotalDanmaku { get; set; }
        public int TotalGifts { get; set; }
        public double TotalGiftValue { get; set; }
        public int TotalSuperChats { get; set; }
        public int TotalEnters { get; set; }
        public int PeakOnline { get; set; }

        public List<MinuteStat> Minutes { get; set; } = new();

        /// <summary>发言最多的人：昵称 → 条数</summary>
        public Dictionary<string, int> TopTalkers { get; set; } = new();

        /// <summary>送礼最多的人：昵称 → 价值</summary>
        public Dictionary<string, double> TopGifters { get; set; } = new();

        /// <summary>手动打点的高能切片时间轴（相对开播时长）</summary>
        public List<string> Highlights { get; set; } = new();

        public TimeSpan Duration => EndedAt > StartedAt
            ? EndedAt - StartedAt
            : TimeSpan.Zero;

        public string DurationText
        {
            get
            {
                var d = Duration;
                if (d.TotalHours >= 1)
                    return $"{(int)d.TotalHours} 小时 {d.Minutes} 分";
                return $"{d.Minutes} 分 {d.Seconds} 秒";
            }
        }
    }

    public sealed class StatsConfig
    {
        /// <summary>是否启用</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>下播后把小结写到日志</summary>
        public bool LogSummary { get; set; } = true;

        /// <summary>是否把每场统计存成文件</summary>
        public bool SaveToFile { get; set; } = true;

        /// <summary>窗口位置记忆</summary>
        public bool HasPosition { get; set; }
        public double WindowLeft { get; set; }
        public double WindowTop { get; set; }
        public double WindowWidth { get; set; }
        public double WindowHeight { get; set; }

        /// <summary>随主程序启动自动打开</summary>
        public bool AutoOpen { get; set; }
    }
}

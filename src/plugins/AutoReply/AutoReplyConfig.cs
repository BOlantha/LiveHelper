using System;
using System.Collections.Generic;

namespace AutoReply
{
    /// <summary>一条规则：关键词 → 回复</summary>
    public sealed class ReplyRule
    {
        /// <summary>触发词（多个用 | 分隔）</summary>
        public string Keywords { get; set; } = "";

        /// <summary>要发的回复内容（留空 = 只提醒不发）</summary>
        public string Reply { get; set; } = "";

        /// <summary>是否启用</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>同一规则冷却秒数（防止刷屏）</summary>
        public int CooldownSeconds { get; set; } = 30;

        public ReplyRule Clone() => new ReplyRule
        {
            Keywords = Keywords,
            Reply = Reply,
            Enabled = Enabled,
            CooldownSeconds = CooldownSeconds
        };
    }

    /// <summary>关键词提醒插件配置</summary>
    public sealed class AutoReplyConfig
    {
        /// <summary>总开关</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>规则列表</summary>
        public List<ReplyRule> Rules { get; set; } = new();

        /// <summary>只提醒不发弹幕（默认只提醒，避免误发）</summary>
        public bool RemindOnly { get; set; } = true;

        /// <summary>命中后是否在面板显示一条提示</summary>
        public bool ShowInPanel { get; set; } = true;

        /// <summary>窗口位置记忆</summary>
        public bool HasPosition { get; set; }
        public double WindowLeft { get; set; }
        public double WindowTop { get; set; }
        public double WindowWidth { get; set; }
        public double WindowHeight { get; set; }

        /// <summary>随主程序启动自动打开</summary>
        public bool AutoOpen { get; set; }

        /// <summary>定时公告开关（默认关）</summary>
        public bool AnnounceEnabled { get; set; } = false;

        /// <summary>定时公告间隔（分钟，最小 3 分钟防刷屏）</summary>
        public int AnnounceIntervalMinutes { get; set; } = 20;

        /// <summary>定时公告内容（支持多行，每行一条按顺序轮播）</summary>
        public string AnnounceText { get; set; } = "喜欢主播可以点个关注哦～";

        /// <summary>是否开启礼物 / 上舰自动公屏答谢（默认关）</summary>
        public bool ThankGiftEnabled { get; set; } = false;

        /// <summary>礼物答谢最低金额（元，默认 1 元，滤掉免费小礼物）</summary>
        public double ThankGiftMinPrice { get; set; } = 1.0;

        /// <summary>自动答谢冷却（秒，防连续刷屏）</summary>
        public int ThankGiftCooldownSeconds { get; set; } = 15;

        /// <summary>礼物答谢模板（支持 $USER、$GIFT、$NUM）</summary>
        public string ThankGiftTemplate { get; set; } = "感谢 $USER 送的 $GIFT！";

        /// <summary>上舰答谢模板（支持 $USER、$GUARD）</summary>
        public string ThankGuardTemplate { get; set; } = "感谢 $USER 上舰 $GUARD！";
    }
}

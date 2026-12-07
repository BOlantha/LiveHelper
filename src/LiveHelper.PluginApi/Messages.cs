using System;

namespace LiveHelper.PluginApi
{
    /// <summary>
    /// 弹幕消息。
    /// UserName 在未登录或登录失效时可能是 "***"。
    /// </summary>
    public sealed class DanmakuMessage
    {
        public long UserId { get; set; }
        public string UserName { get; set; } = "";
        public string Text { get; set; } = "";
        public DateTime Time { get; set; }

        public int FanMedalLevel { get; set; }
        public string FanMedalName { get; set; } = "";
        public int GuardLevel { get; set; }     // 0=无 1=总督 2=提督 3=舰长

        /// <summary>
        /// 弹幕唯一 ID。删除弹幕时要用。
        /// 可能为空（某些消息类型没有），用前先判空。
        /// </summary>
        public string DanmakuId { get; set; } = "";
    }

    public sealed class GiftMessage
    {
        public long UserId { get; set; }
        public string UserName { get; set; } = "";
        public string GiftName { get; set; } = "";
        public int Count { get; set; }
        /// <summary>单价，金瓜子。1000 = 1 元</summary>
        public int Price { get; set; }
        public bool IsPaid { get; set; }
        public DateTime Time { get; set; }
    }

    public sealed class GuardMessage
    {
        public long UserId { get; set; }
        public string UserName { get; set; } = "";
        /// <summary>舰长 / 提督 / 总督</summary>
        public string GuardName { get; set; } = "";
        public int GuardLevel { get; set; }
        /// <summary>月数</summary>
        public int Count { get; set; }
        public DateTime Time { get; set; }
    }

    public sealed class SuperChatMessage
    {
        public long UserId { get; set; }
        public string UserName { get; set; } = "";
        public string Text { get; set; } = "";
        /// <summary>人民币元</summary>
        public int Price { get; set; }
        public DateTime Time { get; set; }
    }

    /// <summary>进入直播间</summary>
    public sealed class EnterMessage
    {
        public long UserId { get; set; }
        public string UserName { get; set; } = "";
        public string Face { get; set; } = "";
        public int FanMedalLevel { get; set; }
        public string FanMedalName { get; set; } = "";
        public int GuardLevel { get; set; }
        public DateTime Time { get; set; }

        /// <summary>是否来自 ENTRY_EFFECT（数据更全）</summary>
        public bool FromEntryEffect { get; set; }
    }

    public enum InteractType
    {
        Enter = 1,
        Follow = 2,
        Share = 3,
        SpecialFollow = 4,
        MutualFollow = 5
    }
}

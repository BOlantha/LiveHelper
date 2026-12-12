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

        /// <summary>
        /// 表情列表（B 站自带表情，来自 info[0][13].emoticon_unique）。
        ///
        /// 原始 Text 里表情位置是一个占位符（比如 "[tv_doge]"），
        /// 这里给出「占位符 → 图片地址」的映射，渲染时替换成图片。
        /// 为空表示这条弹幕没有表情。
        /// </summary>
        public System.Collections.Generic.List<DanmakuEmoticon> Emoticons { get; set; }
            = new System.Collections.Generic.List<DanmakuEmoticon>();

        /// <summary>是否含表情</summary>
        public bool HasEmoticon => Emoticons != null && Emoticons.Count > 0;
    }

    /// <summary>弹幕里的一个表情</summary>
    public sealed class DanmakuEmoticon
    {
        /// <summary>在 Text 里出现的占位符，例如 "[tv_doge]"</summary>
        public string Placeholder { get; set; } = "";

        /// <summary>图片地址</summary>
        public string Url { get; set; } = "";

        /// <summary>宽高（像素，B 站表情一般是 20~30）</summary>
        public int Width { get; set; } = 20;
        public int Height { get; set; } = 20;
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

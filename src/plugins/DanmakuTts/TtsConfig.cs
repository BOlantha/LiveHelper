using System.Collections.Generic;

namespace DanmakuTts
{
    /// <summary>弹幕朗读插件的配置（存在插件目录的 config.json）</summary>
    public sealed class TtsConfig
    {
        /// <summary>总开关</summary>
        public bool Enabled { get; set; } = true;

        // ── 语音 ─────────────────────────
        /// <summary>
        /// 默认用百度免费接口，Windows 本地语音作为备用。
        ///
        /// 用户偏好：百度的中文发音更自然。
        /// 百度不可用（断网/接口挂了）时会自动退到本地语音。
        /// </summary>
        public string EngineId { get; set; } = "baidu-free";

        /// <summary>
        /// 首选引擎（百度）重试后仍失败时，是否改用 Windows 本地语音念这一条。
        /// 默认关闭：用户嫌系统语音难听，宁可漏念一条也不要突然换声音。
        /// </summary>
        public bool FallbackToLocal { get; set; } = false;
        public string VoiceId { get; set; } = "";
        public int Volume { get; set; } = 80;
        public int Speed { get; set; } = 0;
        public int Pitch { get; set; } = 0;

        // ── 念什么 ───────────────────────
        public bool ReadDanmaku { get; set; } = true;
        public bool ReadGift { get; set; } = true;
        public bool ReadGuard { get; set; } = true;
        public bool ReadSuperChat { get; set; } = true;

        /// <summary>
        /// 进房播报。默认开启，但有人数阈值和冷却保护，不会刷屏。
        /// </summary>
        public bool ReadEnter { get; set; } = true;

        /// <summary>连上直播间时播报一句「已成功连接至房间 xxx」</summary>
        public bool AnnounceConnect { get; set; } = true;

        // ── 模板 ─────────────────────────
        public string TemplateDanmaku { get; set; } = "$USER 说: $DM";
        public string TemplateGift { get; set; } = "感谢 $USER 送的 $GIFT ×$NUM";
        public string TemplateGuard { get; set; } = "感谢 $USER 上舰 $GUARD";
        public string TemplateSuperChat { get; set; } = "$USER 醒目留言 $PRICE 元: $DM";
        public string TemplateEnter { get; set; } = "欢迎 $USER 进入直播间";

        /// <summary>连接成功播报模板，$ROOM 会被替换成房间号</summary>
        public string TemplateConnect { get; set; } = "已成功连接至房间 $ROOM";

        // ── 过滤 ─────────────────────────
        public int MinLength { get; set; } = 0;
        public int MaxLength { get; set; } = 50;
        public int ReadChance { get; set; } = 100;

        /// <summary>进房朗读冷却（秒），同一人短时间内不重复念。0 = 不限制</summary>
        public int EnterCooldown { get; set; }

        /// <summary>
        /// 进房播报的最小间隔（秒）。0 = 来一个念一个。
        /// 房间人多觉得吵可以调大。
        /// </summary>
        public int EnterMinInterval { get; set; }

        /// <summary>只念带粉丝牌/舰队的人进房（去掉纯路过的）</summary>
        public bool EnterOnlyFans { get; set; } = false;

        /// <summary>弹幕冷却（秒），0 表示不限</summary>
        public int DanmakuCooldown { get; set; }

        /// <summary>
        /// 弹幕队列上限（付费事件不计入，永远不丢）。
        ///
        /// 默认 10：多数直播间人不多，10 条能让弹幕有充分的朗读机会；
        /// 刷屏严重时超出部分才丢弃最旧的。
        /// </summary>
        public int MaxQueue { get; set; } = 10;

        // ── 屏蔽 ─────────────────────────
        /// <summary>关键词黑名单（换行分隔）</summary>
        public string BlockKeywords { get; set; } = "";

        /// <summary>用户名黑名单（换行分隔）</summary>
        public string BlockUsers { get; set; } = "";

        public string GetTemplate(string kind) => kind switch
        {
            "danmaku" => TemplateDanmaku,
            "gift" => TemplateGift,
            "guard" => TemplateGuard,
            "superchat" => TemplateSuperChat,
            "enter" => TemplateEnter,
            "connect" => TemplateConnect,
            _ => ""
        };
    }
}

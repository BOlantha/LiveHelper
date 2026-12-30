using System;
using System.ComponentModel;
using System.Windows.Media;

namespace LivePanel
{
    public enum LineKind { Danmaku, Gift, Guard, SuperChat, Enter }

    /// <summary>面板里的一行</summary>
    public sealed class PanelLine : System.ComponentModel.INotifyPropertyChanged
    {
        public DateTime Time { get; set; }
        public LineKind Kind { get; set; }
        public string User { get; set; } = "";
        public string Text { get; set; } = "";
        public string Medal { get; set; } = "";
        public bool IsHighlighted { get; set; }

        /// <summary>
        /// 表情列表（B 站自带表情）。
        /// 有值时 Text 里的 "[xxx]" 占位符会被替换成图片。
        /// </summary>
        public System.Collections.Generic.List<LiveHelper.PluginApi.DanmakuEmoticon> Emoticons { get; set; }

        public bool HasEmoticon => Emoticons != null && Emoticons.Count > 0;

        private double _opacity = 1.0;

        /// <summary>行透明度，用于新消息淡入。</summary>
        public double Opacity
        {
            get => _opacity;
            set
            {
                if (Math.Abs(_opacity - value) < 0.001) return;
                _opacity = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Opacity)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        public string TimeText => Time.ToString("HH:mm:ss");

        /// <summary>
        /// 显示文字：**不带头部时间戳**。
        ///
        /// 时间在小窗里很占地方，而且看直播时几乎不需要知道精确到秒的发送时间。
        /// 需要看时间可以看主程序的弹幕页。
        /// </summary>
        public string Display
        {
            get
            {
                return Kind switch
                {
                    LineKind.Gift => $"{User} {Text}",
                    LineKind.Guard => $"{User} {Text}",
                    LineKind.SuperChat => $"{User} {Text}",
                    LineKind.Enter => $"{User} {Text}",
                    _ => $"{User} 说: {Text}"
                };
            }
        }

        /// <summary>
        /// 昵称颜色（按 uid 稳定取色）。
        ///
        /// 白色昵称在深色底上不够显眼，分不出谁是谁。
        /// 按 uid 哈希固定取色 —— 同一个人永远同一个颜色。
        /// </summary>
        public Brush UserBrush
        {
            get
            {
                // 取色盘：偏亮的冷色系，深色底上看着舒服
                string[] palette =
                {
                    "#7EC8FF",  // 天蓝
                    "#5EE0B0",  // 青绿
                    "#FFC24D",  // 琥珀
                    "#FF8FAB",  // 粉
                    "#C39BFF",  // 淡紫
                    "#4DD8E8",  // 青
                    "#FFAE7A",  // 橙
                    "#B8E06A"   // 黄绿
                };

                try
                {
                    // ⚠ 不能用 string.GetHashCode()：
                    //   它的结果在不同进程/框架版本间不保证一致，
                    //   而且 Math.Abs(int.MinValue) 会溢出抛异常。
                    //   这里自己算一个稳定的哈希，同一个人永远同一个颜色。
                    int hash = 17;
                    foreach (char c in User ?? "")
                        hash = hash * 31 + c;

                    int idx = Math.Abs(hash % palette.Length);
                    return (Brush)new BrushConverter().ConvertFromString(palette[idx]);
                }
                catch { return Brushes.White; }
            }
        }

        public override string ToString() => Display;
    }
}

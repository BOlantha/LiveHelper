using System;
using System.Collections.Generic;
using System.Windows.Media;

namespace LiveHelper.Views
{
    /// <summary>
    /// 弹幕数据模型：一行 + 一行里的富文本片段。
    ///
    /// 从 DanmakuView.xaml.cs 抽出来 —— 那个文件 1700+ 行，
    /// 模型和界面逻辑混在一起不好找。
    ///
    /// 注意：这两个类是 DanmakuView 的嵌套类型，
    /// 外面用 DanmakuView.Line / DanmakuView.LineSpan 访问。
    /// </summary>
    public partial class DanmakuView
    {
        public sealed class Line : System.ComponentModel.INotifyPropertyChanged
        {
            public string Display { get; set; }
            public Brush Brush { get; set; }
            public DateTime Time { get; set; }

            /// <summary>消息类型，用于过滤显示</summary>
            public int Kind { get; set; }

            /// <summary>
            /// 发送者昵称。
            ///
            /// 单独存一份：Display 是拼好的整行文字，
            /// 想「按用户聚合 / 点昵称筛选」必须能拿到纯昵称。
            /// </summary>
            public string UserName { get; set; } = "";

            /// <summary>发送者 uid（房管操作用）</summary>
            public long UserId { get; set; }

            /// <summary>这条弹幕的唯一 ID（删弹幕用，可能为空）</summary>
            public string DanmakuId { get; set; } = "";

            private bool _isRead;

            /// <summary>
            /// 是否已读（谢过的礼物、处理过的 SC）。
            ///
            /// 注意：已读只是「标记」，数据不删 ——
            /// 和现有的过滤器一样，只影响显示，记录始终保留。
            /// </summary>
            public bool IsRead
            {
                get => _isRead;
                set
                {
                    if (_isRead == value) return;
                    _isRead = value;
                    PropertyChanged?.Invoke(this,
                        new System.ComponentModel.PropertyChangedEventArgs(nameof(IsRead)));
                    PropertyChanged?.Invoke(this,
                        new System.ComponentModel.PropertyChangedEventArgs(nameof(DisplayOpacity)));
                }
            }

        /// <summary>
        /// 已读的行显示得淡一些（不是隐藏，是变淡）。
        ///
        /// ⚠ 原来是 0.45，深色主题下 #E8EAED 会被压成灰黑色，
        ///   看起来就像「文字还是黑的」——切到弹幕页时会把整屏都标成已读，
        ///   等于一进页面所有字都变暗。0.68 既能区分新消息，又不影响阅读。
        /// </summary>
        public double DisplayOpacity => _isRead ? 0.68 : 1.0;

            /// <summary>
            /// 富文本片段：一行由多个段拼成。
            ///
            /// 为什么要拆段：弹幕要显示成「[粉丝牌] [舰长] 昵称: 内容」，
            /// 其中粉丝牌和舰长是带背景和圆角的「小牌子」，
            /// 昵称是彩色的，内容是普通颜色 —— 单一字符串做不到。
            /// </summary>
            public List<LineSpan> Spans { get; set; } = new();

            /// <summary>有没有富文本片段（模板据此决定渲染方式）</summary>
            public bool HasSpans => Spans != null && Spans.Count > 0;

            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        }
        /// <summary>一行里的一个片段</summary>
        public sealed class LineSpan : System.ComponentModel.INotifyPropertyChanged
        {
            private Brush _fg;

            public string Text { get; set; } = "";

            /// <summary>文字颜色</summary>
            public Brush Foreground
            {
                get => _fg;
                set
                {
                    if (ReferenceEquals(_fg, value)) return;
                    _fg = value;
                    PropertyChanged?.Invoke(this,
                        new System.ComponentModel.PropertyChangedEventArgs(nameof(Foreground)));
                }
            }

            /// <summary>
            /// 颜色是否跟着主题走。
            /// 正文用 TextBrush（换主题要重刷），昵称/徽章是固定彩色（不重刷）。
            /// </summary>
            public bool Themed { get; set; }

            /// <summary>徽章背景（null = 不是徽章，只画文字）</summary>
            public Brush Background { get; set; }

            /// <summary>徽章边框</summary>
            public Brush BorderBrush { get; set; }

            /// <summary>字号（0 = 默认 13）</summary>
            public double FontSize { get; set; }

            /// <summary>是否加粗（昵称用）</summary>
            public bool Bold { get; set; }

            /// <summary>是不是徽章（有背景/边框/圆角）</summary>
            public bool IsBadge => Background != null || BorderBrush != null;

            // ── 表情 ──────────────────────────
            //
            // 有 EmoticonUrl 的片段不显示文字，显示一张图。
            // 图片地址由 Core 解析弹幕时给出（B 站 info[0][13]）。

            /// <summary>表情图片地址（null = 普通文字片段）</summary>
            public string EmoticonUrl { get; set; }

            public int EmoticonWidth { get; set; } = 20;
            public int EmoticonHeight { get; set; } = 20;

            /// <summary>是不是表情图片</summary>
            public bool IsEmoticon => !string.IsNullOrEmpty(EmoticonUrl);

            /// <summary>
            /// 表情是否要显示（普通文字恒为 Visible）。
            /// XAML 里文字块绑 TextVisibility，图片绑 ImageVisibility。
            /// </summary>
            public System.Windows.Visibility TextVisibility
                => IsEmoticon ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;

            public System.Windows.Visibility ImageVisibility
                => IsEmoticon ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;

            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        }

        // 消息类型常量（过滤显示用，数据始终保留）

    }
}

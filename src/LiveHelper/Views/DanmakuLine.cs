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

            /// <summary>
            /// 这一段是不是 emoji 字符。
            /// 是的话用 Segoe UI Emoji 画（彩色），否则用微软雅黑。
            /// </summary>
            public bool EmojiFont { get; set; }

            /// <summary>该用的字体族</summary>
            public System.Windows.Media.FontFamily SpanFontFamily
                => EmojiFont
                    ? new System.Windows.Media.FontFamily("Segoe UI Emoji")
                    : new System.Windows.Media.FontFamily("Microsoft YaHei UI, Consolas");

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

            /// <summary>已下载好的表情图片（null = 还没加载）</summary>
            public System.Windows.Media.Imaging.BitmapImage EmoticonCached { get; private set; }

            private static readonly System.Net.Http.HttpClient SharedEmoticonHttp = CreateEmoticonHttp();
            private static readonly System.Collections.Generic.Dictionary<string, System.Windows.Media.Imaging.BitmapImage> EmoticonCache = new();

            private static System.Net.Http.HttpClient CreateEmoticonHttp()
            {
                var handler = new System.Net.Http.SocketsHttpHandler
                {
                    UseProxy = false,
                    PooledConnectionLifetime = TimeSpan.FromMinutes(2),
                    PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30),
                    ConnectTimeout = TimeSpan.FromSeconds(5)
                };
                var http = new System.Net.Http.HttpClient(handler)
                {
                    Timeout = TimeSpan.FromSeconds(10)
                };
                http.DefaultRequestHeaders.Referrer = new Uri("https://live.bilibili.com/");
                http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                    "(KHTML, like Gecko) Chrome/120.0 Safari/537.36");
                return http;
            }

            private bool _loading;

            /// <summary>
            /// 下载表情图片（供 XAML 绑定的 Source 用）。
            /// 下载完设 EmoticonCached 并通知界面。
            /// </summary>
            public async System.Threading.Tasks.Task PreloadEmoticonAsync()
            {
                if (!IsEmoticon || EmoticonCached != null || _loading) return;

                System.Windows.Media.Imaging.BitmapImage hit;
                lock (EmoticonCache)
                {
                    EmoticonCache.TryGetValue(EmoticonUrl, out hit);
                }
                if (hit != null)
                {
                    EmoticonCached = hit;
                    var app = System.Windows.Application.Current;
                    if (app != null)
                    {
                        _ = app.Dispatcher.BeginInvoke(new Action(() =>
                            PropertyChanged?.Invoke(this,
                                new System.ComponentModel.PropertyChangedEventArgs(nameof(EmoticonCached)))));
                    }
                    return;
                }

                _loading = true;
                try
                {
                    LogIgnore?.Invoke($"[表情图] 开始下载 {EmoticonUrl}", null);

                    var bytes = await SharedEmoticonHttp.GetByteArrayAsync(EmoticonUrl).ConfigureAwait(false);
                    LogIgnore?.Invoke($"[表情图] 下载完成 {bytes.Length} 字节", null);

                    var bmp = new System.Windows.Media.Imaging.BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                    bmp.StreamSource = new System.IO.MemoryStream(bytes);
                    // ⚠ 解码时就限制尺寸。
                    //   B 站表情原图是 162x162，不限制的话 WPF 按原始像素解码，
                    //   一旦 Image 的 Width/Height 绑定失效（或 DPI 缩放），
                    //   就会按原图尺寸显示 —— 表情撑满整个弹幕区。
                    //   DecodePixelWidth 在解码阶段就缩好，从根上杜绝这个问题。
                    bmp.DecodePixelWidth = 30;
                    bmp.EndInit();
                    bmp.Freeze();

                    lock (EmoticonCache)
                    {
                        if (EmoticonCache.Count > 300) EmoticonCache.Clear();
                        EmoticonCache[EmoticonUrl] = bmp;
                    }

                    EmoticonCached = bmp;
                    LogIgnore?.Invoke($"[表情图] 解码完成 {bmp.PixelWidth}x{bmp.PixelHeight}", null);

                    // 通知必须在 UI 线程发
                    var app = System.Windows.Application.Current;
                    app?.Dispatcher.BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            PropertyChanged?.Invoke(this,
                                new System.ComponentModel.PropertyChangedEventArgs(nameof(EmoticonCached)));
                        }
                        catch (Exception ex) { LogIgnore?.Invoke("通知界面", ex); }
                    }));
                }
                catch (Exception ex)
                {
                    LogIgnore?.Invoke("[表情图] 失败: " + ex.Message, ex);
                }
                finally
                {
                    _loading = false;
                }
            }

            /// <summary>静态回调，由外层注入日志</summary>
            public static Action<string, Exception> LogIgnore;

            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        }

        // 消息类型常量（过滤显示用，数据始终保留）

    }
}

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LiveHelper.Core;
using LiveHelper.PluginApi;

namespace LiveHelper.Views
{
    public partial class DanmakuView : UserControl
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

            public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
        }

        // 消息类型常量（过滤显示用，数据始终保留）
        private const int LineKindDanmaku = 0;
        private const int LineKindGift = 1;
        private const int LineKindGuard = 2;
        private const int LineKindSuperChat = 3;
        private const int LineKindEnter = 4;

        private readonly ObservableCollection<Line> _lines = new ObservableCollection<Line>();

        /// <summary>界面上实际显示的行（过滤后的视图，数据源是 _lines）</summary>
        private readonly ObservableCollection<Line> _visible = new ObservableCollection<Line>();
        private readonly DispatcherTimer _statsTimer;
        private int _unread;
        private bool _attached;

        /// <summary>总共收到多少条（含被过滤的），用于显示统计</summary>
        private int _totalReceived;

        public DanmakuView()
        {
            InitializeComponent();

            // 界面绑到「过滤后的视图」，数据永远留在 _lines 里
            DanmakuList.ItemsSource = _visible;

            // 换主题时把已有弹幕的颜色一起换掉，
            // 否则只有新消息是新配色，旧消息还是老颜色
            Services.ThemeService.ThemeChanged += OnThemeChanged;
            Unloaded += (s, e) => Services.ThemeService.ThemeChanged -= OnThemeChanged;

            _statsTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _statsTimer.Tick += (s, e) => UpdateStats();

            // 勾选/取消过滤时立即重绘（数据不动，只改显示）
            FilterDanmaku.Checked += (s, e) => RefreshVisible();
            FilterDanmaku.Unchecked += (s, e) => RefreshVisible();
            FilterGift.Checked += (s, e) => RefreshVisible();
            FilterGift.Unchecked += (s, e) => RefreshVisible();
            FilterGuard.Checked += (s, e) => RefreshVisible();
            FilterGuard.Unchecked += (s, e) => RefreshVisible();
            FilterSuperChat.Checked += (s, e) => RefreshVisible();
            FilterSuperChat.Unchecked += (s, e) => RefreshVisible();
            FilterEnter.Checked += (s, e) => RefreshVisible();
            FilterEnter.Unchecked += (s, e) => RefreshVisible();
        }

        /// <summary>
        /// 更新推流状态条。
        ///
        /// 由 StreamView 在推流监控更新时调用 —— 状态条现在放在弹幕页，
        /// 因为推流时看弹幕的时间远多于看推流码页。
        /// </summary>
        /// <summary>把推流健康度画到界面上</summary>
        public void ApplyStreamHealth(StreamHealth h)
        {
            if (StreamStatusCard == null) return;

            // 没在推流就不显示（由 StreamView 判断真实状态后决定要不要调）
            if (h == null)
            {
                StreamStatusCard.Visibility = Visibility.Collapsed;
                return;
            }

            StreamStatusCard.Visibility = Visibility.Visible;

            // 时长
            var ts = TimeSpan.FromMilliseconds(h.DurationMs);
            StreamDurationText.Text = $"{(int)ts.TotalHours:00}:{ts.Minutes:00}:{ts.Seconds:00}";

            // 状态文字 + 颜色
            var success = (System.Windows.Media.Brush)FindResource("SuccessBrush");
            var warn = (System.Windows.Media.Brush)FindResource("WarnBrush");
            var danger = (System.Windows.Media.Brush)FindResource("DangerBrush");
            var sub = (System.Windows.Media.Brush)FindResource("SubTextBrush");

            if (!h.Active)
            {
                StreamStateText.Text = "推流中断";
                StreamDot.Fill = danger;
                StreamQualityBar.Foreground = danger;
                StreamQualityBar.Value = 0;
                StreamDetailText.Text = "正在尝试自动恢复…";
                StreamDetailText.Foreground = danger;
                return;
            }

            if (h.Reconnecting)
            {
                StreamStateText.Text = "重连中";
                StreamDot.Fill = warn;
                StreamQualityBar.Foreground = warn;
                StreamQualityBar.Value = Math.Max(5, h.QualityScore);
                StreamDetailText.Text = "网络不稳定，OBS 正在重试";
                StreamDetailText.Foreground = warn;
                return;
            }

            // 正常推流
            StreamStateText.Text = "推流中";
            StreamDot.Fill = h.QualityScore >= 60 ? success : (h.QualityScore >= 30 ? warn : danger);
            StreamQualityBar.Foreground = StreamDot.Fill;
            StreamQualityBar.Value = h.QualityScore;

            string rate = h.Kbps > 0 ? $"{h.Kbps} kbps" : "—";
            string drop = h.TotalFrames > 0
                ? $"{h.SkippedFrames * 100.0 / Math.Max(1, h.TotalFrames):F1}% 丢帧"
                : "0% 丢帧";

            StreamDetailText.Text = $"{rate} · {drop}";
            StreamDetailText.Foreground = (h.QualityScore >= 60) ? sub : warn;
        }

        /// <summary>
        /// 离开弹幕页时调用（切到别的页签）。
        ///
        /// 停掉每秒统计定时器 —— 页面都看不见了，没必要还在算。
        /// 数据不受影响，切回来 OnEnter 会重新启动并立刻刷一次。
        /// </summary>
        public void OnLeave()
        {
            try
            {
                if (_statsTimer?.IsEnabled == true) _statsTimer.Stop();
            }
            catch (Exception ex) { Log.Ignore("UI", "离开弹幕页时停止统计", ex); }
        }

        public void OnEnter()
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            if (!_attached)
            {
                Attach(mw);
                _attached = true;
            }

            // 回填已保存的房间号
            try
            {
                if (RoomBox != null && string.IsNullOrEmpty(RoomBox.Text))
                    RoomBox.Text = mw.Session.Config.RoomId ?? "";
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

            // 未连接时自动连（并给出可见反馈，否则用户不知道在连）
            if (!mw.Session.IsConnected && !string.IsNullOrEmpty(mw.Session.Config.RoomId))
            {
                // 先显示「连接中」，别停在「未连接」让人以为坏了
                UpdateStatus(false, "连接中…");
                _ = ReconnectAsync(mw);
            }
            else
            {
                // 已经把连着的 —— 必须主动同步一次界面。
                // ConnectionChanged 事件在「弹幕页创建之前」就已经触发过了，
                // 这里不主动刷新的话，界面会一直停在初始的「未连接」。
                SyncCurrentStatus(mw);
            }

            // ⚠ 页面不存在时停掉，切回来再启动。
            //   否则这个每秒定时器从程序启动到退出一直在跑，
            //   哪怕从来没打开过弹幕页。
            if (!_statsTimer.IsEnabled) _statsTimer.Start();
            UpdateStats();

            // 同步控制台模式开关（配置里存的值）
            try
            {
                if (ConsoleMode != null)
                    ConsoleMode.IsChecked = mw.Session?.Config?.ConsoleMode == true;
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

            // 进入弹幕页 = 这些消息我看到了，全部自动置为已读。
            //
            // 这样「隐藏已读」在切页后再进来才会真正有用：
            // 离开期间进来的新消息是未读，回来时才看得到它们。
            MarkAllRead();

            // 进弹幕页自动把插件嵌到右边，不用手动点
            AutoEmbedPlugins(mw);
        }

        /// <summary>是不是已经自动嵌入过（只嵌一次，避免每次切页都重建）</summary>
        private bool _autoEmbedded;

        /// <summary>
        /// 自动嵌入插件。
        ///
        /// 只嵌「在线观众」：
        ///   - 弹幕页本身已经有弹幕列表和统计，直播互动嵌进来是重复的
        ///   - 观众榜是弹幕页看不到的，嵌进来才有价值
        /// </summary>
        private void AutoEmbedPlugins(MainWindow mw)
        {
            if (_autoEmbedded) return;

            try
            {
                var plugins = mw.Session?.Plugins?.Plugins;
                if (plugins == null) return;

                foreach (var p in plugins)
                {
                    if (p?.Instance == null) continue;

                    // 只要在线观众。
                    // 用不区分大小写比较：plugin.json 解析失败时
                    // Id 会退化成目录名 "Viewers"，大写 V 就匹配不上了。
                    string id = p.Manifest?.Id ?? "";
                    bool isViewers = string.Equals(id, "viewers",
                        StringComparison.OrdinalIgnoreCase)
                        || (p.DisplayName != null && p.DisplayName.Contains("在线观众"));

                    if (!isViewers) continue;

                    EmbedPluginQuiet(p);
                    break;
                }

                _autoEmbedded = true;
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "自动嵌入插件失败: " + ex.Message);
            }
        }

        /// <summary>进入页面时，按当前真实连接状态刷新界面</summary>
        private void SyncCurrentStatus(MainWindow mw)
        {
            try
            {
                bool connected = mw.Session.IsConnected;

                UpdateStatus(connected, connected ? "已连接" : "未连接");

                // 连上了就同步一次直播状态，否则徽标停在隐藏状态
                if (connected)
                {
                    UpdateLiveBadge(mw.Session.IsLive);

                    // 进页面时主动校准一次真实状态
                    // （弹幕推送只在变化时来，已开播的房间连上时收不到）
                    long rid = 0;
                    long.TryParse(mw.Session.Config.RoomId, out rid);
                    if (rid > 0)
                        _ = mw.Session.RefreshLiveStatusAsync(rid);
                }

                Log.Info("UI", $"弹幕页同步状态: {(connected ? "已连接" : "未连接")} 房间={mw.Session.Config.RoomId}");
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "同步弹幕状态失败: " + ex.Message);
            }
        }

        /// <summary>自动重连，并把结果显示在连接状态上</summary>
        private async System.Threading.Tasks.Task ReconnectAsync(MainWindow mw)
        {
            try
            {
                Log.Info("UI", "弹幕页：检测到未连接，自动连接");
                bool ok = await mw.Session.ConnectAsync(mw.Session.Config.RoomId);
                if (!ok)
                    Log.Warn("UI", "弹幕页自动连接失败");
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "弹幕页自动连接异常: " + ex.Message);
            }
        }

        // ── 手动连接直播间 ────────────────────
        //
        // 不用开播也能连：填个直播间号（别人的房间也行）就能看弹幕。
        // 插件（观众榜、朗读）也跟着一起生效。

        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            string room = RoomBox?.Text?.Trim() ?? "";
            if (string.IsNullOrEmpty(room))
            {
                UpdateStatus(false, "请先填直播间号");
                return;
            }

            // 已连着就先断开（换房间）
            if (mw.Session.IsConnected)
            {
                try { mw.Session.Disconnect(); } catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            }

            ConnectBtn.IsEnabled = false;
            UpdateStatus(false, "连接中…");

            try
            {
                mw.Session.Config.RoomId = room;
                mw.ConfigService?.Save();

                bool ok = await mw.Session.ConnectAsync(room);
                UpdateStatus(ok, ok ? "已连接" : "连接失败");

                if (ok)
                {
                    // 启动观众轮询，让在线榜插件也能拿到数据
                    try
                    {
                        var (realRoom, _) = await mw.Session.Api.GetRealRoomAsync(room);
                        mw.Session.StartViewerPolling(realRoom);
                    }
                    catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

                    Log.Info("UI", $"已手动连接直播间 {room}");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "连接直播间失败: " + ex.Message);
                UpdateStatus(false, "连接失败");
            }
            finally
            {
                ConnectBtn.IsEnabled = true;
            }
        }

        private void Attach(MainWindow mw)
        {
            var s = mw.Session;

            // ⚠ 关键：消息一律先记下来，过滤器只影响「显示」。
            //   以前是过滤掉就直接 return，切到别的页再回来那些消息就永远丢了，
            //   相当于没记录。现在数据始终在，勾选只是控制看不看得到。

            s.DanmakuReceived += m => OnUi(() =>
                AddRich(FormatDanmaku(m), LineKindDanmaku, m.UserName,
                    BuildDanmakuSpans(m), m.UserId, m.DanmakuId));

            s.GiftReceived += m => OnUi(() =>
                Add($"[{Now()}] {m.UserName} 送出 {m.GiftName} × {m.Count}", LineKindGift, m.UserName));

            s.GuardReceived += m => OnUi(() =>
                Add($"[{Now()}] {m.UserName} 上舰 {m.GuardName} × {m.Count}月", LineKindGuard, m.UserName));

            s.SuperChatReceived += m => OnUi(() =>
                Add($"[{Now()}] {m.UserName} 醒目留言 ¥{m.Price}: {m.Text}", LineKindSuperChat, m.UserName));

            s.EnterReceived += m => OnUi(() =>
                Add($"[{Now()}] {m.UserName} 进入直播间", LineKindEnter, m.UserName));

            s.ConnectionChanged += (ok, msg) => OnUi(() => UpdateStatus(ok, msg));

            // 直播状态（开播中 / 未开播）——和推流码页同一个数据源
            s.LiveStatusChanged += live => OnUi(() => UpdateLiveBadge(live));

            s.ViewersUpdated += snap => OnUi(() =>
            {
                OnlineLabel.Text = $"在线 {snap.OnlineNum:N0}";
            });
        }

        /// <summary>
        /// 更新顶栏的直播状态徽标。
        ///
        /// 只有「已连接」时才有意义 —— 没连上就不知道直播状态，
        /// 这时候藏起来，不显示误导性的「未开播」。
        /// </summary>
        private void UpdateLiveBadge(bool live)
        {
            if (LiveBadge == null || LiveBadgeText == null) return;

            if (live)
            {
                LiveBadge.Visibility = Visibility.Visible;
                LiveBadgeText.Text = "直播中";
                LiveBadge.Background = (Brush)FindResource("DangerBrush");
                LiveBadge.BorderBrush = (Brush)FindResource("DangerBrush");
                LiveBadgeText.Foreground = Brushes.White;
            }
            else
            {
                LiveBadge.Visibility = Visibility.Visible;
                LiveBadgeText.Text = "未开播";
                LiveBadge.Background = (Brush)FindResource("PanelBgBrush");
                LiveBadge.BorderBrush = (Brush)FindResource("BorderBrush");
                LiveBadgeText.Foreground = (Brush)FindResource("SubTextBrush");
            }
        }

        private string FormatDanmaku(DanmakuMessage m)
        {
            // 格式：[时间] 昵称 说: 内容
            // 不带粉丝牌 —— 实战里那一串 [主播名 等级] 挡在前面反而碍眼，
            // 昵称和内容才是要看的。
            string name = string.IsNullOrWhiteSpace(m.UserName) ? "***" : m.UserName;
            return $"[{Now()}] {name} 说: {m.Text}";
        }

        // ── 富文本渲染 ────────────────────────
        //
        // 弹幕渲染成：[粉丝牌] [舰长] 昵称: 内容
        //   粉丝牌 = 带背景色的小牌子
        //   舰长   = 带边框的徽章
        //   昵称   = 彩色加粗
        //   内容   = 普通颜色
        //
        // 这些都由 Spans 表达，模板里逐段渲染。

        /// <summary>把一条弹幕转成富文本片段</summary>
        private List<LineSpan> BuildDanmakuSpans(DanmakuMessage m)
        {
            var spans = new List<LineSpan>();

            // 粉丝牌（有牌才显示）
            if (!string.IsNullOrEmpty(m.FanMedalName) && m.FanMedalLevel > 0)
            {
                spans.Add(new LineSpan
                {
                    Text = $"{m.FanMedalName} {m.FanMedalLevel}",
                    FontSize = 11,
                    Foreground = Brushes.White,
                    Background = MedalBrush(m),      // 粉丝牌背景色
                    BorderBrush = MedalBorderBrush(m)
                });
            }

            // 舰队徽章（总督/提督/舰长）
            string guard = m.GuardLevel switch
            {
                1 => "总督",
                2 => "提督",
                3 => "舰长",
                _ => null
            };

            if (guard != null)
            {
                var accent = (Brush)FindResource("AccentBrush");
                spans.Add(new LineSpan
                {
                    Text = guard,
                    FontSize = 10,
                    Foreground = accent,
                    BorderBrush = accent
                });
            }

            // 昵称（彩色加粗）
            string name = string.IsNullOrWhiteSpace(m.UserName) ? "***" : m.UserName;
            spans.Add(new LineSpan
            {
                Text = name + ": ",
                Foreground = NickBrush(m),
                Bold = true
            });

            // 内容
            spans.Add(new LineSpan
            {
                Text = m.Text ?? "",
                Foreground = (Brush)FindResource("TextBrush"),
                Themed = true          // 换主题时要跟着重刷
            });

            return spans;
        }

        /// <summary>粉丝牌背景色（按等级取一套渐变色）</summary>
        private Brush MedalBrush(DanmakuMessage m)
        {
            // B 站粉丝牌按等级变色：低等级偏蓝灰，高等级偏金
            int lv = m.FanMedalLevel;
            string hex = lv >= 40 ? "#E8A33D"   // 金
                       : lv >= 30 ? "#D97706"   // 橙金
                       : lv >= 20 ? "#9333EA"   // 紫
                       : lv >= 10 ? "#2563EB"   // 蓝
                       : "#5A6472";             // 灰蓝

            try { return (Brush)new BrushConverter().ConvertFromString(hex); }
            catch { return Brushes.Gray; }
        }

        /// <summary>粉丝牌边框色</summary>
        private Brush MedalBorderBrush(DanmakuMessage m)
        {
            try
            {
                var bg = MedalBrush(m) as SolidColorBrush;
                if (bg == null) return Brushes.Transparent;

                // 同色稍亮一点做边框
                var c = bg.Color;
                return new SolidColorBrush(Color.FromRgb(
                    (byte)Math.Min(255, c.R + 40),
                    (byte)Math.Min(255, c.G + 40),
                    (byte)Math.Min(255, c.B + 40)));
            }
            catch { return Brushes.Transparent; }
        }

        /// <summary>昵称颜色（按 uid 稳定取色，同一个人永远同一个颜色）</summary>
        private Brush NickBrush(DanmakuMessage m)
        {
            // 用 uid 做哈希保证稳定 —— 同一个人每次都是同一个颜色
            string[] palette =
            {
                "#5CB0FF", "#52D9A6", "#FFB03A", "#FF7B9C",
                "#B08CFF", "#4DD0E1", "#FF9F68", "#A5D65C"
            };

            try
            {
                int idx = (int)(Math.Abs(m.UserId) % palette.Length);
                return (Brush)new BrushConverter().ConvertFromString(palette[idx]);
            }
            catch { return (Brush)FindResource("TextBrush"); }
        }

        private static string Now() => DateTime.Now.ToString("HH:mm:ss");

        // 静态冻结画刷，避免每条消息都 new 一个（内存泄漏源）
        private static readonly Brush BrushDarkGift = Frozen(0x7A, 0xD9, 0xFF);
        private static readonly Brush BrushDarkGuard = Frozen(0xFF, 0xC8, 0x6B);
        private static readonly Brush BrushDarkSc = Frozen(0xFF, 0x8A, 0x8A);
        private static readonly Brush BrushDarkEnter = Frozen(0x9A, 0xA0, 0xAA);
        private static readonly Brush BrushDarkNormal = Frozen(0xE8, 0xEA, 0xED);
        private static readonly Brush BrushLight = Brushes.Black;

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private ScrollViewer _listScroll;

        /// <summary>用户是否在底部（决定要不要自动滚动）</summary>
        private bool IsAtBottom()
        {
            if (_listScroll == null)
            {
                _listScroll = FindScrollViewer(DanmakuList);
                if (_listScroll == null) return true;
            }
            return _listScroll.VerticalOffset >= _listScroll.ScrollableHeight - 24;
        }

        private static ScrollViewer FindScrollViewer(DependencyObject d)
        {
            if (d is ScrollViewer sv) return sv;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var r = FindScrollViewer(VisualTreeHelper.GetChild(d, i));
                if (r != null) return r;
            }
            return null;
        }

        /// <summary>
        /// 按当前过滤勾选重建可见列表。
        /// 数据（_lines）不动，只是把该显示的挑出来。
        /// </summary>
        private void RefreshVisible()
        {
            bool hideRead = HideRead?.IsChecked == true;

            // 搜索词：不区分大小写，匹配昵称或内容（Display 里两者都有）
            string q = SearchBox?.Text?.Trim() ?? "";

            var keep = new List<Line>(_lines.Count);
            foreach (var l in _lines)
            {
                if (!IsKindVisible(l.Kind)) continue;

                // 「隐藏已读」只是不显示，数据还在 _lines 里
                if (hideRead && l.IsRead) continue;

                // 搜索过滤
                if (q.Length > 0 &&
                    (l.Display == null ||
                     l.Display.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0))
                    continue;

                keep.Add(l);
            }

            // 差异同步，避免整表重建（人多时会闪）
            if (_visible.Count == keep.Count)
            {
                bool same = true;
                for (int i = 0; i < keep.Count; i++)
                {
                    if (!ReferenceEquals(_visible[i], keep[i])) { same = false; break; }
                }
                if (same) return;
            }

            _visible.Clear();
            foreach (var l in keep) _visible.Add(l);
        }

        private void Add(string text, int kind, string userName = "")
        {
            AddRich(text, kind, userName, null);
        }

        /// <summary>
        /// 加一行（可带富文本片段）。
        ///
        /// Spans 为 null 时退化成纯文本 —— 保证老调用点不受影响。
        /// </summary>
        private void AddRich(string text, int kind, string userName,
            List<LineSpan> spans, long userId = 0, string danmakuId = "")
        {
            var line = new Line
            {
                Display = text,
                Brush = ResolveBrush(text),
                Time = DateTime.Now,
                Kind = kind,
                UserName = userName ?? "",
                UserId = userId,
                DanmakuId = danmakuId ?? "",
                Spans = spans ?? new List<LineSpan>()
            };

            // 诊断：确认深色主题下用的到底是什么颜色
            try
            {
                var sb2 = new System.Text.StringBuilder();
                foreach (var sp in line.Spans)
                {
                    if (sp.Foreground is SolidColorBrush scb)
                        sb2.Append($"[{sp.Text}]=#{scb.Color.A:X2}{scb.Color.R:X2}{scb.Color.G:X2}{scb.Color.B:X2} ");
                }
                Log.Info("Danmaku", $"[颜色诊断] IsDark={Services.ThemeService.IsDark} " +
                    $"行画刷={(line.Brush is SolidColorBrush lb ? $"#{lb.Color.A:X2}{lb.Color.R:X2}{lb.Color.G:X2}{lb.Color.B:X2}" : "?")} " +
                    $"不透明度={line.DisplayOpacity:F2} span: {sb2}");
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }

            // 数据永远进 _lines（不管页签在不在、过滤开不开）
            _lines.Add(line);
            _totalReceived++;

            int max = MainWindow.Instance?.Session.Config.MaxDanmakuLines ?? 5000;
            while (_lines.Count > max)
            {
                var dropped = _lines[0];
                _lines.RemoveAt(0);
                _visible.Remove(dropped);
            }

            EmptyHint.Visibility = Visibility.Collapsed;

            // 过滤只影响「显示」，数据已经在上面存好了
            if (!IsKindVisible(kind)) return;

            _visible.Add(line);

            if (AutoScroll.IsChecked == true && IsAtBottom())
                DanmakuList.ScrollIntoView(line);

            _unread++;
        }

        /// <summary>按过滤勾选状态判断这类消息要不要显示</summary>
        private bool IsKindVisible(int kind)
        {
            return kind switch
            {
                LineKindDanmaku => FilterDanmaku.IsChecked == true,
                LineKindGift => FilterGift.IsChecked == true,
                LineKindGuard => FilterGuard.IsChecked == true,
                LineKindSuperChat => FilterSuperChat.IsChecked == true,
                LineKindEnter => FilterEnter.IsChecked == true,
                _ => true
            };
        }

        /// <summary>按内容前缀推断颜色（复用静态画刷）</summary>
        private Brush ResolveBrush(string text)
        {
            if (!IsDark) return BrushLight;

            if (text.Contains(" 送出 ")) return BrushDarkGift;
            if (text.Contains(" 上舰 ")) return BrushDarkGuard;
            if (text.Contains(" 醒目留言 ")) return BrushDarkSc;
            if (text.Contains(" 进入直播间")) return BrushDarkEnter;
            return BrushDarkNormal;
        }

        private static bool IsDark => Services.ThemeService.IsDark;

        /// <summary>
        /// 主题变了：把已显示的弹幕重新上色。
        /// 正文用 TextBrush（要换），昵称/徽章是固定彩色（不动）。
        /// </summary>
        private void OnThemeChanged()
        {
            try
            {
                OnUi(() =>
                {
                    var textBrush = (Brush)FindResource("TextBrush");

                    foreach (var line in _lines)
                    {
                        // 兜底纯文本行
                        line.Brush = ResolveBrush(line.Display);

                        if (line.Spans == null) continue;
                        foreach (var sp in line.Spans)
                        {
                            if (sp.Themed) sp.Foreground = textBrush;
                        }
                    }

                    Log.Info("UI", $"主题切换，已重刷 {_lines.Count} 条弹幕颜色（深色={IsDark}）");
                });
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "重刷弹幕颜色失败: " + ex.Message);
            }
        }

        private void OnUi(Action a)
        {
            if (!Dispatcher.CheckAccess()) Dispatcher.BeginInvoke(a);
            else a();
        }

        private void UpdateStatus(bool connected, string msg)
        {
            StatusLabel.Text = connected ? "已连接" : msg;
            StatusDot.Fill = (Brush)FindResource(connected ? "SuccessBrush" : "SubTextBrush");

            var mw = MainWindow.Instance;
            if (mw != null && !string.IsNullOrEmpty(mw.Session.Config.RoomId))
                RoomLabel.Text = $"房间 {mw.Session.Config.RoomId}";

            // 没连上就没有直播状态可言 —— 藏起来，别显示误导性的「未开播」
            if (LiveBadge != null)
            {
                if (connected)
                    UpdateLiveBadge(mw?.Session?.IsLive ?? false);
                else
                    LiveBadge.Visibility = Visibility.Collapsed;
            }
        }

        private void UpdateStats()
        {
            // _lines 是「全部记录」（含被过滤的），_visible 是「当前显示」
            if (_visible.Count == _lines.Count)
                CountLabel.Text = $"{_lines.Count} 条";
            else
                CountLabel.Text = $"{_visible.Count} / {_lines.Count} 条";   // 显示 / 总计

            _unread = 0;

            // 每秒兜底一次：万一某个事件没收到，状态也不会一直错着
            var mw = MainWindow.Instance;
            if (mw != null)
            {
                bool connected = mw.Session.IsConnected;
                if (connected && StatusLabel.Text != "已连接")
                {
                    UpdateStatus(true, "已连接");
                    Log.Info("UI", "定时器修正连接状态为已连接");
                }
            }
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            _lines.Clear();
            EmptyHint.Visibility = Visibility.Visible;
            UpdateStats();
        }

        private async void Export_Click(object sender, RoutedEventArgs e)
        {
            if (_lines.Count == 0) return;

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "文本文件|*.txt",
                FileName = $"弹幕_{DateTime.Now:yyyyMMdd_HHmmss}.txt"
            };
            if (dlg.ShowDialog() != true) return;

            // 先拷一份再写 —— 写文件期间弹幕还在进来，直接遍历会撞集合修改
            var lines = _lines.Select(l => l.Display).ToList();
            string path = dlg.FileName;

            try
            {
                // 后台写：几千条同步写会卡住界面几百毫秒
                await Task.Run(() => File.WriteAllLines(path, lines, Encoding.UTF8));

                // 不弹框打扰：状态栏给个轻提示就够了
                SetStatusHint($"已导出 {lines.Count} 条");
                Log.Info("UI", $"弹幕已导出 {lines.Count} 条 → {path}");
            }
            catch (Exception ex)
            {
                MessageBox.Show("导出失败：" + ex.Message, "LiveHelper");
            }
        }

        /// <summary>在页面上显示一条几秒后自动消失的轻提示（不打扰用户）</summary>
        private void SetStatusHint(string text)
        {
            try
            {
                HintLabel.Text = text;
                HintLabel.Visibility = Visibility.Visible;

                _hintTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                _hintTimer.Stop();
                _hintTimer.Tick -= OnHintTick;
                _hintTimer.Tick += OnHintTick;
                _hintTimer.Start();
            }
            catch (Exception ex) { Log.Ignore("UI", "显示轻提示", ex); }
        }

        private void OnHintTick(object sender, EventArgs e)
        {
            _hintTimer?.Stop();
            try { HintLabel.Visibility = Visibility.Collapsed; } catch { }
        }

        private DispatcherTimer _hintTimer;

        private void CopySelected_Click(object sender, RoutedEventArgs e)
        {
            var sel = DanmakuList.SelectedItems.Cast<Line>().ToList();
            if (sel.Count == 0) return;

            try
            {
                Clipboard.SetText(string.Join(Environment.NewLine, sel.Select(x => x.Display)));
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        private void SelectAll_Click(object sender, RoutedEventArgs e)
        {
            DanmakuList.SelectAll();
        }

        /// <summary>
        /// 把当前所有消息标为已读。
        ///
        /// 用途：刚切到弹幕页时，列表里已经堆着的那批消息其实都算看过了，
        /// 标成已读后，「隐藏已读」就只显示「离开期间新来的」。
        /// 这比手动双击有用得多 —— 双击更像是补充手段。
        /// </summary>
        private void MarkAllRead()
        {
            try
            {
                int n = 0;
                foreach (var l in _lines)
                {
                    if (!l.IsRead) { l.IsRead = true; n++; }
                }

                if (n > 0)
                    Log.Info("UI", $"进入弹幕页，{n} 条消息自动标记为已读");

                // 注意：这里**不刷新可见列表**。
                // 刚进页面就让列表变空很奇怪 —— 用户会以为丢了消息。
                // 已读只是把文字变淡；要清掉等下次「隐藏已读」开关变动时再刷。
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        // ── 已读标记 ──────────────────────────
        //
        // 双击一条消息 = 标为已读（谢过这个礼物 / 处理过这条 SC）。
        // 勾上「隐藏已读」后已读的就不显示了，剩下的就是待办。
        //
        // 数据始终保留在 _lines 里，只是显示层过滤 ——
        // 和现有的类型过滤是同一套逻辑。

        private void DanmakuList_DoubleClick(object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            try
            {
                // 找到双击的那一行
                var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
                if (!(item?.DataContext is Line line)) return;

                // 切换已读状态
                line.IsRead = !line.IsRead;

                Log.Info("UI", $"消息{(line.IsRead ? "标记已读" : "取消已读")}");

                // 开了「隐藏已读」的话，标记后要立刻从列表里消失
                if (HideRead?.IsChecked == true)
                    RefreshVisible();

                e.Handled = true;
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "标记已读失败: " + ex.Message);
            }
        }

        private void HideRead_Changed(object sender, RoutedEventArgs e)
        {
            RefreshVisible();
            UpdateStats();
        }

        // ── 控制台模式 ────────────────────────
        //
        // 只连直播间看消息，不开播、不推流。
        // 在另一台电脑开播时，用这台做控制台。

        private void ConsoleMode_Changed(object sender, RoutedEventArgs e)
        {
            try
            {
                bool on = ConsoleMode?.IsChecked == true;

                var mw = MainWindow.Instance;
                if (mw?.Session?.Config != null)
                {
                    mw.Session.Config.ConsoleMode = on;
                    mw.ConfigService?.Save();
                }

                Log.Info("UI", $"控制台模式: {(on ? "开启（只读，不会开播）" : "关闭")}");
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "切换控制台模式失败: " + ex.Message);
            }
        }

        // ── 搜索 ──────────────────────────────
        //
        // 只要一个输入框，匹配昵称或内容。
        // 不做 username:/price: 那套语法 —— 太重，记不住也用不上。
        //
        // 数据依然保留在 _lines 里，搜索只影响显示。

        /// <summary>搜索防抖：连续输入时不要每敲一个字就全表过一遍</summary>
        private DispatcherTimer _searchTimer;

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            // 占位提示 + 清除按钮的显隐
            bool has = !string.IsNullOrWhiteSpace(SearchBox?.Text);
            if (SearchHint != null)
                SearchHint.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
            if (ClearSearchBtn != null)
                ClearSearchBtn.Visibility = has ? Visibility.Visible : Visibility.Collapsed;

            // 防抖 250ms
            _searchTimer ??= new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _searchTimer.Stop();
            _searchTimer.Tick -= OnSearchTick;
            _searchTimer.Tick += OnSearchTick;
            _searchTimer.Start();
        }

        private void OnSearchTick(object sender, EventArgs e)
        {
            _searchTimer.Stop();
            RefreshVisible();
            UpdateStats();
        }

        private void ClearSearch_Click(object sender, RoutedEventArgs e)
        {
            if (SearchBox == null) return;
            SearchBox.Text = "";
            SearchBox.Focus();
        }

        // ── 用户历史 ──────────────────────────
        //
        // 右键某条消息 → 可以看这个人在本场直播里都说过什么、送过什么。
        // 典型场景：观众说「我上次送的礼物你没谢」，右键查一下就知道有没有。
        //
        // 数据本来就在 _lines 里，不需要额外存储。

        private void DanmakuList_RightClick(object sender,
            System.Windows.Input.MouseButtonEventArgs e)
        {
            try
            {
                var item = FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject);
                if (!(item?.DataContext is Line line)) return;

                var menu = new ContextMenu();

                // ① 只看这个人
                if (!string.IsNullOrEmpty(line.UserName))
                {
                    var only = new MenuItem { Header = $"只看 {line.UserName}" };
                    only.Click += (s2, e2) => FilterByUser(line.UserName);
                    menu.Items.Add(only);

                    // ② 看他的历史
                    var history = new MenuItem { Header = "查看历史记录…" };
                    history.Click += (s2, e2) => ShowUserHistory(line.UserName);
                    menu.Items.Add(history);

                    menu.Items.Add(new Separator());
                }

                // ③ 单条操作
                var markRead = new MenuItem
                {
                    Header = line.IsRead ? "标为未读" : "标为已读"
                };
                markRead.Click += (s2, e2) =>
                {
                    line.IsRead = !line.IsRead;
                    if (HideRead?.IsChecked == true) RefreshVisible();
                };
                menu.Items.Add(markRead);

                var copy = new MenuItem { Header = "复制这条" };
                copy.Click += (s2, e2) =>
                {
                    try { Clipboard.SetText(line.Display ?? ""); } catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
                };
                menu.Items.Add(copy);

                // ④ 房管操作（需要主播/房管权限，失败会提示）
                menu.Items.Add(new Separator());

                var del = new MenuItem
                {
                    Header = "删除这条弹幕",
                    IsEnabled = !string.IsNullOrEmpty(line.DanmakuId)
                };
                del.Click += async (s2, e2) => await DeleteDanmakuAsync(line);
                menu.Items.Add(del);

                if (line.UserId > 0 && !string.IsNullOrEmpty(line.UserName))
                {
                    var silence1h = new MenuItem { Header = $"禁言 {line.UserName} 1 小时" };
                    silence1h.Click += async (s2, e2) => await SilenceAsync(line, 1);
                    menu.Items.Add(silence1h);

                    var silence24h = new MenuItem { Header = $"禁言 {line.UserName} 24 小时" };
                    silence24h.Click += async (s2, e2) => await SilenceAsync(line, 24);
                    menu.Items.Add(silence24h);

                    var ban = new MenuItem { Header = $"永久禁言 {line.UserName}" };
                    ban.Click += async (s2, e2) => await SilenceAsync(line, 0);
                    menu.Items.Add(ban);

                    var unsilence = new MenuItem { Header = "解除禁言" };
                    unsilence.Click += async (s2, e2) => await UnsilenceAsync(line);
                    menu.Items.Add(unsilence);
                }

                menu.IsOpen = true;
                e.Handled = true;
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "右键菜单失败: " + ex.Message);
            }
        }

        // ── 房管操作 ──────────────────────────
        //
        // 都需要主播或房管权限。失败时把原因告诉用户，
        // 而不是静默什么都不做 —— 那样用户会以为程序坏了。

        private async System.Threading.Tasks.Task DeleteDanmakuAsync(Line line)
        {
            var mw = MainWindow.Instance;
            long rid = RoomIdOf(mw);
            if (rid <= 0) { MessageBox.Show("还没连上直播间", "房管"); return; }

            try
            {
                var (ok, msg) = await mw.Session.Api.DeleteDanmakuAsync(rid, line.DanmakuId);
                Log.Info("UI", $"删弹幕: {msg}");

                if (ok)
                {
                    // 让自己这边也消失，别等 B 站推回来
                    line.IsRead = true;
                    if (HideRead?.IsChecked != true)
                    {
                        // 直接标灰即可，保留记录
                    }
                    line.Display = "[已删除] " + line.Display;
                }
                else
                {
                    MessageBox.Show(msg, "删除失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "删弹幕异常: " + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task SilenceAsync(Line line, int hours)
        {
            var mw = MainWindow.Instance;
            long rid = RoomIdOf(mw);
            if (rid <= 0) { MessageBox.Show("还没连上直播间", "房管"); return; }

            string what = hours > 0 ? $"禁言 {hours} 小时" : "永久禁言";
            if (MessageBox.Show($"确定要对 {line.UserName} {what}吗？", "房管",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            try
            {
                var (ok, msg) = await mw.Session.Api.SilenceUserAsync(rid, line.UserId, hours);
                Log.Info("UI", $"禁言 {line.UserName}: {msg}");

                if (!ok)
                    MessageBox.Show(msg, "禁言失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "禁言异常: " + ex.Message);
            }
        }

        private async System.Threading.Tasks.Task UnsilenceAsync(Line line)
        {
            var mw = MainWindow.Instance;
            long rid = RoomIdOf(mw);
            if (rid <= 0) { MessageBox.Show("还没连上直播间", "房管"); return; }

            try
            {
                var (ok, msg) = await mw.Session.Api.UnsilenceUserAsync(rid, line.UserId);
                Log.Info("UI", $"解除禁言 {line.UserName}: {msg}");

                if (!ok)
                    MessageBox.Show(msg, "解除失败", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                Log.Warn("UI", "解除禁言异常: " + ex.Message);
            }
        }

        /// <summary>当前直播间号</summary>
        private static long RoomIdOf(MainWindow mw)
        {
            try
            {
                if (long.TryParse(mw?.Session?.Config?.RoomId, out long rid) && rid > 0)
                    return rid;
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            return 0;
        }

        /// <summary>按用户名筛选（放到搜索框里，复用现有逻辑）</summary>
        private void FilterByUser(string userName)
        {
            if (string.IsNullOrEmpty(userName) || SearchBox == null) return;

            SearchBox.Text = userName;
            Log.Info("UI", $"按用户筛选: {userName}");
        }

        /// <summary>
        /// 显示某个用户在本场直播里的全部记录。
        ///
        /// 只从内存里已有的 _lines 里查 —— 不持久化，不开数据库。
        /// 直播场景下当场的记录够用了，做持久化反而增加复杂度。
        /// </summary>
        private void ShowUserHistory(string userName)
        {
            try
            {
                var mine = _lines.Where(l =>
                    string.Equals(l.UserName, userName, StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (mine.Count == 0) return;

                // 分类统计
                int danmaku = mine.Count(l => l.Kind == LineKindDanmaku);
                int gift = mine.Count(l => l.Kind == LineKindGift);
                int guard = mine.Count(l => l.Kind == LineKindGuard);
                int sc = mine.Count(l => l.Kind == LineKindSuperChat);

                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"共 {mine.Count} 条记录");
                sb.AppendLine();

                if (danmaku > 0) sb.AppendLine($"  弹幕      {danmaku} 条");
                if (gift > 0) sb.AppendLine($"  礼物      {gift} 次");
                if (guard > 0) sb.AppendLine($"  上舰      {guard} 次");
                if (sc > 0) sb.AppendLine($"  醒目留言  {sc} 条");

                sb.AppendLine();
                sb.AppendLine($"首次出现  {mine[0].Time:HH:mm:ss}");
                sb.AppendLine($"最后出现  {mine[mine.Count - 1].Time:HH:mm:ss}");

                var w = new Window
                {
                    Title = $"{userName} — 本场记录",
                    Width = 620,
                    Height = 520,
                    Owner = Window.GetWindow(this),
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Background = (Brush)FindResource("BgBrush")
                };

                var grid = new Grid();
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                // 顶部统计
                var head = new Border
                {
                    Padding = new Thickness(16),
                    BorderBrush = (Brush)FindResource("BorderBrush"),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Child = new TextBlock
                    {
                        Text = sb.ToString().TrimEnd(),
                        FontSize = 12,
                        TextWrapping = TextWrapping.Wrap,
                        Foreground = (Brush)FindResource("TextBrush")
                    }
                };
                Grid.SetRow(head, 0);
                grid.Children.Add(head);

                // 明细列表
                var list = new ListBox
                {
                    Background = Brushes.Transparent,
                    BorderThickness = new Thickness(0),
                    ItemsSource = mine.Select(l => l.Display).ToList(),
                    FontSize = 12
                };
                ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
                Grid.SetRow(list, 1);
                grid.Children.Add(list);

                w.Content = grid;
                w.Show();
            }
            catch (Exception ex)
            {
                Log.Error("UI", "打开用户历史失败", ex);
            }
        }

        /// <summary>往上找指定类型的祖先</summary>
        private static T FindAncestor<T>(DependencyObject node) where T : DependencyObject
        {
            while (node != null)
            {
                if (node is T t) return t;
                node = System.Windows.Media.VisualTreeHelper.GetParent(node);
            }
            return null;
        }

        // ── 嵌入式插件 ────────────────────────
        //
        // 把插件面板嵌到弹幕页右边，方便「一边看弹幕一边看观众」。
        //
        // 三条规则（用户要求的）：
        //   1. 不影响插件单独打开窗口 —— 嵌入用的是新建的视图实例
        //   2. 最多同时嵌 2 个
        //   3. 直播互动嵌入时不给发送框，只看弹幕

        /// <summary>已嵌入的插件视图</summary>
        private readonly System.Collections.Generic.List<object> _embedded
            = new System.Collections.Generic.List<object>();

        /// <summary>静默嵌入（自动调用，失败不弹窗）</summary>
        private void EmbedPluginQuiet(LoadedPlugin plugin)
        {
            try
            {
                // 新建实例，不影响插件单独打开的窗口
                object view = plugin.Instance.CreateMainView();
                if (!(view is FrameworkElement))
                {
                    Log.Warn("UI", $"嵌入 {plugin.DisplayName} 失败：视图不是 UI 元素");
                    return;
                }

                // 告诉插件它被嵌入了 —— 插件会自己关掉
                // 置顶、位置记忆、拖动、发送框这些「影响主程序」的功能
                if (view is IEmbeddablePanel emb)
                    emb.SetEmbeddedMode(true);

                _embedded.Add(view);
                RebuildEmbedLayout();

                Log.Info("UI", $"已嵌入插件: {plugin.DisplayName}");
            }
            catch (Exception ex)
            {
                Log.Warn("UI", $"嵌入 {plugin.DisplayName} 失败: {ex.Message}");
            }
        }

        /// <summary>按当前 _embedded 重建右侧布局</summary>
        private void RebuildEmbedLayout()
        {
            EmbedContent.Children.Clear();

            if (_embedded.Count == 0)
            {
                EmbedCol.Width = new GridLength(0);
                EmbedHost.Visibility = Visibility.Collapsed;
                return;
            }

            var list = new StackPanel();

            foreach (var v in _embedded)
            {
                if (!(v is System.Windows.UIElement ui)) continue;

                // 同一控件不能有两个父级，先摘
                DetachFromParent(ui as FrameworkElement);

                // 外面只套一条分隔线，不加自己的边框/标题栏 ——
                // 风格跟着主程序走，不额外装饰
                var host = new ContentControl
                {
                    Content = ui,
                    Margin = new Thickness(0, 0, 0, 10)
                };

                list.Children.Add(host);
            }

            EmbedContent.Children.Add(list);

            EmbedCol.Width = new GridLength(360);
            EmbedHost.Visibility = Visibility.Visible;
        }

        private void Embed_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw?.Session?.Plugins == null) return;

            var menu = new ContextMenu();

            // 已在嵌入列表里的插件，打勾标识
            foreach (var p in mw.Session.Plugins.Plugins)
            {
                if (p?.Instance == null) continue;

                bool already = _embedded.Any(v => IsFromPlugin(v, p));

                var mi = new MenuItem
                {
                    Header = p.DisplayName + (already ? "  ✓" : ""),
                    IsEnabled = !already && _embedded.Count < 2
                };
                var captured = p;
                mi.Click += (s2, e2) => EmbedPlugin(captured);

                menu.Items.Add(mi);
            }

            if (_embedded.Count >= 2)
            {
                menu.Items.Add(new Separator());
                menu.Items.Add(new MenuItem
                {
                    Header = "最多同时嵌入 2 个，先关掉一个",
                    IsEnabled = false
                });
            }

            menu.PlacementTarget = EmbedBtn;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Top;
            menu.IsOpen = true;
        }

        /// <summary>判断一个视图是不是某个插件创建的</summary>
        private static bool IsFromPlugin(object view, LoadedPlugin plugin)
        {
            if (view == null || plugin == null) return false;
            return view.GetType().Assembly == plugin.Instance.GetType().Assembly;
        }

        /// <summary>把一个插件嵌进来</summary>
        private void EmbedPlugin(LoadedPlugin plugin)
        {
            try
            {
                if (_embedded.Count >= 2)
                {
                    MessageBox.Show("最多同时嵌入 2 个插件。\n请先关掉一个再试。",
                        "嵌入插件");
                    return;
                }

                // ⚠ 新建一个视图实例，不复用插件里缓存的那个 ——
                //   否则嵌入和单独打开的窗口会抢同一个控件。
                object view = plugin.Instance.CreateMainView();
                if (!(view is FrameworkElement fe))
                {
                    MessageBox.Show("这个插件没有可嵌入的界面", "嵌入插件");
                    return;
                }

                // 告诉插件它被嵌入了（关掉窗口相关功能）
                if (view is IEmbeddablePanel emb)
                    emb.SetEmbeddedMode(true);

                _embedded.Add(view);
                RebuildEmbedLayout();

                Log.Info("UI", $"已嵌入插件: {plugin.DisplayName}");
            }
            catch (Exception ex)
            {
                Log.Error("UI", "嵌入插件失败", ex);
                MessageBox.Show("嵌入失败：" + ex.Message, "嵌入插件");
            }
        }

        /// <summary>
        /// 把直播互动的发送框藏起来。
        ///
        /// 嵌入模式下只用来看弹幕，发消息还是去单独窗口。
        /// 做法：递归找「发送」按钮，把它的父容器隐藏。
        /// </summary>
        private static void TryHideSendBox(FrameworkElement root)
        {
            try
            {
                var all = new System.Collections.Generic.List<DependencyObject>();
                Collect(root, all);

                foreach (var d in all)
                {
                    if (d is Button b && b.Content is string s &&
                        (s.Contains("发送") || s.Contains("Send")))
                    {
                        // 隐藏按钮所在的整行（输入框 + 按钮）
                        if (b.Parent is Panel p)
                            p.Visibility = Visibility.Collapsed;
                        else
                            b.Visibility = Visibility.Collapsed;
                    }
                }
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        private static void Collect(DependencyObject root,
            System.Collections.Generic.List<DependencyObject> outList)
        {
            if (root == null) return;
            outList.Add(root);

            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
                Collect(System.Windows.Media.VisualTreeHelper.GetChild(root, i), outList);
        }

        private static void DetachFromParent(FrameworkElement fe)
        {
            try
            {
                var p = System.Windows.Media.VisualTreeHelper.GetParent(fe);
                switch (p)
                {
                    case Border b: b.Child = null; break;
                    case ContentControl cc: cc.Content = null; break;
                    case Panel pa: pa.Children.Remove(fe); break;
                }
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        private void CloseEmbed_Click(object sender, RoutedEventArgs e)
        {
            // 关掉嵌入的所有视图
            foreach (var v in _embedded)
            {
                try
                {
                    // ⚠ 必须先退出嵌入模式，再通知关闭。
                    //
                    //   不退出的话，这个视图实例永远认为自己是「嵌入中」，
                    //   之后即使单独打开窗口，ChoosePalette() 也会走
                    //   「嵌入 → 跟随主程序」分支，用户选的配色永远不生效。
                    //   （这就是「改配色完全没反应」的真正原因）
                    if (v is IEmbeddablePanel emb)
                        emb.SetEmbeddedMode(false);

                    if (v is IPluginPanel panel) panel.OnWindowClosed();
                }
                catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            }

            _embedded.Clear();
            EmbedContent.Children.Clear();
            EmbedCol.Width = new GridLength(0);
            EmbedHost.Visibility = Visibility.Collapsed;

            Log.Info("UI", "嵌入面板已关闭");
        }
    }

    /// <summary>桥接，避免循环引用</summary>
    internal static class ThemeServiceAccess
    {
        public static bool IsDark => Services.ThemeService.IsDark;
    }

    // ── 弹幕富文本用的转换器 ──────────────────

    /// <summary>bool → Visibility</summary>
    public sealed class BoolToVisConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter,
            System.Globalization.CultureInfo culture)
            => value is bool b && b ? Visibility.Visible : Visibility.Collapsed;

        public object ConvertBack(object value, Type targetType, object parameter,
            System.Globalization.CultureInfo culture)
            => value is Visibility v && v == Visibility.Visible;
    }

    /// <summary>bool 取反 → Visibility</summary>
    public sealed class InverseBoolToVisConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter,
            System.Globalization.CultureInfo culture)
            => value is bool b && b ? Visibility.Collapsed : Visibility.Visible;

        public object ConvertBack(object value, Type targetType, object parameter,
            System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }

    /// <summary>字号：0 或未设置时用默认 13</summary>
    public sealed class SpanFontSizeConverter : System.Windows.Data.IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter,
            System.Globalization.CultureInfo culture)
        {
            if (value is double d && d > 0) return d;
            return 13.0;
        }

        public object ConvertBack(object value, Type targetType, object parameter,
            System.Globalization.CultureInfo culture)
            => throw new NotSupportedException();
    }
}

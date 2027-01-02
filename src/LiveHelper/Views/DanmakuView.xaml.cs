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

            // 一创建就开始收消息，不用等用户点开弹幕页。
            //   以前订阅写在 OnEnter 里 —— 程序启动停在推流页时，
            //   弹幕页一条都没记录，用户切过来看到的是空的。
            LineSpan.LogIgnore = (what, ex) => Log.Info("Danmaku", what);

            AttachIfPossible();
            Loaded += (s, e) => AttachIfPossible();
        }

        /// <summary>
        /// 能连上 Session 就订阅消息事件。
        ///
        /// 幂等：重复调用不会重复订阅（_attached 拦住）。
        /// 构造函数里调一次、Loaded 里再调一次 —— 因为构造时
        /// MainWindow.Instance 可能还没就绪。
        /// </summary>
        private void AttachIfPossible()
        {
            if (_attached) return;

            var mw = MainWindow.Instance;
            if (mw == null) return;

            try
            {
                Attach(mw);
                _attached = true;
                Log.Info("Danmaku", "已订阅弹幕事件（页面尚未打开也开始记录）");
            }
            catch (Exception ex)
            {
                Log.Error("Danmaku", "订阅弹幕事件失败", ex);
            }
        }

        /// <summary>
        /// 更新推流状态条。
        ///
        /// 由 StreamView 在推流监控更新时调用 —— 状态条现在放在弹幕页，
        /// 因为推流时看弹幕的时间远多于看推流码页。
        /// </summary>
        private DateTime _lastStreamAlertUtc = DateTime.MinValue;

        private void TryPlayStreamAlert(string reason)
        {
            var now = DateTime.UtcNow;
            if ((now - _lastStreamAlertUtc).TotalSeconds < 30) return;
            _lastStreamAlertUtc = now;
            try
            {
                System.Media.SystemSounds.Exclamation.Play();
                Log.Warn("Alert", $"推流异常声音告警: {reason}");
            }
            catch (Exception ex) { Log.Ignore("Alert", "播放推流告警音失败", ex); }
        }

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

            bool wasCollapsed = StreamStatusCard.Visibility != Visibility.Visible;
            StreamStatusCard.Visibility = Visibility.Visible;
            if (wasCollapsed) Services.UiMotion.FadeIn(StreamStatusCard, 140);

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
                TryPlayStreamAlert("推流中断");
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
                TryPlayStreamAlert("推流重连中");
                return;
            }

            // 正常推流
            StreamStateText.Text = "推流中";
            StreamDot.Fill = h.QualityScore >= 60 ? success : (h.QualityScore >= 30 ? warn : danger);
            StreamQualityBar.Foreground = StreamDot.Fill;
            StreamQualityBar.Value = h.QualityScore;

            double dropPct = h.TotalFrames > 0
                ? h.SkippedFrames * 100.0 / Math.Max(1, h.TotalFrames)
                : 0;
            if (dropPct >= 10.0)
                TryPlayStreamAlert($"丢帧 {dropPct:F1}%");

            string rate = h.Kbps > 0 ? $"{h.Kbps} kbps" : "—";
            string drop = h.TotalFrames > 0
                ? $"{dropPct:F1}% 丢帧"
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
                Services.UiMotion.StopPulseRing(StatusDotRing);
            }
            catch (Exception ex) { Log.Ignore("UI", "离开弹幕页时停止统计", ex); }
        }

        public void OnEnter()
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;

            // ⚠ 订阅已经移到 AttachIfPossible()（构造函数里就调了），
            //   这里只做界面相关的事。
            //   以前订阅写在 OnEnter 里，意味着「用户没点开弹幕页 = 一条都不记录」——
            //   程序启动停在推流页时，整个弹幕页是空的，用户看到的就是「没记住弹幕」。
            AttachIfPossible();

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
            RebuildQuickPhrases();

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
                bool embedded = false;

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
                    embedded = true;
                    break;
                }

                // 插件可能还没加载完（例如登录校验还没回来）；这时不要提前标记“已嵌入过”，
                // 否则插件之后加载完再进弹幕页也不会自动嵌入。只有真的嵌入成功才置 true。
                if (embedded) _autoEmbedded = true;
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

            Log.Info("Danmaku", "Attach: 开始订阅弹幕事件");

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
            {
                Add($"[{Now()}] {m.UserName} 醒目留言 ¥{m.Price}: {m.Text}", LineKindSuperChat, m.UserName);
                ShowPinnedSuperChat(m.UserName, m.Price, m.Text);
            });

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

            // ⚠ 表情图片必须在这里主动开始下载。
            //   XAML 里 Image 绑的是 EmoticonCached，
            //   没人调 PreloadEmoticonAsync 的话它永远是 null ——
            //   表现就是「表情位置一片空白」。
            if (line.Spans != null)
            {
                foreach (var sp in line.Spans)
                {
                    if (sp.IsEmoticon) _ = sp.PreloadEmoticonAsync();
                }
            }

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
            if (connected) Services.UiMotion.StartPulseRing(StatusDotRing, periodMs: 2200, maxScale: 2.3);
            else Services.UiMotion.StopPulseRing(StatusDotRing);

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

            // SC 置顶条逐秒倒计时刷新与到期自动收起
            if (_pinnedScUntil.HasValue && PinnedScBar != null && PinnedScBar.Visibility == Visibility.Visible)
            {
                int rem = (int)Math.Ceiling((_pinnedScUntil.Value - DateTime.Now).TotalSeconds);
                if (rem <= 0)
                {
                    _pinnedScUntil = null;
                    PinnedScBar.Visibility = Visibility.Collapsed;
                }
                else if (PinnedScCountdown != null)
                {
                    PinnedScCountdown.Text = $"置顶剩余 {rem}s";
                }
            }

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
            _visible.Clear();   // 列表实际绑定的是 _visible；只清 _lines 的话旧消息还留在界面上
            try { DanmakuList.SelectedItems.Clear(); } catch { }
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
            {
                var targetVis = has ? Visibility.Visible : Visibility.Collapsed;
                if (ClearSearchBtn.Visibility != targetVis)
                {
                    ClearSearchBtn.Visibility = targetVis;
                    if (has) Services.UiMotion.FadeIn(ClearSearchBtn, 110);
                }
            }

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

        private void AddUserToTtsBlacklist(string userName)
        {
            if (string.IsNullOrWhiteSpace(userName)) return;
            try
            {
                string ttsCfgPath = System.IO.Path.Combine(
                    AppPaths.PluginsDir, "DanmakuTts", "config.json");
                System.Text.Json.Nodes.JsonObject obj;
                if (System.IO.File.Exists(ttsCfgPath))
                {
                    obj = System.Text.Json.Nodes.JsonNode.Parse(
                        System.IO.File.ReadAllText(ttsCfgPath))?.AsObject()
                        ?? new System.Text.Json.Nodes.JsonObject();
                }
                else
                {
                    System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(ttsCfgPath));
                    obj = new System.Text.Json.Nodes.JsonObject();
                }

                string existing = obj["BlockUsers"]?.GetValue<string>() ?? "";
                var lines = new System.Collections.Generic.List<string>();
                foreach (var l in existing.Split('\n'))
                {
                    var t = l.Trim();
                    if (!string.IsNullOrEmpty(t)) lines.Add(t);
                }

                if (!lines.Exists(x => string.Equals(x, userName, StringComparison.OrdinalIgnoreCase)))
                {
                    lines.Add(userName);
                    obj["BlockUsers"] = string.Join("\n", lines);
                    System.IO.File.WriteAllText(ttsCfgPath,
                        obj.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                    ShowBriefHint($"已屏蔽 {userName} 的语音朗读（即时生效）");
                    Log.Info("Danmaku", $"已加入 TTS 用户名黑名单: {userName}");
                }
                else
                {
                    ShowBriefHint($"{userName} 已在语音朗读黑名单中");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Danmaku", "写入 TTS 黑名单失败: " + ex.Message);
                ShowBriefHint("屏蔽失败，详见日志");
            }
        }

        private void ShowBriefHint(string text)
        {
            if (HintLabel == null) return;
            HintLabel.Text = text;
            HintLabel.Visibility = Visibility.Visible;
            _hintTimer ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _hintTimer.Stop();
            _hintTimer.Tick -= OnBriefHintTick;
            _hintTimer.Tick += OnBriefHintTick;
            _hintTimer.Start();
        }

        private void OnBriefHintTick(object sender, EventArgs e)
        {
            _hintTimer?.Stop();
            if (HintLabel != null) HintLabel.Visibility = Visibility.Collapsed;
        }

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

                    // ②b 一键屏蔽此人语音朗读（仅主窗口弹幕列表，写入 DanmakuTts 黑名单即时生效）
                    var muteTts = new MenuItem { Header = $"屏蔽 {line.UserName} 的语音朗读" };
                    muteTts.Click += (s2, e2) => AddUserToTtsBlacklist(line.UserName);
                    menu.Items.Add(muteTts);

                    if (line.UserId > 0)
                    {
                        var openSpace = new MenuItem { Header = $"打开 {line.UserName} 的 B 站主页" };
                        openSpace.Click += (s2, e2) =>
                        {
                            try
                            {
                                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                                {
                                    FileName = $"https://space.bilibili.com/{line.UserId}",
                                    UseShellExecute = true
                                });
                            }
                            catch { }
                        };
                        menu.Items.Add(openSpace);
                    }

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

        private void OpenSilentList_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            long rid = RoomIdOf(mw);
            if (mw == null || rid <= 0)
            {
                MessageBox.Show("请先连接直播间后再查看禁言列表。", "禁言列表",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var win = new Window
            {
                Title = $"观众禁言列表 · 房间 {rid}",
                Width = 560,
                Height = 520,
                MinWidth = 460,
                MinHeight = 360,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = mw,
                FontFamily = new FontFamily("Microsoft YaHei UI")
            };
            win.SetResourceReference(Window.BackgroundProperty, "WindowBgBrush");
            TextOptions.SetTextFormattingMode(win, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(win, TextRenderingMode.ClearType);
            win.SourceInitialized += (_, _) =>
            {
                Services.ThemeService.ApplyTitleBarTheme(win);
                Services.ThemeService.ApplyBackdrop(win);
            };

            var root = new Grid { Margin = new Thickness(22, 18, 22, 18) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 顶栏
            var header = new Grid { Margin = new Thickness(0, 0, 0, 14) };
            var titleStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var titleTb = new TextBlock { Text = "观众禁言列表", FontSize = 18, FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center };
            titleTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            var countBadge = new Border { CornerRadius = new CornerRadius(5), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            countBadge.SetResourceReference(Border.BackgroundProperty, "PillBgBrush");
            var countTb = new TextBlock { Text = "加载中…", FontSize = 11.5, FontFamily = new FontFamily("Consolas") };
            countTb.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            countBadge.Child = countTb;
            titleStack.Children.Add(titleTb);
            titleStack.Children.Add(countBadge);

            var refreshBtn = new Button
            {
                Content = "↻ 刷新",
                Height = 30,
                Padding = new Thickness(12, 0, 12, 0),
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            if (TryFindResource("GhostButton") is Style ghostStyle)
                refreshBtn.Style = ghostStyle;

            header.Children.Add(titleStack);
            header.Children.Add(refreshBtn);
            Grid.SetRow(header, 0);
            root.Children.Add(header);

            // 列表容器
            var scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var listPanel = new StackPanel();
            scroll.Content = listPanel;
            Grid.SetRow(scroll, 1);
            root.Children.Add(scroll);

            win.Content = root;

            async System.Threading.Tasks.Task LoadAsync()
            {
                refreshBtn.IsEnabled = false;
                countTb.Text = "加载中…";
                listPanel.Children.Clear();

                var all = new List<BiliApi.SilentUserItem>();
                bool ok = false;
                string err = "";
                for (int p = 1; p <= 5; p++)
                {
                    var res = await mw.Session.Api.GetSilentUserListAsync(rid, p);
                    ok = res.Ok;
                    err = res.Message;
                    if (!res.Ok) break;
                    all.AddRange(res.Items);
                    if (p >= res.TotalPage || res.Items.Count == 0) break;
                }

                refreshBtn.IsEnabled = true;

                if (!ok)
                {
                    countTb.Text = "加载失败";
                    var errTb = new TextBlock
                    {
                        Text = err,
                        FontSize = 12.5,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 24, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    errTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                    listPanel.Children.Add(errTb);
                    return;
                }

                countTb.Text = $"{all.Count} 人";
                if (all.Count == 0)
                {
                    var emptyTb = new TextBlock
                    {
                        Text = "当前直播间没有被禁言的观众",
                        FontSize = 13,
                        Margin = new Thickness(0, 48, 0, 0),
                        HorizontalAlignment = HorizontalAlignment.Center
                    };
                    emptyTb.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
                    listPanel.Children.Add(emptyTb);
                    return;
                }

                foreach (var item in all)
                {
                    var rowCard = new Border
                    {
                        CornerRadius = new CornerRadius(9),
                        BorderThickness = new Thickness(1),
                        Padding = new Thickness(14, 10, 14, 10),
                        Margin = new Thickness(0, 0, 0, 8)
                    };
                    rowCard.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
                    rowCard.SetResourceReference(Border.BorderBrushProperty, "CardRimBrush");

                    var rowGrid = new Grid();
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    var left = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                    var topLine = new StackPanel { Orientation = Orientation.Horizontal };
                    var nameTb = new TextBlock { Text = item.UserName, FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                    nameTb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                    var uidTb = new TextBlock { Text = $"  UID {item.Uid}", FontSize = 11, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center };
                    uidTb.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
                    topLine.Children.Add(nameTb);
                    topLine.Children.Add(uidTb);

                    var subLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 5, 0, 0) };
                    var durPill = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1.5, 6, 1.5), Margin = new Thickness(0, 0, 8, 0) };
                    durPill.SetResourceReference(Border.BackgroundProperty, "DangerTintBrush");
                    var durTb = new TextBlock { Text = item.DurationLabel, FontSize = 11, FontWeight = FontWeights.Medium };
                    durTb.SetResourceReference(TextBlock.ForegroundProperty, "DangerBrush");
                    durPill.Child = durTb;

                    string meta = $"解禁: {item.EndTimeDisplay}";
                    if (!string.IsNullOrEmpty(item.AdminName)) meta += $"  ·  操作人: {item.AdminName}";
                    var metaTb = new TextBlock { Text = meta, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                    metaTb.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");

                    subLine.Children.Add(durPill);
                    subLine.Children.Add(metaTb);

                    left.Children.Add(topLine);
                    left.Children.Add(subLine);
                    Grid.SetColumn(left, 0);
                    rowGrid.Children.Add(left);

                    var unbanBtn = new Button
                    {
                        Content = "解除禁言",
                        Height = 28,
                        Padding = new Thickness(12, 0, 12, 0),
                        FontSize = 11.5,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    if (TryFindResource("GhostButton") is Style gs)
                        unbanBtn.Style = gs;

                    unbanBtn.Click += async (_, _) =>
                    {
                        unbanBtn.IsEnabled = false;
                        unbanBtn.Content = "处理中…";
                        var (uOk, uMsg) = await mw.Session.Api.UnsilenceUserAsync(rid, item.Uid);
                        if (uOk)
                        {
                            listPanel.Children.Remove(rowCard);
                            int remain = listPanel.Children.Count;
                            countTb.Text = $"{remain} 人";
                            if (remain == 0)
                            {
                                var emptyTb = new TextBlock
                                {
                                    Text = "当前直播间没有被禁言的观众",
                                    FontSize = 13,
                                    Margin = new Thickness(0, 48, 0, 0),
                                    HorizontalAlignment = HorizontalAlignment.Center
                                };
                                emptyTb.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
                                listPanel.Children.Add(emptyTb);
                            }
                        }
                        else
                        {
                            unbanBtn.IsEnabled = true;
                            unbanBtn.Content = "解除禁言";
                            MessageBox.Show(uMsg, "解除失败", MessageBoxButton.OK, MessageBoxImage.Warning);
                        }
                    };
                    Grid.SetColumn(unbanBtn, 1);
                    rowGrid.Children.Add(unbanBtn);

                    rowCard.Child = rowGrid;
                    listPanel.Children.Add(rowCard);
                }
            }

            refreshBtn.Click += async (_, _) => await LoadAsync();
            win.Loaded += async (_, _) => await LoadAsync();
            win.ShowDialog();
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
                    if (v is IPluginPanel panel) panel.OnWindowClosed();

                    // 先 OnWindowClosed（此时 _embedded 仍为 true，几何/AutoOpen 保存会跳过），
                    // 再 SetEmbeddedMode(false) 恢复视图配色状态。否则会把主窗口几何写进插件配置。
                    if (v is IEmbeddablePanel emb)
                        emb.SetEmbeddedMode(false);
                }
                catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            }

            _embedded.Clear();
            EmbedContent.Children.Clear();
            EmbedCol.Width = new GridLength(0);
            EmbedHost.Visibility = Visibility.Collapsed;

            Log.Info("UI", "嵌入面板已关闭");
        }

        /// <summary>插件重新扫描前：关掉所有嵌入面板并允许下次进入弹幕页再次自动嵌入。</summary>
        public void ResetEmbeddedPlugins()
        {
            CloseEmbed_Click(null, null);
            _autoEmbedded = false;
        }

        private DateTime? _pinnedScUntil;

        private void ShowPinnedSuperChat(string user, double price, string text)
        {
            if (PinnedScBar == null) return;
            int seconds = price >= 100 ? 120 : 60;
            _pinnedScUntil = DateTime.Now.AddSeconds(seconds);
            PinnedScPrice.Text = $"SC ¥{price:0.#}";
            PinnedScUser.Text = user ?? "";
            PinnedScText.Text = text ?? "";
            PinnedScCountdown.Text = $"置顶 {seconds}s";
            PinnedScBar.Visibility = Visibility.Visible;
            Services.UiMotion.FadeInUp(PinnedScBar, offset: -6, ms: 200);
        }

        private void DismissPinnedSc_Click(object sender, RoutedEventArgs e)
        {
            _pinnedScUntil = null;
            if (PinnedScBar != null) PinnedScBar.Visibility = Visibility.Collapsed;
        }

        private void RebuildQuickPhrases()
        {
            if (QuickPhrasePanel == null) return;
            QuickPhrasePanel.Children.Clear();
            var mw = MainWindow.Instance;
            var phrases = mw?.Session?.Config?.QuickPhrases;
            if (phrases == null || phrases.Count == 0)
            {
                phrases = new List<string> { "欢迎新来的小伙伴～", "喜欢可以点个关注", "马上开下一把" };
            }

            foreach (var raw in phrases)
            {
                string p = (raw ?? "").Trim();
                if (string.IsNullOrEmpty(p)) continue;
                var btn = new Button
                {
                    Content = p,
                    Height = 25,
                    Padding = new Thickness(10, 0, 10, 0),
                    FontSize = 11.5,
                    Margin = new Thickness(0, 0, 6, 4),
                    ToolTip = "点击直接发送这条弹幕"
                };
                if (TryFindResource("GhostButton") is Style gs) btn.Style = gs;
                btn.Click += async (_, _) => await SendDirectTextAsync(p);
                QuickPhrasePanel.Children.Add(btn);
            }

            var editBtn = new Button
            {
                Content = "✎ 编辑短语",
                Height = 25,
                Padding = new Thickness(9, 0, 9, 0),
                FontSize = 11,
                Margin = new Thickness(2, 0, 0, 4),
                Opacity = 0.78,
                ToolTip = "自定义快捷弹幕短语（每行一条）"
            };
            if (TryFindResource("GhostButton") is Style gs2) editBtn.Style = gs2;
            editBtn.Click += EditQuickPhrases_Click;
            QuickPhrasePanel.Children.Add(editBtn);
        }

        private void EditQuickPhrases_Click(object sender, RoutedEventArgs e)
        {
            var mw = MainWindow.Instance;
            if (mw == null) return;
            var cur = mw.Session.Config.QuickPhrases ?? new List<string>();

            var win = new Window
            {
                Title = "编辑快捷弹幕短语",
                Width = 420,
                Height = 320,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = mw,
                FontFamily = new FontFamily("Microsoft YaHei UI")
            };
            win.SetResourceReference(Window.BackgroundProperty, "WindowBgBrush");
            win.SourceInitialized += (_, _) =>
            {
                Services.ThemeService.ApplyTitleBarTheme(win);
                Services.ThemeService.ApplyBackdrop(win);
            };

            var g = new Grid { Margin = new Thickness(18) };
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var tip = new TextBlock { Text = "每行一条快捷短语（最多 40 字/条）：", FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            tip.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            Grid.SetRow(tip, 0);
            g.Children.Add(tip);

            var tb = new TextBox
            {
                AcceptsReturn = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Text = string.Join(Environment.NewLine, cur),
                Padding = new Thickness(10, 8, 10, 8),
                FontSize = 12.5
            };
            Grid.SetRow(tb, 1);
            g.Children.Add(tb);

            var saveBtn = new Button
            {
                Content = "保存短语",
                Height = 34,
                Padding = new Thickness(18, 0, 18, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            if (TryFindResource("PrimaryButton") is Style ps) saveBtn.Style = ps;
            saveBtn.Click += (_, _) =>
            {
                var list = tb.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => x.Trim())
                    .Where(x => x.Length > 0)
                    .Take(12)
                    .ToList();
                mw.Session.Config.QuickPhrases = list;
                mw.ConfigService.Save();
                RebuildQuickPhrases();
                win.Close();
            };
            Grid.SetRow(saveBtn, 2);
            g.Children.Add(saveBtn);

            win.Content = g;
            win.ShowDialog();
        }

        private async System.Threading.Tasks.Task SendDirectTextAsync(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return;
            var mw = MainWindow.Instance;
            var writer = mw?.Session?.Writer;
            if (writer == null)
            {
                ShowBriefHint("当前未登录或未连接房间，无法发送");
                return;
            }
            try
            {
                await writer.SendDanmakuAsync(text);
                ShowBriefHint($"已发送：{text} ✓");
            }
            catch (Exception ex)
            {
                ShowBriefHint("发送失败：" + ex.Message);
            }
        }

        private void DirectSendBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (DirectSendHint != null)
                DirectSendHint.Visibility = string.IsNullOrEmpty(DirectSendBox?.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
        }

        private async void DirectSendBtn_Click(object sender, RoutedEventArgs e)
            => await SendDirectDanmakuAsync();

        private async void DirectSendBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                await SendDirectDanmakuAsync();
            }
        }

        private async System.Threading.Tasks.Task SendDirectDanmakuAsync()
        {
            if (DirectSendBox == null) return;
            string text = DirectSendBox.Text?.Trim();
            if (string.IsNullOrEmpty(text)) return;

            var writer = MainWindow.Instance?.Session?.Writer;
            if (writer == null || !writer.CanWrite)
            {
                ShowBriefHint("当前未登录或未连接房间，无法发送");
                return;
            }

            try
            {
                DirectSendBox.IsEnabled = false;
                await writer.SendDanmakuAsync(text);
                DirectSendBox.Text = "";
                ShowBriefHint("弹幕已发送 ✓");
            }
            catch (Exception ex)
            {
                Log.Warn("Danmaku", "主窗口发弹幕失败: " + ex.Message);
                ShowBriefHint("发送失败：" + ex.Message);
            }
            finally
            {
                DirectSendBox.IsEnabled = true;
                DirectSendBox.Focus();
            }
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

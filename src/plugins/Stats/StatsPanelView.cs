using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using LiveHelper.PluginApi;

namespace Stats
{
    /// <summary>开播统计面板：实时显示本场数据</summary>
    public sealed class StatsPanelView : UserControl, IPluginPanel, IPluginWindowStyle, IEmbeddablePanel
    {
        private readonly StatsPlugin _plugin;
        private readonly PluginPalette _pal;
        private readonly DispatcherTimer _timer;

        private Border _frame;
        private TextBlock _titleText;
        private TextBlock _lblDuration;
        private TextBlock _lblDanmaku;
        private TextBlock _lblGift;
        private TextBlock _lblOnline;
        private TextBlock _lblEnter;
        private TextBlock _lblBusiest;
        private System.Windows.Shapes.Polyline _sparkLine;
        private Canvas _sparkCanvas;
        private TextBlock _sparkPeakLabel;
        private bool _embedded;

        public StatsPanelView(StatsPlugin plugin)
        {
            _plugin = plugin;
            _pal = PluginPalette.FromHost(this);

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => Refresh();

            Build();
        }

        // ── 窗口外观 ──

        public string WindowTitle => "开播统计";
        public double WindowWidth => 300;
        public double WindowHeight => 360;
        public double WindowMinWidth => 240;
        public double WindowMinHeight => 180;
        public bool CompactChrome => true;
        public string WindowBackground => "Transparent";

        private void Build()
        {
            _frame = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = _pal.BgBrush,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(3)
            };

            var root = new StackPanel { Margin = new Thickness(10, 0, 10, 10) };

            // 标题栏
            var bar = new Grid { Height = 38, Margin = new Thickness(-10, 0, -10, 6) };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bar.MouseLeftButtonDown += (s, e) =>
            {
                try
                {
                    if (_embedded) return;
                    Window.GetWindow(this)?.DragMove();
                }
                catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
            };

            _titleText = new TextBlock
            {
                Text = "开播统计",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            bar.Children.Add(_titleText);

            var btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };

            var markBtn = MakeIconButton("📌", "记录高能切片时间点", (s, e) =>
            {
                try
                {
                    string stamp = _plugin.AddHighlight();
                    _titleText.Text = $"已打点 {stamp} ✓";
                    var reset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    reset.Tick += (_, _) => { reset.Stop(); _titleText.Text = "开播统计"; };
                    reset.Start();
                }
                catch { }
            });
            btns.Children.Add(markBtn);

            var copyBtn = MakeIconButton("📋", "复制本场战报（含高能时间轴）", (s, e) =>
            {
                try
                {
                    var stat = _plugin.Current ?? _plugin.Last;
                    string timeline = _plugin.FormatHighlightTimeline(stat);
                    string summary =
                        $"【本场直播战报】\n" +
                        $"时长：{_lblDuration.Text}\n" +
                        $"弹幕：{_lblDanmaku.Text} · 进场：{_lblEnter.Text}\n" +
                        $"礼物：{_lblGift.Text} · 在线峰值：{_lblOnline.Text}\n" +
                        $"最活跃：{_lblBusiest.Text}" +
                        (string.IsNullOrEmpty(timeline) ? "" : "\n" + timeline);
                    Clipboard.SetText(summary);
                    _titleText.Text = "战报已复制 ✓";
                    var reset = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                    reset.Tick += (_, _) => { reset.Stop(); _titleText.Text = "开播统计"; };
                    reset.Start();
                }
                catch { }
            });
            btns.Children.Add(copyBtn);

            var closeBtn = MakeIconButton("✕", "关闭", (s, e) =>
            {
                try { Window.GetWindow(this)?.Close(); } catch { }
            });
            btns.Children.Add(closeBtn);

            Grid.SetColumn(btns, 1);
            bar.Children.Add(btns);
            root.Children.Add(bar);

            // 数据行
            _lblDuration = AddRow(root, "时长", "—");
            _lblDanmaku = AddRow(root, "弹幕", "0 条");
            _lblGift = AddRow(root, "礼物", "¥0.0");
            _lblEnter = AddRow(root, "进场", "0 人次");
            _lblOnline = AddRow(root, "在线峰值", "0 人");
            _lblBusiest = AddRow(root, "最活跃", "—");

            root.Children.Add(new Border { Height = 8 });

            // 迷你弹幕趋势折线图（近 15 分钟每分钟弹幕量）
            var sparkHeader = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            sparkHeader.Children.Add(new TextBlock
            {
                Text = "弹幕趋势（近 15 分钟）",
                FontSize = 10.5,
                Foreground = _pal.SubTextBrush
            });
            _sparkPeakLabel = new TextBlock
            {
                Text = "",
                FontSize = 10.5,
                FontFamily = new FontFamily("Consolas"),
                Foreground = _pal.SubTextBrush,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            sparkHeader.Children.Add(_sparkPeakLabel);
            root.Children.Add(sparkHeader);

            var sparkBorder = new Border
            {
                Height = 42,
                CornerRadius = new CornerRadius(6),
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(4, 4, 4, 4),
                Margin = new Thickness(0, 0, 0, 6)
            };
            _sparkCanvas = new Canvas { ClipToBounds = true };
            _sparkLine = new System.Windows.Shapes.Polyline
            {
                Stroke = _pal.AccentBrush,
                StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
            _sparkCanvas.Children.Add(_sparkLine);
            sparkBorder.Child = _sparkCanvas;
            root.Children.Add(sparkBorder);

            var hint = new TextBlock
            {
                Text = "下播后会自动保存小结",
                FontSize = 10,
                Foreground = _pal.SubTextBrush,
                TextWrapping = TextWrapping.Wrap
            };
            root.Children.Add(hint);

            _frame.Child = root;

            var shell = new Grid
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
            };
            shell.Children.Add(_frame);
            Content = shell;

            Loaded += (s, e) =>
            {
                _timer.Start();
                Refresh();
            };
            Unloaded += (s, e) => _timer.Stop();
        }

        private TextBlock AddRow(Panel host, string label, string value)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            g.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 12,
                Foreground = _pal.SubTextBrush,
                VerticalAlignment = VerticalAlignment.Center
            });

            var val = new TextBlock
            {
                Text = value,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(val, 1);
            g.Children.Add(val);

            host.Children.Add(g);
            return val;
        }

        private Button MakeIconButton(string glyph, string tip, RoutedEventHandler onClick)
        {
            var tb = new TextBlock
            {
                Text = glyph,
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = _pal.TextBrush
            };

            var b = new Button
            {
                Content = tb,
                Width = 30,
                Height = 26,
                ToolTip = tip,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            b.Click += onClick;

            b.MouseEnter += (s, e) =>
            {
                b.Background = new SolidColorBrush(_pal.Hover);
                tb.Foreground = _pal.AccentBrush;
            };
            b.MouseLeave += (s, e) =>
            {
                b.Background = Brushes.Transparent;
                tb.Foreground = _pal.TextBrush;
            };

            return b;
        }

        /// <summary>每秒刷新一次显示</summary>
        private void Refresh()
        {
            try
            {
                var s = _plugin.Current ?? _plugin.Last;
                if (s == null)
                {
                    _lblDuration.Text = "—";
                    _lblDanmaku.Text = "0 条";
                    _lblGift.Text = "¥0.0";
                    _lblEnter.Text = "0 人次";
                    _lblOnline.Text = "0 人";
                    _lblBusiest.Text = "—";
                    UpdateSparkline(null);
                    return;
                }

                // 进行中的场次，时长用「现在 - 开始」
                var duration = s.EndedAt > s.StartedAt && _plugin.Current == null
                    ? s.Duration
                    : DateTime.Now - s.StartedAt;

                _lblDuration.Text = FormatDuration(duration);
                _lblDanmaku.Text = $"{s.TotalDanmaku} 条";
                _lblGift.Text = $"¥{s.TotalGiftValue:F1}";
                _lblEnter.Text = $"{s.TotalEnters} 人次";
                _lblOnline.Text = $"{s.PeakOnline} 人";

                // 最活跃的分钟
                MinuteStat best = null;
                foreach (var m in s.Minutes)
                    if (best == null || m.Danmaku > best.Danmaku) best = m;

                _lblBusiest.Text = best != null && best.Danmaku > 0
                    ? $"{best.TimeText}（{best.Danmaku}）"
                    : "—";
                UpdateSparkline(s);
            }
            catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
        }

        private void UpdateSparkline(SessionStat s)
        {
            if (_sparkLine == null || _sparkCanvas == null) return;
            var pts = new PointCollection();
            MinuteStat[] snap = null;
            try { snap = s?.Minutes?.ToArray(); } catch { }
            if (snap == null || snap.Length == 0)
            {
                _sparkLine.Points = pts;
                if (_sparkPeakLabel != null) _sparkPeakLabel.Text = "";
                return;
            }

            double w = _sparkCanvas.ActualWidth > 10 ? _sparkCanvas.ActualWidth : 240;
            double h = _sparkCanvas.ActualHeight > 10 ? _sparkCanvas.ActualHeight : 32;

            int count = Math.Min(15, snap.Length);
            int start = snap.Length - count;
            int max = 1;
            for (int i = start; i < snap.Length; i++)
                if (snap[i].Danmaku > max) max = snap[i].Danmaku;

            if (_sparkPeakLabel != null) _sparkPeakLabel.Text = $"峰值 {max}/分";

            if (count == 1)
            {
                double y = h - (snap[start].Danmaku / (double)max) * (h - 6) - 3;
                pts.Add(new Point(0, y));
                pts.Add(new Point(w, y));
            }
            else
            {
                double step = w / (count - 1);
                for (int i = 0; i < count; i++)
                {
                    int val = snap[start + i].Danmaku;
                    double x = i * step;
                    double y = h - (val / (double)max) * (h - 6) - 3;
                    pts.Add(new Point(x, y));
                }
            }
            _sparkLine.Points = pts;
        }

        private static string FormatDuration(TimeSpan d)
        {
            if (d.TotalHours >= 1)
                return $"{(int)d.TotalHours}:{d.Minutes:D2}:{d.Seconds:D2}";
            return $"{d.Minutes}:{d.Seconds:D2}";
        }

        public void OnWindowClosed()
        {
            try { _timer.Stop(); } catch { }
            // ⚠ 关闭统计窗口只是关 UI，不是下播！真正结束场次只交给
            //   LiveStateChanged(false) / 设置页「结束本场」/ OnUnload。
        }

        public void SetEmbeddedMode(bool embedded)
        {
            _embedded = embedded;
            try
            {
                if (_frame != null && embedded)
                {
                    _frame.CornerRadius = new CornerRadius(0);
                    _frame.BorderThickness = new Thickness(0);
                    _frame.Background = Brushes.Transparent;
                    _frame.Margin = new Thickness(0);
                }
            }
            catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
        }
    }
}

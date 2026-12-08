using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveHelper.PluginApi;

namespace Stats
{
    /// <summary>
    /// 下播总结窗口：一场直播结束后弹出来，把本场数据讲清楚。
    ///
    /// 比看日志直观 —— 用户下播后本来就该知道这场播得怎么样。
    /// </summary>
    public sealed class SummaryWindow : Window
    {
        private readonly SessionStat _stat;
        private readonly PluginPalette _pal;

        public SummaryWindow(SessionStat stat, PluginPalette pal)
        {
            _stat = stat;
            _pal = pal;

            Title = "本场直播总结";
            Width = 380;
            // ⚠ 用 SizeToContent 而不是固定高度。
            //   原来写死 460，但如果这场直播只有弹幕没有礼物，
            //   内容只占一半，下面空一大块（用户截图里的情况）。
            //   现在高度跟着内容走，最多不超过 640（避免内容太多时超出屏幕）。
            SizeToContent = SizeToContent.Height;
            MaxHeight = 640;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.NoResize;
            Background = pal.BgBrush;
            ShowInTaskbar = false;
            Topmost = true;

            Content = Build();

            // Win11 圆角
            SourceInitialized += (s, e) =>
            {
                try
                {
                    var h = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    if (h != IntPtr.Zero)
                    {
                        int pref = 2;
                        DwmSetWindowAttribute(h, 33, ref pref, sizeof(int));
                    }
                }
                catch (Exception ex) { LiveHelper.PluginApi.ApiDiag.Ignore("Stats", "忽略的异常", ex); }
            };
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr,
            ref int value, int size);

        private UIElement Build()
        {
            var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };

            root.Children.Add(new TextBlock
            {
                Text = "本场直播总结",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextBrush,
                Margin = new Thickness(0, 0, 0, 4)
            });

            root.Children.Add(new TextBlock
            {
                Text = $"{_stat.StartedAt:MM-dd HH:mm} ～ {_stat.EndedAt:HH:mm}",
                FontSize = 11,
                Foreground = _pal.SubTextBrush,
                Margin = new Thickness(0, 0, 0, 16)
            });

            // 核心数据
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // ⚠ 必须有行定义！
            //   原来只加了 ColumnDefinitions，没加 RowDefinitions，
            //   结果 Grid.SetRow(stack, 1/2) 的元素全部挤在第 0 行，
            //   标签和数值糊成一团（用户截图里「时长」和「00:02:20」重叠）。
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            AddCell(grid, 0, 0, "时长", _stat.DurationText);
            AddCell(grid, 1, 0, "在线峰值", $"{_stat.PeakOnline} 人");
            AddCell(grid, 0, 1, "弹幕", $"{_stat.TotalDanmaku} 条");
            AddCell(grid, 1, 1, "进场", $"{_stat.TotalEnters} 人次");
            AddCell(grid, 0, 2, "礼物", $"¥{_stat.TotalGiftValue:F1}");
            AddCell(grid, 1, 2, "醒目留言", $"{_stat.TotalSuperChats} 条");

            root.Children.Add(grid);

            // 分隔
            root.Children.Add(new Border
            {
                Height = 1,
                Background = _pal.BorderBrush,
                Margin = new Thickness(0, 14, 0, 14)
            });

            // Top 观众
            var talkers = _stat.TopTalkers.OrderByDescending(kv => kv.Value).Take(3).ToList();
            if (talkers.Count > 0)
            {
                root.Children.Add(SectionTitle("发言最多"));
                foreach (var kv in talkers)
                    root.Children.Add(Row(kv.Key, $"{kv.Value} 条"));
            }

            var gifters = _stat.TopGifters.OrderByDescending(kv => kv.Value).Take(3).ToList();
            if (gifters.Count > 0)
            {
                root.Children.Add(SectionTitle("送礼最多"));
                foreach (var kv in gifters)
                    root.Children.Add(Row(kv.Key, $"¥{kv.Value:F1}"));
            }

            // 关闭
            var okBtn = new Button
            {
                Content = "知道了",
                Height = 38,
                Margin = new Thickness(0, 18, 0, 0),
                Background = _pal.AccentBrush,
                Foreground = Brushes.White,
                BorderThickness = new Thickness(0),
                FontSize = 13,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            okBtn.Click += (s, e) => Close();
            root.Children.Add(okBtn);

            return new ScrollViewer
            {
                Content = root,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
        }

        private void AddCell(Grid grid, int col, int row, string label, string value)
        {
            var stack = new StackPanel
            {
                Margin = new Thickness(0, 4, 0, 8),
                // 让内容不会溢出到隔壁列
                HorizontalAlignment = HorizontalAlignment.Left
            };

            stack.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = _pal.SubTextBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            stack.Children.Add(new TextBlock
            {
                Text = value,
                FontSize = 16,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextBrush,
                Margin = new Thickness(0, 2, 0, 0),
                // 数值太长时截断而不是压到隔壁列
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            Grid.SetColumn(stack, col);
            Grid.SetRow(stack, row);
            grid.Children.Add(stack);
        }

        private TextBlock SectionTitle(string t) => new TextBlock
        {
            Text = t,
            FontSize = 12,
            FontWeight = FontWeights.SemiBold,
            Foreground = _pal.SubTextBrush,
            Margin = new Thickness(0, 8, 0, 4)
        };

        private Grid Row(string name, string value)
        {
            var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            g.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 12,
                Foreground = _pal.TextBrush,
                TextTrimming = TextTrimming.CharacterEllipsis
            });

            var v = new TextBlock
            {
                Text = value,
                FontSize = 12,
                Foreground = _pal.AccentBrush
            };
            Grid.SetColumn(v, 1);
            g.Children.Add(v);

            return g;
        }
    }
}

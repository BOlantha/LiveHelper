using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace VotePoll
{
    public sealed class VotePollView : UserControl
    {
        private readonly VotePollPlugin _plugin;
        private readonly TextBox _optionsBox;
        private readonly Button _voteBtn;
        private readonly StackPanel _voteResultPanel;

        private readonly TextBox _raffleKwBox;
        private readonly CheckBox _medalOnlyBox;
        private readonly Button _raffleBtn;
        private readonly TextBlock _raffleStatus;
        private readonly TextBlock _winnerText;
        private readonly TextBlock _historyText;

        public VotePollView(VotePollPlugin plugin)
        {
            _plugin = plugin;
            SetResourceReference(BackgroundProperty, "BgBrush");

            var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Padding = new Thickness(16) };
            var root = new StackPanel();

            // ── 卡片 1：弹幕投票 ──
            var voteCard = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(16), Margin = new Thickness(0, 0, 0, 14) };
            voteCard.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
            voteCard.SetResourceReference(Border.BorderBrushProperty, "CardRimBrush");
            var voteStack = new StackPanel();

            var vTitle = new TextBlock { Text = "弹幕投票（观众发 1 / 2 / 3 自动去重计票）", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
            vTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            voteStack.Children.Add(vTitle);

            _optionsBox = new TextBox
            {
                Text = "堡垒之夜\n终末地\nCS2",
                AcceptsReturn = true,
                Height = 76,
                Padding = new Thickness(10, 6, 10, 6),
                VerticalContentAlignment = VerticalAlignment.Top,
                ToolTip = "每行一个选项，最多 6 项"
            };
            voteStack.Children.Add(_optionsBox);

            var vBtns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 12) };
            _voteBtn = new Button { Content = "开始投票", Height = 32, Padding = new Thickness(16, 0, 16, 0) };
            _voteBtn.SetResourceReference(StyleProperty, "PrimaryButton");
            _voteBtn.Click += (_, _) =>
            {
                if (_plugin.VoteActive) _plugin.StopVote();
                else _plugin.StartVote(_optionsBox.Text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries));
            };
            vBtns.Children.Add(_voteBtn);
            voteStack.Children.Add(vBtns);

            _voteResultPanel = new StackPanel();
            voteStack.Children.Add(_voteResultPanel);
            voteCard.Child = voteStack;
            root.Children.Add(voteCard);

            // ── 卡片 2：口令抽奖 ──
            var raffleCard = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(16) };
            raffleCard.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
            raffleCard.SetResourceReference(Border.BorderBrushProperty, "CardRimBrush");
            var rStack = new StackPanel();

            var rTitle = new TextBlock { Text = "口令抽奖（发送口令自动去重入池）", FontSize = 14.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 10) };
            rTitle.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            rStack.Children.Add(rTitle);

            var rRow = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            rRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            rRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            rRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _raffleKwBox = new TextBox { Text = _plugin.RaffleKeyword, Height = 32, MinHeight = 32, VerticalContentAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_raffleKwBox, 0);

            _raffleBtn = new Button { Content = "开始收集", Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0) };
            _raffleBtn.SetResourceReference(StyleProperty, "GhostButton");
            _raffleBtn.Click += (_, _) =>
            {
                if (_plugin.RaffleActive) _plugin.StopRaffle();
                else _plugin.StartRaffle(_raffleKwBox.Text);
            };
            Grid.SetColumn(_raffleBtn, 1);

            var drawBtn = new Button { Content = "抽取一位", Height = 32, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0) };
            drawBtn.SetResourceReference(StyleProperty, "PrimaryButton");
            drawBtn.Click += (_, _) => _plugin.DrawWinner();
            Grid.SetColumn(drawBtn, 2);

            rRow.Children.Add(_raffleKwBox);
            rRow.Children.Add(_raffleBtn);
            rRow.Children.Add(drawBtn);
            rStack.Children.Add(rRow);

            _raffleStatus = new TextBlock { FontSize = 12, Margin = new Thickness(0, 0, 0, 8) };
            _raffleStatus.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            rStack.Children.Add(_raffleStatus);

            _medalOnlyBox = new CheckBox
            {
                Content = "仅限佩戴粉丝牌的观众参与",
                IsChecked = _plugin.RequireMedal,
                FontSize = 12,
                Margin = new Thickness(0, 0, 0, 10)
            };
            _medalOnlyBox.Checked += (_, _) => _plugin.RequireMedal = true;
            _medalOnlyBox.Unchecked += (_, _) => _plugin.RequireMedal = false;
            rStack.Children.Add(_medalOnlyBox);

            var winBox = new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Padding = new Thickness(12, 10, 12, 10) };
            winBox.SetResourceReference(Border.BackgroundProperty, "AccentTintBrush");
            winBox.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            _winnerText = new TextBlock { Text = "中奖水友：暂未开奖", FontSize = 14, FontWeight = FontWeights.SemiBold };
            _winnerText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            winBox.Child = _winnerText;
            rStack.Children.Add(winBox);

            // 历史中奖记录 + 复制/清空
            var histHeader = new Grid { Margin = new Thickness(0, 12, 0, 6) };
            var histTitle = new TextBlock { Text = "历史中奖名单", FontSize = 12, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
            histTitle.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            var histBtns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            var copyWinBtn = new Button { Content = "复制名单", Height = 24, Padding = new Thickness(10, 0, 10, 0), FontSize = 11, Margin = new Thickness(0, 0, 6, 0) };
            copyWinBtn.SetResourceReference(StyleProperty, "GhostButton");
            copyWinBtn.Click += (_, _) =>
            {
                var hist = _plugin.WinnerHistory();
                if (hist.Count > 0) Clipboard.SetText(string.Join("\n", hist));
            };
            var clearWinBtn = new Button { Content = "清空", Height = 24, Padding = new Thickness(10, 0, 10, 0), FontSize = 11 };
            clearWinBtn.SetResourceReference(StyleProperty, "GhostButton");
            clearWinBtn.Click += (_, _) => _plugin.ClearWinners();
            histBtns.Children.Add(copyWinBtn);
            histBtns.Children.Add(clearWinBtn);
            histHeader.Children.Add(histTitle);
            histHeader.Children.Add(histBtns);
            rStack.Children.Add(histHeader);

            _historyText = new TextBlock
            {
                Text = "暂无中奖记录",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 20
            };
            _historyText.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            rStack.Children.Add(_historyText);

            raffleCard.Child = rStack;
            root.Children.Add(raffleCard);

            scroll.Content = root;
            Content = scroll;

            _plugin.Changed += OnPluginChanged;
            Unloaded += (_, _) => _plugin.Changed -= OnPluginChanged;
            Refresh();
        }

        private void OnPluginChanged() => Dispatcher.BeginInvoke(new Action(Refresh));

        private void Refresh()
        {
            _voteBtn.Content = _plugin.VoteActive ? "结束投票" : "开始投票";
            var opts = _plugin.VoteSnapshot();
            int total = opts.Sum(o => o.Votes);

            _voteResultPanel.Children.Clear();
            foreach (var o in opts)
            {
                double pct = total > 0 ? o.Votes * 100.0 / total : 0;
                var sp = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                var g = new Grid { Margin = new Thickness(0, 0, 0, 4) };
                var left = new TextBlock { Text = $"{o.Number}. {o.Label}", FontSize = 13 };
                left.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                var right = new TextBlock { Text = $"{o.Votes} 票 ({pct:0.#}%)", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Right };
                right.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
                g.Children.Add(left);
                g.Children.Add(right);

                var bar = new ProgressBar { Minimum = 0, Maximum = 100, Value = pct, Height = 6 };
                sp.Children.Add(g);
                sp.Children.Add(bar);
                _voteResultPanel.Children.Add(sp);
            }

            _raffleBtn.Content = _plugin.RaffleActive ? "停止收集" : "开始收集";
            _raffleStatus.Text = _plugin.RaffleActive
                ? $"正在收集口令「{_plugin.RaffleKeyword}」 · 已参与 {_plugin.RaffleCount} 人"
                : $"未在收集 · 当前奖池 {_plugin.RaffleCount} 人";
            _winnerText.Text = string.IsNullOrEmpty(_plugin.LastWinner)
                ? "中奖水友：暂未开奖"
                : $"🎉 中奖水友：{_plugin.LastWinner}";

            var hist = _plugin.WinnerHistory();
            _historyText.Text = hist.Count == 0 ? "暂无中奖记录" : string.Join("\n", hist);
        }
    }
}

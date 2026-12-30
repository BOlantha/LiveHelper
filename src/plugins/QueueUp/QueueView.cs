using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QueueUp
{
    public sealed class QueueView : UserControl
    {
        private readonly QueuePlugin _plugin;
        private readonly TextBlock _statusText;
        private readonly TextBlock _currentText;
        private readonly Button _toggleBtn;
        private readonly StackPanel _listPanel;
        private readonly CheckBox _guardFirstBox;

        public QueueView(QueuePlugin plugin)
        {
            _plugin = plugin;
            SetResourceReference(BackgroundProperty, "BgBrush");

            var root = new Grid { Margin = new Thickness(16) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // 顶部控制栏
            var top = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var titleStack = new StackPanel();
            var title = new TextBlock { Text = "水友开黑排队", FontSize = 16, FontWeight = FontWeights.SemiBold };
            title.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            _statusText = new TextBlock { FontSize = 12, Margin = new Thickness(0, 3, 0, 0) };
            _statusText.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
            titleStack.Children.Add(title);
            titleStack.Children.Add(_statusText);
            Grid.SetColumn(titleStack, 0);
            top.Children.Add(titleStack);

            var btnBar = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _toggleBtn = new Button { Height = 30, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(0, 0, 8, 0) };
            _toggleBtn.SetResourceReference(StyleProperty, "GhostButton");
            _toggleBtn.Click += (_, _) => _plugin.SetOpen(!_plugin.IsOpen);

            var nextBtn = new Button { Content = "下一位", Height = 30, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(0, 0, 8, 0) };
            nextBtn.SetResourceReference(StyleProperty, "PrimaryButton");
            nextBtn.Click += (_, _) => _plugin.Next();

            var clearBtn = new Button { Content = "清空", Height = 30, Padding = new Thickness(12, 0, 12, 0) };
            clearBtn.SetResourceReference(StyleProperty, "GhostButton");
            clearBtn.Click += (_, _) => _plugin.Clear();

            btnBar.Children.Add(_toggleBtn);
            btnBar.Children.Add(nextBtn);
            btnBar.Children.Add(clearBtn);
            Grid.SetColumn(btnBar, 1);
            top.Children.Add(btnBar);
            Grid.SetRow(top, 0);
            root.Children.Add(top);

            // 当前上车提示卡
            var curCard = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 12) };
            curCard.SetResourceReference(Border.BackgroundProperty, "AccentTintBrush");
            curCard.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            _currentText = new TextBlock { Text = "当前上车：暂无", FontSize = 13.5, FontWeight = FontWeights.SemiBold };
            _currentText.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            curCard.Child = _currentText;
            Grid.SetRow(curCard, 1);
            root.Children.Add(curCard);

            // 排队列表
            var listCard = new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), Padding = new Thickness(10) };
            listCard.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
            listCard.SetResourceReference(Border.BorderBrushProperty, "CardRimBrush");
            _listPanel = new StackPanel();
            listCard.Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _listPanel };
            Grid.SetRow(listCard, 2);
            root.Children.Add(listCard);

            // 底部选项
            var footer = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            _guardFirstBox = new CheckBox
            {
                Content = "舰长优先插队（弹幕发送「排队」或「上车」加入，「取消排队」退出）",
                IsChecked = _plugin.Config.GuardPriority,
                FontSize = 12
            };
            _guardFirstBox.Checked += (_, _) => { _plugin.Config.GuardPriority = true; _plugin.SaveConfig(); };
            _guardFirstBox.Unchecked += (_, _) => { _plugin.Config.GuardPriority = false; _plugin.SaveConfig(); };
            footer.Children.Add(_guardFirstBox);

            var announceBox = new CheckBox
            {
                Content = "公屏自动通知入队位置与叫号（仅开播时生效，队列自动本地保存）",
                IsChecked = _plugin.Config.AnnounceInChat,
                Margin = new Thickness(0, 6, 0, 0),
                FontSize = 12
            };
            announceBox.Checked += (_, _) => { _plugin.Config.AnnounceInChat = true; _plugin.SaveConfig(); };
            announceBox.Unchecked += (_, _) => { _plugin.Config.AnnounceInChat = false; _plugin.SaveConfig(); };
            footer.Children.Add(announceBox);

            Grid.SetRow(footer, 3);
            root.Children.Add(footer);

            Content = root;

            _plugin.Changed += OnPluginChanged;
            Unloaded += (_, _) => _plugin.Changed -= OnPluginChanged;
            Refresh();
        }

        private void OnPluginChanged() => Dispatcher.BeginInvoke(new Action(Refresh));

        private void Refresh()
        {
            var list = _plugin.Snapshot();
            _toggleBtn.Content = _plugin.IsOpen ? "暂停排队" : "开放排队";
            _statusText.Text = _plugin.IsOpen
                ? $"排队开放中 · 当前 {list.Count} 人等待"
                : $"已暂停接收新排队 · 当前 {list.Count} 人等待";
            _currentText.Text = _plugin.CurrentPlayer == null
                ? "当前上车：暂无（点右上角「下一位」叫号）"
                : $"当前上车：{_plugin.CurrentPlayer.UserName}" +
                  (_plugin.CurrentPlayer.GuardLevel > 0 ? "  [舰长]" : "");

            _listPanel.Children.Clear();
            if (list.Count == 0)
            {
                var empty = new TextBlock
                {
                    Text = "队列为空，水友发送「排队」会自动出现在这里",
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 36, 0, 36),
                    FontSize = 12.5
                };
                empty.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
                _listPanel.Children.Add(empty);
                return;
            }

            for (int i = 0; i < list.Count; i++)
            {
                var m = list[i];
                var row = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(10, 7, 10, 7),
                    Margin = new Thickness(0, 0, 0, 6)
                };
                row.SetResourceReference(Border.BackgroundProperty, m.GuardLevel > 0 ? "GuardTintBrush" : "CardAltBgBrush");

                var g = new Grid();
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                var idx = new TextBlock { Text = $"#{i + 1}", FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
                idx.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                Grid.SetColumn(idx, 0);

                var info = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var name = new TextBlock { Text = m.UserName, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
                name.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
                info.Children.Add(name);

                if (m.GuardLevel > 0)
                {
                    var badge = new TextBlock { Text = "  舰长", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                    badge.SetResourceReference(TextBlock.ForegroundProperty, "AccentBrush");
                    info.Children.Add(badge);
                }
                if (!string.IsNullOrEmpty(m.Medal))
                {
                    var medal = new TextBlock { Text = $"  {m.Medal}", FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                    medal.SetResourceReference(TextBlock.ForegroundProperty, "SubTextBrush");
                    info.Children.Add(medal);
                }
                Grid.SetColumn(info, 1);

                var kick = new Button { Content = "移出", Height = 24, Padding = new Thickness(8, 0, 8, 0), FontSize = 11 };
                kick.SetResourceReference(StyleProperty, "GhostButton");
                var captured = m;
                kick.Click += (_, _) => _plugin.Remove(captured);
                Grid.SetColumn(kick, 2);

                g.Children.Add(idx);
                g.Children.Add(info);
                g.Children.Add(kick);
                row.Child = g;
                _listPanel.Children.Add(row);
            }
        }
    }
}

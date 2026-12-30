using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveHelper.PluginApi;

namespace AutoReply
{
    /// <summary>关键词提醒的设置页</summary>
    public sealed class AutoReplySettingsView : UserControl
    {
        private readonly AutoReplyPlugin _plugin;
        private readonly PluginPalette _pal;

        private CheckBox _chkEnabled;
        private CheckBox _chkRemindOnly;
        private CheckBox _chkAnnounce;
        private TextBox _txtAnnounceMin;
        private TextBox _txtAnnounceText;
        private CheckBox _chkThankGift;
        private TextBox _txtThankMinYuan;
        private TextBox _txtThankGiftTpl;
        private readonly List<RuleEditor> _editors = new();
        private StackPanel _ruleHost;

        public AutoReplySettingsView(AutoReplyPlugin plugin)
        {
            _plugin = plugin;
            _pal = PluginPalette.FromHost(this);

            Build();
        }

        private void Build()
        {
            Background = Brushes.Transparent;

            var root = new StackPanel { Margin = PanelAppearance.PagePadding };

            // 卡片 1：基础开关
            var basicCard = new StackPanel();
            basicCard.Children.Add(PanelAppearance.CreateSectionHeader("关键词提醒", new Thickness(0, 0, 0, 6)));
            basicCard.Children.Add(Note(
                "弹幕里出现关键词时提醒你。默认只提醒、不自动发弹幕 —— " +
                "自动发有被判刷屏的风险，需要的话自己开。"));
            basicCard.Children.Add(new Border { Height = 12 });

            _chkEnabled = new CheckBox
            {
                Content = "启用关键词提醒",
                IsChecked = _plugin.Config.Enabled,
                Margin = new Thickness(0, 0, 0, 10),
                Foreground = _pal.TextBrush
            };
            basicCard.Children.Add(_chkEnabled);

            _chkRemindOnly = new CheckBox
            {
                Content = "只提醒，不自动发弹幕（推荐）",
                IsChecked = _plugin.Config.RemindOnly,
                Margin = new Thickness(0, 0, 0, 4),
                Foreground = _pal.TextBrush
            };
            basicCard.Children.Add(_chkRemindOnly);
            basicCard.Children.Add(Note("关掉这个开关后，命中关键词会自动用你的账号发一条回复。"));
            root.Children.Add(PanelAppearance.CreateSettingsCard(basicCard));

            // 卡片 2：规则列表
            var rulesCard = new StackPanel();
            rulesCard.Children.Add(PanelAppearance.CreateSectionHeader("关键词规则", new Thickness(0, 0, 0, 6)));
            rulesCard.Children.Add(Note("关键词多个用 | 分隔，例如：配置|怎么设置|在哪"));

            _ruleHost = new StackPanel { Margin = new Thickness(0, 10, 0, 8) };
            rulesCard.Children.Add(_ruleHost);

            var addBtn = PanelAppearance.CreateGhostButton("+ 添加规则", 32);
            addBtn.HorizontalAlignment = HorizontalAlignment.Left;
            addBtn.Click += (s, e) =>
            {
                _plugin.Config.Rules.Add(new ReplyRule
                {
                    Keywords = "",
                    Reply = "",
                    CooldownSeconds = 30
                });
                ReloadRules();
            };
            rulesCard.Children.Add(addBtn);
            root.Children.Add(PanelAppearance.CreateSettingsCard(rulesCard));

            // 卡片 3：定时公告
            var annCard = new StackPanel();
            annCard.Children.Add(PanelAppearance.CreateSectionHeader("定时公告"));
            _chkAnnounce = new CheckBox
            {
                Content = "开启定时自动发公告",
                IsChecked = _plugin.Config.AnnounceEnabled,
                Margin = new Thickness(0, 0, 0, 10),
                Foreground = _pal.TextBrush
            };
            annCard.Children.Add(_chkAnnounce);

            var annRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            annRow.Children.Add(new TextBlock
            {
                Text = "间隔（分钟，≥3）：",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = _pal.SubTextBrush,
                FontSize = 12
            });
            _txtAnnounceMin = new TextBox
            {
                Text = Math.Max(3, _plugin.Config.AnnounceIntervalMinutes).ToString(),
                Width = 72,
                Height = 32,
                MinHeight = 32,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            annRow.Children.Add(_txtAnnounceMin);
            annCard.Children.Add(annRow);

            _txtAnnounceText = new TextBox
            {
                Text = _plugin.Config.AnnounceText ?? "",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 72,
                Padding = new Thickness(10, 6, 10, 6),
                VerticalContentAlignment = VerticalAlignment.Top,
                ToolTip = "每行一条公告，按顺序轮播发送"
            };
            annCard.Children.Add(_txtAnnounceText);
            root.Children.Add(PanelAppearance.CreateSettingsCard(annCard));

            // 卡片 4：礼物 / 上舰自动答谢
            var thankCard = new StackPanel();
            thankCard.Children.Add(PanelAppearance.CreateSectionHeader("礼物 / 上舰自动答谢"));
            _chkThankGift = new CheckBox
            {
                Content = "收到付费礼物或上舰时自动公屏答谢（仅开播时生效）",
                IsChecked = _plugin.Config.ThankGiftEnabled,
                Margin = new Thickness(0, 0, 0, 10),
                Foreground = _pal.TextBrush
            };
            thankCard.Children.Add(_chkThankGift);

            var thankRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
            thankRow.Children.Add(new TextBlock
            {
                Text = "最低金额（元）：",
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = _pal.SubTextBrush,
                FontSize = 12
            });
            _txtThankMinYuan = new TextBox
            {
                Text = Math.Max(0, _plugin.Config.ThankGiftMinPrice).ToString("0.##"),
                Width = 72,
                Height = 32,
                MinHeight = 32,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            thankRow.Children.Add(_txtThankMinYuan);
            thankCard.Children.Add(thankRow);

            _txtThankGiftTpl = new TextBox
            {
                Text = _plugin.Config.ThankGiftTemplate ?? "感谢 $USER 送的 $GIFT！",
                Height = 34,
                MinHeight = 34,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "支持占位符：$USER、$GIFT、$NUM"
            };
            thankCard.Children.Add(_txtThankGiftTpl);
            root.Children.Add(PanelAppearance.CreateSettingsCard(thankCard));

            // 保存
            var saveBtn = PanelAppearance.CreatePrimaryButton("保存设置", 36);
            saveBtn.HorizontalAlignment = HorizontalAlignment.Left;
            saveBtn.Click += (s, e) => Save();
            root.Children.Add(saveBtn);

            ReloadRules();

            var scroll = new ScrollViewer
            {
                Content = root,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            Content = scroll;
        }

        private TextBlock Head(string text) => new TextBlock
        {
            Text = text,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = _pal.TextBrush,
            Margin = new Thickness(0, 0, 0, 8)
        };

        private TextBlock Note(string text) => new TextBlock
        {
            Text = text,
            FontSize = 11,
            Foreground = _pal.SubTextBrush,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4)
        };

        private void ReloadRules()
        {
            if (_ruleHost == null) return;

            _ruleHost.Children.Clear();
            _editors.Clear();

            for (int i = 0; i < _plugin.Config.Rules.Count; i++)
            {
                var rule = _plugin.Config.Rules[i];
                var editor = new RuleEditor(rule, _pal, i,
                    () =>
                    {
                        // 删除当前这一条：不要捕获循环变量 i（循环结束后 i==Count，永远删不掉）
                        _plugin.Config.Rules.Remove(rule);
                        ReloadRules();
                    });
                _editors.Add(editor);
                _ruleHost.Children.Add(editor);
            }
        }

        private void Save()
        {
            try
            {
                var c = _plugin.Config;
                c.Enabled = _chkEnabled.IsChecked == true;
                c.RemindOnly = _chkRemindOnly.IsChecked == true;
            c.AnnounceEnabled = _chkAnnounce.IsChecked == true;
            if (int.TryParse(_txtAnnounceMin.Text?.Trim(), out int mins) && mins >= 3)
                c.AnnounceIntervalMinutes = mins;
            c.AnnounceText = _txtAnnounceText.Text?.Trim() ?? "";
            c.ThankGiftEnabled = _chkThankGift.IsChecked == true;
            if (double.TryParse(_txtThankMinYuan.Text?.Trim(), out double yuan) && yuan >= 0)
                c.ThankGiftMinPrice = yuan;
            c.ThankGiftTemplate = string.IsNullOrWhiteSpace(_txtThankGiftTpl.Text)
                ? "感谢 $USER 送的 $GIFT！"
                : _txtThankGiftTpl.Text.Trim();

                // 把编辑器里的值写回配置
                foreach (var ed in _editors)
                    ed.Apply();

                _plugin.Context.SaveConfig(c);

                // 和在线观众一致：保存后直接关设置窗，不弹提示
                var w = Window.GetWindow(this);
                if (w != null && w.Title != "LiveHelper") w.Close();
            }
            catch (Exception ex)
            {
                _plugin.Context?.LogError("保存关键词提醒设置失败", ex);
            }
        }

        /// <summary>单条规则的编辑行</summary>
        private sealed class RuleEditor : Border
        {
            private readonly ReplyRule _rule;
            private readonly PluginPalette _pal;
            private readonly TextBox _tbKeywords;
            private readonly TextBox _tbReply;
            private readonly TextBox _tbCooldown;
            private readonly CheckBox _chkEnabled;

            public RuleEditor(ReplyRule rule, PluginPalette pal, int index, Action onDelete)
            {
                _rule = rule;
                _pal = pal;

                SetResourceReference(BackgroundProperty, "CardAltBgBrush");
                SetResourceReference(BorderBrushProperty, "BorderBrush");
                BorderThickness = new Thickness(1);
                CornerRadius = new CornerRadius(8);
                Padding = new Thickness(12);
                Margin = new Thickness(0, 0, 0, 8);

                var stack = new StackPanel();

                // 第一行：启用 + 删除
                var head = new Grid();
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                _chkEnabled = new CheckBox
                {
                    Content = $"规则 {index + 1}",
                    IsChecked = rule.Enabled,
                    Foreground = pal.TextBrush,
                    VerticalAlignment = VerticalAlignment.Center
                };
                head.Children.Add(_chkEnabled);

                var del = new Button
                {
                    Content = "删除",
                    Padding = new Thickness(8, 2, 8, 2),
                    FontSize = 11,
                    Background = Brushes.Transparent,
                    Foreground = pal.SubTextBrush,
                    BorderThickness = new Thickness(0),
                    Cursor = System.Windows.Input.Cursors.Hand
                };
                del.Click += (s, e) => onDelete?.Invoke();
                Grid.SetColumn(del, 1);
                head.Children.Add(del);

                stack.Children.Add(head);

                stack.Children.Add(Label("关键词（用 | 分隔）"));
                _tbKeywords = MakeBox(rule.Keywords);
                stack.Children.Add(_tbKeywords);

                stack.Children.Add(Label("回复内容"));
                _tbReply = MakeBox(rule.Reply);
                stack.Children.Add(_tbReply);

                stack.Children.Add(Label("冷却秒数（同一规则多久只触发一次）"));
                _tbCooldown = MakeBox(rule.CooldownSeconds.ToString());
                stack.Children.Add(_tbCooldown);

                Child = stack;
            }

            private TextBlock Label(string t) => new TextBlock
            {
                Text = t,
                FontSize = 11,
                Foreground = _pal.SubTextBrush,
                Margin = new Thickness(0, 6, 0, 3)
            };

            private TextBox MakeBox(string text) => new TextBox
            {
                Text = text ?? "",
                FontSize = 12,
                Padding = new Thickness(6, 4, 6, 4),
                Background = _pal.BgBrush,
                Foreground = _pal.TextBrush,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1)
            };

            public void Apply()
            {
                _rule.Keywords = _tbKeywords.Text?.Trim() ?? "";
                _rule.Reply = _tbReply.Text?.Trim() ?? "";
                _rule.Enabled = _chkEnabled.IsChecked == true;

                if (int.TryParse(_tbCooldown.Text, out int cd) && cd > 0)
                    _rule.CooldownSeconds = cd;
            }
        }
    }
}

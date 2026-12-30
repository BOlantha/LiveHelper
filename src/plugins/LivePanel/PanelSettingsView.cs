using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveHelper.PluginApi;

namespace LivePanel
{
    /// <summary>直播互动插件的设置页</summary>
    public sealed class PanelSettingsView : UserControl
    {
        private readonly LivePanelPlugin _plugin;

        private CheckBox _chkEnableSend;
        private TextBox _txtQuickPhrases;
        private CheckBox _chkGift, _chkGuard, _chkSC, _chkEnter, _chkAutoScroll;
        private TextBox _txtMaxLines;
        private TextBox _txtHighlightKeywords;

        private Slider _slBgOpacity;
        private TextBlock _lblBgOpacity;
        private ComboBox _cmbScheme;

        public PanelSettingsView(LivePanelPlugin plugin)
        {
            _plugin = plugin;

            Background = Brushes.Transparent;
            var root = new StackPanel();

            BuildWarning(root);

            var sendCard = new StackPanel();
            BuildSendToggle(sendCard);
            root.Children.Add(PanelAppearance.CreateSettingsCard(sendCard));

            var displayCard = new StackPanel();
            BuildDisplayOptions(displayCard);
            root.Children.Add(PanelAppearance.CreateSettingsCard(displayCard));

            var appearCard = new StackPanel();
            BuildAppearance(appearCard);
            root.Children.Add(PanelAppearance.CreateSettingsCard(appearCard));

            BuildSaveButton(root);

            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                // 和在线观众设置页一致的内边距：
                // 左边留够、底部留够，滚动条那一侧留窄一点
                Padding = LiveHelper.PluginApi.PanelAppearance.PagePadding,
                Content = root
            };

            Load();
        }

        /// <summary>顶部风险提示：说明发送功能可能带来的后果</summary>
        private void BuildWarning(StackPanel root)
        {
            var warnBox = new Border
            {
                Background = Brush("GiftTintBrush"),
                BorderBrush = Brush("CardRimBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(0, 0, 0, 14)
            };

            warnBox.Child = new TextBlock
            {
                Text = "⚠ 发送功能会用你自己的账号发弹幕。\n" +
                       "频率异常可能触发 B 站风控导致禁言。\n" +
                       "程序已做保护：最少间隔 5 秒、每分钟最多 20 条、只允许手动点击发送。",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brush("WarnBrush")
            };

            root.Children.Add(warnBox);
        }

        /// <summary>发送开关</summary>
        private void BuildSendToggle(StackPanel root)
        {
            root.Children.Add(Header("发送"));

            _chkEnableSend = new CheckBox
            {
                Content = "允许发送弹幕（默认关闭，勾选后才能用发送框）",
                Margin = new Thickness(0, 4, 0, 4),
                FontSize = 13,
                Foreground = Brush("TextBrush")
            };
            root.Children.Add(_chkEnableSend);

            root.Children.Add(new TextBlock
            {
                Text = "即使关闭，弹幕流依然正常显示，只是不能发言。",
                FontSize = 11,
                Foreground = Brush("SubTextBrush"),
                Margin = new Thickness(0, 2, 0, 10),
                TextWrapping = TextWrapping.Wrap
            });

            root.Children.Add(new TextBlock
            {
                Text = "快捷短语（用 | 分隔，留空隐藏，最多 6 个）：",
                FontSize = 12,
                Foreground = Brush("SubTextBrush"),
                Margin = new Thickness(0, 0, 0, 4)
            });

            _txtQuickPhrases = new TextBox
            {
                Height = 30,
                MinHeight = 30,
                FontSize = 12.5,
                VerticalContentAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 16),
                ToolTip = "例如：稍等马上回来|感谢老板|上车发排队"
            };
            root.Children.Add(_txtQuickPhrases);
        }

        /// <summary>显示哪些消息类型 + 保留条数</summary>
        private void BuildDisplayOptions(StackPanel root)
        {
            // ── 显示内容 ──
            root.Children.Add(Header("显示哪些消息"));

            var checks = new WrapPanel { Margin = new Thickness(0, 4, 0, 12) };
            _chkGift = MakeCheck("礼物");
            _chkGuard = MakeCheck("上舰");
            _chkSC = MakeCheck("醒目留言");
            _chkEnter = MakeCheck("进房");
            foreach (var c in new[] { _chkGift, _chkGuard, _chkSC, _chkEnter })
            {
                c.Margin = new Thickness(0, 0, 16, 8);
                checks.Children.Add(c);
            }
            root.Children.Add(checks);

            _chkAutoScroll = MakeCheck("新消息自动滚动到底部");
            _chkAutoScroll.Margin = new Thickness(0, 0, 0, 16);
            root.Children.Add(_chkAutoScroll);

            // ── 保留条数 ──
            root.Children.Add(Header("列表"));

            var lineRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 4)
            };
            lineRow.Children.Add(new TextBlock
            {
                Text = "最多保留条数：",
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush("TextBrush")
            });

            _txtMaxLines = new TextBox
            {
                Width = 90,
                MinHeight = 32,
                FontSize = 13,
                Text = "500",
                VerticalContentAlignment = VerticalAlignment.Center
            };
            lineRow.Children.Add(_txtMaxLines);
            root.Children.Add(lineRow);

            root.Children.Add(new TextBlock
            {
                Text = "重点关键词高亮（命中时显示玫瑰红高亮底条）",
                FontSize = 12.5,
                Margin = new Thickness(0, 10, 0, 4),
                Foreground = Brush("TextBrush")
            });
            _txtHighlightKeywords = new TextBox
            {
                MinHeight = 32,
                FontSize = 12.5,
                Padding = new Thickness(8, 0, 8, 0),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "多个关键词用逗号或 | 隔开，例如：主播,开黑,切歌"
            };
            root.Children.Add(_txtHighlightKeywords);
            root.Children.Add(new TextBlock
            {
                Text = "多个词用逗号、顿号或 | 隔开，留空表示不启用高亮",
                FontSize = 11,
                Margin = new Thickness(0, 4, 0, 2),
                Foreground = Brush("SubTextBrush")
            });

            root.Children.Add(new TextBlock
            {
                Text = "超出的旧消息会自动丢弃，避免长时间直播吃内存。建议 300-1000。",
                FontSize = 11,
                Foreground = Brush("SubTextBrush"),
                Margin = new Thickness(0, 2, 0, 20),
                TextWrapping = TextWrapping.Wrap
            });

        }

        /// <summary>外观：背景不透明度 + 配色方案</summary>
        private void BuildAppearance(StackPanel root)
        {
            // ── 外观 ──
            root.Children.Add(Header("外观"));

            var opacityRow = new Grid { Margin = new Thickness(0, 4, 0, 2) };
            opacityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            opacityRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            opacityRow.Children.Add(new TextBlock
            {
                Text = "背景不透明度",
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush("TextBrush")
            });

            _lblBgOpacity = new TextBlock
            {
                Text = "100%",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush("SubTextBrush")
            };
            Grid.SetColumn(_lblBgOpacity, 1);
            opacityRow.Children.Add(_lblBgOpacity);

            root.Children.Add(opacityRow);

            _slBgOpacity = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                Value = 100,
                SmallChange = 1,
                LargeChange = 10,
                Margin = new Thickness(0, 0, 0, 4),
                Foreground = Brush("AccentBrush")
            };
            _slBgOpacity.ValueChanged += (s, e) =>
            {
                if (_lblBgOpacity != null)
                    _lblBgOpacity.Text = ((int)Math.Round(e.NewValue)) + "%";

                // ⚠ 拖动时实时预览到面板上。
                //   之前只改标签文字，面板完全不知道 ——
                //   用户拖动滑块看不到任何变化，就是「不透明度失效」。
                //   和在线观众一致：写内存配置后立刻刷新面板（不落盘）。
                try
                {
                    _plugin.Config.BackgroundOpacity =
                        Math.Clamp(e.NewValue / 100.0, 0.0, 1.0);
                    _plugin.RefreshOpenPanel();
                }
                catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
            };
            root.Children.Add(_slBgOpacity);

            root.Children.Add(new TextBlock
            {
                Text = "只影响背景，文字和头像永远清晰。\n" +
                       "拉到 0 就是纯透明，只剩文字浮在画面上。",
                FontSize = 11,
                Foreground = Brush("SubTextBrush"),
                Margin = new Thickness(0, 2, 0, 20),
                TextWrapping = TextWrapping.Wrap
            });

            // ── 配色方案（和在线观众一致）──
            root.Children.Add(new TextBlock
            {
                Text = "配色方案：",
                FontSize = 12,
                Foreground = Brush("TextBrush"),
                Margin = new Thickness(0, 0, 0, 6)
            });

            _cmbScheme = new ComboBox
            {
                Height = 34,
                Margin = new Thickness(0, 0, 0, 8)
            };

            _cmbScheme.Items.Add(new ComboBoxItem { Content = "跟随主程序", Tag = "auto" });
            _cmbScheme.Items.Add(new ComboBoxItem { Content = "深色（白字深底）", Tag = "dark" });
            _cmbScheme.Items.Add(new ComboBoxItem { Content = "浅色（黑字白底）", Tag = "light" });

            // 换配色立刻预览（只影响这个面板）
            _cmbScheme.SelectionChanged += (s, e) => ApplySchemePreview();

            root.Children.Add(_cmbScheme);

            root.Children.Add(new TextBlock
            {
                Text = "只影响这个面板自己的配色。嵌入到主程序时会自动跟随主程序主题。",
                FontSize = 11,
                Foreground = Brush("SubTextBrush"),
                Margin = new Thickness(0, 0, 0, 20),
                TextWrapping = TextWrapping.Wrap
            });

        }

        /// <summary>保存按钮</summary>
        private void BuildSaveButton(StackPanel root)
        {
            var saveBtn = PanelAppearance.CreatePrimaryButton("保存设置", 36);
            saveBtn.MinWidth = 112;
            saveBtn.HorizontalAlignment = HorizontalAlignment.Left;
            saveBtn.Click += (s, e) => Save();
            root.Children.Add(saveBtn);
        }

        private void Load()
        {
            var c = _plugin.Config;
            _chkEnableSend.IsChecked = c.EnableSend;
            _txtQuickPhrases.Text = c.QuickPhrases ?? "";
            _chkGift.IsChecked = c.ShowGift;
            _chkGuard.IsChecked = c.ShowGuard;
            _chkSC.IsChecked = c.ShowSuperChat;
            _chkEnter.IsChecked = c.ShowEnter;
            _chkAutoScroll.IsChecked = c.AutoScroll;
            _txtMaxLines.Text = c.MaxLines.ToString();
            if (_txtHighlightKeywords != null)
                _txtHighlightKeywords.Text = c.HighlightKeywords ?? "";

            // 背景不透明度
            _slBgOpacity.Value = Math.Clamp(c.BackgroundOpacity * 100, 0, 100);
            _lblBgOpacity.Text = ((int)Math.Round(_slBgOpacity.Value)) + "%";

            // 配色方案
            string scheme = c.ColorScheme ?? "auto";
            foreach (ComboBoxItem item in _cmbScheme.Items)
            {
                if (item.Tag is string t && t == scheme)
                {
                    _cmbScheme.SelectedItem = item;
                    break;
                }
            }
            if (_cmbScheme.SelectedItem == null) _cmbScheme.SelectedIndex = 0;
        }

        /// <summary>
        /// 换配色立刻预览（只影响这个面板，不写盘）。
        /// 真正的保存交给「保存设置」按钮。
        /// </summary>
        private void ApplySchemePreview()
        {
            try
            {
                if (_cmbScheme.SelectedItem is ComboBoxItem sel && sel.Tag is string tag)
                {
                    _plugin.Config.ColorScheme = tag;

                    // 打日志确认这条链路真的跑到了
                    _plugin.Context?.Log($"[预览] 配色切换为 {tag}，开始刷新面板");
                    _plugin.RefreshOpenPanel();
                }
            }
            catch (Exception ex)
            {
                _plugin.Context?.LogError("配色预览失败", ex);
            }
        }

        private void Save()
        {
            var c = _plugin.Config;

            // 开启发送时不再弹确认框。
            //
            // 用户明确要求「所有插件保存都不要跳框」。
            // 说明文字已经在复选框下面写清楚了（发得太频繁可能被禁言），
            // 再弹一次模态框只是打断操作。
            c.EnableSend = _chkEnableSend.IsChecked == true;
            c.QuickPhrases = _txtQuickPhrases.Text?.Trim() ?? "";
            c.ShowGift = _chkGift.IsChecked == true;
            c.ShowGuard = _chkGuard.IsChecked == true;
            c.ShowSuperChat = _chkSC.IsChecked == true;
            c.ShowEnter = _chkEnter.IsChecked == true;
            c.AutoScroll = _chkAutoScroll.IsChecked == true;
            c.MaxLines = ParseInt(_txtMaxLines.Text, 500, 50, 5000);
            if (_txtHighlightKeywords != null)
                c.HighlightKeywords = (_txtHighlightKeywords.Text ?? "").Trim();

            // 背景不透明度：滑块 0-100 换算成 0.0-1.0
            c.BackgroundOpacity = Math.Clamp(_slBgOpacity.Value / 100.0, 0.0, 1.0);

            // 配色方案
            if (_cmbScheme.SelectedItem is ComboBoxItem sc && sc.Tag is string schemeTag)
                c.ColorScheme = schemeTag;

            _plugin.SaveConfig();

            // 保存后立刻应用到已打开的面板（不用关掉重开）
            _plugin.RefreshOpenPanel();

            // ⚠ 不弹「已保存」提示框 —— 保存本身已经是反馈了。
            //   和在线观众一致：保存后直接关掉设置窗口。
            try
            {
                var w = Window.GetWindow(this);
                if (w != null && w.Title != "LiveHelper")
                    w.Close();
            }
            catch { }
        }

        private static int ParseInt(string s, int def, int min, int max)
        {
            if (!int.TryParse(s?.Trim(), out int v)) return def;
            return Math.Max(min, Math.Min(max, v));
        }

        private static TextBlock Header(string text) => new TextBlock
        {
            Text = text,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 6, 0, 8),
            Foreground = BrushStatic("TextBrush")
        };

        private CheckBox MakeCheck(string text) => new CheckBox
        {
            Content = text,
            FontSize = 13,
            Foreground = Brush("TextBrush")
        };

        private Brush Brush(string key)
        {
            try { if (TryFindResource(key) is Brush b) return b; } catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
            return Brushes.Transparent;
        }

        private static Brush BrushStatic(string key) => Brushes.Gray;
    }
}

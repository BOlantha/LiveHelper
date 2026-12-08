using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

// 和面板共用同一份配色
using Palette = LiveHelper.PluginApi.PluginPalette;

namespace Viewers
{
    /// <summary>在线观众插件的设置页</summary>
    public sealed class ViewerSettingsView : UserControl
    {
        private readonly ViewerPlugin _plugin;

        private TextBox _txtRefresh, _txtPageSize;
        private CheckBox _chkAvatar, _chkPauseFullscreen;
        private ComboBox _cmbScheme;

        private Slider _slBgOpacity;
        private TextBlock _lblBgOpacity;

        public ViewerSettingsView(ViewerPlugin plugin)
        {
            _plugin = plugin;

            // 设置窗永远跟随主程序主题 —— 不受下面那个配色下拉框影响。
            _pal = Palette.FromHost(this);

            _plugin.Context?.Log(
                $"设置页配色=跟随主程序 " +
                $"背景=#{_pal.Bg.R:X2}{_pal.Bg.G:X2}{_pal.Bg.B:X2} " +
                $"文字=#{_pal.Text.R:X2}{_pal.Text.G:X2}{_pal.Text.B:X2}");

            // ⚠ 背景由外层窗口统一铺，这里不要再设自己的底色 ——
            //   两层底色不一致会出现「白窗口里套一块深色板」的割裂感。
            Background = System.Windows.Media.Brushes.Transparent;

            var root = new StackPanel();

            BuildTip(root);
            BuildRefreshSection(root);
            BuildDisplaySection(root);
            BuildAppearanceSection(root);
            BuildSaveButton(root);

            // 内边距放在 ScrollViewer 上：之前放在外层 Border 里，
            // 滚动条会把内容挤出去，文字贴边甚至被截断。
            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Padding = LiveHelper.PluginApi.PanelAppearance.PagePadding,
                Content = root
            };

            Load();
        }

        /// <summary>顶部说明卡片：解释这是高能榜不是全部观众</summary>
        private void BuildTip(StackPanel root)
        {
            // 说明卡片：用 BgAlt（比窗口底略深/略浅一档），
            // 和背景同色的话边框看不出来，整块会糊在一起。
            var tip = new Border
            {
                Background = _pal.BgAltBrush,
                BorderBrush = Comm("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(14, 12, 14, 12),
                Margin = new Thickness(0, 0, 0, 18)
            };
            tip.Child = new TextBlock
            {
                Text = "这只是「高能榜」，不是全部观众。\n" +
                       "只有发过弹幕、投过心、送过礼的人才会出现在列表里。\n" +
                       "纯围观的观众 B 站不提供名单。",
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Comm("SubTextBrush")
            };
            root.Children.Add(tip);
        }

        /// <summary>刷新设置：间隔 + 每页条数</summary>
        private void BuildRefreshSection(StackPanel root)
        {

            // 刷新
            root.Children.Add(Header("刷新"));

            _txtRefresh = AddNumberRow(root, "刷新间隔（秒）：", "10");
            root.Children.Add(new TextBlock
            {
                Text = "建议 10-30 秒。太快会增加请求量，太慢看的人不是最新的。",
                FontSize = 11,
                Foreground = Comm("SubTextBrush"),
                Margin = new Thickness(0, 0, 0, 14),
                TextWrapping = TextWrapping.Wrap
            });

            _txtPageSize = AddNumberRow(root, "每次拉取条数：", "50");
            root.Children.Add(new TextBlock
            {
                Text = "最多 50 条。人少的时候拉多了也没意义。",
                FontSize = 11,
                Foreground = Comm("SubTextBrush"),
                Margin = new Thickness(0, 0, 0, 18),
                TextWrapping = TextWrapping.Wrap
            });
        }

        /// <summary>显示选项：头像、全屏暂停</summary>
        private void BuildDisplaySection(StackPanel root)
        {
            // 显示
            root.Children.Add(Header("显示"));

            _chkAvatar = MakeCheck("显示头像（关掉能省流量）");
            _chkAvatar.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(_chkAvatar);

            _chkPauseFullscreen = MakeCheck("检测到全屏应用时暂停刷新");
            _chkPauseFullscreen.Margin = new Thickness(0, 0, 0, 4);
            root.Children.Add(_chkPauseFullscreen);

            root.Children.Add(new TextBlock
            {
                Text = "你在打全屏游戏时看不到这个窗口，暂停刷新能省点资源。",
                FontSize = 11,
                Foreground = Comm("SubTextBrush"),
                Margin = new Thickness(0, 0, 0, 20),
                TextWrapping = TextWrapping.Wrap
            });
        }

        /// <summary>外观：背景不透明度 + 配色方案</summary>
        private void BuildAppearanceSection(StackPanel root)
        {
            // 外观
            root.Children.Add(Header("外观"));

            _slBgOpacity = AddSliderRow(root, "背景不透明度", 0, 100, 100, out _lblBgOpacity);
            root.Children.Add(new TextBlock
            {
                Text = "只影响背景，文字和头像永远清晰。\n拉到 0 就是纯透明，只剩文字浮在画面上。",
                FontSize = 11,
                Foreground = Comm("SubTextBrush"),
                Margin = new Thickness(0, 0, 0, 12),
                TextWrapping = TextWrapping.Wrap
            });

            // ── 配色方案（只管这个设置窗口自己）──
            //
            // ⚠ 它不影响主面板，也不影响主程序。
            //   作用仅仅是：设置窗口自己用深色还是浅色背景。
            //   因为设置窗有时候会摆在白色桌面/亮色窗口上，
            //   用户可能想让这一个窗口反着来，方便看清。
            root.Children.Add(new TextBlock
            {
                Text = "这个窗口的配色：",
                FontSize = 12,
                Foreground = Comm("TextBrush"),
                Margin = new Thickness(0, 0, 0, 6)
            });

            _cmbScheme = new ComboBox
            {
                Height = 30,
                Margin = new Thickness(0, 0, 0, 20),
                Background = _pal.BgAltBrush,
                Foreground = _pal.TextBrush,
                BorderBrush = _pal.BorderBrush
            };

            _cmbScheme.Items.Add(new ComboBoxItem { Content = "跟随主程序", Tag = "auto" });
            _cmbScheme.Items.Add(new ComboBoxItem { Content = "深色（白字深底）", Tag = "dark" });
            _cmbScheme.Items.Add(new ComboBoxItem { Content = "浅色（黑字白底）", Tag = "light" });

            // 换配色 → 立刻重刷「房间观众」面板（这是给面板用的选项）
            _cmbScheme.SelectionChanged += (s, e) => ApplyPanelScheme();

            root.Children.Add(_cmbScheme);
        }

        /// <summary>保存按钮</summary>
        private void BuildSaveButton(StackPanel root)
        {
            // 保存
            var saveBtn = new Button
            {
                Content = "保存设置",
                Height = 34,
                MinWidth = 110,
                HorizontalAlignment = HorizontalAlignment.Left,
                FontSize = 13,
                BorderThickness = new Thickness(0),
                Background = Comm("AccentBrush"),
                Foreground = Brushes.White,
                Cursor = System.Windows.Input.Cursors.Hand
            };
            saveBtn.Click += (s, e) => Save();
            root.Children.Add(saveBtn);

        }

        private void Load()
        {
            var c = _plugin.Config;
            _txtRefresh.Text = c.RefreshSeconds.ToString();
            _txtPageSize.Text = c.PageSize.ToString();
            _chkAvatar.IsChecked = c.ShowAvatar;
            _chkPauseFullscreen.IsChecked = c.PauseOnFullscreen;

            _slBgOpacity.Value = Math.Clamp(c.BackgroundOpacity * 100, 0, 100);
            _lblBgOpacity.Text = ((int)Math.Round(_slBgOpacity.Value)) + "%";

            string scheme = c.ColorScheme ?? "auto";
            foreach (var item in _cmbScheme.Items)
            {
                if (item is ComboBoxItem ci && (string)ci.Tag == scheme)
                {
                    _cmbScheme.SelectedItem = ci;
                    break;
                }
            }
            if (_cmbScheme.SelectedItem == null) _cmbScheme.SelectedIndex = 0;
        }

        private void Save()
        {
            var c = _plugin.Config;
            c.RefreshSeconds = ParseInt(_txtRefresh.Text, 10, 5, 120);
            c.PageSize = ParseInt(_txtPageSize.Text, 50, 10, 50);
            c.ShowAvatar = _chkAvatar.IsChecked == true;
            c.PauseOnFullscreen = _chkPauseFullscreen.IsChecked == true;

            // 窗口整体透明度已弃用（会让文字变淡），恒为 1
            c.Opacity = 1.0;
            c.BackgroundOpacity = Math.Clamp(_slBgOpacity.Value / 100.0, 0.0, 1.0);

            // 配色方案：这条控制「房间观众」面板的配色
            if (_cmbScheme.SelectedItem is ComboBoxItem sel && sel.Tag is string tag)
                c.ColorScheme = tag;

            _plugin.SaveConfig();

            // 按新配置重建已打开的面板
            _plugin.RefreshOpenPanel();

            // 保存成功后直接关掉设置窗。
            // 不弹 MessageBox —— 那会打断操作，还要多点一次「确定」。
            try
            {
                var w = Window.GetWindow(this);
                if (w != null && w.Title != "LiveHelper")
                    w.Close();
            }
            catch { }
        }

        /// <summary>
        /// 实时预览。
        ///
        /// 设置窗现在是非模态的，可以和面板同时显示 ——
        /// 所以这里直接把值同步到面板，拖滑块就能看到实时效果。
        /// 不写盘（写盘交给保存按钮），避免拖动时疯狂 IO。
        /// </summary>
        private void LivePreview()
        {
            try
            {
                var c = _plugin.Config;

                // 只同步「背景不透明度」到面板（预览用，不落盘）
                c.BackgroundOpacity = Math.Clamp(_slBgOpacity.Value / 100.0, 0.0, 1.0);

                // 注意：不动 c.ColorScheme。
                // 那个下拉框只管设置窗口自己的深浅，与面板无关。

                _plugin.RefreshOpenPanel();
            }
            catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>
        /// 按当前选择重刷「这个设置窗口自己的」配色。
        ///
        /// ⚠ 只影响本窗口，不动主面板、不动主程序。
        ///   用户在这里选深色，只是让这个设置窗变深色而已。
        /// </summary>
        /// <summary>
        /// 把「配色方案」下拉框的选择应用到「房间观众」面板。
        ///
        /// ⚠ 这个选项是给面板用的，不是给设置窗用的。
        ///   设置窗永远跟随主程序主题，不受这里影响。
        /// </summary>
        private void ApplyPanelScheme()
        {
            try
            {
                string tag = "auto";
                if (_cmbScheme?.SelectedItem is ComboBoxItem sel && sel.Tag is string t)
                    tag = t;

                // 写进配置（这条确实属于面板的配置）
                _plugin.Config.ColorScheme = tag;

                // 立刻按新配色重建面板
                _plugin.RefreshOpenPanel();
            }
            catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>递归把所有已知控件的颜色刷新一遍</summary>
        private void ApplyColorsRecursive(DependencyObject root)
        {
            if (root == null) return;

            int n = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < n; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);

                switch (child)
                {
                    case TextBlock tb:
                        tb.Foreground = new SolidColorBrush(_pal.Text);
                        break;
                    case CheckBox cb:
                        cb.Foreground = new SolidColorBrush(_pal.Text);
                        if (cb.Content is TextBlock cbt)
                            cbt.Foreground = new SolidColorBrush(_pal.Text);
                        break;
                    case TextBox tx:
                        tx.Background = _pal.BgAltBrush;
                        tx.Foreground = _pal.TextBrush;
                        tx.BorderBrush = _pal.BorderBrush;
                        tx.CaretBrush = _pal.TextBrush;
                        break;
                    case ComboBox cbb:
                        cbb.Background = _pal.BgAltBrush;
                        cbb.Foreground = _pal.TextBrush;
                        cbb.BorderBrush = _pal.BorderBrush;
                        break;
                    case Border bd:
                        // 只改有填充的卡片，不动没设背景的容器
                        if (bd.Background != null)
                        {
                            var c = (bd.Background as SolidColorBrush)?.Color;
                            if (c.HasValue && c.Value.A > 0)
                                bd.Background = new SolidColorBrush(_pal.BgAlt);
                        }
                        break;
                }

                ApplyColorsRecursive(child);
            }
        }

        private static int ParseInt(string s, int def, int min, int max)
        {
            if (!int.TryParse(s?.Trim(), out int v)) return def;
            return Math.Max(min, Math.Min(max, v));
        }

        /// <summary>
        /// 加一行「标签 + 滑条 + 当前值」。
        /// 滑动时实时更新右边数字，松手才写配置（Precise 意思是没有刻度吸附）。
        /// </summary>
        private Slider AddSliderRow(StackPanel root, string label, double min, double max,
            double def, out TextBlock valueLabel)
        {
            // 标题行：标签 + 数值
            var head = new Grid { Margin = new Thickness(0, 6, 0, 2) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            head.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 13,
                Foreground = Comm("TextBrush")
            });

            valueLabel = new TextBlock
            {
                Text = ((int)def) + "%",
                FontSize = 12,
                Foreground = Comm("SubTextBrush"),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            Grid.SetColumn(valueLabel, 1);
            head.Children.Add(valueLabel);

            root.Children.Add(head);

            // 用局部变量接住，lambda 里不能直接用 out 参数
            var lbl = valueLabel;

            var sl = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = def,
                SmallChange = 1,
                LargeChange = 10,
                IsSnapToTickEnabled = false,
                TickFrequency = 1,
                Margin = new Thickness(0, 0, 0, 2),
                // 滑条轨道用系统色，深色主题下是刺眼的白条
                Foreground = _pal.AccentBrush
            };

            // 拖动时实时生效：更新数字 + 立刻把新值打到面板上。
            // 不用等点保存，拖的时候就能看到效果。
            sl.ValueChanged += (s, e) =>
            {
                if (lbl != null)
                    lbl.Text = ((int)Math.Round(e.NewValue)) + "%";

                // 只预览，不写盘（写盘留给保存按钮，避免拖动时疯狂写文件）
                LivePreview();
            };

            root.Children.Add(sl);
            return sl;
        }

        private TextBox AddNumberRow(StackPanel root, string label, string def)
        {
            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 4, 0, 4)
            };
            row.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Comm("TextBrush")
            });

            var tb = new TextBox
            {
                Width = 90,
                MinHeight = 32,
                FontSize = 13,
                Text = def,
                VerticalContentAlignment = VerticalAlignment.Center,
                // 深色主题下白底输入框太刺眼，跟着配色走
                Background = _pal.BgAltBrush,
                Foreground = _pal.TextBrush,
                BorderBrush = _pal.BorderBrush,
                CaretBrush = _pal.TextBrush
            };
            row.Children.Add(tb);
            root.Children.Add(row);
            return tb;
        }

        private TextBlock Header(string text) => new TextBlock
        {
            Text = text,
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 6, 0, 8),
            Foreground = Comm("TextBrush")
        };

        /// <summary>
        /// 建一个复选框。
        ///
        /// ⚠ CheckBox 的 Content 是普通字符串时，WPF 会用系统默认色画文字，
        ///   不跟 Foreground 走 —— 深色背景上就变成一片看不见的黑字。
        ///   所以这里把 Content 包成 TextBlock，颜色才能真正受控。
        /// </summary>
        private CheckBox MakeCheck(string text)
        {
            var cb = new CheckBox
            {
                FontSize = 13,
                Foreground = Comm("TextBrush"),
                Content = new TextBlock
                {
                    Text = text,
                    FontSize = 13,
                    Foreground = Comm("TextBrush")
                }
            };
            return cb;
        }

        private Brush Comm(string key)
        {
            // ⚠ 必须用插件自己的配色，不能用 TryFindResource 拿主程序主题色。
            //   主程序是浅色主题 → 文字取到深色，
            //   而设置窗背景是插件配色的深色 → 深底黑字，完全看不清。
            //   （用户截图里就是这个 bug）

            var p = _pal ?? Palette.Fallback();

            return key switch
            {
                "BgBrush" => p.BgBrush,
                "PanelBgBrush" => p.BgBrush,
                "TextBrush" => p.TextBrush,
                "SubTextBrush" => p.SubTextBrush,
                "AccentBrush" => p.AccentBrush,
                "BorderBrush" => p.BorderBrush,
                _ => p.TextBrush
            };
        }

        /// <summary>
        /// 设置页的配色。
        ///
        /// ⚠ 和面板的关键区别：设置窗**背景是不透明的**（实色 _pal.Bg），
        ///   所以这里**不能**套用面板那套「背景透明就反转文字」的逻辑。
        ///   套了就会变成：深色背景 + 反转后的深色字 = 看不见。
        ///
        /// <summary>
        /// 本设置页使用的配色（永远跟随主程序主题）。
        /// </summary>
        private Palette _pal;
    }
}

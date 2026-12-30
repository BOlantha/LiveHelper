using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DanmakuTts.Tts;

namespace DanmakuTts
{
    /// <summary>
    /// 弹幕朗读设置界面（纯代码构建，避免 XAML 依赖）
    /// </summary>
    public sealed class TtsSettingsView : UserControl
    {
        private readonly TtsPlugin _plugin;
        private readonly TtsConfig _cfg;

        private ComboBox _engineBox;
        private ComboBox _voiceBox;
        private Slider _volume;
        private Slider _speed;
        private TextBlock _engineHint;

        private CheckBox _chkEnabled, _chkDanmaku, _chkGift, _chkGuard, _chkSC, _chkEnter, _chkConnect, _chkFallback;

        private TextBox _tplDanmaku, _tplGift, _tplGuard, _tplSC, _tplEnter, _tplConnect;

        private TextBox _minLen, _maxLen, _chance, _enterCd, _enterMinGap, _maxQueue, _giftComboMs;
        private TextBox _blockUsers, _blockKeywords;

        private TextBox _testText;
        private TextBlock _status;

        public TtsSettingsView(TtsPlugin plugin)
        {
            _plugin = plugin;
            _cfg = plugin.Config;

            Background = Brushes.Transparent;
            Build();
            LoadValues();
        }

        // ── 构建界面 ────────────────────────
        private void Build()
        {
            var root = new StackPanel { MaxWidth = 620 };

            Content = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Padding = LiveHelper.PluginApi.PanelAppearance.PagePadding,
                Content = root
            };

            var topCard = new StackPanel();
            BuildMasterSwitch(topCard);
            BuildVoiceSection(topCard);
            root.Children.Add(LiveHelper.PluginApi.PanelAppearance.CreateSettingsCard(topCard));

            var contentCard = new StackPanel();
            BuildContentSection(contentCard);
            root.Children.Add(LiveHelper.PluginApi.PanelAppearance.CreateSettingsCard(contentCard));

            var filterCard = new StackPanel();
            BuildFilterSection(filterCard);
            root.Children.Add(LiveHelper.PluginApi.PanelAppearance.CreateSettingsCard(filterCard));

            var testCard = new StackPanel();
            BuildTestSection(testCard);
            root.Children.Add(LiveHelper.PluginApi.PanelAppearance.CreateSettingsCard(testCard));

            BuildSaveSection(root);
        }

        /// <summary>总开关</summary>
        private void BuildMasterSwitch(StackPanel root)
        {
            _chkEnabled = new CheckBox
            {
                Content = "启用弹幕朗读",
                IsChecked = _cfg.Enabled,
                Margin = new Thickness(0, 0, 0, 4)
            };
            _chkEnabled.Checked += (s, e) => _cfg.Enabled = true;
            _chkEnabled.Unchecked += (s, e) => _cfg.Enabled = false;
            root.Children.Add(_chkEnabled);
        }

        /// <summary>语音：引擎和音色选择</summary>
        private void BuildVoiceSection(StackPanel root)
        {
            // ── 语音 ──
            root.Children.Add(Header("语音"));

            _engineBox = new ComboBox { MinHeight = 34, Margin = new Thickness(0, 0, 0, 6) };
            foreach (var e in _plugin.Engines)
            {
                _engineBox.Items.Add(new ComboItem
                {
                    Display = e.IsAvailable ? e.Name : $"{e.Name}（不可用）",
                    Value = e.Id,
                    Enabled = e.IsAvailable
                });
            }
            _engineBox.SelectionChanged += (s, e) => RebuildVoices();
            root.Children.Add(Label("语音来源"));
            root.Children.Add(_engineBox);

            _engineHint = new TextBlock
            {
                FontSize = 11,
                Foreground = SubText(),
                Margin = new Thickness(0, 0, 0, 12),
                TextWrapping = TextWrapping.Wrap
            };
            root.Children.Add(_engineHint);

            _chkFallback = new CheckBox
            {
                Content = "在线语音失败时用 Windows 系统语音兜底（音质较差，关闭则跳过该条）",
                IsChecked = _cfg.FallbackToLocal,
                Margin = new Thickness(0, 0, 0, 12)
            };
            root.Children.Add(_chkFallback);

            _voiceBox = new ComboBox { MinHeight = 34, Margin = new Thickness(0, 0, 0, 12) };
            root.Children.Add(Label("音色"));
            root.Children.Add(_voiceBox);

            _volume = AddSlider(root, "音量", 0, 100, 1);
            _volume.ValueChanged += (s, e) =>
            {
                // 拖动立即生效
                _cfg.Volume = (int)_volume.Value;
                _plugin.ApplyVolume();
            };

            _speed = AddSlider(root, "语速", -50, 50, 5);
        }

        /// <summary>念哪些消息类型</summary>
        private void BuildContentSection(StackPanel root)
        {
            // ── 念什么 ──
            root.Children.Add(Header("念什么"));
            var checks = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            _chkDanmaku = MakeCheck("弹幕");
            _chkGift = MakeCheck("礼物");
            _chkGuard = MakeCheck("上舰");
            _chkSC = MakeCheck("醒目留言");
            _chkEnter = MakeCheck("进房");
            _chkConnect = MakeCheck("连接成功");
            foreach (var c in new[] { _chkDanmaku, _chkGift, _chkGuard, _chkSC, _chkEnter, _chkConnect })
            {
                c.Margin = new Thickness(0, 0, 14, 0);
                checks.Children.Add(c);
            }
            root.Children.Add(checks);

            _tplDanmaku = AddTemplate(root, "弹幕模板", "$USER 说: $DM");
            _tplGift = AddTemplate(root, "礼物模板", "感谢 $USER 送的 $GIFT ×$NUM");
            _tplGuard = AddTemplate(root, "上舰模板", "感谢 $USER 上舰 $GUARD");
            _tplSC = AddTemplate(root, "醒目留言模板", "$USER 醒目留言 $PRICE 元: $DM");
            _tplEnter = AddTemplate(root, "进房模板", "欢迎 $USER 进入直播间");
            _tplConnect = AddTemplate(root, "连接成功模板", "已成功连接至房间 $ROOM");

            root.Children.Add(new TextBlock
            {
                Text = "可用变量：$USER 用户名  $DM 内容  $GIFT 礼物名  $NUM 数量  $GUARD 舰队等级  $PRICE 金额  $ROOM 房间号",
                FontSize = 11, Foreground = SubText(), TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 16)
            });

        }

        /// <summary>过滤规则：最小字数、忽略词等</summary>
        private void BuildFilterSection(StackPanel root)
        {
            // ── 过滤 ──
            root.Children.Add(Header("过滤"));

            var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            for (int i = 0; i < 5; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _minLen = AddGridText(grid, 0, "最短字数", "0");
            _maxLen = AddGridText(grid, 1, "最长字数", "50");
            _chance = AddGridText(grid, 2, "朗读概率%", "100");
            _enterCd = AddGridText(grid, 3, "进房冷却秒", "0");
            _maxQueue = AddGridText(grid, 4, "队列上限（仅弹幕）", "10");
            root.Children.Add(grid);

            // 进房播报全局节流 + 同人礼物连击合并窗口
            var grid2 = new Grid { Margin = new Thickness(0, 0, 0, 4) };
            for (int i = 0; i < 2; i++)
                grid2.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _enterMinGap = AddGridText(grid2, 0, "进房最小间隔秒", "0");
            _giftComboMs = AddGridText(grid2, 1, "礼物连击合并窗口（毫秒，0=不合并）", "2500");
            root.Children.Add(grid2);

            root.Children.Add(new TextBlock
            {
                Text = "进房冷却：同一个人再次进房要隔多少秒才念。\n" +
                       "进房最小间隔：任意两人之间至少隔多少秒。\n" +
                       "两个都填 0 就是来一个念一个；嫌吵可以调大。\n\n" +
                       "队列上限只算弹幕：礼物、上舰、醒目留言不计入，" +
                       "而且永远优先朗读。",
                FontSize = 11,
                Foreground = SubText(),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            });

            _blockUsers = AddTemplate(root, "用户名黑名单（换行分隔）", "");
            _blockUsers.AcceptsReturn = true;
            _blockUsers.Height = 56;

            _blockKeywords = AddTemplate(root, "关键词黑名单（换行分隔）", "");
            _blockKeywords.AcceptsReturn = true;
            _blockKeywords.Height = 56;
        }

        /// <summary>试听：输入一段文字试读</summary>
        private void BuildTestSection(StackPanel root)
        {
            // ── 测试 ──
            root.Children.Add(Header("测试"));
            var testRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            testRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            testRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            testRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _testText = new TextBox
            {
                Text = "这是一条测试弹幕，主播你好",
                MinHeight = 34,
                Margin = new Thickness(0, 0, 8, 0)
            };
            Grid.SetColumn(_testText, 0);
            testRow.Children.Add(_testText);

            var btnTest = new Button
            {
                Content = "试听",
                Height = 34,
                Padding = new Thickness(16, 0, 16, 0),
                Margin = new Thickness(0, 0, 8, 0),
                Style = StyleOf("PrimaryButton")
            };
            btnTest.Click += async (s, e) =>
            {
                SaveValues();
                _status.Text = "正在合成…";
                await _plugin.TestSpeakAsync(_testText.Text);
                _status.Text = "已加入播放队列";
            };
            Grid.SetColumn(btnTest, 1);
            testRow.Children.Add(btnTest);

            var btnSkip = new Button
            {
                Content = "跳过并清空队列",
                Height = 34,
                Padding = new Thickness(12, 0, 12, 0),
                Style = StyleOf("GhostButton"),
                ToolTip = "立刻打断当前正在朗读的语音，并清空排队中的弹幕"
            };
            btnSkip.Click += (s, e) =>
            {
                int n = _plugin.SkipAndClearQueue();
                _status.Text = n > 0 ? $"已打断当前语音并清空 {n} 条队列" : "已停止当前语音";
            };
            Grid.SetColumn(btnSkip, 2);
            testRow.Children.Add(btnSkip);
            root.Children.Add(testRow);

            _status = new TextBlock
            {
                FontSize = 12,
                Foreground = SubText(),
                Margin = new Thickness(0, 4, 0, 16)
            };
            root.Children.Add(_status);
        }

        /// <summary>保存按钮</summary>
        private void BuildSaveSection(StackPanel root)
        {
            // ── 保存 ──
            var saveRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
            var btnSave = new Button
            {
                Content = "保存设置",
                Height = 36,
                Padding = new Thickness(22, 0, 22, 0),
                Style = StyleOf("PrimaryButton")
            };
            btnSave.Click += (s, e) =>
            {
                SaveValues();
                _plugin.SaveConfig();
                _status.Text = "设置已保存";
            };
            saveRow.Children.Add(btnSave);
            root.Children.Add(saveRow);
        }

        // ── 加载/保存值 ─────────────────────

        private void LoadValues()
        {
            // 引擎
            var cur = _engineBox.Items.Cast<ComboItem>().FirstOrDefault(i => i.Value == _cfg.EngineId);
            _engineBox.SelectedItem = cur ?? _engineBox.Items.Cast<ComboItem>().FirstOrDefault(i => i.Enabled);

            _volume.Value = _cfg.Volume;
            _speed.Value = _cfg.Speed;

            _chkDanmaku.IsChecked = _cfg.ReadDanmaku;
            _chkGift.IsChecked = _cfg.ReadGift;
            _chkGuard.IsChecked = _cfg.ReadGuard;
            _chkSC.IsChecked = _cfg.ReadSuperChat;
            _chkEnter.IsChecked = _cfg.ReadEnter;
            _chkConnect.IsChecked = _cfg.AnnounceConnect;
            _chkFallback.IsChecked = _cfg.FallbackToLocal;
            _tplDanmaku.Text = _cfg.TemplateDanmaku;
            _tplGift.Text = _cfg.TemplateGift;
            _tplGuard.Text = _cfg.TemplateGuard;
            _tplSC.Text = _cfg.TemplateSuperChat;
            _tplEnter.Text = _cfg.TemplateEnter;
            _tplConnect.Text = _cfg.TemplateConnect;

            _minLen.Text = _cfg.MinLength.ToString();
            _maxLen.Text = _cfg.MaxLength.ToString();
            _chance.Text = _cfg.ReadChance.ToString();
            _enterCd.Text = _cfg.EnterCooldown.ToString();
            _enterMinGap.Text = _cfg.EnterMinInterval.ToString();
            _giftComboMs.Text = _cfg.GiftComboWindowMs.ToString();
            _maxQueue.Text = _cfg.MaxQueue.ToString();

            _blockUsers.Text = _cfg.BlockUsers;
            _blockKeywords.Text = _cfg.BlockKeywords;
        }

        private void SaveValues()
        {
            var sel = _engineBox.SelectedItem as ComboItem;
            if (sel != null) _cfg.EngineId = sel.Value;

            var voice = _voiceBox.SelectedItem as TtsVoice;
            if (voice != null) _cfg.VoiceId = voice.Id;

            _cfg.Volume = (int)_volume.Value;
            _cfg.Speed = (int)_speed.Value;

            _cfg.ReadDanmaku = _chkDanmaku.IsChecked == true;
            _cfg.ReadGift = _chkGift.IsChecked == true;
            _cfg.ReadGuard = _chkGuard.IsChecked == true;
            _cfg.ReadSuperChat = _chkSC.IsChecked == true;
            _cfg.ReadEnter = _chkEnter.IsChecked == true;
            _cfg.AnnounceConnect = _chkConnect.IsChecked == true;
            _cfg.FallbackToLocal = _chkFallback.IsChecked == true;
            _cfg.TemplateDanmaku = _tplDanmaku.Text;
            _cfg.TemplateGift = _tplGift.Text;
            _cfg.TemplateGuard = _tplGuard.Text;
            _cfg.TemplateSuperChat = _tplSC.Text;
            _cfg.TemplateEnter = _tplEnter.Text;
            _cfg.TemplateConnect = _tplConnect.Text;

            _cfg.MinLength = ParseInt(_minLen.Text, 0, 0, 999);
            _cfg.MaxLength = ParseInt(_maxLen.Text, 50, 1, 999);
            _cfg.ReadChance = ParseInt(_chance.Text, 100, 0, 100);
            _cfg.EnterCooldown = ParseInt(_enterCd.Text, 0, 0, 600);
            _cfg.EnterMinInterval = ParseInt(_enterMinGap.Text, 0, 0, 600);
            _cfg.GiftComboWindowMs = ParseInt(_giftComboMs.Text, 2500, 0, 15000);
            _cfg.MaxQueue = ParseInt(_maxQueue.Text, 10, 1, 50);

            _cfg.BlockUsers = _blockUsers.Text;
            _cfg.BlockKeywords = _blockKeywords.Text;
        }

        private void RebuildVoices()
        {
            _voiceBox.Items.Clear();
            var sel = _engineBox.SelectedItem as ComboItem;
            if (sel == null) return;

            var engine = _plugin.Engines.FirstOrDefault(e => e.Id == sel.Value);
            if (engine == null) return;

            if (!engine.IsAvailable)
            {
                _engineHint.Text = "不可用：" + engine.UnavailableReason;
                return;
            }

            var voices = engine.GetVoices();
            foreach (var v in voices) _voiceBox.Items.Add(v);

            var match = voices.FirstOrDefault(v => v.Id == _cfg.VoiceId);
            _voiceBox.SelectedItem = match ?? voices.FirstOrDefault();

            _engineHint.Text = sel.Value switch
            {
                "edge-tts" => "微软 Edge 免费神经语音（晓晓/云希/晓伊等），真人级自然度，无需 API Key。\n" +
                              "若偶发断连，将自动回退到百度免费在线语音。",
                "sapi" => "使用系统已安装的语音包，完全离线。\n" +
                          "需要系统装了中文语音包，否则不可用。",
                _ => "百度翻译免费接口，中文发音稳定，无需密钥。\n" +
                     "断网或接口暂时不可用时可选择是否用本地语音兜底。"
            };
        }

        // ── 小工具 ──────────────────────────

        private static Style StyleOf(string key)
            => Application.Current.TryFindResource(key) as Style;

        private static Brush SubText()
            => (Brush)Application.Current.TryFindResource("SubTextBrush") ?? Brushes.Gray;

        private static TextBlock Header(string text) => new TextBlock
        {
            Text = text,
            FontSize = 14.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 0, 0, 12)
        };

        private static TextBlock Label(string text) => new TextBlock
        {
            Text = text,
            FontSize = 12,
            Foreground = SubText(),
            Margin = new Thickness(0, 0, 0, 5)
        };

        private static Border Section(UIElement content) => new Border
        {
            Child = content,
            Padding = new Thickness(0)
        };

        private static CheckBox MakeCheck(string text) => new CheckBox
        {
            Content = text,
            VerticalContentAlignment = VerticalAlignment.Center
        };

        private Slider AddSlider(Panel parent, string title, int min, int max, int step)
        {
            parent.Children.Add(Label(title));
            var row = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                TickFrequency = step,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center
            };
            var value = new TextBlock
            {
                Width = 48,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };

            slider.ValueChanged += (s, e) => value.Text = ((int)slider.Value).ToString();
            value.Text = ((int)slider.Value).ToString();

            Grid.SetColumn(slider, 0);
            Grid.SetColumn(value, 1);
            row.Children.Add(slider);
            row.Children.Add(value);
            parent.Children.Add(row);
            return slider;
        }

        private TextBox AddTemplate(Panel parent, string title, string placeholder)
        {
            parent.Children.Add(Label(title));
            var tb = new TextBox
            {
                MinHeight = 34,
                Margin = new Thickness(0, 0, 0, 10),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            parent.Children.Add(tb);
            return tb;
        }

        private TextBox AddGridText(Grid grid, int col, string title, string def)
        {
            var stack = new StackPanel { Margin = new Thickness(0, 0, col < 4 ? 8 : 0, 0) };
            stack.Children.Add(Label(title));

            var tb = new TextBox
            {
                Text = def,
                MinHeight = 34,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            stack.Children.Add(tb);

            Grid.SetColumn(stack, col);
            grid.Children.Add(stack);
            return tb;
        }

        private static int ParseInt(string s, int def, int min, int max)
        {
            if (!int.TryParse(s?.Trim(), out int v)) return def;
            return Math.Clamp(v, min, max);
        }

        private sealed class ComboItem
        {
            public string Display { get; set; }
            public string Value { get; set; }
            public bool Enabled { get; set; }

            public override string ToString() => Display ?? "";
        }
    }

    internal static class FluentExt
    {
        public static T Also<T>(this T self, Action<T> action)
        {
            action(self);
            return self;
        }
    }
}

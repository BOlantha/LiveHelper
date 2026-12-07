using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using LiveHelper.PluginApi;

namespace LivePanel
{
    /// <summary>
    /// 直播互动面板：上面弹幕流，下面输入框 + 发送按钮。
    /// </summary>
    public sealed class LivePanelView : UserControl, IPluginPanel, IPluginWindowStyle,
        IEmbeddablePanel
    {
        /// <summary>
        /// 是否被嵌入主程序（弹幕页右侧）。
        ///
        /// 嵌入模式下砍掉这些：
        ///   - 标题栏（主窗口已经有标题了）
        ///   - 输入框和发送按钮（只看弹幕）
        ///   - 拖动窗口
        /// </summary>
        private bool _embedded;

        /// <summary>标题栏（嵌入时隐藏）</summary>
        private FrameworkElement _titleBar;

        /// <summary>底部输入区（嵌入时隐藏）</summary>
        private StackPanel _bottomBar;

        public void SetEmbeddedMode(bool embedded)
        {
            _embedded = embedded;

            if (_titleBar != null)
                _titleBar.Visibility = embedded ? Visibility.Collapsed : Visibility.Visible;

            // 发送区整个藏掉 —— 嵌入只是用来看弹幕
            if (_bottomBar != null)
                _bottomBar.Visibility = embedded ? Visibility.Collapsed : Visibility.Visible;

            // 嵌入时去掉自己的窗口外观（主程序提供底板）
            ApplyBackgroundOpacity();

            _ctx?.Log(embedded
                ? "直播互动：进入嵌入模式（隐藏标题栏和发送框）"
                : "直播互动：退出嵌入模式");
        }

        /// <summary>
        /// 按最新配置刷新界面（设置里点保存时调用）。
        /// </summary>
        public void ApplyConfig()
        {
            try
            {
                // 重新算配色（用户可能在设置里换了方案）
                _pal = ChoosePalette();

                _ctx?.Log($"[ApplyConfig] 配色={(_plugin.Config.ColorScheme ?? "auto")} " +
                          $"背景=#{_pal.Bg.R:X2}{_pal.Bg.G:X2}{_pal.Bg.B:X2} " +
                          $"文字=#{_pal.Text.R:X2}{_pal.Text.G:X2}{_pal.Text.B:X2} " +
                          $"嵌入={_embedded}");

                ApplyBackgroundOpacity();
                RebuildColors();

                if (_list != null)
                    _list.ItemTemplate = BuildLineTemplate();

                _ctx?.Log("直播互动面板已按新配置刷新");
            }
            catch (Exception ex)
            {
                _ctx?.LogError("刷新配置失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 输入框模板：固定 6px 圆角。
        ///
        /// 焦点态只改边框颜色，不换模板 —— 圆角始终存在。
        /// </summary>
        private static ControlTemplate BuildInputTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.SnapsToDevicePixelsProperty, true);
            border.SetValue(Border.BackgroundProperty,
                new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.BorderBrushProperty,
                new TemplateBindingExtension(Control.BorderBrushProperty));
            border.SetValue(Border.BorderThicknessProperty,
                new TemplateBindingExtension(Control.BorderThicknessProperty));

            var sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(ScrollViewer.FocusableProperty, false);
            sv.SetValue(ScrollViewer.VerticalAlignmentProperty, VerticalAlignment.Center);
            sv.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,
                ScrollBarVisibility.Hidden);
            sv.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,
                ScrollBarVisibility.Hidden);
            sv.SetValue(FrameworkElement.MarginProperty,
                new TemplateBindingExtension(Control.PaddingProperty));

            border.AppendChild(sv);

            var tpl = new ControlTemplate(typeof(TextBox));
            tpl.VisualTree = border;

            // 焦点变色交给 GotFocus/LostFocus 事件处理（见调用处），
            // 模板里不再放 Trigger —— 两处都改容易互相覆盖。

            return tpl;
        }

        /// <summary>
        /// 把当前配色重新刷到所有已有控件上。
        ///
        /// 控件的颜色是创建时设的，不重建就永远是旧颜色。
        /// </summary>
        private void RebuildColors()
        {
            try
            {
                // 标题
                if (_titleText != null)
                    _titleText.Foreground = _pal.TextBrush;

                // 标题栏按钮
                foreach (var b in _titleButtons)
                {
                    if (b?.Content is TextBlock tb)
                        tb.Foreground = _pal.TextBrush;
                }

                // 输入框
                if (_input != null)
                {
                    // 只换文字色；底色和描边是固定的，不跟背景透明度走
                    _input.Background = new SolidColorBrush(InputBoxBg());
                    _input.Foreground = _pal.TextBrush;
                    // 有焦点时保持蓝色描边，别被重刷盖掉
                    _input.BorderBrush = _input.IsFocused
                        ? new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0xAE, 0xEC))
                        : new SolidColorBrush(InputBoxBorder());
                    _input.CaretBrush = _pal.TextBrush;
                }

                if (_inputPlaceholder != null)
                    _inputPlaceholder.Foreground = new SolidColorBrush(InputBoxPlaceholder());

                // 提示文字
                if (_hintLabel != null)
                    _hintLabel.Foreground = _pal.SubTextBrush;

                // 列表
                if (_list != null)
                    _list.Foreground = _pal.TextBrush;

                // 空提示
                if (_emptyHint != null)
                    _emptyHint.Foreground = _pal.SubTextBrush;

                // 外框（只在非嵌入模式）
                if (_frame != null && !_embedded)
                {
                    // ⚠ 边框要带当前透明度，否则改配色后会把用户调的透明度覆盖掉
                    double alpha = Math.Clamp(_plugin.Config.BackgroundOpacity, 0.0, 1.0);
                    _frame.BorderThickness = alpha > 0.02 ? new Thickness(1) : new Thickness(0);
                    _frame.BorderBrush = alpha > 0.02
                        ? new SolidColorBrush(LiveHelper.PluginApi.PluginPalette.WithAlpha(_pal.Border, alpha))
                        : Brushes.Transparent;
                }
            }
            catch (Exception ex)
            {
                _ctx?.LogError("重建颜色失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 按配置应用背景不透明度。
        ///
        /// ⚠ 只动背景，不动 Window.Opacity ——
        ///   后者会把文字、头像一起变淡，深色底上直接糊成一团。
        ///
        ///   嵌入模式下背景交给主程序，自己保持全透明。
        /// </summary>
        /// <summary>
        /// 背景最少要多不透明，才能让文字看清。
        ///
        /// 深色底 + 白字需要 80%（12% 时叠在浅色桌面上是浅灰，白字看不见）
        /// 浅色底 + 黑字需要 55%。
        /// </summary>
        private double MinReadableOpacity()
        {
            try { return _pal != null && _pal.IsDarkBg ? 0.80 : 0.55; }
            catch { return 0.80; }
        }

        /// <summary>
        /// 按配置选配色。
        ///
        /// ⚠ 嵌入模式跟随主程序（这时面板没有自己的底）；
        ///   独立窗口才用用户选的方案。
        /// </summary>
        // ── 输入框的固定配色 ──────────────────
        //
        // ⚠ 这三个颜色和面板背景透明度无关，永远固定。
        //
        //   面板可以拉到全透明，但输入框必须始终「看得见、点得到」：
        //   一块半透明底 + 一圈灰色描边 + 灰色占位文字。
        //   跟着面板一起淡的话，就是用户说的「大白框 / 大黑框」。

        /// <summary>输入框底色：深色配色用淡白，浅色配色用淡灰</summary>
        private Color InputBoxBg()
            => _pal != null && _pal.IsDarkBg
                ? Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF)    // 深色面板：18% 白
                : Color.FromArgb(0x18, 0x00, 0x00, 0x00);   // 浅色面板：9% 黑

        /// <summary>输入框描边：中性灰，深浅配色都能看清</summary>
        private Color InputBoxBorder()
            => _pal != null && _pal.IsDarkBg
                ? Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF)    // 深色面板：40% 白
                : Color.FromArgb(0x50, 0x00, 0x00, 0x00);   // 浅色面板：31% 黑

        /// <summary>占位文字颜色：比正文淡一档</summary>
        private Color InputBoxPlaceholder()
            => _pal != null && _pal.IsDarkBg
                ? Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF)
                : Color.FromArgb(0x77, 0x00, 0x00, 0x00);

        private LiveHelper.PluginApi.PluginPalette ChoosePalette()
        {
            if (_embedded)
                return LiveHelper.PluginApi.PluginPalette.FromHost(this);

            string scheme = "auto";
            try { scheme = _plugin.Config.ColorScheme ?? "auto"; }
            catch { }

            var pal = scheme == "light" ? LiveHelper.PluginApi.PluginPalette.LightTheme()
                    : scheme == "dark" ? LiveHelper.PluginApi.PluginPalette.DarkTheme()
                    : LiveHelper.PluginApi.PluginPalette.FromHost(this);

            // ⚠ 绝对不要在这里「强制」改配色。
            //
            //   之前加了「背景透明 < 15% 就强制 DarkTheme」，
            //   结果用户选「浅色（黑字白底）」时，面板实际显示成黑底白字 ——
            //   设置项和实际效果对不上，用户直接骂。
            //
            //   用户选什么就是什么。背景透明时的可读性靠描边解决，
            //   不靠篡改用户的配色选择。

            return pal;
        }

        private void ApplyBackgroundOpacity()
        {            if (_frame == null) return;
            try
            {
                if (_embedded)
                {
                    // 嵌进主程序时不画自己的底
                    _frame.Background = Brushes.Transparent;
                    _frame.BorderThickness = new Thickness(0);
                    _frame.CornerRadius = new CornerRadius(0);
                    _frame.Effect = null;
                    _frame.Margin = new Thickness(0);
                    return;
                }

                double bg = _plugin.Config.BackgroundOpacity;

                // 用户要 0% 就给 0%，不加保底
                double effective = Math.Clamp(bg, 0.0, 1.0);

                _frame.Background = new SolidColorBrush(
                    LiveHelper.PluginApi.PluginPalette.WithAlpha(_pal.Bg, effective));

                // ⚠ 边框要「宽度和颜色一起清」，只改一个不生效。
                //   BorderThickness=0 但 BorderBrush 还是深色时，
                //   WPF 仍可能画出边框 —— 用户看到的就是那个大黑圆角框。
                if (effective > 0.02)
                {
                    _frame.BorderThickness = new Thickness(1);
                    _frame.BorderBrush = new SolidColorBrush(
                        LiveHelper.PluginApi.PluginPalette.WithAlpha(_pal.Border, effective));
                }
                else
                {
                    _frame.BorderThickness = new Thickness(0);
                    _frame.BorderBrush = Brushes.Transparent;   // 颜色也必须清
                }

                // ⚠ 输入框不在这里处理。
                //   它的底色和描边是固定值（见 InputBoxBg / InputBoxBorder），
                //   不跟随面板透明度 —— 面板全透明时输入框仍要看得见。

                if (_list != null)
                    _list.Background = Brushes.Transparent;   // 列表本来就不铺底

                // 输入区容器（StackPanel）不设背景，用外框的底就够了
                if (_bottomBar != null)
                    _bottomBar.Background = Brushes.Transparent;
            }
            catch { }
        }
        // ── 窗口外观（和在线观众保持一致）──────────

        public string WindowTitle => "直播互动";

        // 尺寸：小一点，别碍事。
        //   宽度 300 是「能读完一句弹幕」的最小值，
        //   高度 380 约显示 10 条。
        //   嫌小可以自己拖大（最小 240）。
        public double WindowWidth => 300;
        public double WindowHeight => 380;

        // 允许缩到很小 —— 悬在直播画面上不挡视线
        public double WindowMinWidth => 240;
        public double WindowMinHeight => 200;

        /// <summary>用紧凑无边框样式，和在线观众面板统一</summary>
        public bool CompactChrome => true;

        public string WindowBackground => null;

        private readonly LivePanelPlugin _plugin;
        private readonly IPluginContext _ctx;

        private readonly ObservableCollection<PanelLine> _lines = new();
        private ListBox _list;

        /// <summary>列表为空时显示的提示</summary>
        private TextBlock _emptyHint;

        /// <summary>标题文字（换配色时要重刷颜色）</summary>
        private TextBlock _titleText;

        /// <summary>标题栏的图标按钮（换配色时要重刷）</summary>
        private readonly System.Collections.Generic.List<Button> _titleButtons = new();

        /// <summary>输入框占位提示（空的时候显示「请输入文字…」）</summary>
        private TextBlock _inputPlaceholder;

        /// <summary>内联提示的自动消失计时器</summary>
        private DispatcherTimer _hintTimer;

        private TextBox _input;
        private TextBlock _hintLabel;

        private DispatcherTimer _cooldownTimer;
        private bool _sending;

        // 限速参数（和主程序保持一致）
        private const int MinIntervalSeconds = 5;
        private const int MaxLength = 40;

        public LivePanelView(LivePanelPlugin plugin)
        {
            _plugin = plugin;
            _ctx = plugin.Context;

            // 配色要在建控件之前定下来（Brush() 依赖它）
            _pal = ChoosePalette();

            var shell = new Grid
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Margin = new Thickness(0)
            };

            var root = InitFrame();
            BuildDanmakuList(root);
            BuildInputArea(root);
            BuildHeaderAndTimers(root);

            _frame.Child = root;
            shell.Children.Add(_frame);
            Content = shell;
        }

        /// <summary>外框 + 根布局（三行：标题栏 / 弹幕 / 输入区）</summary>
        private Grid InitFrame()
        {
            _frame = new Border
            {
                CornerRadius = new CornerRadius(10),
                // ⚠ 构造时就要用「带透明度」的颜色，不能用 _pal.BgBrush（实色）。
                //   和在线观众保持一致：那边一开始就是 WithAlpha，所以透明度一直生效；
                //   这里原来是实色，靠后面 ApplyBackgroundOpacity 修正，
                //   但那个修正时机在窗口显示之前，WPF 有时不认 —— 表现就是「透明度不生效」。
                Background = new SolidColorBrush(
                    LiveHelper.PluginApi.PluginPalette.WithAlpha(
                        _pal.Bg, Math.Clamp(_plugin.Config.BackgroundOpacity, 0.0, 1.0))),
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Margin = new Thickness(3)     // 只留最小阴影空间
            };

            // 外圈极淡阴影，透明背景下能看出窗口边界
            _frame.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 12,
                ShadowDepth = 0,
                Opacity = _pal.IsDark ? 0.45 : 0.22,
                RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
            };

            var root = new Grid { Margin = new Thickness(2, 0, 2, 0) };
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 标题栏
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            return root;
        }

        /// <summary>弹幕流区域（含空提示）</summary>
        private void BuildDanmakuList(Grid root)
        {
            // ── 弹幕流 ──
            // 和在线观众一致：不额外套自己的边框/圆角，
            // 用外框 _frame 的那一层底，视觉上才是一套 UI。
            var listHost = new Grid { Margin = new Thickness(0, 0, 0, 8) };

            _list = new ListBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brush("TextBrush"),
                FontSize = 13
            };
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
            // ⚠ 弹幕列表永远不可交互（不管锁没锁）：
            //   不能选中、不能高亮，纯展示。只有三个按钮和输入框可操作。
            _list.IsHitTestVisible = false;
            _list.Focusable = false;

            // ⚠ 消息少时贴底显示（像聊天软件）。
            //   做法：让内部 StackPanel 底部对齐，而不是从顶部开始排。
            //   只设 VerticalContentAlignment 对 ListBox 无效 ——
            //   ItemsPanel 会被 ScrollViewer 撑满，必须改 ItemsPanel 本身。
            var ips = new ItemsPanelTemplate();
            var sp = new FrameworkElementFactory(typeof(StackPanel));
            sp.SetValue(StackPanel.VerticalAlignmentProperty, VerticalAlignment.Bottom);
            ips.VisualTree = sp;
            _list.ItemsPanel = ips;

            _list.ItemsSource = _lines;

            // 每行的透明度绑定到 PanelLine.Opacity，
            // 新消息从 0 淡入到 1（见 FadeIn）
            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(UIElement.OpacityProperty,
                new System.Windows.Data.Binding(nameof(PanelLine.Opacity))
                {
                    Mode = System.Windows.Data.BindingMode.OneWay
                }));
            _list.ItemContainerStyle = style;

            // 行模板：昵称彩色 + 内容普通色
            // 不显示时间戳 —— 小窗里太占地方
            _list.ItemTemplate = BuildLineTemplate();

            listHost.Children.Add(_list);

            // 空提示（盖在列表上）—— 和在线观众的写法一致
            _emptyHint = new TextBlock
            {
                Text = "还没有弹幕\n来消息后会出现在这里",
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brush("SubTextBrush"),
                Margin = new Thickness(20),
                TextWrapping = TextWrapping.Wrap
            };
            listHost.Children.Add(_emptyHint);

            Grid.SetRow(listHost, 1);
            root.Children.Add(listHost);
        }

        /// <summary>底部输入区：输入框 + 占位提示</summary>
        private void BuildInputArea(Grid root)
        {
            // ── 底部输入区 ──
            // 嵌入到主程序时整块隐藏（只看弹幕，不给发送）
            _bottomBar = new StackPanel();
            // 标记整块输入区「可交互」，主程序的点击穿透会跳过它 ——
            // 否则弹幕区的穿透逻辑会连带影响输入框。
            _bottomBar.Tag = "interactive";
            var bottom = _bottomBar;

            // 提示行
            _hintLabel = new TextBlock
            {
                FontSize = 11,
                Foreground = Brush("SubTextBrush"),
                Margin = new Thickness(0, 0, 0, 6),
                TextWrapping = TextWrapping.Wrap,
                // 没文字时完全收起，不占位置
                Visibility = Visibility.Collapsed
            };
            bottom.Children.Add(_hintLabel);

            var inputRow = new Grid();
            inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _input = new TextBox
            {
                MinHeight = 36,
                MaxHeight = 36,
                FontSize = 13,
                MaxLength = MaxLength,
                VerticalContentAlignment = VerticalAlignment.Center,
                // ⚠ 输入框不跟随背景透明度。
                //   面板透明时，输入框必须始终「看得见、摸得到」：
                //   固定半透明底 + 固定灰描边，和面板透明度脱钩。
                Background = new SolidColorBrush(InputBoxBg()),
                Foreground = _pal.TextBrush,
                BorderBrush = new SolidColorBrush(InputBoxBorder()),
                BorderThickness = new Thickness(1),
                CaretBrush = _pal.TextBrush,
                // 内边距小一点：文字离边框太远会显得空
                Padding = new Thickness(7, 0, 7, 0),
                ToolTip = "输入后按 Enter 发送（Shift+Enter 换行）"
            };

            // ⚠ 必须用自定义模板。
            //
            //   插件在独立的 AssemblyLoadContext 里加载，拿不到主程序的
            //   Styles.xaml —— 所以 TextBox 用的是 WPF 系统默认模板。
            //   系统模板在获得焦点时会换成另一套边框渲染，
            //   圆角直接消失（用户看到的就是「选中后变成直角」）。
            //
            //   这里自己给一个固定圆角 6px 的模板，焦点态只改边框颜色。
            _input.Template = BuildInputTemplate();

            // ⚠ 焦点变色用事件处理，不靠模板 Trigger。
            //
            //   模板里用 Trigger + Setter 改 BorderBrush 在某些情况下不生效
            //   （用户反馈「连蓝色都没了」）。直接在 GotFocus/LostFocus 里
            //   改属性最可靠，也不依赖模板结构。
            _input.GotFocus += (s, e) =>
                _input.BorderBrush = new SolidColorBrush(
                    Color.FromArgb(0xCC, 0x00, 0xAE, 0xEC));
            _input.LostFocus += (s, e) =>
                _input.BorderBrush = new SolidColorBrush(InputBoxBorder());

            _input.TextChanged += OnInputChanged;
            _input.KeyDown += OnInputKeyDown;
            Grid.SetColumn(_input, 0);
            inputRow.Children.Add(_input);

            // 占位提示（空的时候显示）
            _inputPlaceholder = new TextBlock
            {
                Text = "请输入文字…",
                FontSize = 13,
                Foreground = new SolidColorBrush(InputBoxPlaceholder()),
                VerticalAlignment = VerticalAlignment.Center,
                // 和输入框内边距对齐（边框 1px + padding 7px ≈ 8px）
                Margin = new Thickness(8, 0, 0, 0),
                IsHitTestVisible = false              // 不挡输入框点击
            };
            Grid.SetColumn(_inputPlaceholder, 0);
            inputRow.Children.Add(_inputPlaceholder);

            // ⚠ 去掉「0/40 计数」和「发送按钮」：
            //   输入框 + Enter 就够了，那两个控件白占地方。
            //   超长时用 ToolTip 和边框变色提示（见 OnInputChanged）。

            bottom.Children.Add(inputRow);
            Grid.SetRow(bottom, 2);
            // 底部输入区留内边距，不要贴窗口边缘
            bottom.Margin = new Thickness(0, 6, 0, 10);
            root.Children.Add(bottom);
        }

        /// <summary>标题栏 + 定时器 + 窗口生命周期</summary>
        private void BuildHeaderAndTimers(Grid root)
        {
            // ── 标题栏（自己画，和在线观众一致）──
            var titleBar = BuildTitleBar();
            _titleBar = titleBar;
            Grid.SetRow(titleBar, 0);
            root.Children.Add(titleBar);

            // 冷却倒计时
            _cooldownTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _cooldownTimer.Tick += (s, e) => UpdateSendState();
            _cooldownTimer.Start();

            // 窗口关闭后定时器会停，重新打开时要接着跑
            Loaded += (s, e) =>
            {
                if (!_cooldownTimer.IsEnabled) _cooldownTimer.Start();
                UpdateSendState();

                // 应用背景不透明度（窗口出来之后才有效）
                ApplyBackgroundOpacity();

                // 恢复上次的窗口位置和大小
                var w = Window.GetWindow(this);
                if (w != null && !_embedded)
                {
                    RestoreWindowGeometry(w);

                    // 恢复上次的锁定状态
                    _locked = _pinned;
                    ApplyLockState(w, _pinned);

                    // 之后只要移动/改大小就记下来
                    w.LocationChanged += (s2, e2) => SaveWindowGeometry(w);
                    w.SizeChanged += (s3, e3) => SaveWindowGeometry(w);
                }
            };

            Subscribe();
            UpdateSendState();
        }

        /// <summary>带圆角的外框（窗口无边框，圆角要自己画）</summary>
        private Border _frame;

        /// <summary>标题栏的三个按钮（锁定时除锁定键外全部禁用）</summary>
        private Button _pinBtn;
        private Button _settingsBtn;
        private Button _closeBtn;

        /// <summary>标题栏：标题 + 关闭按钮</summary>
        private FrameworkElement BuildTitleBar()
        {
            var bar = new Grid { Height = 42, Background = Brushes.Transparent };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            // ⚠ 按钮列必须自适应，不能写死。
            //   之前写 GridLength(74)，但三个按钮各 34px = 102px，
            //   装不下就把最左边的锁按钮挤出可视区了 ——
            //   这就是「按钮在但看不见」的真正原因。
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 拖动窗口（自己实现，不用 DragMove —— 那个会显示虚线预览框）
            bar.MouseLeftButtonDown += (s, e) => StartDrag(e);

            // 标题栏默认不可穿透（能拖），锁定后由 ApplyLockState 去掉标记
            bar.Tag = "interactive";

            var title = new TextBlock
            {
                Text = "直播互动",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                // 标题更贴左边（原来是 14）
                Margin = new Thickness(8, 0, 0, 0)
            };
            _titleText = title;
            Grid.SetColumn(title, 0);
            bar.Children.Add(title);

            var btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                // 更贴边但仍留一点间距（原来是 6）
                Margin = new Thickness(0, 0, 3, 0)
            };

            // 锁定：固定在最前 + 锁定当前位置（不能拖动）
            //
            // ✅ 完全照抄在线观众插件的实现（那边已验证可用）：
            //   图标用 Segoe MDL2 Assets 的单色锁图标
            //   \uE72E = 闭锁，\uE785 = 开锁
            _pinBtn = MakeIconButton("\uE785", "锁定面板（内容不可操作，防止误点）", (s, e) =>
            {
                _pinned = !_pinned;

                var w = Window.GetWindow(this);
                if (w != null) ApplyLockState(w, _pinned);

                ApplyPinStyle(_pinBtn, _pinned);

                _ctx?.Log(_pinned
                    ? "窗口已锁定：固定在最前，且不能拖动"
                    : "窗口已解锁：可以拖动，会被其他窗口盖住");
            }, "Segoe MDL2 Assets");

            ApplyPinStyle(_pinBtn, _pinned);
            btns.Children.Add(_pinBtn);

            // 设置
            _settingsBtn = MakeIconButton("\u2699", "设置", (s, e) =>
            {
                try
                {
                    if (_settingsWindow != null && _settingsWindow.IsVisible)
                    {
                        _settingsWindow.Activate();
                        return;
                    }

                    var panelWin = Window.GetWindow(this);

                    var host = new Window
                    {
                        Title = "直播互动 设置",
                        Width = 480,
                        Height = 620,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        // 设置窗跟随主程序主题（和设置页文字同一来源）
                        Background = LiveHelper.PluginApi.PluginPalette.FromHost(this).BgBrush,
                        Content = _plugin.CreateSettingsView() as UIElement
                    };

                    if (panelWin != null)
                    {
                        host.Left = panelWin.Left + panelWin.ActualWidth + 12;
                        host.Top = panelWin.Top;
                    }
                    else
                    {
                        host.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    }

                    _settingsWindow = host;
                    host.Closed += (s2, e2) => { _settingsWindow = null; };

                    // Win11 系统圆角，和主程序其它窗口一致
                    host.SourceInitialized += (s3, e3) =>
                    {
                        try
                        {
                            var h = new System.Windows.Interop.WindowInteropHelper(host).Handle;
                            if (h != IntPtr.Zero)
                            {
                                int pref = 2;   // DWMWCP_ROUND
                                DwmSetWindowAttribute(h, 33, ref pref, sizeof(int));
                            }
                        }
                        catch { }
                    };

                    host.Show();
                }
                catch (Exception ex)
                {
                    _ctx?.LogError("打开设置失败: " + ex.Message);
                }
            });
            btns.Children.Add(_settingsBtn);

            // 关闭
            _closeBtn = MakeIconButton("\u2715", "关闭", (s, e) =>
            {
                try { Window.GetWindow(this)?.Close(); } catch { }
            });
            btns.Children.Add(_closeBtn);

            Grid.SetColumn(btns, 1);
            bar.Children.Add(btns);

            return bar;
        }

        /// <summary>
        /// 拖动窗口（自己实现）。
        ///
        /// ⚠ 不用 Window.DragMove()：无边框窗口上会显示虚线预览框，
        ///   松开后才「跳」过去，手感很差。
        ///   这里用定时器轮询鼠标位置 + SetWindowPos，窗口实时跟手。
        /// </summary>
        private void StartDrag(System.Windows.Input.MouseButtonEventArgs e)
        {
            if (_embedded) return;   // 嵌入模式：不许拖主程序的窗口

            if (_locked) return;     // 锁定状态：不能拖

            try
            {
                var win = Window.GetWindow(this);
                if (win == null) return;

                var hwnd = new System.Windows.Interop.WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;
                if (!GetWindowRect(hwnd, out RECT wr)) return;

                _dragHwnd = hwnd;
                _dragStartMouse = win.PointToScreen(e.GetPosition(win));
                _dragStartL = wr.Left;
                _dragStartT = wr.Top;
                _dragging = true;

                // ⚠ 拖动期间关掉外框投影。
                //   分层窗口 + 12px 模糊，每帧重做一次高斯合成，
                //   会把 UI 线程打满 → 掉帧。
                //   松手后装回去。
                try { if (_frame != null) _frame.Effect = null; } catch { }

                // ⚠ 用 CompositionTarget.Rendering 替代 DispatcherTimer。
                //
                //   DispatcherTimer 是按时间间隔触发的，和 WPF 的实际渲染帧
                //   不同步 —— 有时候在帧之间改了窗口位置，下一次合成才显示出来，
                //   看起来就是「拖一下卡一下」。
                //
                //   CompositionTarget.Rendering 每渲染帧触发一次，
                //   正好在合成之前改位置，跟手程度明显更好。
                _dragTimer?.Stop();
                _dragFrameHandler = (s2, e2) =>
                {
                    if (!_dragging)
                    {
                        DetachDragFrameHandler();
                        return;
                    }

                    if (!GetCursorPos(out POINT pt))
                    {
                        _dragging = false;
                        DetachDragFrameHandler();
                        RestoreFrameShadow();
                        return;
                    }

                    // 左键松开 → 结束
                    if ((GetAsyncKeyState(VK_LBUTTON) & 0x8000) == 0)
                    {
                        _dragging = false;
                        DetachDragFrameHandler();
                        RestoreFrameShadow();
                        return;
                    }

                    int dx = pt.X - (int)Math.Round(_dragStartMouse.X);
                    int dy = pt.Y - (int)Math.Round(_dragStartMouse.Y);

                    SetWindowPos(_dragHwnd, IntPtr.Zero,
                        _dragStartL + dx, _dragStartT + dy, 0, 0,
                        SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                };

                System.Windows.Media.CompositionTarget.Rendering += _dragFrameHandler;
            }
            catch { }
        }

        [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr,
            ref int value, int size);

        /// <summary>拖动结束后把外框投影装回去（拖动时为了流畅被摘掉了）</summary>
        private void RestoreFrameShadow()
        {
            try
            {
                if (_frame == null || _embedded) return;

                _frame.Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12,
                    ShadowDepth = 0,
                    Opacity = _pal != null && _pal.IsDarkBg ? 0.45 : 0.22,
                    RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                };
            }
            catch { }
        }

        /// <summary>已打开的设置窗（非模态，只允许一个）</summary>
        private Window _settingsWindow;

        private DispatcherTimer _dragTimer;

        /// <summary>拖动用的逐帧回调（CompositionTarget.Rendering）</summary>
        private EventHandler _dragFrameHandler;

        /// <summary>解绑逐帧回调（必须解绑，否则会一直跑）</summary>
        private void DetachDragFrameHandler()
        {
            try
            {
                if (_dragFrameHandler != null)
                {
                    System.Windows.Media.CompositionTarget.Rendering -= _dragFrameHandler;
                    _dragFrameHandler = null;
                }
            }
            catch { }
        }

        private bool _dragging;
        private IntPtr _dragHwnd;
        private Point _dragStartMouse;
        private int _dragStartL, _dragStartT;

        private const int VK_LBUTTON = 0x01;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOZORDER = 0x0004;
        private const uint SWP_NOACTIVATE = 0x0010;

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct POINT
        {
            public int X, Y;
        }

        [System.Runtime.InteropServices.StructLayout(
            System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT pt);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter,
            int x, int y, int cx, int cy, uint flags);

        // ── 窗口位置记忆 ──────────────────────
        //
        // 和在线观众面板一样的做法：
        // 关掉再打开，回到上次的位置和大小。
        // 位置存的是 DIP，换分辨率/DPI 也能大概还原。

        private DateTime _lastGeometrySave = DateTime.MinValue;

        /// <summary>恢复上次的窗口位置和大小</summary>
        private void RestoreWindowGeometry(Window w)
        {
            if (w == null) return;

            try
            {
                var c = _plugin.Config;
                if (!c.HasPosition) return;

                if (c.WindowWidth > 0) w.Width = c.WindowWidth;
                if (c.WindowHeight > 0) w.Height = c.WindowHeight;

                // 检查位置是否还在屏幕内（拔掉副屏后不能跑到屏幕外）
                bool onScreen =
                    c.WindowLeft >= SystemParameters.VirtualScreenLeft - 50 &&
                    c.WindowTop >= SystemParameters.VirtualScreenTop - 50 &&
                    c.WindowLeft < SystemParameters.VirtualScreenLeft +
                        SystemParameters.VirtualScreenWidth - 100 &&
                    c.WindowTop < SystemParameters.VirtualScreenTop +
                        SystemParameters.VirtualScreenHeight - 100;

                if (!onScreen)
                {
                    _ctx?.Log("上次的窗口位置不在屏幕内，改为默认位置");
                    return;
                }

                w.Left = c.WindowLeft;
                w.Top = c.WindowTop;

                _ctx?.Log($"恢复窗口位置: {c.WindowLeft:F0},{c.WindowTop:F0} " +
                          $"{c.WindowWidth:F0}x{c.WindowHeight:F0}");
            }
            catch (Exception ex)
            {
                _ctx?.Log("恢复窗口位置失败: " + ex.Message);
            }
        }

        /// <summary>记录当前位置和大小（防抖 800ms）</summary>
        private void SaveWindowGeometry(Window w)
        {
            if (w == null || _embedded) return;
            if (w.WindowState == WindowState.Minimized) return;

            // 拖动时事件很密，合并一下
            if ((DateTime.Now - _lastGeometrySave).TotalMilliseconds < 800) return;
            _lastGeometrySave = DateTime.Now;

            try
            {
                var c = _plugin.Config;

                // 位置没变就不写盘
                if (c.HasPosition &&
                    Math.Abs(c.WindowLeft - w.Left) < 1 &&
                    Math.Abs(c.WindowTop - w.Top) < 1 &&
                    Math.Abs(c.WindowWidth - w.Width) < 1 &&
                    Math.Abs(c.WindowHeight - w.Height) < 1)
                    return;

                c.HasPosition = true;
                c.WindowLeft = w.Left;
                c.WindowTop = w.Top;
                c.WindowWidth = w.Width;
                c.WindowHeight = w.Height;

                _plugin.SaveConfig();
            }
            catch { }
        }

        /// <summary>
        /// 弹幕行模板：昵称用彩色，内容用普通色，不显示时间。        ///
        /// 这样做的好处：小窗里省掉 10 个字符的时间戳，
        /// 昵称又足够显眼，一眼能看出谁在说话。
        /// </summary>
        private DataTemplate BuildLineTemplate()
        {
            // 用 TextBlock + 代码拼 Inlines：昵称彩色 + 内容普通色
            var tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            tb.SetValue(TextBlock.FontSizeProperty, 13.0);
            tb.SetValue(TextBlock.FontFamilyProperty,
                new FontFamily("Microsoft YaHei UI, Consolas"));

            // 背景透明时给文字加描边，否则字浮在桌面上读不出来。
            // 用 DropShadow 做一圈淡边（ShadowDepth=0 是四周均匀）。
            try
            {
                if (_plugin.Config.BackgroundOpacity < 0.6 && !_embedded)
                {
                    var halo = _pal.IsDarkBg ? Colors.Black : Colors.White;
                    tb.SetValue(UIElement.EffectProperty,
                        new System.Windows.Media.Effects.DropShadowEffect
                        {
                            Color = halo,
                            BlurRadius = 2.5,
                            ShadowDepth = 0,
                            Opacity = 0.9,
                            RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                        });
                }
            }
            catch { }

            tb.AddHandler(FrameworkElement.LoadedEvent,
                new RoutedEventHandler((s, e) =>
                {
                    try
                    {
                        var block = s as TextBlock;
                        var line = block?.DataContext as PanelLine;
                        if (block == null || line == null) return;
                        if (block.Inlines.Count > 0) return;   // 已经填过

                        block.Inlines.Clear();
                        block.Inlines.Add(new System.Windows.Documents.Run(line.User + " ")
                        {
                            Foreground = line.UserBrush,
                            FontWeight = FontWeights.SemiBold
                        });
                        block.Inlines.Add(new System.Windows.Documents.Run(line.Text ?? "")
                        {
                            Foreground = _pal.TextBrush
                        });
                    }
                    catch { }
                }));

            return new DataTemplate(typeof(PanelLine)) { VisualTree = tb };
        }

        /// <summary>
        /// 窗口是否固定在最前。状态存配置里，关掉再开还记得。
        /// </summary>
        private bool _pinned
        {
            get => _plugin.Config.PinToTop;
            set
            {
                if (_plugin.Config.PinToTop == value) return;
                _plugin.Config.PinToTop = value;
                _plugin.SaveConfig();
            }
        }

        /// <summary>当前是否锁定</summary>
        private bool _locked;

        /// <summary>
        /// 应用锁定状态。
        ///
        /// 锁定只控制「窗口置顶」。
        /// 内容（弹幕列表）本来就永远不可交互 —— 见 _list.IsHitTestVisible = false；
        /// 输入框也始终可用，不受锁定影响。
        /// 嵌入模式下不生效（窗口归主程序管）。
        /// </summary>
        private void ApplyLockState(Window w, bool locked)
        {
            if (w == null || _embedded) return;

            try
            {
                w.Topmost = locked;
                _locked = locked;

                // 标题栏的穿透标记跟着锁定状态走：
                //   解锁 → 打标记（不穿透，可拖动）
                //   锁定 → 去标记（可穿透，反正也拖不动了）
                if (_titleBar != null)
                    _titleBar.Tag = locked ? null : "interactive";

                _ctx?.Log(locked ? "面板已锁定（置顶）" : "面板已解锁");
            }
            catch { }
        }

        /// <summary>锁定按钮的视觉状态</summary>
        private void ApplyPinStyle(Button btn, bool pinned)
        {
            if (btn == null) return;

            try
            {
                var iconTb = btn.Content as TextBlock;

                // icon: closed lock when pinned, open lock otherwise
                if (iconTb != null)
                    iconTb.Text = pinned ? "\uE72E" : "\uE785";

                if (pinned)
                {
                    var accent = Brush("AccentBrush");
                    btn.Foreground = accent;
                    if (iconTb != null) iconTb.Foreground = accent;
                    if (accent is SolidColorBrush scb)
                    {
                        btn.Background = new SolidColorBrush(
                            Color.FromArgb(0x28, scb.Color.R, scb.Color.G, scb.Color.B));
                    }
                    btn.BorderThickness = new Thickness(1);
                    btn.BorderBrush = accent;
                    btn.ToolTip = "已锁定：内容不可操作 — 点击解锁";
                }
                else
                {
                    btn.Foreground = _pal.TextBrush;
                    if (iconTb != null) iconTb.Foreground = _pal.TextBrush;
                    btn.Background = Brushes.Transparent;
                    btn.BorderThickness = new Thickness(0);
                    btn.ToolTip = "锁定面板 — 点击开启";
                }
            }
            catch { }
        }

        /// <summary>
        /// 检查系统里有没有这个字体。
        ///
        /// 用于图标字体的兜底：没有 Segoe MDL2 Assets 时，
        /// 图标会渲染成空白方块 —— 不如换成普通文字。
        /// </summary>
        private static bool IconFontAvailable(string fontName)
        {
            try
            {
                foreach (var ff in Fonts.SystemFontFamilies)
                {
                    // 字体家族名可能带本地化名称，逐个别名比对
                    if (string.Equals(ff.Source, fontName, StringComparison.OrdinalIgnoreCase))
                        return true;

                    foreach (var n in ff.FamilyNames.Values)
                    {
                        if (string.Equals(n, fontName, StringComparison.OrdinalIgnoreCase))
                            return true;
                    }
                }
            }
            catch { }

            return false;
        }

        private Button MakeIconButton(string glyph, string tip,
            RoutedEventHandler onClick, string iconFont = null)
        {
            var tb = new TextBlock
            {
                Text = glyph,
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = _pal.TextBrush
            };

            // 指定图标字体（Segoe MDL2 的锁图标是单色的，颜色可控）
            if (!string.IsNullOrEmpty(iconFont))
                tb.FontFamily = new FontFamily(iconFont);

            var b = new Button
            {
                Content = tb,
                Width = 34,
                Height = 30,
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

            // 记下来，换配色时要重刷
            _titleButtons.Add(b);

            return b;
        }

        // ── 订阅消息 ──────────────────────────

        private bool _subscribed;

        private void Subscribe()
        {
            if (_subscribed) return;
            _subscribed = true;

            _ctx.DanmakuReceived += (s, m) => Ui(() =>
            {
                Add(new PanelLine
                {
                    Time = DateTime.Now,
                    Kind = LineKind.Danmaku,
                    User = m.UserName,
                    Text = m.Text
                });
            });

            _ctx.GiftReceived += (s, m) => Ui(() =>
            {
                if (!_plugin.Config.ShowGift) return;
                Add(new PanelLine
                {
                    Time = DateTime.Now,
                    Kind = LineKind.Gift,
                    User = m.UserName,
                    Text = $"送出 {m.GiftName} ×{m.Count}"
                });
            });

            _ctx.GuardReceived += (s, m) => Ui(() =>
            {
                if (!_plugin.Config.ShowGuard) return;
                Add(new PanelLine
                {
                    Time = DateTime.Now,
                    Kind = LineKind.Guard,
                    User = m.UserName,
                    Text = $"开通 {m.GuardName}"
                });
            });

            _ctx.SuperChatReceived += (s, m) => Ui(() =>
            {
                if (!_plugin.Config.ShowSuperChat) return;
                Add(new PanelLine
                {
                    Time = DateTime.Now,
                    Kind = LineKind.SuperChat,
                    User = m.UserName,
                    Text = $"[¥{m.Price}] {m.Text}"
                });
            });

            _ctx.EnterReceived += (s, m) => Ui(() =>
            {
                if (!_plugin.Config.ShowEnter) return;
                Add(new PanelLine
                {
                    Time = DateTime.Now,
                    Kind = LineKind.Enter,
                    User = m.UserName,
                    Text = "进入直播间"
                });
            });
        }

        private void Ui(Action a)
        {
            if (!Dispatcher.CheckAccess()) Dispatcher.BeginInvoke(a);
            else a();
        }

        private void Add(PanelLine line)
        {
            // 新消息从透明淡入，配合列表上滑，看起来是「冒出来」的
            if (_plugin.Config.AutoScroll)
                line.Opacity = 0.0;

            _lines.Add(line);

            // 有内容了就把空提示藏起来
            if (_emptyHint != null)
                _emptyHint.Visibility = Visibility.Collapsed;

            // 超出上限就砍掉最早的
            int max = Math.Max(50, _plugin.Config.MaxLines);
            while (_lines.Count > max)
                _lines.RemoveAt(0);

            if (_plugin.Config.AutoScroll && _lines.Count > 0)
            {
                ScrollToBottomSmooth();
                FadeIn(line);
            }
        }

        /// <summary>
        /// 新行淡入。
        ///
        /// 行的 Opacity 通过 ItemContainerStyle 绑到 PanelLine.Opacity，
        /// 所以这里只要把它从 0 拉回 1，WPF 会自动更新显示。
        /// 用 Dispatcher 延迟一帧，让这一行先以透明状态渲染出来，
        /// 否则可能直接以 1 显示，看不到淡入过程。
        /// </summary>
        private void FadeIn(PanelLine line)
        {
            try
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        line.Opacity = 1.0;

                        // 找到这一行对应的容器，加一个「从下方滑入」的位移动画。
                        // 配合列表整体上滑，观感是「消息从底部冒出来往上推」。
                        AnimateRowSlideIn(line);
                    }
                    catch { }
                }), System.Windows.Threading.DispatcherPriority.Background);
            }
            catch { line.Opacity = 1.0; }
        }

        /// <summary>
        /// 新行从下方 8px 滑入 + 淡入。
        ///
        /// 用 TranslateTransform 位移动画的真实像素值 ——
        /// 不能对 LayoutTransform 做动画（会导致每帧重新布局，很卡）。
        /// </summary>
        private void AnimateRowSlideIn(PanelLine line)
        {
            try
            {
                var container = _list.ItemContainerGenerator
                    .ContainerFromItem(line) as FrameworkElement;
                if (container == null) return;

                // 每次动画用新的 Transform，避免和上一次的叠加
                var tt = new TranslateTransform(0, 8);
                container.RenderTransform = tt;

                var slide = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = 8,
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(180),
                    EasingFunction = new System.Windows.Media.Animation
                        .CubicEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                    }
                };

                tt.BeginAnimation(TranslateTransform.YProperty, slide);
            }
            catch { }
        }

        /// <summary>
        /// 平滑滚动到底部。
        ///
        /// 直接 ScrollIntoView 是瞬间跳过去的，新弹幕密集时看着很生硬。
        /// 这里改成对 ScrollViewer 的 VerticalOffset 做动画，产生「向上滑动」的效果。
        /// </summary>
        /// <summary>滚动动画用的定时器（同一时间只跑一个）</summary>
        private DispatcherTimer _scrollTimer;

        /// <summary>
        /// 平滑滚动到底部，产生「向上滑」的观感。
        ///
        /// ⚠ ScrollViewer.VerticalOffset 是只读依赖属性，不能挂 WPF 动画
        ///   （BeginAnimation 会直接抛异常）。
        ///   这里用定时器逐帧推 ScrollToVerticalOffset，效果一样且稳定。
        /// </summary>
        private void ScrollToBottomSmooth()
        {
            try
            {
                _list.UpdateLayout();

                var sv = FindScrollViewer(_list);
                if (sv == null)
                {
                    _list.ScrollIntoView(_lines[^1]);
                    return;
                }

                double target = sv.ScrollableHeight;
                double current = sv.VerticalOffset;

                // 已经在底部，或离得太远（用户手动翻过历史）就直接跳
                double gap = target - current;
                if (gap <= 1)
                {
                    sv.ScrollToVerticalOffset(target);
                    return;
                }

                // 新消息只需要滚一点点，滚太快反而眼花
                _scrollTimer?.Stop();

                double step = Math.Max(2, gap / 6);      // 6 帧滚完
                int tick = 0;

                _scrollTimer = new DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(16)   // 约 60fps
                };

                _scrollTimer.Tick += (s, e) =>
                {
                    tick++;

                    try
                    {
                        double now = sv.VerticalOffset + step;

                        if (now >= target || tick >= 8)
                        {
                            sv.ScrollToVerticalOffset(target);
                            _scrollTimer.Stop();
                            return;
                        }

                        sv.ScrollToVerticalOffset(now);
                    }
                    catch
                    {
                        _scrollTimer?.Stop();
                    }
                };

                _scrollTimer.Start();
            }
            catch
            {
                try { _list.ScrollIntoView(_lines[^1]); } catch { }
            }
        }

        /// <summary>在可视化树里找 ListBox 内部的 ScrollViewer</summary>
        private static ScrollViewer FindScrollViewer(DependencyObject root)
        {
            if (root == null) return null;
            if (root is ScrollViewer sv) return sv;

            int count = System.Windows.Media.VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
                var found = FindScrollViewer(child);
                if (found != null) return found;
            }
            return null;
        }

        // ── 发送 ─────────────────────────────

        private void OnInputChanged(object sender, TextChangedEventArgs e)
        {
            int len = _input.Text?.Length ?? 0;

            // 占位提示：有字就藏起来
            if (_inputPlaceholder != null)
                _inputPlaceholder.Visibility = len == 0
                    ? Visibility.Visible
                    : Visibility.Collapsed;

            // ⚠ 没有「0/40」计数了 —— 改成超长时才提示。
            if (len >= MaxLength)
            {
                _hintLabel.Text = $"已经 {len} 字，B 站上限 {MaxLength} 字，超出的发不出去。";
                _hintLabel.Visibility = Visibility.Visible;
                _input.BorderBrush = Brush("WarnBrush");
            }
            else
            {
                // 恢复灰色描边 —— 但输入框有焦点时要保持蓝色，不能盖掉
                _input.BorderBrush = _input.IsFocused
                    ? new SolidColorBrush(Color.FromArgb(0xCC, 0x00, 0xAE, 0xEC))
                    : new SolidColorBrush(InputBoxBorder());
            }

            UpdateSendState();
        }

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            // Enter 直接发送（Shift+Enter 换行）
            if (e.Key == Key.Enter && !e.KeyboardDevice.IsKeyDown(Key.LeftShift))
            {
                e.Handled = true;
                _ = SendAsync();
            }
        }

        private void UpdateSendState()
        {
            var writer = _ctx?.Writer;

            // 超长提示优先（OnInputChanged 已经显示过了）
            int len = _input.Text?.Length ?? 0;
            if (len >= MaxLength)
            {
                _input.ToolTip = $"已 {len} 字，超出 {MaxLength} 字上限";
                return;
            }

            // 功能没开
            if (!_plugin.Config.EnableSend)
            {
                _hintLabel.Text = "发送功能未启用。到插件设置里勾选「允许发送弹幕」才能用。";
                _hintLabel.Visibility = Visibility.Visible;
                return;
            }

            if (writer == null || !writer.CanWrite)
            {
                _hintLabel.Text = "当前无法发送（未登录或未连接到直播间）。";
                _hintLabel.Visibility = Visibility.Visible;
                return;
            }

            int remain = writer.CooldownSeconds;
            if (remain > 0)
            {
                // 冷却中：底部小字，不弹框。文字保持简短。
                _hintLabel.Text = $"还需 {remain} 秒";
                _hintLabel.Visibility = Visibility.Visible;
                return;
            }

            // 一切正常：不显示任何提示
            // （但如果内联提示计时器还在跑，不要抢它的显示）
            if (_hintTimer == null || !_hintTimer.IsEnabled)
            {
                _hintLabel.Text = "";
                _hintLabel.Visibility = Visibility.Collapsed;
            }
        }

        /// <summary>
        /// 底部一行小字提示，到时间自动消失。
        ///
        /// 用来替代 MessageBox：冷却、发送失败这类「几秒就过去」的情况，
        /// 弹模态框太打断操作。
        /// </summary>
        private void ShowInlineHint(string text, int ms)
        {
            try
            {
                if (_hintLabel == null) return;

                _hintLabel.Text = text;
                _hintLabel.Visibility = Visibility.Visible;

                // 每次提示都重置计时器，避免旧的把它提前关掉
                _hintTimer?.Stop();
                if (_hintTimer == null)
                {
                    _hintTimer = new DispatcherTimer();
                    _hintTimer.Tick += (s, e) =>
                    {
                        _hintTimer.Stop();
                        try
                        {
                            _hintLabel.Text = "";
                            _hintLabel.Visibility = Visibility.Collapsed;
                        }
                        catch { }
                    };
                }

                _hintTimer.Interval = TimeSpan.FromMilliseconds(ms);
                _hintTimer.Start();
            }
            catch { }
        }

        private async System.Threading.Tasks.Task SendAsync()
        {
            if (_sending) return;
            if (!_plugin.Config.EnableSend) return;

            string text = _input.Text?.Trim();
            if (string.IsNullOrEmpty(text)) return;

            var writer = _ctx?.Writer;
            if (writer == null || !writer.CanWrite) return;

            // ⚠ 冷却中直接内联提示，不弹 MessageBox。
            //
            //   B 站限制最少 5 秒一条，这种「等一下就好」的情况
            //   弹模态框太打扰 —— 用户原话「太low了」。
            //   改成底部一行小字提示，几秒后自动消失。
            int remain = writer.CooldownSeconds;
            if (remain > 0)
            {
                ShowInlineHint($"还需 {remain} 秒才能再发一条", 2500);
                return;
            }

            _sending = true;
            UpdateSendState();

            try
            {
                await writer.SendDanmakuAsync(text);

                // 发成功只清空输入框，不再本地插一行。
                // B 站会把这条弹幕原样推回来（显示成「你的昵称 说: ...」），
                // 本地再加一条就会变成一模一样的两行。
                _input.Clear();
            }
            catch (Exception ex)
            {
                // 失败也用内联提示，不弹模态框。
                // 只有真需要用户操作的情况（未登录等）才在设置里提示。
                ShowInlineHint(ex.Message, 4000);
                _ctx.LogError("发送弹幕失败: " + ex.Message);
            }
            finally
            {
                _sending = false;
                UpdateSendState();
            }
        }

        public void Cleanup()
        {
            try { _cooldownTimer?.Stop(); } catch { }
            try { _scrollTimer?.Stop(); } catch { }
            try { _dragTimer?.Stop(); } catch { }
            DetachDragFrameHandler();
        }

        /// <summary>窗口关闭时主程序会调这个，停掉定时器</summary>
        public void OnWindowClosed()
        {
            // 关闭前最后存一次位置（拖动事件可能被防抖吞掉）
            try
            {
                _lastGeometrySave = DateTime.MinValue;
                SaveWindowGeometry(Window.GetWindow(this));
            }
            catch { }

            // ⚠ 记录「下次启动要不要自动打开」：
            //   用户手动关 → 下次不自动开；主程序退出连带关 → 保持开着。
            try
            {
                bool mainStillOpen = false;
                try
                {
                    var ws = Application.Current?.Windows;
                    if (ws != null)
                    {
                        for (int i = 0; i < ws.Count; i++)
                        {
                            var w = ws[i];
                            if (w != null && w.Title == "LiveHelper" && w.IsVisible)
                            {
                                mainStillOpen = true;
                                break;
                            }
                        }
                    }
                }
                catch { }

                if (mainStillOpen)
                {
                    _plugin.Config.AutoOpen = false;
                    _plugin.SaveConfig();
                }
            }
            catch { }

            Cleanup();
        }

        // ── 主题 ─────────────────────────────

        /// <summary>
        /// 按语义取配色。
        ///
        /// ⚠ 不再用 TryFindResource 拿主程序主题色 ——
        ///   那样和「在线观众」插件（用自己的 Palette）配色不一致，
        ///   两个面板放一起明显不是一套 UI。
        ///   现在两个插件都从 PluginApi.PluginPalette 取色。
        /// </summary>
        private Brush Brush(string key)
        {
            var p = _pal ?? LiveHelper.PluginApi.PluginPalette.Fallback();

            return key switch
            {
                "BgBrush" => p.BgBrush,
                "PanelBgBrush" => p.BgBrush,
                "CardBgBrush" => p.BgAltBrush,
                "TextBrush" => p.TextBrush,
                "SubTextBrush" => p.SubTextBrush,
                "AccentBrush" => p.AccentBrush,
                "BorderBrush" => p.BorderBrush,
                _ => p.TextBrush
            };
        }

        /// <summary>本面板的配色（和在线观众共用同一套）</summary>
        private LiveHelper.PluginApi.PluginPalette _pal;

        private void StylePrimary(Button btn)
        {
            var accent = Brush("AccentBrush");

            btn.Background = accent;
            btn.Foreground = Brushes.White;
            btn.Template = MakeButtonTemplate();

            // 禁用态：背景变深灰、文字变次要色。
            // 用 Style 触发器（作用于控件本身），不需要 TargetName。
            var style = new Style(typeof(Button));
            style.Setters.Add(new Setter(Control.BackgroundProperty, accent));
            style.Setters.Add(new Setter(Control.ForegroundProperty, Brushes.White));

            var disabled = new Trigger
            {
                Property = UIElement.IsEnabledProperty,
                Value = false
            };
            disabled.Setters.Add(new Setter(Control.BackgroundProperty, _pal.BgAltBrush));
            disabled.Setters.Add(new Setter(Control.ForegroundProperty, _pal.SubTextBrush));
            style.Triggers.Add(disabled);

            btn.Style = style;
        }

        private ControlTemplate MakeButtonTemplate()
        {
            var border = new FrameworkElementFactory(typeof(Border));
            // 背景绑到控件自己的 Background，这样 Style 触发器能改得动
            border.SetValue(Border.BackgroundProperty,
                new TemplateBindingExtension(Control.BackgroundProperty));
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            border.SetValue(Border.PaddingProperty, new Thickness(12, 0, 12, 0));

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
            border.AppendChild(cp);

            // 模板只管画，颜色全由控件的属性/样式决定。
            // 这样禁用态可以直接改 Button.Background，不需要 TargetName。
            return new ControlTemplate(typeof(Button)) { VisualTree = border };
        }
    }

    public enum LineKind { Danmaku, Gift, Guard, SuperChat, Enter }

    /// <summary>面板里的一行</summary>
    public sealed class PanelLine : System.ComponentModel.INotifyPropertyChanged
    {
        public DateTime Time { get; set; }
        public LineKind Kind { get; set; }
        public string User { get; set; } = "";
        public string Text { get; set; } = "";
        public string Medal { get; set; } = "";

        private double _opacity = 1.0;

        /// <summary>行透明度，用于新消息淡入。</summary>
        public double Opacity
        {
            get => _opacity;
            set
            {
                if (Math.Abs(_opacity - value) < 0.001) return;
                _opacity = value;
                PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(nameof(Opacity)));
            }
        }

        public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;

        public string TimeText => Time.ToString("HH:mm:ss");

        /// <summary>
        /// 显示文字：**不带头部时间戳**。
        ///
        /// 时间在小窗里很占地方，而且看直播时几乎不需要知道精确到秒的发送时间。
        /// 需要看时间可以看主程序的弹幕页。
        /// </summary>
        public string Display
        {
            get
            {
                return Kind switch
                {
                    LineKind.Gift => $"{User} {Text}",
                    LineKind.Guard => $"{User} {Text}",
                    LineKind.SuperChat => $"{User} {Text}",
                    LineKind.Enter => $"{User} {Text}",
                    _ => $"{User} 说: {Text}"
                };
            }
        }

        /// <summary>
        /// 昵称颜色（按 uid 稳定取色）。
        ///
        /// 白色昵称在深色底上不够显眼，分不出谁是谁。
        /// 按 uid 哈希固定取色 —— 同一个人永远同一个颜色。
        /// </summary>
        public Brush UserBrush
        {
            get
            {
                // 取色盘：偏亮的冷色系，深色底上看着舒服
                string[] palette =
                {
                    "#7EC8FF",  // 天蓝
                    "#5EE0B0",  // 青绿
                    "#FFC24D",  // 琥珀
                    "#FF8FAB",  // 粉
                    "#C39BFF",  // 淡紫
                    "#4DD8E8",  // 青
                    "#FFAE7A",  // 橙
                    "#B8E06A"   // 黄绿
                };

                try
                {
                    // ⚠ 不能用 string.GetHashCode()：
                    //   它的结果在不同进程/框架版本间不保证一致，
                    //   而且 Math.Abs(int.MinValue) 会溢出抛异常。
                    //   这里自己算一个稳定的哈希，同一个人永远同一个颜色。
                    int hash = 17;
                    foreach (char c in User ?? "")
                        hash = hash * 31 + c;

                    int idx = Math.Abs(hash % palette.Length);
                    return (Brush)new BrushConverter().ConvertFromString(palette[idx]);
                }
                catch { return Brushes.White; }
            }
        }

        public override string ToString() => Display;
    }
}

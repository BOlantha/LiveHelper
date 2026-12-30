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
    public sealed partial class LivePanelView : UserControl, IPluginPanel, IPluginWindowStyle,
        IEmbeddablePanel, IWindowResizeControl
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

            // 嵌入了要跟随主程序主题，独立窗口要按用户选择的配色 —— 模式变了必须重算！
            // 以前只 ApplyBackgroundOpacity，_pal 还是构造时（未嵌入）的配色；
            // 主程序浅色 + 插件深色方案时会出现白字浮在浅色底上。
            try
            {
                _pal = ChoosePalette();
                ApplyBackgroundOpacity();
                RebuildColors();
                if (_list != null) _list.ItemTemplate = BuildLineTemplate();
                if (_frame != null)
                {
                    if (embedded) _frame.Effect = null;
                    else _frame.Effect = new System.Windows.Media.Effects.DropShadowEffect
                    {
                        Color = Colors.Black, BlurRadius = 12, ShadowDepth = 0,
                        Opacity = _pal.IsDark ? 0.45 : 0.22,
                        RenderingBias = System.Windows.Media.Effects.RenderingBias.Performance
                    };
                }
            }
            catch (Exception ex) { _ctx?.LogIgnore("切换嵌入模式外观", ex); }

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
                RebuildQuickBar();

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
            string scheme = "auto";
            double bgOpacity = 1.0;
            try
            {
                scheme = _plugin.Config.ColorScheme ?? "auto";
                bgOpacity = _plugin.Config.BackgroundOpacity;
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

            // 独立悬浮窗且背景接近透明时（如叠加在深色游戏上），即使主程序是浅色主题，
            // 也强制用浅色文字（Dark 方案），避免浅色主题下出现「深灰字压深色游戏看不清」。
            if (!_embedded && scheme == "auto" &&
                LiveHelper.PluginApi.PanelAppearance.IsNearlyTransparent(bgOpacity))
                return LiveHelper.PluginApi.PanelAppearance.Choose(this, "dark", false);

            // 统一用公共实现：嵌入时跟随主程序，否则按用户选的方案
            return LiveHelper.PluginApi.PanelAppearance.Choose(this, scheme, _embedded);
        }

        private void ApplyBackgroundOpacity()
        {
            if (_frame == null) return;

            // 统一用公共实现：背景 + 边框一起按透明度处理
            LiveHelper.PluginApi.PanelAppearance.ApplyBackground(
                _frame, _pal, _plugin.Config.BackgroundOpacity, _embedded);

            if (_embedded) return;

            try
            {
                // ⚠ 输入框不在这里处理。
                //   它的底色和描边是固定值，不跟随面板透明度 ——
                //   面板全透明时输入框仍要看得见、点得到。

                if (_list != null)
                    _list.Background = Brushes.Transparent;

                if (_bottomBar != null)
                    _bottomBar.Background = Brushes.Transparent;
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        /// <summary>旧实现的残留（保留以防其他地方引用）</summary>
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

        private System.Threading.Timer _cooldownTimer;

        /// <summary>发送状态诊断用：上一次的状态描述</summary>
        private string _lastSendStateKey;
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
            // ⚠ 列表要能接收鼠标，否则滚轮滚不动（用户反馈）。
            //   但仍然不能选中/高亮 —— 用 PreviewMouseLeftButtonDown 吞掉左键。
            _list.IsHitTestVisible = true;
            _list.Focusable = false;

            _list.PreviewMouseLeftButtonDown += (s, e) =>
            {
                try
                {
                    if (e.OriginalSource is DependencyObject d && InScrollBar(d))
                        return;   // 滚动条仍然可以拖
                }
                catch { /* OriginalSource 可能是 Run（非 Visual），不能让它爆到全局异常 */ }
                e.Handled = true;   // 其余区域不选中、不高亮
            };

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
            // 新消息从 0 淡入到 1（见 FadeIn）；同时去掉选中/悬停白框模板
            var style = PanelAppearance.CreatePlainListBoxItemStyle();
            style.Setters.Add(new Setter(UIElement.OpacityProperty,
                new System.Windows.Data.Binding(nameof(PanelLine.Opacity))
                {
                    Mode = System.Windows.Data.BindingMode.OneWay
                }));
            _list.ItemContainerStyle = style;
            _list.SelectionChanged += (s, e) =>
            {
                if (_list.SelectedIndex != -1) _list.SelectedIndex = -1;
            };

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

            // 快捷短语栏（开启发言且配置了短语时显示，点击一键发送）
            _quickBar = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            bottom.Children.Add(_quickBar);
            RebuildQuickBar();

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
            //
            // ⚠ 用 System.Threading.Timer 而不是 DispatcherTimer。
            //   DispatcherTimer 依赖 UI 消息循环，全屏独占程序运行时会降频，
            //   表现就是「还需 N 秒」卡住不动或跳得不准。
            //   Threading.Timer 走独立线程，不受全屏影响，
            //   回调里再用 Dispatcher 切回 UI 更新文字。
            _cooldownTimer = new System.Threading.Timer(
                _ => CooldownTick(), null,
                dueTime: 500, period: 500);

            // 窗口关闭后定时器会停，重新打开时要接着跑
            Loaded += (s, e) =>
            {
                // Threading.Timer 一直在跑（独立线程），这里只刷新一次显示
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

                    // ⚠ 启动时窗口句柄可能还没就绪，Topmost 会丢。
                    //   句柄创建后补一次，完全显示后再确认一次。
                    if (!w.IsInitialized)
                    {
                        w.SourceInitialized += (s4, e4) =>
                        {
                            if (_pinned) ApplyLockState(w, true);
                        };
                    }
                    w.ContentRendered += (s5, e5) =>
                    {
                        if (_pinned && w.Topmost != true)
                        {
                            ApplyLockState(w, true);
                            _ctx?.Log("置顶：ContentRendered 补正");
                        }
                    };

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
            _pinBtn.Tag = "lock-toggle";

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
                        catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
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
        private EventHandler<DanmakuMessage> _onDanmaku;
        private EventHandler<GiftMessage> _onGift;
        private EventHandler<GuardMessage> _onGuard;
        private EventHandler<SuperChatMessage> _onSuperChat;
        private EventHandler<EnterMessage> _onEnter;

        private bool MatchesHighlight(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string raw = _plugin?.Config?.HighlightKeywords;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            var parts = raw.Split(new[] { ',', '，', '、', '|', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (var p in parts)
            {
                string kw = p.Trim();
                if (kw.Length > 0 && text.IndexOf(kw, StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private void Subscribe()
        {
            if (_subscribed) return;
            _subscribed = true;

            _onDanmaku = (s, m) => Ui(() =>
            {
                Add(new PanelLine
                {
                    Time = DateTime.Now,
                    Kind = LineKind.Danmaku,
                    User = m.UserName,
                    Text = m.Text,
                    Emoticons = m.Emoticons,
                    IsHighlighted = MatchesHighlight(m.Text)
                });
            });
            _ctx.DanmakuReceived += _onDanmaku;

            _onGift = (s, m) => Ui(() =>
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
            _ctx.GiftReceived += _onGift;

            _onGuard = (s, m) => Ui(() =>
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
            _ctx.GuardReceived += _onGuard;

            _onSuperChat = (s, m) => Ui(() =>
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
            _ctx.SuperChatReceived += _onSuperChat;

            _onEnter = (s, m) => Ui(() =>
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
            _ctx.EnterReceived += _onEnter;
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
                    catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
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
                container.Opacity = 0;

                var ease = new System.Windows.Media.Animation.CubicEase
                {
                    EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut
                };

                var fade = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = 0,
                    To = 1,
                    Duration = TimeSpan.FromMilliseconds(160),
                    EasingFunction = ease
                };

                var slide = new System.Windows.Media.Animation.DoubleAnimation
                {
                    From = 8,
                    To = 0,
                    Duration = TimeSpan.FromMilliseconds(180),
                    EasingFunction = ease
                };

                container.BeginAnimation(UIElement.OpacityProperty, fade);
                tt.BeginAnimation(TranslateTransform.YProperty, slide);
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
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
                try { _list.ScrollIntoView(_lines[^1]); } catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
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

        /// <summary>鼠标是不是按在滚动条/滑块上（这些地方要放行，不能吞掉左键）</summary>
        private static bool InScrollBar(DependencyObject d)
        {
            while (d != null)
            {
                if (d is System.Windows.Controls.Primitives.ScrollBar) return true;
                d = System.Windows.Media.VisualTreeHelper.GetParent(d);
            }
            return false;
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

        private readonly System.Collections.Generic.List<string> _sentHistory = new();
        private int _historyIndex = -1;

        private void OnInputKeyDown(object sender, KeyEventArgs e)
        {
            // Enter 直接发送（Shift+Enter 换行）
            if (e.Key == Key.Enter && !e.KeyboardDevice.IsKeyDown(Key.LeftShift))
            {
                e.Handled = true;
                string txt = _input?.Text?.Trim();
                if (!string.IsNullOrEmpty(txt))
                {
                    if (_sentHistory.Count == 0 || _sentHistory[_sentHistory.Count - 1] != txt)
                    {
                        _sentHistory.Add(txt);
                        if (_sentHistory.Count > 20) _sentHistory.RemoveAt(0);
                    }
                    _historyIndex = _sentHistory.Count;
                }
                _ = SendAsync();
                return;
            }

            // ↑ / ↓ 方向键回溯自己发过的历史弹幕
            if (e.Key == Key.Up && _sentHistory.Count > 0)
            {
                e.Handled = true;
                if (_historyIndex < 0 || _historyIndex > _sentHistory.Count)
                    _historyIndex = _sentHistory.Count;
                if (_historyIndex > 0) _historyIndex--;
                _input.Text = _sentHistory[_historyIndex];
                _input.CaretIndex = _input.Text.Length;
            }
            else if (e.Key == Key.Down && _sentHistory.Count > 0)
            {
                e.Handled = true;
                if (_historyIndex < _sentHistory.Count - 1)
                {
                    _historyIndex++;
                    _input.Text = _sentHistory[_historyIndex];
                    _input.CaretIndex = _input.Text.Length;
                }
                else
                {
                    _historyIndex = _sentHistory.Count;
                    _input.Text = "";
                }
            }
        }

        private void UpdateSendState()
        {
            var writer = _ctx?.Writer;

            // 诊断：只在状态变化时记一条，避免刷屏
            try
            {
                string key = writer == null
                    ? "null"
                    : $"can={writer.CanWrite},cool={writer.CooldownSeconds > 0},enable={_plugin.Config.EnableSend}";
                if (key != _lastSendStateKey)
                {
                    _lastSendStateKey = key;
                    _ctx?.Log($"[发送状态] {key}");
                }
            }
            catch { }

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
                // 分清楚到底卡在哪一步 —— 原来三种原因都显示「未登录或未连接」，
                // 用户连上了直播间还看到「未登录」，以为登录掉了。
                string why;
                if (writer == null)
                    why = "发送器未就绪";
                else if (_ctx?.CurrentRoomId <= 0)
                    why = "未连接直播间";
                else
                    why = "未登录或登录已过期";

                _hintLabel.Text = $"当前无法发送（{why}）。";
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
        /// 冷却倒计时的定时回调（跑在独立线程）。
        ///
        /// ⚠ 必须切回 UI 线程再碰控件。
        ///   用 Threading.Timer 而不是 DispatcherTimer 的原因：
        ///   全屏独占程序运行时，WPF 的 DispatcherTimer 会被系统降频，
        ///   「还需 N 秒」就会卡住不动。
        /// </summary>
        private void CooldownTick()
        {
            try
            {
                // ⚠ 用 _hintLabel.Dispatcher 而不是 this.Dispatcher：
                //   这条回调跑在 Threading.Timer 的线程池线程上，
                //   直接读 this.Dispatcher 在某些时机（窗口还没完全初始化）会拿到 null。
                var d = _hintLabel?.Dispatcher;
                if (d == null || d.HasShutdownStarted) return;

                d.BeginInvoke(new Action(() =>
                {
                    try
                    {
                        if (!IsLoaded) return;
                        UpdateSendState();
                    }
                    catch (Exception ex) { _ctx?.LogIgnore("更新冷却提示", ex); }
                }));
            }
            catch (Exception ex) { _ctx?.LogIgnore("冷却定时器", ex); }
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
                        catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
                    };
                }

                _hintTimer.Interval = TimeSpan.FromMilliseconds(ms);
                _hintTimer.Start();
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }
        }

        private WrapPanel _quickBar;

        private void RebuildQuickBar()
        {
            if (_quickBar == null) return;
            _quickBar.Children.Clear();

            var cfg = _plugin?.Config;
            if (cfg == null || !cfg.EnableSend || string.IsNullOrWhiteSpace(cfg.QuickPhrases))
            {
                _quickBar.Visibility = Visibility.Collapsed;
                return;
            }

            var rawParts = cfg.QuickPhrases.Split(new[] { '|', '｜' }, StringSplitOptions.RemoveEmptyEntries);
            var phrases = new System.Collections.Generic.List<string>(6);
            foreach (var raw in rawParts)
            {
                var t = raw.Trim();
                if (!string.IsNullOrEmpty(t))
                {
                    phrases.Add(t);
                    if (phrases.Count >= 6) break;
                }
            }

            if (phrases.Count == 0)
            {
                _quickBar.Visibility = Visibility.Collapsed;
                return;
            }

            _quickBar.Visibility = Visibility.Visible;
            var bgBrush = new SolidColorBrush(InputBoxBg());
            var bdBrush = new SolidColorBrush(InputBoxBorder());
            foreach (var p in phrases)
            {
                string phrase = p;
                var btn = new Button
                {
                    Content = phrase,
                    FontSize = 11,
                    Padding = new Thickness(8, 2, 8, 2),
                    Margin = new Thickness(0, 0, 5, 4),
                    Background = bgBrush,
                    Foreground = _pal.TextBrush,
                    BorderBrush = bdBrush,
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    ToolTip = "点击一键发送：" + phrase
                };
                btn.Click += (_, _) =>
                {
                    if (_input == null) return;
                    _input.Text = phrase;
                    _ = SendAsync();
                };
                _quickBar.Children.Add(btn);
            }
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
            // ⚠ 窗口关闭必须退订！只停自己计时器不够：PluginContext 还拿着这个视图的
            //   5 个事件委托，关闭后每条弹幕仍会进 Add/_lines/滚动，开几次就叠加几份。
            if (_subscribed)
            {
                try
                {
                    if (_onDanmaku != null) _ctx.DanmakuReceived -= _onDanmaku;
                    if (_onGift != null) _ctx.GiftReceived -= _onGift;
                    if (_onGuard != null) _ctx.GuardReceived -= _onGuard;
                    if (_onSuperChat != null) _ctx.SuperChatReceived -= _onSuperChat;
                    if (_onEnter != null) _ctx.EnterReceived -= _onEnter;
                }
                catch (Exception ex) { _ctx?.LogIgnore("退订直播互动事件", ex); }
                _subscribed = false;
            }
            try { _hintTimer?.Stop(); } catch { }
            try { _cooldownTimer?.Dispose(); } catch { }
            _cooldownTimer = null;
            try { _scrollTimer?.Stop(); } catch { }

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
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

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
                catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

                if (!_embedded && mainStillOpen)
                {
                    _plugin.Config.AutoOpen = false;
                    _plugin.SaveConfig();
                }
            }
            catch (Exception ex) { _ctx?.LogIgnore("忽略的异常", ex); }

            Cleanup();
            _plugin.ForgetView(this);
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
}

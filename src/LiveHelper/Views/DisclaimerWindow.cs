using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using LiveHelper.Core;

namespace LiveHelper.Views
{
    /// <summary>
    /// 首次启动的免责声明确认窗口。
    ///
    /// 为什么做成独立窗口而不是 MessageBox：
    ///   免责声明内容不少，MessageBox 显示不了这么长，
    ///   而且需要「同意」「不同意」「查看完整文档」三个出口。
    ///
    /// 用户点「不同意」直接退出程序 —— 不同意就不该继续用。
    /// </summary>
    public sealed class DisclaimerWindow : Window
    {
        private readonly Border _root;
        private ScrollViewer _scroll;
        private bool _scrolledToBottom;
        private Button _agreeBtn;

        public bool Accepted { get; private set; }

        public DisclaimerWindow()
        {
            Title = "使用前请阅读";
            // 屏幕小的时候别超出可视区
            var work = SystemParameters.WorkArea;
            Width = Math.Min(700, work.Width - 80);
            Height = Math.Min(720, work.Height - 80);
            MinWidth = 480;
            MinHeight = 420;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            ResizeMode = ResizeMode.CanResize;
            ShowInTaskbar = true;
            Background = ThemeBrush("BgBrush");

            // ⚠ 关键：在窗口级别覆盖掉隐式 TextBlock 样式。
            //
            //   Styles.xaml 里有：
            //       <Style TargetType="TextBlock">
            //           <Setter Property="Foreground" Value="{DynamicResource TextBrush}"/>
            //   这个 DynamicResource 在本窗口创建时会求值失败（资源还没注册），
            //   导致所有 TextBlock 变成黑色/透明 —— 卡片里什么文字都看不见。
            //
            //   在窗口资源里放一个显式的空样式，优先级更高，
            //   直接屏蔽掉全局那个引用失效动态度资源的样式。
            Resources.Add(typeof(TextBlock), new Style(typeof(TextBlock)));

            _root = new Border
            {
                Padding = new Thickness(24, 20, 24, 20)
            };

            Content = _root;
            Build();
        }

        private void Build()
        {
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // ── 标题 ──
            var head = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };

            head.Children.Add(new TextBlock
            {
                Text = "⚠ 使用前请阅读并同意",
                FontSize = 20,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrush("TextBrush"),
                Margin = new Thickness(0, 0, 0, 8)
            });

            head.Children.Add(new TextBlock
            {
                Text = "LiveHelper 使用未授权的 B 站私有接口，" +
                       "可能带来账号和直播风险。请阅读以下要点，滚动到底部后才能继续。",
                FontSize = 13,
                TextWrapping = TextWrapping.Wrap,
                Foreground = ThemeBrush("SubTextBrush")
            });

            Grid.SetRow(head, 0);
            grid.Children.Add(head);

            // ── 正文（可滚动）──
            _scroll = new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            var body = new StackPanel
            {
                // ⚠ 右边距加在这里，不是加在 ScrollViewer.Padding 上。
                //   ScrollViewer 的 Padding 不作用于滚动内容区 ——
                //   加在那里等于没加，卡片照样铺到窗口边缘、右侧文字被切。
                Margin = new Thickness(0, 0, 12, 0)
            };
            AddPoint(body, "1", "使用的是未授权的私有接口",
                "本程序通过逆向分析的 B 站网页接口获取数据。这些接口未公开、未授权，" +
                "B 站随时可能修改，修改后程序可能直接失效。");

            AddPoint(body, "2", "可能违反 B 站用户协议",
                "使用非官方客户端访问服务，在多数平台的用户协议中属于违反约定。" +
                "这属于民事违约，平台理论上可限制或封禁账号。");

            AddPoint(body, "3", "账号与直播风险",
                "可能出现：账号被风控、直播中断、推流失败、" +
                "本地弹幕记录或统计数据丢失。程序内做了限速保护，但无法保证完全安全。");

            AddPoint(body, "4", "登录凭据以明文保存",
                "扫码登录后凭据保存在本机 %LOCALAPPDATA%\\LiveHelper\\config.json，" +
                "不会上传任何服务器，但没有加密。" +
                "任何能访问该文件的程序都能读取它。");

            AddPoint(body, "5", "作者不承担任何责任",
                "本程序按「现状」提供，不附带任何担保。" +
                "因使用本程序导致的账号封禁、直播事故、数据丢失、" +
                "收益损失等，作者均不承担责任。");

            AddPoint(body, "6", "本项目永久免费开源",
                "作者从未也无意将其商业化 —— 不收费、不放广告、不接受任何形式的付费合作。" +
                "代码采用 MIT 许可，你可以自由使用和修改。");

            AddPoint(body, "7", "请遵守以下约定",
                "只用自己账号登录、只用它管理你有权限的直播间、" +
                "不要声称这是 B 站官方出品、不要用它伤害别人。");

            // 底部：完整文档链接
            var more = new TextBlock
            {
                Text = "完整条款见程序目录下的 DISCLAIMER.md",
                FontSize = 12,
                Margin = new Thickness(0, 16, 0, 8),
                Foreground = ThemeBrush("SubTextBrush")
            };
            body.Children.Add(more);

            _scroll.Content = body;

            // 滚动到底部触发「可以同意」
            _scroll.ScrollChanged += (s, e) =>
            {
                try
                {
                    // 内容太短不需要滚动时，也算「读过了」
                    bool atBottom = _scroll.VerticalOffset >= _scroll.ScrollableHeight - 1
                                    || _scroll.ScrollableHeight <= 1;

                    if (atBottom && !_scrolledToBottom)
                    {
                        _scrolledToBottom = true;
                        UpdateButtons();
                    }
                }
                catch { }
            };

            Grid.SetRow(_scroll, 1);
            grid.Children.Add(_scroll);

            // ── 按钮 ──
            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 16, 0, 0)
            };

            var docBtn = new Button
            {
                Content = "查看完整文档",
                Height = 34,
                MinWidth = 110,
                Padding = new Thickness(16, 0, 16, 0),
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand,
                Background = ThemeBrush("PanelBgBrush"),
                Foreground = ThemeBrush("TextBrush"),
                BorderBrush = ThemeBrush("BorderBrush")
            };
            docBtn.Click += (s, e) => OpenDisclaimerFile();
            btnRow.Children.Add(docBtn);

            var quitBtn = new Button
            {
                Content = "不同意，退出",
                Height = 34,
                MinWidth = 110,
                Padding = new Thickness(16, 0, 16, 0),
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand,
                Background = ThemeBrush("PanelBgBrush"),
                Foreground = ThemeBrush("TextBrush"),
                BorderBrush = ThemeBrush("BorderBrush")
            };
            quitBtn.Click += (s, e) =>
            {
                Accepted = false;
                Close();
            };
            btnRow.Children.Add(quitBtn);

            _agreeBtn = new Button
            {
                Content = "同意并继续",
                Height = 34,
                MinWidth = 130,
                Padding = new Thickness(16, 0, 16, 0),
                Cursor = Cursors.Hand,
                Background = ThemeBrush("AccentBrush"),
                Foreground = Brushes.White,
                BorderBrush = Brushes.Transparent,
                IsEnabled = false          // 滚到底才启用
            };
            _agreeBtn.Click += (s, e) =>
            {
                Accepted = true;
                Close();
            };
            btnRow.Children.Add(_agreeBtn);

            Grid.SetRow(btnRow, 2);
            grid.Children.Add(btnRow);

            _root.Child = grid;

            // 内容本来就短（窗口够大）时，直接启用按钮
            Loaded += (s, e) => UpdateButtons();
        }

        /// <summary>禁用「同意」时也给出原因，别让用户盯着灰按钮发愣</summary>
        private void UpdateButtons()
        {
            if (_agreeBtn == null) return;

            bool canAgree = _scrolledToBottom
                            || _scroll.ScrollableHeight <= 1;

            _agreeBtn.IsEnabled = canAgree;
            _agreeBtn.ToolTip = canAgree
                ? "我已阅读并理解上述风险，自愿使用本程序"
                : "请先滚动阅读完上述条款";
        }

        private void AddPoint(StackPanel parent, string num, string title, string text)
        {
            var box = new Border
            {
                // ⚠ 左右也要留边距，否则卡片会一直铺到窗口边缘，
                //   右边的文字被切掉、滚动条也会压在卡片上
                Margin = new Thickness(0, 0, 0, 14),
                Padding = new Thickness(14, 12, 14, 12),
                Background = ThemeBrush("PanelBgBrush"),
                BorderBrush = ThemeBrush("BorderBrush"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            var sp = new StackPanel();

            var head = new StackPanel { Orientation = Orientation.Horizontal };

            head.Children.Add(new Border
            {
                Width = 20, Height = 20,
                CornerRadius = new CornerRadius(10),
                Background = ThemeBrush("AccentBrush"),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                Child = new TextBlock
                {
                    Text = num,
                    FontSize = 11,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            });

            head.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = ThemeBrush("TextBrush"),
                VerticalAlignment = VerticalAlignment.Center
            });

            sp.Children.Add(head);

            sp.Children.Add(new TextBlock
            {
                Text = text,
                FontSize = 12,
                Margin = new Thickness(0, 6, 0, 0),
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Foreground = ThemeBrush("SubTextBrush")
            });

            box.Child = sp;
            parent.Children.Add(box);
        }

        private void OpenDisclaimerFile()
        {
            try
            {
                // 优先找程序目录，其次找数据目录
                string[] candidates =
                {
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DISCLAIMER.md"),
                    Path.Combine(AppPaths.Root, "DISCLAIMER.md")
                };

                foreach (var p in candidates)
                {
                    if (File.Exists(p))
                    {
                        Process.Start(new ProcessStartInfo(p) { UseShellExecute = true });
                        return;
                    }
                }

                MessageBox.Show("找不到 DISCLAIMER.md。\n\n" +
                                "完整条款也可以在本项目仓库里查看。",
                    "提示", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log.Ignore("UI", "打开免责声明文件", ex);
            }
        }

        /// <summary>
        /// 取主题画刷。
        ///
        /// ⚠ 这个窗口在 App.OnStartup 里创建，那时主题可能还没应用完，
        ///   TryFindResource 会返回 null —— 原来的兜底是 Brushes.Black，
        ///   结果「黑背景 + 黑文字」什么都看不见。
        ///
        /// 现在兜底改成「深色主题的合理默认值」，保证任何情况下文字都读得出来。
        /// </summary>
        /// <summary>
        /// 取画刷。
        ///
        /// ⚠ 这个窗口是「第一个弹出来的」—— 在 App.OnStartup 里创建，
        ///   那时还没走到主题应用那一步，Application.Current.Resources
        ///   里根本没有 BgBrush / TextBrush 这些键。
        ///
        ///   更麻烦的是 Styles.xaml 里有个隐式样式：
        ///       <Style TargetType="TextBlock">
        ///           <Setter Property="Foreground" Value="{DynamicResource TextBrush}"/>
        ///   资源没注册时这个 DynamicResource 求值失败，
        ///   文字就变成透明/黑色 —— 用户看到的就是「卡片里一片黑，什么都没有」。
        ///
        /// 所以这里不依赖主题，直接用一组固定的深色配色。
        /// 免责声明窗口生命周期很短，没必要跟着主题变。
        /// </summary>
        private static Brush ThemeBrush(string key)
        {
            // 注：先试着取主题（万一已加载），取不到就用固定值
            try
            {
                var b = Application.Current?.TryFindResource(key) as Brush;
                if (b != null) return b;
            }
            catch { }

            switch (key)
            {
                case "BgBrush": return Fixed(0x18, 0x19, 0x1C);
                case "PanelBgBrush": return Fixed(0x21, 0x23, 0x27);
                case "BorderBrush": return Fixed(0x2E, 0x31, 0x36);
                case "TextBrush": return Fixed(0xE8, 0xEA, 0xED);
                case "SubTextBrush": return Fixed(0x9A, 0x9F, 0xA8);
                case "AccentBrush": return Fixed(0x00, 0xBB, 0xF5);
                default: return Fixed(0xCC, 0xCC, 0xCC);
            }
        }

        /// <summary>冻结的实色画刷（避免隐式样式干扰）</summary>
        private static Brush Fixed(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }
    }
}

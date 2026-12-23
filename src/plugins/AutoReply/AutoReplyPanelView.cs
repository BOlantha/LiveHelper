using System;
using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveHelper.PluginApi;

namespace AutoReply
{
    /// <summary>
    /// 关键词命中面板：列出谁说了什么、命中了哪条规则。
    ///
    /// 只有设置页也能用，但有个小窗能实时看到命中情况更方便。
    /// </summary>
    public sealed class AutoReplyPanelView : UserControl, IPluginPanel, IPluginWindowStyle, IEmbeddablePanel
    {
        private readonly AutoReplyPlugin _plugin;
        private readonly PluginPalette _pal;
        private readonly ObservableCollection<HitRecord> _rows = new();
        private ListBox _list;
        private TextBlock _titleText;
        private Border _frame;
        private bool _embedded;

        public AutoReplyPanelView(AutoReplyPlugin plugin)
        {
            _plugin = plugin;
            _pal = PluginPalette.FromHost(this);

            Build();
        }

        // ── 窗口外观（和另外两个插件一致）──

        public string WindowTitle => "关键词提醒";
        public double WindowWidth => 320;
        public double WindowHeight => 340;
        public double WindowMinWidth => 240;
        public double WindowMinHeight => 200;
        public bool CompactChrome => true;

        /// <summary>无边框窗口，背景交给主程序保持透明</summary>
        public string WindowBackground => "Transparent";

        private void Build()
        {
            _frame = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = _pal.BgBrush,
                BorderBrush = _pal.BorderBrush,
                BorderThickness = new Thickness(1),
                ClipToBounds = true,
                Margin = new Thickness(3)
            };

            var root = new Grid { Margin = new Thickness(2, 0, 2, 0) };
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(42) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // 标题栏
            var bar = new Grid { Height = 42 };
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            bar.MouseLeftButtonDown += (s, e) =>
            {
                try
                {
                    if (_embedded) return;
                    var w = Window.GetWindow(this);
                    if (w != null) w.DragMove();
                }
                catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
            };

            _titleText = new TextBlock
            {
                Text = "关键词提醒",
                FontSize = 15,
                FontWeight = FontWeights.SemiBold,
                Foreground = _pal.TextBrush,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            };
            bar.Children.Add(_titleText);

            var btns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 0, 3, 0)
            };

            var clearBtn = MakeIconButton("🗑", "清空记录", (s, e) =>
            {
                _plugin.ClearHits();
                _rows.Clear();
            });
            btns.Children.Add(clearBtn);

            var closeBtn = MakeIconButton("✕", "关闭", (s, e) =>
            {
                try { Window.GetWindow(this)?.Close(); } catch { }
            });
            btns.Children.Add(closeBtn);

            Grid.SetColumn(btns, 1);
            bar.Children.Add(btns);

            Grid.SetRow(bar, 0);
            root.Children.Add(bar);

            // 命中列表
            _list = new ListBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = _pal.TextBrush,
                FontSize = 12
            };
            VirtualizingPanel.SetIsVirtualizing(_list, true);
            // 行内 Run 是命令式写入的，容器回收复用不会重建 Inlines → 会显示上一条内容
            VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Standard);
            VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);
            ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
            ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
            // 列表要能接收鼠标，否则滚轮滚不动。
            // 用 PreviewMouseLeftButtonDown 吞掉左键，避免选中/高亮。
            _list.IsHitTestVisible = true;
            _list.Focusable = false;
            _list.PreviewMouseLeftButtonDown += (s, e) =>
            {
                try
                {
                    if (e.OriginalSource is DependencyObject d && InScrollBar(d))
                        return;
                }
                catch { /* Run 不是 Visual，防全局异常 */ }
                e.Handled = true;
            };
            _list.ItemContainerStyle = PanelAppearance.CreatePlainListBoxItemStyle();
            _list.SelectionChanged += (s, e) =>
            {
                if (_list.SelectedIndex != -1) _list.SelectedIndex = -1;
            };
            _list.ItemsSource = _rows;

            _list.ItemTemplate = BuildRowTemplate();

            Grid.SetRow(_list, 1);
            root.Children.Add(_list);

            _frame.Child = root;

            var shell = new Grid
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
            };
            shell.Children.Add(_frame);
            Content = shell;

            Loaded += (s, e) =>
            {
                RestoreList();
                _plugin.Hit += OnHit;

                var w = Window.GetWindow(this);
                if (w != null && !_embedded)
                {
                    try { w.Topmost = false; } catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
                }
            };
        }

        private void RestoreList()
        {
            try
            {
                _rows.Clear();
                foreach (var h in _plugin.Hits) _rows.Add(h);

                // 新的在下面
                if (_list != null && _rows.Count > 0)
                    _list.ScrollIntoView(_rows[_rows.Count - 1]);
            }
            catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
        }

        private void OnHit(HitRecord hit)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    _rows.Add(hit);
                    if (_rows.Count > 200) _rows.RemoveAt(0);
                    _list?.ScrollIntoView(hit);
                }
                catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
            }));
        }

        private static bool InScrollBar(DependencyObject d)
        {
            while (d != null)
            {
                if (d is System.Windows.Controls.Primitives.ScrollBar) return true;
                d = System.Windows.Media.VisualTreeHelper.GetParent(d);
            }
            return false;
        }

        /// <summary>一行：时间 昵称 命中词 / 原文</summary>
        private DataTemplate BuildRowTemplate()
        {
            var tb = new FrameworkElementFactory(typeof(TextBlock));
            tb.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            tb.SetValue(TextBlock.FontSizeProperty, 12.0);
            tb.SetValue(FrameworkElement.MarginProperty, new Thickness(6, 3, 6, 3));

            tb.AddHandler(FrameworkElement.LoadedEvent, new RoutedEventHandler((s, e) =>
            {
                try
                {
                    var block = s as TextBlock;
                    var hit = block?.DataContext as HitRecord;
                    if (block == null || hit == null) return;
                    if (block.Inlines.Count > 0) return;

                    block.Inlines.Add(new System.Windows.Documents.Run(hit.TimeText + "  ")
                    {
                        Foreground = _pal.SubTextBrush
                    });
                    block.Inlines.Add(new System.Windows.Documents.Run(hit.UserName + ": ")
                    {
                        Foreground = _pal.AccentBrush,
                        FontWeight = FontWeights.SemiBold
                    });
                    block.Inlines.Add(new System.Windows.Documents.Run(hit.DanmakuText ?? "")
                    {
                        Foreground = _pal.TextBrush
                    });
                }
                catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
            }));

            return new DataTemplate(typeof(HitRecord)) { VisualTree = tb };
        }

        private Button MakeIconButton(string glyph, string tip, RoutedEventHandler onClick)
        {
            var tb = new TextBlock
            {
                Text = glyph,
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = _pal.TextBrush
            };

            var b = new Button
            {
                Content = tb,
                Width = 32,
                Height = 28,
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

            return b;
        }

        public void OnWindowClosed()
        {
            try { _plugin.Hit -= OnHit; } catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
        }

        public void SetEmbeddedMode(bool embedded)
        {
            _embedded = embedded;
            try
            {
                if (_frame != null)
                {
                    if (embedded)
                    {
                        _frame.CornerRadius = new CornerRadius(0);
                        _frame.BorderThickness = new Thickness(0);
                        _frame.Background = Brushes.Transparent;
                        _frame.Margin = new Thickness(0);
                    }
                }
            }
            catch (Exception ex) { _plugin.Context?.LogIgnore("忽略的异常", ex); }
        }
    }
}

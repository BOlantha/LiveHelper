using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using LiveHelper.PluginApi;

namespace Viewers
{
    public sealed partial class ViewersView : UserControl, IPluginPanel, IPluginWindowStyle,
        IWindowResizeControl, IEmbeddablePanel
    {
private sealed class DragState
    {
        public IntPtr Hwnd;

        public Point StartMouse;

        public int StartL;

        public int StartT;

        public bool Active;
    }

    private struct POINT
    {
        public int X;

        public int Y;
    }

    private struct RECT
    {
        public int Left;

        public int Top;

        public int Right;

        public int Bottom;
    }

    private bool _embedded;

    private FrameworkElement _titleBar;

    private readonly ViewerPlugin _plugin;

    private readonly ObservableCollection<ViewerRow> _rows = new ObservableCollection<ViewerRow>();

    private TextBlock _countLabel;

    private ListBox _list;

    private TextBlock _emptyHint;

    private Border _frame;

    private DispatcherTimer _timer;

    private DispatcherTimer _debounce;

    private DispatcherTimer _watchTimer;

    private readonly Dictionary<long, ViewerRow> _seen = new Dictionary<long, ViewerRow>();

    private readonly object _lock = new object();

    private bool _fetching;

    private bool _subscribed;

    private long _selfUid;

    private int _onlineNum;

    private bool _wasFullscreen;

    private Action<bool> _setResizable;

    private Window _settingsWindow;

    private Button _closeBtn;

    private Button _settingsBtn;

    private TextBlock _titleText;

    private TextBlock _onlineLabel;

    private Grid _subBar;

    private double _configuredShadowOpacity = 0.28;

    private DateTime _lastGeometrySave = DateTime.MinValue;

    private bool _locked;

    private DragState _drag;

    private DispatcherTimer _dragTimer;

    private EventHandler _dragFrameHandler;

    private const int VK_LBUTTON = 1;

    private const uint SWP_NOSIZE = 1;

    private const uint SWP_NOZORDER = 4;

    private const uint SWP_NOACTIVATE = 16;

    private EventHandler<DanmakuMessage> _onDanmaku;

    private EventHandler<EnterMessage> _onEnter;

    private EventHandler<GiftMessage> _onGift;

    private EventHandler<GuardMessage> _onGuard;

    private EventHandler<SuperChatMessage> _onSuperChat;

    private EventHandler _onWatchedChanged;

    private EventHandler<List<OnlineViewerInfo>> _onRank;

    private string _lastScheme;

    private PluginPalette _pal;

    private PluginPalette _chrome;

    public string WindowTitle => "房间观众";

    public double WindowWidth => 346.0;

    public double WindowHeight => 426.0;

    public double WindowMinWidth => 286.0;

    public double WindowMinHeight => 206.0;

    public bool CompactChrome => true;

    public string WindowBackground => null;

    private bool _pinned
    {
        get
        {
            return _plugin.Config.PinToTop;
        }
        set
        {
            if (_plugin.Config.PinToTop != value)
            {
                _plugin.Config.PinToTop = value;
                _plugin.SaveConfig();
            }
        }
    }

    public void SetEmbeddedMode(bool embedded)
    {
        bool embedded2 = _embedded;
        _embedded = embedded;
        if (embedded2 != embedded)
        {
            try
            {
                _pal = ChoosePalette();
                RebuildColors();
                if (_list != null)
                {
                    _list.ItemTemplate = BuildRowTemplate();
                    _list.ItemsSource = null;
                    _list.ItemsSource = _rows;
                }
            }
            catch (Exception ex)
            {
                _plugin.Context?.LogError("嵌入模式切换配色失败: " + ex.Message, null);
            }
        }
        if (_titleBar != null)
        {
            _titleBar.Visibility = (embedded ? Visibility.Collapsed : Visibility.Visible);
        }
        if (_frame != null)
        {
            if (embedded)
            {
                _frame.CornerRadius = new CornerRadius(0.0);
                _frame.BorderThickness = new Thickness(0.0);
                _frame.Background = Brushes.Transparent;
                _frame.Effect = null;
                _frame.Margin = new Thickness(0.0);
            }
            else
            {
                _frame.CornerRadius = new CornerRadius(10.0);
                _frame.BorderThickness = new Thickness(1.0);
                _frame.Margin = new Thickness(3.0);
                RebuildColors();
            }
        }
        if (embedded && _pinned)
        {
            _pinned = false;
            Window window = Window.GetWindow(this);
            if (window != null)
            {
                ApplyLockState(window, locked: false);
            }
        }
        _plugin.Context?.Log(embedded ? "在线观众：进入嵌入模式（关闭置顶/位置记忆/拖动/标题栏/窗口外观）" : "在线观众：退出嵌入模式");
    }

    /// <summary>
    /// 在线观众面板。
    ///
    /// ⚠ 本文件曾被误删过一部分，现从编译产物反编译恢复。
    ///   逻辑与原来完全一致，但变量命名和注释有损，见谅。
    ///   改动时请先确认编译通过再部署。
    /// </summary>
    public ViewersView(ViewerPlugin plugin)
    {
        _plugin = plugin;
        _pal = ChoosePalette();
        _configuredShadowOpacity = _pal.Text.R > 128 ? 0.45 : 0.22;

        _plugin.Context?.Log(
            $"配色={_plugin.Config.ColorScheme} " +
            $"背景=#{_pal.Bg.R:X2}{_pal.Bg.G:X2}{_pal.Bg.B:X2} " +
            $"文字=#{_pal.Text.R:X2}{_pal.Text.G:X2}{_pal.Text.B:X2}" +
            (IsBackgroundNearlyTransparent() ? "（背景透明→文字已反转）" : ""));

        InitFrame();

        var grid = BuildLayout();
        _frame.Child = grid;

        var shell = new Grid
        {
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            Margin = new Thickness(0.0)
        };
        shell.Children.Add(_frame);
        _frame.Margin = new Thickness(3.0);
        Content = shell;

        InitTimers();
    }

    /// <summary>外框 + 阴影（窗口无边框，圆角自己画）</summary>
    private void InitFrame()
    {
        _frame = new Border
        {
            CornerRadius = new CornerRadius(10.0),
            Background = new SolidColorBrush(WithAlpha(_pal.Bg, _plugin.Config.BackgroundOpacity)),
            BorderBrush = new SolidColorBrush(_pal.Border),
            BorderThickness = new Thickness(1.0),
            ClipToBounds = true,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };

        _frame.Effect = new DropShadowEffect
        {
            Color = Colors.Black,
            BlurRadius = 12.0,
            ShadowDepth = 0.0,
            Opacity = _configuredShadowOpacity,
            RenderingBias = RenderingBias.Performance
        };
    }

    /// <summary>四行布局：标题栏 / 副栏 / 观众列表 / 空提示</summary>
    private Grid BuildLayout()
    {
        var grid = new Grid
        {
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 标题栏
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 副栏
        grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1.0, GridUnitType.Star) }); // 列表
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });   // 底部

        _titleBar = BuildTitleBar();
        Grid.SetRow(_titleBar, 0);
        grid.Children.Add(_titleBar);

        BuildSubBar(grid);
        BuildViewerList(grid);

        return grid;
    }

    /// <summary>副栏：左边「在线榜」，右边「N 人在线」</summary>
    private void BuildSubBar(Grid grid)
    {
        _subBar = new Grid { Margin = new Thickness(12.0, 2.0, 12.0, 8.0) };
        _subBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.0, GridUnitType.Star) });
        _subBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _onlineLabel = new TextBlock
        {
            Text = "在线榜",
            FontSize = 12.0,
            Foreground = ChromeBrush("SubTextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };

        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        stack.Children.Add(_onlineLabel);
        _subBar.Children.Add(stack);

        _countLabel = new TextBlock
        {
            Text = "—",
            FontSize = 12.0,
            Foreground = ChromeBrush("SubTextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_countLabel, 1);
        _subBar.Children.Add(_countLabel);

        Grid.SetRow(_subBar, 1);
        grid.Children.Add(_subBar);
    }

    /// <summary>观众列表 + 空提示（叠在同一行）</summary>
    private void BuildViewerList(Grid grid)
    {
        _list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0.0),
            Foreground = Comm("TextBrush"),
            FontSize = 13.0,
            Padding = new Thickness(0.0)
        };
        VirtualizingPanel.SetIsVirtualizing(_list, true);
        VirtualizingPanel.SetVirtualizationMode(_list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(_list, ScrollUnit.Pixel);
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility(_list, ScrollBarVisibility.Auto);
        _list.Focusable = false;
        _list.MouseRightButtonUp += ViewerList_RightClick;

        // 列表能接收鼠标（滚轮才能滚动），但左键不要选中/高亮行。
        // 不能简单设 IsHitTestVisible=false —— 那样滚轮事件也收不到，列表演示就滚不动了。
        _list.PreviewMouseLeftButtonDown += (s, e) =>
        {
            try
            {
                if (e.OriginalSource is DependencyObject d &&
                    FindAncestor<System.Windows.Controls.Primitives.ScrollBar>(d) != null)
                    return;   // 滚动条仍然可以拖
            }
            catch { /* Run 不是 Visual，防全局异常 */ }
            e.Handled = true;   // 其余区域吞掉，不选中、不高亮
        };
        _list.ItemContainerStyle = PanelAppearance.CreatePlainListBoxItemStyle();
        _list.SelectionChanged += (s, e) =>
        {
            if (_list.SelectedIndex != -1) _list.SelectedIndex = -1;
        };
        _list.ItemsSource = _rows;
        _list.ItemTemplate = BuildRowTemplate();

        _lastScheme = (_plugin.Config.ColorScheme ?? "auto") + "|" +
                      (_plugin.Config.ShowAvatar ? "1" : "0");

        Grid.SetRow(_list, 2);
        grid.Children.Add(_list);

        _emptyHint = new TextBlock
        {
            Text = "还没有观众\n有人进房或发言后会出现在这里",
            FontSize = 12.0,
            TextAlignment = TextAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = Comm("SubTextBrush"),
            Margin = new Thickness(20.0),
            TextWrapping = TextWrapping.Wrap
        };
        Grid.SetRow(_emptyHint, 2);
        grid.Children.Add(_emptyHint);
    }
    /// <summary>三个定时器：刷新榜单 / 防抖刷新 / 观看状态轮询</summary>
    private void InitTimers()
    {
        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(Math.Max(5, _plugin.Config.RefreshSeconds))
        };
        _timer.Tick += async delegate
        {
            await RefreshAsync();
        };
        _debounce = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(1200.0)
        };
        _debounce.Tick += async delegate
        {
            _debounce.Stop();
            await RefreshAsync();
        };
        _watchTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.0)
        };
        _watchTimer.Tick += async delegate
        {
            await WatchStateAsync();
        };
        base.Loaded += async delegate
        {
            Subscribe();
            if (!_timer.IsEnabled)
            {
                _timer.Start();
            }
            if (!_watchTimer.IsEnabled)
            {
                _watchTimer.Start();
            }
            Window w = Window.GetWindow(this);
            if (_embedded)
            {
                _plugin.Context?.Log("在线观众：嵌入模式，跳过窗口位置/锁定处理");
                await RefreshAsync();
            }
            else
            {
                if (w != null)
                {
                    _locked = _plugin.Config.PinToTop;
                    ApplyLockState(w, _locked);
                    RestoreWindowGeometry(w);
                    ApplyOpacity(w);

                    // ⚠ 启动时窗口句柄可能还没建好，Topmost 会失效。
                    //   等 SourceInitialized（句柄已创建）再补一次，
                    //   然后 ContentRendered（完全显示）再确认一次。
                    if (w.IsInitialized)
                    {
                        ApplyLockState(w, _locked);
                    }
                    else
                    {
                        w.SourceInitialized += (ss, ee) =>
                        {
                            if (_plugin.Config.PinToTop)
                            {
                                _locked = true;
                                ApplyLockState(w, true);
                                _plugin.Context?.Log("置顶：SourceInitialized 补充设置");
                            }
                        };
                    }

                    w.ContentRendered += (ss, ee) =>
                    {
                        if (_plugin.Config.PinToTop && w.Topmost != true)
                        {
                            ApplyLockState(w, true);
                            _plugin.Context?.Log("置顶：ContentRendered 补正（原本丢了）");
                        }
                    };
                    w.LocationChanged += delegate
                    {
                        SaveWindowGeometry(w);
                    };
                    w.SizeChanged += delegate
                    {
                        SaveWindowGeometry(w);
                    };
                }
                await RefreshAsync();
            }
        };
    }

    private FrameworkElement BuildTitleBar()
    {
        Grid grid = new Grid
        {
            Height = 42.0,
            Background = Brushes.Transparent,
            Margin = new Thickness(0.0, 0.0, 0.0, 0.0)
        };
        grid.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            TryDragWindow(e);
        };
        _titleBar = grid;
        grid.Tag = "interactive";
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1.0, GridUnitType.Star)
        });
        grid.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(112.0)
        });
        _titleText = new TextBlock
        {
            Text = "房间观众",
            FontSize = 15.0,
            FontWeight = FontWeights.SemiBold,
            Foreground = ChromeBrush("TextBrush"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(14.0, 0.0, 0.0, 0.0)
        };
        TextBlock titleText = _titleText;
        Grid.SetColumn(titleText, 0);
        grid.Children.Add(titleText);
        StackPanel stackPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0.0, 0.0, 6.0, 0.0)
        };
        Button pinBtn = null;
        pinBtn = MakeIconButton("\ue785", "锁定面板（内容不可操作，防止误点）", delegate
        {
            if (IsForegroundBlockingLock())
            {
                _plugin.Context?.Log("前台有其他应用，忽略锁定操作");
            }
            else
            {
                _pinned = !_pinned;
                Window window2 = Window.GetWindow(this);
                if (window2 != null)
                {
                    ApplyLockState(window2, _pinned);
                }
                ApplyPinStyle(pinBtn, _pinned);
                _plugin.Context?.Log(_pinned ? "窗口已锁定：固定在最前，且不能拖动" : "窗口已解锁：可以拖动，会被其他窗口盖住");
            }
        }, "Segoe MDL2 Assets");
        ApplyPinStyle(pinBtn, _pinned);
        stackPanel.Children.Add(pinBtn);
        stackPanel.Children.Add(_settingsBtn = MakeIconButton("⚙", "设置", delegate
        {
            try
            {
                if (_settingsWindow != null && _settingsWindow.IsVisible)
                {
                    _settingsWindow.Activate();
                }
                else
                {
                    Window window = Window.GetWindow(this);
                    Window host = new Window
                    {
                        Title = "房间观众 设置",
                        Width = 480.0,
                        Height = 620.0,
                        WindowStartupLocation = WindowStartupLocation.Manual,
                        Background = new SolidColorBrush(PluginPalette.FromHost((FrameworkElement)this).Bg),
                        Content = (_plugin.CreateSettingsView() as UIElement)
                    };
                    if (window != null)
                    {
                        host.Left = window.Left + window.ActualWidth + 12.0;
                        host.Top = window.Top;
                    }
                    else
                    {
                        host.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                    }
                    _settingsWindow = host;
                    host.Closed += delegate
                    {
                        _settingsWindow = null;
                    };
                    host.SourceInitialized += delegate
                    {
                        ApplyDwmRoundCorners(host);
                    };
                    host.Show();
                }
            }
            catch (Exception ex)
            {
                _plugin.Context?.LogError("打开设置失败: " + ex.Message, null);
            }
        }));
        stackPanel.Children.Add(_closeBtn = MakeIconButton("✕", "关闭", delegate
        {
            try
            {
                Window.GetWindow(this)?.Close();
            }
            catch
            {
            }
        }));
        Grid.SetColumn(stackPanel, 1);
        grid.Children.Add(stackPanel);
        return grid;
    }

    private static void ApplyDwmRoundCorners(Window win)
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(win).Handle;
            if (handle != IntPtr.Zero)
            {
                int value = 2;
                DwmSetWindowAttribute(handle, 33, ref value, 4);
            }
        }
        catch
        {
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    public void BindResizeControl(Action<bool> setResizable)
    {
        _setResizable = setResizable;
    }

    public void OnGeometryChanged()
    {
        try
        {
            _lastGeometrySave = DateTime.MinValue;
            SaveWindowGeometry(Window.GetWindow(this));
        }
        catch
        {
        }
    }

    private void ApplyButtonLockState(bool locked)
    {
        try
        {
            if (_closeBtn != null)
            {
                _closeBtn.IsHitTestVisible = !locked;
                _closeBtn.Cursor = (locked ? Cursors.Arrow : Cursors.Hand);
                _closeBtn.Opacity = locked ? 0.35 : 1.0;
            }
            if (_settingsBtn != null)
            {
                _settingsBtn.IsHitTestVisible = !locked;
                _settingsBtn.Cursor = (locked ? Cursors.Arrow : Cursors.Hand);
                _settingsBtn.Opacity = locked ? 0.35 : 1.0;
            }
        }
        catch
        {
        }
    }

    private void ViewerList_RightClick(object sender, MouseButtonEventArgs e)
    {
        try
        {
            object originalSource = e.OriginalSource;
            object obj = FindAncestor<ListBoxItem>((DependencyObject)((originalSource is DependencyObject) ? originalSource : null))?.DataContext;
            ViewerRow row = obj as ViewerRow;
            if (row != null)
            {
                ContextMenu obj2 = new ContextMenu
                {
                    Items = 
                    {
                        (object)new MenuItem
                        {
                            Header = $"{row.Name}（uid {row.Uid}）",
                            IsEnabled = false
                        },
                        (object)new Separator()
                    }
                };
                MenuItem menuItem = new MenuItem
                {
                    Header = "禁言 1 小时"
                };
                menuItem.Click += async delegate
                {
                    await DoSilenceAsync(row, 1);
                };
                obj2.Items.Add(menuItem);
                MenuItem menuItem2 = new MenuItem
                {
                    Header = "禁言 24 小时"
                };
                menuItem2.Click += async delegate
                {
                    await DoSilenceAsync(row, 24);
                };
                obj2.Items.Add(menuItem2);
                MenuItem menuItem3 = new MenuItem
                {
                    Header = "永久禁言"
                };
                menuItem3.Click += async delegate
                {
                    await DoSilenceAsync(row, 0);
                };
                obj2.Items.Add(menuItem3);
                MenuItem menuItem4 = new MenuItem
                {
                    Header = "解除禁言"
                };
                menuItem4.Click += async delegate
                {
                    await DoUnsilenceAsync(row);
                };
                obj2.Items.Add(menuItem4);
                obj2.IsOpen = true;
                e.Handled = true;
            }
        }
        catch (Exception ex)
        {
            _plugin.Context?.LogError("观众右键菜单失败", ex);
        }
    }

    private async Task DoSilenceAsync(ViewerRow row, int hours)
    {
        if (row.Uid <= 0)
        {
            return;
        }
        string what = ((hours > 0) ? $"禁言 {hours} 小时" : "永久禁言");
        if (MessageBox.Show($"确定要对 {row.Name} {what}吗？", "房管", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
        {
            return;
        }
        try
        {
            IPluginContext context = _plugin.Context;
            ILiveModerator value = ((context != null) ? context.Moderator : null);
            if (value != null)
            {
                (bool, string) obj = await value.SilenceUserAsync(row.Uid, hours);
                bool item = obj.Item1;
                string item2 = obj.Item2;
                _plugin.Context?.Log($"{what} {row.Name}: {item2}");
                if (!item)
                {
                    MessageBox.Show(item2, "操作失败", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                }
            }
        }
        catch (Exception ex)
        {
            _plugin.Context?.LogError("禁言失败", ex);
        }
    }

    private async Task DoUnsilenceAsync(ViewerRow row)
    {
        if (row.Uid <= 0)
        {
            return;
        }
        try
        {
            IPluginContext context = _plugin.Context;
            ILiveModerator value = ((context != null) ? context.Moderator : null);
            if (value != null)
            {
                (bool, string) obj = await value.UnsilenceUserAsync(row.Uid);
                bool item = obj.Item1;
                string item2 = obj.Item2;
                _plugin.Context?.Log("解除禁言 " + row.Name + ": " + item2);
                if (!item)
                {
                    MessageBox.Show(item2, "操作失败", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                }
            }
        }
        catch (Exception ex)
        {
            _plugin.Context?.LogError("解除禁言失败", ex);
        }
    }

    private static T FindAncestor<T>(DependencyObject cur) where T : DependencyObject
    {
        while (cur != null)
        {
            T value = (T)(object)((cur is T) ? cur : null);
            if (value != null)
            {
                return value;
            }
            cur = VisualTreeHelper.GetParent(cur);
        }
        return default(T);
    }

    private Button MakeIconButton(string glyph, string tip, RoutedEventHandler onClick, string iconFont = null)
    {
        Button b = new Button
        {
            Width = 34.0,
            Height = 30.0,
            ToolTip = tip,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0.0),
            Cursor = Cursors.Hand
        };
        TextBlock tb = new TextBlock
        {
            Text = glyph,
            FontSize = 15.0,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            Foreground = ChromeBrush("TextBrush")
        };
        if (!string.IsNullOrEmpty(iconFont))
        {
            tb.FontFamily = new FontFamily(iconFont);
        }
        b.Content = tb;
        b.Click += onClick;
        Brush normalFg = Comm("TextBrush");
        SolidColorBrush hoverBg = new SolidColorBrush(_pal.Hover);
        b.MouseEnter += delegate
        {
            b.Background = hoverBg;
            tb.Foreground = Comm("AccentBrush");
        };
        b.MouseLeave += delegate
        {
            b.Background = Brushes.Transparent;
            tb.Foreground = normalFg;
        };
        return b;
    }

    private void RestoreWindowGeometry(Window w)
    {
        ViewerConfig config = _plugin.Config;
        if (!config.HasPosition)
        {
            return;
        }
        try
        {
            double virtualScreenWidth = SystemParameters.VirtualScreenWidth;
            double virtualScreenHeight = SystemParameters.VirtualScreenHeight;
            double virtualScreenLeft = SystemParameters.VirtualScreenLeft;
            double virtualScreenTop = SystemParameters.VirtualScreenTop;
            Rect value = new Rect(config.WindowLeft, config.WindowTop, Math.Max(config.WindowWidth, 200.0), Math.Max(config.WindowHeight, 150.0));
            Rect virtualRect = default(Rect);
            virtualRect = new Rect(virtualScreenLeft, virtualScreenTop, virtualScreenWidth, virtualScreenHeight);
            Rect currentRect = Rect.Intersect(value, virtualRect);
            if (currentRect.IsEmpty || !(currentRect.Width > 60.0) || !(currentRect.Height > 40.0))
            {
                _plugin.Context?.Log("上次的窗口位置已不在屏幕内，改为居中显示");
                return;
            }
            if (config.WindowWidth > 0.0)
            {
                w.Width = config.WindowWidth;
            }
            if (config.WindowHeight > 0.0)
            {
                w.Height = config.WindowHeight;
            }
            w.Left = config.WindowLeft;
            w.Top = config.WindowTop;
            _plugin.Context?.Log($"恢复窗口位置: {config.WindowLeft:F0},{config.WindowTop:F0} {config.WindowWidth:F0}x{config.WindowHeight:F0}");
        }
        catch (Exception ex)
        {
            _plugin.Context?.Log("恢复窗口位置失败: " + ex.Message);
        }
    }

    private void SaveWindowGeometry(Window w)
    {
        if (w == null || _embedded || w.WindowState == WindowState.Minimized || (DateTime.Now - _lastGeometrySave).TotalMilliseconds < 800.0)
        {
            return;
        }
        _lastGeometrySave = DateTime.Now;
        try
        {
            ViewerConfig config = _plugin.Config;
            double offset = w.Left;
            double topDelta = w.Top;
            double rectRight = w.Width;
            double rectBottom = w.Height;
            try
            {
                IntPtr handle = new WindowInteropHelper(w).Handle;
                if (handle != IntPtr.Zero && GetWindowRect(handle, out var rect))
                {
                    Matrix value = ((HwndSource.FromHwnd(handle)?.CompositionTarget?.TransformFromDevice) ?? Matrix.Identity);
                    offset = (double)rect.Left * value.M11;
                    topDelta = (double)rect.Top * value.M22;
                    rectRight = (double)(rect.Right - rect.Left) * value.M11;
                    rectBottom = (double)(rect.Bottom - rect.Top) * value.M22;
                }
            }
            catch
            {
            }
            if (!config.HasPosition || !(Math.Abs(config.WindowLeft - offset) < 1.0) || !(Math.Abs(config.WindowTop - topDelta) < 1.0) || !(Math.Abs(config.WindowWidth - rectRight) < 1.0) || !(Math.Abs(config.WindowHeight - rectBottom) < 1.0))
            {
                config.HasPosition = true;
                config.WindowLeft = offset;
                config.WindowTop = topDelta;
                config.WindowWidth = rectRight;
                config.WindowHeight = rectBottom;
                _plugin.SaveConfig();
            }
        }
        catch
        {
        }
    }


    private void Subscribe()
    {
        if (_subscribed)
        {
            return;
        }
        IPluginContext context = _plugin.Context;
        if (context == null)
        {
            return;
        }
        _selfUid = context.SelfUid;
        _subscribed = true;
        _onDanmaku = delegate
        {
            OnSomeoneActive();
        };
        _onEnter = delegate
        {
            OnSomeoneActive();
        };
        _onGift = delegate
        {
            OnSomeoneActive();
        };
        _onGuard = delegate
        {
            OnSomeoneActive();
        };
        _onSuperChat = delegate
        {
            OnSomeoneActive();
        };
        _onWatchedChanged = delegate
        {
            OnSomeoneActive();
        };
        context.DanmakuReceived += _onDanmaku;
        context.EnterReceived += _onEnter;
        context.GiftReceived += _onGift;
        context.GuardReceived += _onGuard;
        context.SuperChatReceived += _onSuperChat;
        context.WatchedCountChanged += _onWatchedChanged;
        _onRank = delegate(object s, List<OnlineViewerInfo> list)
        {
            Ui(delegate
            {
                ApplyRank(list);
            });
        };
        context.OnlineRankUpdated += _onRank;
    }

    public void Detach()
    {
        Stop();
        IPluginContext context = _plugin.Context;
        if (context != null && _subscribed)
        {
            try
            {
                if (_onDanmaku != null)
                {
                    context.DanmakuReceived -= _onDanmaku;
                }
                if (_onEnter != null)
                {
                    context.EnterReceived -= _onEnter;
                }
                if (_onGift != null)
                {
                    context.GiftReceived -= _onGift;
                }
                if (_onGuard != null)
                {
                    context.GuardReceived -= _onGuard;
                }
                if (_onSuperChat != null)
                {
                    context.SuperChatReceived -= _onSuperChat;
                }
                if (_onWatchedChanged != null)
                {
                    context.WatchedCountChanged -= _onWatchedChanged;
                }
                if (_onRank != null)
                {
                    context.OnlineRankUpdated -= _onRank;
                }
            }
            catch
            {
            }
        }
        _subscribed = false;
    }

    private void OnSomeoneActive()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private async Task WatchStateAsync()
    {
        bool full = IsFullscreenSafe();

        // 退出全屏时清掉可能卡住的标志
        if (full != _wasFullscreen && !full)
        {
            _fetching = false;
        }

        if (_wasFullscreen && !full)
        {
            _plugin.Context?.Log("退出全屏 → 恢复刷新和计时器");

            // 1) 立刻恢复计时器（全屏期间可能被外部逻辑停掉了）
            try
            {
                if (_timer != null && !_timer.IsEnabled)
                {
                    _timer.Start();
                }
            }
            catch (Exception ex) { _plugin.Context?.LogIgnore("重启计时器", ex); }

            // 2) 清掉可能卡住的 _fetching 标志 ——
            //    全屏期间有一次请求如果抛异常没走到 finally，
            //    这个标志会一直是 true，之后所有刷新都被拦截。
            _fetching = false;

            // 3) 立刻刷一次，不等下一个周期
            await RefreshAsync(force: true);
        }
        _wasFullscreen = full;
    }

    private async Task RefreshAsync(bool force = false)
    {
        // force=true：退出全屏后强制刷一次，跳过「全屏暂停」判断。
        // 否则刚退出全屏时检测器可能还没反应过来，又被自己拦掉。
        if (!force && (_fetching || (!_pinned && _plugin.Config.PauseOnFullscreen && IsFullscreenSafe())))
        {
            return;
        }
        IPluginContext context = _plugin.Context;
        IViewerService value = ((context != null) ? context.Viewers : null);
        if (value == null)
        {
            return;
        }
        _fetching = true;
        try
        {
            OnlineSnapshotInfo snap = await value.FetchAsync(_plugin.Config.PageSize);
            if (snap == null)
            {
                return;
            }
            int offset = snap.OnlineNum;
            if (offset <= 0)
            {
                IPluginContext context2 = _plugin.Context;
                offset = ((context2 != null) ? context2.LastOnlineCount : 0);
            }
            _onlineNum = offset;

            // ⚠ 更新控件必须回到 UI 线程。
            //   原来这两行写在外面（await 之后可能已经不是 UI 线程了），
            //   赋值静默失败或抛异常，结果「N 人在线」永远不刷新。
            Ui(delegate
            {
                _countLabel.Text = ((offset > 0) ? $"{offset} 人在线" : "—");
            });

            Ui(delegate
            {
                ApplyRank(((IEnumerable<OnlineViewerInfo>)snap.Viewers).Select((Func<OnlineViewerInfo, OnlineViewerInfo>)((OnlineViewerInfo v) => new OnlineViewerInfo
                {
                    Uid = v.Uid,
                    Name = v.Name,
                    Face = v.Face,
                    Score = v.Score,
                    Rank = v.Rank,
                    MedalName = v.MedalName,
                    MedalLevel = v.MedalLevel,
                    MedalColor = v.MedalColor,
                    MedalColorStart = v.MedalColorStart,
                    MedalColorEnd = v.MedalColorEnd,
                    MedalBorderColor = v.MedalBorderColor,
                    GuardLevel = v.GuardLevel
                })).ToList());
            });
        }
        catch (Exception ex)
        {
            _plugin.Context?.LogError("刷新在线观众失败: " + ex.Message, null);
        }
        finally
        {
            _fetching = false;
        }
    }

    /// <summary>
    /// 收到在线榜快照，更新列表。
    /// 每次都是完整快照，直接整表替换，不是增量合并。
    /// </summary>
    private void ApplyRank(List<OnlineViewerInfo> list)
    {
        if (list == null)
        {
            return;
        }

        var dictionary = new Dictionary<long, ViewerRow>();

        foreach (OnlineViewerInfo item in list)
        {
            if (item.Uid <= 0 || string.IsNullOrWhiteSpace(item.Name) || item.Uid == _selfUid)
            {
                continue;
            }

            ViewerRow value;
            lock (_lock)
            {
                if (!_seen.TryGetValue(item.Uid, out value))
                {
                    value = new ViewerRow
                    {
                        Uid = item.Uid
                    };
                    value.SetDispatcher(((DispatcherObject)this).Dispatcher);
                    value.SetFaceResolver((long u) => _plugin.Context.GetUserFaceAsync(u));
                }
                else
                {
                    _seen.Remove(item.Uid);
                }
            }
            value.Apply(item.Name, item.Face, item.MedalName, item.MedalLevel, item.GuardLevel, item.Score, item.MedalColor, item.MedalColorStart, item.MedalColorEnd, item.MedalBorderColor, item.WealthLevel);
            value.SetRank(item.Rank);
            dictionary[item.Uid] = value;
        }
        lock (_lock)
        {
            _seen.Clear();
            foreach (KeyValuePair<long, ViewerRow> item2 in dictionary)
            {
                _seen[item2.Key] = item2.Value;
            }
        }
        Rebuild();
    }

    /// <summary>
    /// 重建列表：把 _seen 里缓存的观众按贡献值排序后同步到界面。
    /// </summary>
    private void Rebuild()
    {
        List<ViewerRow> list;
        lock (_lock)
        {
            list = (from r in _seen.Values
                orderby (r.Rank <= 0) ? int.MaxValue : r.Rank, r.LastSeen descending
                select r).ToList();
        }

        SyncRows(list);
        _emptyHint.Visibility = ((list.Count != 0) ? Visibility.Collapsed : Visibility.Visible);
    }

    private void SyncRows(List<ViewerRow> sorted)
    {
        // 数量一样时再逐个比对，完全一致就不用刷新界面
        if (_rows.Count == sorted.Count)
        {
            bool unchanged = true;
            for (int i = 0; i < sorted.Count; i++)
            {
                if (_rows[i] != sorted[i])
                {
                    unchanged = false;
                    break;
                }
            }
            if (unchanged)
            {
                return;
            }
        }
        HashSet<ViewerRow> hashSet = new HashSet<ViewerRow>(sorted);
        for (int offset = _rows.Count - 1; offset >= 0; offset--)
        {
            if (!hashSet.Contains(_rows[offset]))
            {
                _rows.RemoveAt(offset);
            }
        }
        for (int j = 0; j < sorted.Count; j++)
        {
            ViewerRow viewerRow = sorted[j];
            if (j >= _rows.Count || _rows[j] != viewerRow)
            {
                int topDelta = _rows.IndexOf(viewerRow);
                if (topDelta >= 0)
                {
                    _rows.Move(topDelta, j);
                }
                else
                {
                    _rows.Insert(j, viewerRow);
                }
            }
        }
    }

    private void Ui(Action a)
    {
        if (!((DispatcherObject)this).Dispatcher.CheckAccess())
        {
            ((DispatcherObject)this).Dispatcher.BeginInvoke((Delegate)a, Array.Empty<object>());
        }
        else
        {
            a();
        }
    }

    private static bool IsFullscreenSafe()
    {
        try
        {
            return FullscreenHelper.IsFullscreen();
        }
        catch
        {
            return false;
        }
    }

    private static bool IsForegroundBlockingLock()
    {
        try
        {
            return FullscreenHelper.IsImmersiveForeground();
        }
        catch
        {
            return false;
        }
    }

    private Brush ChromeBrush(string key)
    {
        PluginPalette value = _chrome ?? _pal ?? PluginPalette.Fallback();
        return key switch
        {
            "TextBrush" => new SolidColorBrush(value.Text), 
            "SubTextBrush" => new SolidColorBrush(value.SubText), 
            "AccentBrush" => new SolidColorBrush(value.Accent), 
            "BorderBrush" => new SolidColorBrush(value.Border), 
            _ => new SolidColorBrush(value.Text), 
        };
    }

    private Brush Comm(string key)
    {
        PluginPalette value = _pal ?? PluginPalette.Fallback();
        return key switch
        {
            "BgBrush" => new SolidColorBrush(value.Bg), 
            "PanelBgBrush" => new SolidColorBrush(value.Bg), 
            "TextBrush" => new SolidColorBrush(value.Text), 
            "SubTextBrush" => new SolidColorBrush(value.SubText), 
            "AccentBrush" => new SolidColorBrush(value.Accent), 
            "BorderBrush" => new SolidColorBrush(value.Border), 
            _ => new SolidColorBrush(value.Text), 
        };
    }

    private double MinReadableOpacity()
    {
        try
        {
            return (_pal != null && _pal.IsDarkBg) ? 0.8 : 0.55;
        }
        catch
        {
            return 0.8;
        }
    }

    /// <summary>
    /// 应用背景不透明度。
    ///
    /// ⚠ 边框宽度和颜色必须一起清：
    ///   只设 BorderThickness=0 而留着深色 BorderBrush，
    ///   WPF 仍会画出边框，用户看到的就是「一圈纯黑的框」。
    /// </summary>
    private void ApplyOpacity(Window w)
    {
        if (_embedded || w == null) return;

        try
        {
            w.Opacity = 1.0;   // 只让背景淡，文字始终不透明

            // 统一用公共实现：背景 + 边框一起按透明度处理
            PanelAppearance.ApplyBackground(
                _frame, _pal, _plugin.Config.BackgroundOpacity, false);

            ApplyTextBackdrop(PanelAppearance.IsNearlyTransparent(_plugin.Config.BackgroundOpacity));

            _plugin.Context?.Log(
                $"透明度: 设置={_plugin.Config.BackgroundOpacity:P0}（文字始终不透明）");
        }
        catch (Exception ex)
        {
            _plugin.Context?.Log("应用透明度失败: " + ex.Message);
        }
    }

    private void ApplyTextBackdrop(bool needBackdrop)
    {
        try
        {
            if (_list != null)
            {
                _list.Background = Brushes.Transparent;
                if (_subBar != null)
                {
                    _subBar.Background = Brushes.Transparent;
                }
            }
        }
        catch
        {
        }
    }

    public void ApplyConfig()
    {
        try
        {
            _pal = ChoosePalette();
            RebuildColors();
            try
            {
                if (_timer != null)
                {
                    TimeSpan timeSpan = TimeSpan.FromSeconds(Math.Max(5, _plugin.Config.RefreshSeconds));
                    if (_timer.Interval != timeSpan)
                    {
                        bool isEnabled = _timer.IsEnabled;
                        _timer.Stop();
                        _timer.Interval = timeSpan;
                        if (isEnabled)
                        {
                            _timer.Start();
                        }
                        _plugin.Context?.Log($"刷新间隔已更新为 {timeSpan.TotalSeconds:F0} 秒");
                    }
                }
            }
            catch
            {
            }
            Window window = Window.GetWindow(this);
            if (window != null)
            {
                ApplyOpacity(window);
            }
            _plugin.Context?.Log("面板已按新配置刷新");
        }
        catch (Exception ex)
        {
            _plugin.Context?.LogError("刷新配置失败: " + ex.Message, null);
        }
    }

    /// <summary>
    /// 把当前配色重新刷到所有已有控件上。
    ///
    /// 控件的颜色是创建时设的，不重建就永远是旧颜色 ——
    /// 改配色看不到变化就是这个原因。
    /// </summary>
    private void RebuildColors()
    {
        _configuredShadowOpacity = _pal.Text.R > 128 ? 0.45 : 0.22;

        if (_frame != null && !_embedded)
        {
            // 统一用公共实现：背景 + 边框一起按透明度处理
            // （不能直接 _pal.Bg，那是实色，会把用户调的透明度覆盖掉）
            PanelAppearance.ApplyBackground(
                _frame, _pal, _plugin.Config.BackgroundOpacity, false);

            _frame.Effect = new DropShadowEffect
            {
                Color = Colors.Black,
                BlurRadius = 12.0,
                ShadowDepth = 0.0,
                Opacity = _configuredShadowOpacity,
                RenderingBias = RenderingBias.Performance
            };
        }
        PluginPalette value = _chrome ?? _pal;
        if (_titleText != null)
        {
            _titleText.Foreground = new SolidColorBrush(value.Text);
        }
        if (_onlineLabel != null)
        {
            _onlineLabel.Foreground = new SolidColorBrush(value.SubText);
        }
        if (_countLabel != null)
        {
            _countLabel.Foreground = new SolidColorBrush(value.SubText);
        }
        if (_emptyHint != null)
        {
            _emptyHint.Foreground = new SolidColorBrush(_pal.SubText);
        }
        if (_list != null)
        {
            _list.Foreground = new SolidColorBrush(_pal.Text);
        }
        Button[] array = new Button[2] { _closeBtn, _settingsBtn };
        foreach (Button button in array)
        {
            if (button != null && button.Content is TextBlock textBlock)
            {
                textBlock.Foreground = new SolidColorBrush(_pal.Text);
            }
        }
        string text = (_plugin.Config.ColorScheme ?? "auto") + "|" + (_plugin.Config.ShowAvatar ? "1" : "0");
        if (_list != null && _lastScheme != text)
        {
            _lastScheme = text;
            _list.ItemTemplate = BuildRowTemplate();
            _list.ItemsSource = null;
            _list.ItemsSource = _rows;
        }
    }

    private static Color WithAlpha(Color c, double opacity)
    {
        if (opacity >= 1.0)
        {
            return c;
        }
        return Color.FromArgb((byte)Math.Clamp((int)Math.Round(opacity * 255.0), 0, 255), c.R, c.G, c.B);
    }

    private PluginPalette ChoosePalette()
    {
        string scheme = "auto";
        try { scheme = _plugin.Config.ColorScheme ?? "auto"; }
        catch (Exception ex) { _plugin.Context?.LogIgnore("读取配色方案", ex); }

        // 统一用公共实现：嵌入时跟随主程序，否则按用户选的方案
        var pal = PanelAppearance.Choose(this, scheme, _embedded);

        // 标题栏/按钮用同一份（它们下面垫着实色底）
        _chrome = pal;

        return pal;
    }

    private Color EffectiveBg(Color bg)
    {
        try
        {
            double offset = ActualBackgroundOpacity();
            return Color.FromRgb((byte)Math.Clamp((double)(int)bg.R * offset + 245.0 * (1.0 - offset), 0.0, 255.0), (byte)Math.Clamp((double)(int)bg.G * offset + 245.0 * (1.0 - offset), 0.0, 255.0), (byte)Math.Clamp((double)(int)bg.B * offset + 247.0 * (1.0 - offset), 0.0, 255.0));
        }
        catch
        {
            return bg;
        }
    }

    private bool IsBackgroundNearlyTransparent()
    {
        try
        {
            return _plugin.Config.BackgroundOpacity < 0.25;
        }
        catch
        {
            return false;
        }
    }

    private double ActualBackgroundOpacity()
    {
        try
        {
            double backgroundOpacity = _plugin.Config.BackgroundOpacity;
            if (_embedded)
            {
                return 1.0;
            }
            return (backgroundOpacity < 0.02) ? 0.12 : backgroundOpacity;
        }
        catch
        {
            return 1.0;
        }
    }

    private bool NeedsTextOutline()
    {
        try
        {
            if (_embedded)
            {
                return false;
            }
            return _plugin.Config.BackgroundOpacity < 0.6;
        }
        catch
        {
            return false;
        }
    }

    public void Stop()
    {
        try
        {
            DispatcherTimer timer = _timer;
            if (timer != null)
            {
                timer.Stop();
            }
        }
        catch
        {
        }
        try
        {
            DispatcherTimer debounce = _debounce;
            if (debounce != null)
            {
                debounce.Stop();
            }
        }
        catch
        {
        }
        try
        {
            DispatcherTimer watchTimer = _watchTimer;
            if (watchTimer != null)
            {
                watchTimer.Stop();
            }
        }
        catch
        {
        }
    }

    public void OnWindowClosed()
    {
        try
        {
            _lastGeometrySave = DateTime.MinValue;
            SaveWindowGeometry(Window.GetWindow(this));
        }
        catch
        {
        }
        try
        {
            bool flag = false;
            try
            {
                WindowCollection windowCollection = Application.Current?.Windows;
                if (windowCollection != null)
                {
                    for (int i = 0; i < windowCollection.Count; i++)
                    {
                        Window window = windowCollection[i];
                        if (window != null && window.Title == "LiveHelper" && window.IsVisible)
                        {
                            flag = true;
                            break;
                        }
                    }
                }
            }
            catch
            {
            }
            if (flag)
            {
                _plugin.Config.AutoOpen = false;
                _plugin.SaveConfig();
            }
        }
        catch
        {
        }
        // ⚠ 不能只 Stop 定时器：_subscribed 还保持 true，之后任意弹幕事件
        //   会通过 OnSomeoneActive 重新启动 _debounce → 关闭的窗口继续刷在线榜。
        //   Detach() 里会 Stop() 并退订全部事件、_subscribed=false。
        Detach();
        _plugin.ForgetView(this);
    }

    private FrameworkElementFactory BuildOutlinedText(string bindingPath, double size, Brush fill, Thickness? margin)
    {
        if (!NeedsTextOutline())
        {
            FrameworkElementFactory frameworkElementFactory = new FrameworkElementFactory(typeof(TextBlock));
            frameworkElementFactory.SetValue(TextBlock.FontSizeProperty, size);
            frameworkElementFactory.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            frameworkElementFactory.SetValue(TextBlock.TextProperty, new Binding(bindingPath));
            frameworkElementFactory.SetValue(TextBlock.ForegroundProperty, fill);
            if (margin.HasValue)
            {
                frameworkElementFactory.SetValue(FrameworkElement.MarginProperty, margin.Value);
            }
            return frameworkElementFactory;
        }
        Color color = (fill as SolidColorBrush)?.Color ?? Colors.White;
        Color color2 = ((0.299 * (double)(int)color.R + 0.587 * (double)(int)color.G + 0.114 * (double)(int)color.B > 140.0) ? Colors.Black : Colors.White);
        color2 = Color.FromArgb(102, color2.R, color2.G, color2.B);
        SolidColorBrush value = new SolidColorBrush(color2);
        FrameworkElementFactory frameworkElementFactory2 = new FrameworkElementFactory(typeof(Grid));
        if (margin.HasValue)
        {
            frameworkElementFactory2.SetValue(FrameworkElement.MarginProperty, margin.Value);
        }
        List<int[]> list = new List<int[]>();
        int offset = (true ? 1 : 2);
        for (int i = -offset; i <= offset; i++)
        {
            for (int j = -offset; j <= offset; j++)
            {
                if ((i != 0 || j != 0) && (offset != 2 || Math.Abs(i) > 1 || Math.Abs(j) > 1))
                {
                    list.Add(new int[2] { i, j });
                }
            }
        }
        foreach (int[] item in list)
        {
            FrameworkElementFactory frameworkElementFactory3 = new FrameworkElementFactory(typeof(TextBlock));
            frameworkElementFactory3.SetValue(TextBlock.FontSizeProperty, size);
            frameworkElementFactory3.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            frameworkElementFactory3.SetValue(TextBlock.ForegroundProperty, value);
            frameworkElementFactory3.SetValue(TextBlock.TextProperty, new Binding(bindingPath));
            frameworkElementFactory3.SetValue(FrameworkElement.MarginProperty, new Thickness(item[0], item[1], 0.0, 0.0));
            frameworkElementFactory2.AppendChild(frameworkElementFactory3);
        }
        FrameworkElementFactory frameworkElementFactory4 = new FrameworkElementFactory(typeof(TextBlock));
        frameworkElementFactory4.SetValue(TextBlock.FontSizeProperty, size);
        frameworkElementFactory4.SetValue(TextBlock.FontWeightProperty, FontWeights.Normal);
        frameworkElementFactory4.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
        frameworkElementFactory4.SetValue(TextBlock.ForegroundProperty, fill);
        frameworkElementFactory4.SetValue(TextBlock.TextProperty, new Binding(bindingPath));
        frameworkElementFactory2.AppendChild(frameworkElementFactory4);
        return frameworkElementFactory2;
    }

    private DataTemplate BuildRowTemplate()
    {
        // ⚠ 用 XAML 字符串构造模板，不用 FrameworkElementFactory。
        //
        //   原因：FrameworkElementFactory 加 ColumnDefinition 是无效的 ——
        //   Grid 的列定义在 XAML 里叫 <Grid.ColumnDefinitions>，
        //   用 AppendChild 塞一个 ColumnDefinition 进去不会生效，
        //   结果就是「数据有、控件有、行画不出来」。
        //
        //   之前这个 bug 一直存在，只是某些主题/尺寸下看不出来。
        string xaml = @"
<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
              xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Grid Margin='10,3,10,3'>
    <Grid.ColumnDefinitions>
      <ColumnDefinition Width='16'/>
      <ColumnDefinition Width='__AVCOL__'/>
      <ColumnDefinition Width='*'/>
      <ColumnDefinition Width='Auto'/>
    </Grid.ColumnDefinitions>

    <!-- 排名 -->
    <TextBlock Grid.Column='0' FontSize='12' Foreground='__SUB__'
               TextAlignment='Center' VerticalAlignment='Center'
               Text='{Binding RankText}'/>

    <!-- 头像：Ellipse 填充 ImageBrush 才是正圆（Border.CornerRadius 裁不干净图片四角） -->
    <Ellipse Grid.Column='1' Width='__AVSIZE__' Height='__AVSIZE__'
             VerticalAlignment='Center'
             Fill='{Binding AvatarBrush}'
             Visibility='__AVATARVIS__'/>

    <!-- 昵称在上，粉丝牌和等级在下 -->
    <StackPanel Grid.Column='2' Margin='8,0,4,0' VerticalAlignment='Center'>
      <TextBlock Text='{Binding Name}' FontSize='13' Foreground='__TEXT__'
                 TextTrimming='CharacterEllipsis' TextWrapping='NoWrap'/>
      <StackPanel Orientation='Horizontal' Margin='0,3,0,0'
                  Visibility='{Binding MedalVisibility}'>
        <Border Background='{Binding MedalBackground}'
                BorderBrush='{Binding MedalBorder}'
                BorderThickness='1' CornerRadius='3'
                Padding='4,0,4,1' Margin='0,0,4,0'
                VerticalAlignment='Center'>
          <TextBlock Text='{Binding MedalBadgeText}' FontSize='9' Foreground='White'/>
        </Border>
        <TextBlock Text='{Binding LevelText}' FontSize='10' Foreground='__SUB__'
                   VerticalAlignment='Center'/>
      </StackPanel>
    </StackPanel>

    <!-- 贡献值 -->
    <TextBlock Grid.Column='3' Text='{Binding ScoreText}' FontSize='11'
               Foreground='__SUB__' VerticalAlignment='Center'
               HorizontalAlignment='Right'/>
  </Grid>
</DataTemplate>";

        try
        {
            string textColor = ColorHex(Comm("TextBrush"));
            string subColor = ColorHex(Comm("SubTextBrush"));

            // 头像开关：关掉时把尺寸和可见性一起改，
            // 只改 Visibility 会留下 22px 的空白列
            bool showAvatar = _plugin.Config.ShowAvatar;
            string avSize = showAvatar ? "32" : "0";
            string avVis = showAvatar ? "Visible" : "Collapsed";
            string avCol = showAvatar ? "Auto" : "0";

            // ⚠ 用 __XXX__ 这种显式占位符，不用 {0}/{1} ——
            //   XAML 里 {Binding} 也是花括号，替换顺序一乱就会把绑定语法搞坏。
            string filled = xaml.Replace("__TEXT__", textColor)
                                .Replace("__SUB__", subColor)
                                .Replace("__AVSIZE__", avSize)
                                .Replace("__AVATARVIS__", avVis)
                                .Replace("__AVCOL__", avCol);

            var template = (DataTemplate)System.Windows.Markup.XamlReader.Parse(filled);

            return template;
        }
        catch (Exception ex)
        {
            _plugin.Context?.LogError("构建行模板失败: " + ex.Message, ex);
            return new DataTemplate(typeof(ViewerRow));
        }
    }

    /// <summary>把画刷转成 XAML 里的 #RRGGBB，供模板字符串拼接</summary>
    private static string ColorHex(Brush b)
    {
        if (b is SolidColorBrush scb) return $"#{scb.Color.R:X2}{scb.Color.G:X2}{scb.Color.B:X2}";
        return "#E8EAED";
    }

    }
}

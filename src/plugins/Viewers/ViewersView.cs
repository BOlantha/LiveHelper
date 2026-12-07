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
    public sealed class ViewersView : UserControl, IPluginPanel, IPluginWindowStyle,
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

    private readonly TextBlock _countLabel;

    private readonly ListBox _list;

    private readonly TextBlock _emptyHint;

    private readonly Border _frame;

    private readonly DispatcherTimer _timer;

    private readonly DispatcherTimer _debounce;

    private readonly DispatcherTimer _watchTimer;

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
                IPluginContext context = _plugin.Context;
                if (context != null)
                {
                    context.LogError("嵌入模式切换配色失败: " + ex.Message, (Exception)null);
                }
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
            Window window = Window.GetWindow((DependencyObject)(object)this);
            if (window != null)
            {
                ApplyLockState(window, locked: false);
            }
        }
        IPluginContext context2 = _plugin.Context;
        if (context2 != null)
        {
            context2.Log(embedded ? "在线观众：进入嵌入模式（关闭置顶/位置记忆/拖动/标题栏/窗口外观）" : "在线观众：退出嵌入模式");
        }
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
        _configuredShadowOpacity = ((_pal.Text.R > 128) ? 0.45 : 0.22);
        IPluginContext context = _plugin.Context;
        if (context != null)
        {
            context.Log($"配色={_plugin.Config.ColorScheme} 背景=#{_pal.Bg.R:X2}{_pal.Bg.G:X2}{_pal.Bg.B:X2} 文字=#{_pal.Text.R:X2}{_pal.Text.G:X2}{_pal.Text.B:X2}" + (IsBackgroundNearlyTransparent() ? "（背景透明→文字已反转）" : ""));
        }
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
        Grid grid = new Grid
        {
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        grid.RowDefinitions.Add(new RowDefinition
        {
            Height = GridLength.Auto
        });
        grid.RowDefinitions.Add(new RowDefinition
        {
            Height = GridLength.Auto
        });
        grid.RowDefinitions.Add(new RowDefinition
        {
            Height = new GridLength(1.0, GridUnitType.Star)
        });
        grid.RowDefinitions.Add(new RowDefinition
        {
            Height = GridLength.Auto
        });
        _titleBar = BuildTitleBar();
        Grid.SetRow(_titleBar, 0);
        grid.Children.Add(_titleBar);
        _subBar = new Grid
        {
            Margin = new Thickness(12.0, 2.0, 12.0, 8.0)
        };
        Grid subBar = _subBar;
        subBar.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = new GridLength(1.0, GridUnitType.Star)
        });
        subBar.ColumnDefinitions.Add(new ColumnDefinition
        {
            Width = GridLength.Auto
        });
        StackPanel stackPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal
        };
        _onlineLabel = new TextBlock
        {
            Text = "在线榜",
            FontSize = 12.0,
            Foreground = ChromeBrush("SubTextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        stackPanel.Children.Add(_onlineLabel);
        subBar.Children.Add(stackPanel);
        _countLabel = new TextBlock
        {
            Text = "—",
            FontSize = 12.0,
            Foreground = ChromeBrush("SubTextBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(_countLabel, 1);
        subBar.Children.Add(_countLabel);
        Grid.SetRow(subBar, 1);
        grid.Children.Add(subBar);
        _list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0.0),
            Foreground = Comm("TextBrush"),
            FontSize = 13.0,
            Padding = new Thickness(0.0)
        };
        VirtualizingPanel.SetIsVirtualizing((DependencyObject)(object)_list, value: true);
        VirtualizingPanel.SetVirtualizationMode((DependencyObject)(object)_list, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit((DependencyObject)(object)_list, ScrollUnit.Pixel);
        ScrollViewer.SetHorizontalScrollBarVisibility((DependencyObject)(object)_list, ScrollBarVisibility.Disabled);
        ScrollViewer.SetVerticalScrollBarVisibility((DependencyObject)(object)_list, ScrollBarVisibility.Auto);
        _list.Focusable = false;
        _list.MouseRightButtonUp += ViewerList_RightClick;
        _list.ItemsSource = _rows;
        _list.ItemTemplate = BuildRowTemplate();
        _lastScheme = (_plugin.Config.ColorScheme ?? "auto") + "|" + (_plugin.Config.ShowAvatar ? "1" : "0");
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
        _frame.Child = grid;
        Grid grid2 = new Grid
        {
            Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
            Margin = new Thickness(0.0)
        };
        grid2.Children.Add(_frame);
        _frame.Margin = new Thickness(3.0);
        base.Content = grid2;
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
            Window w = Window.GetWindow((DependencyObject)(object)this);
            if (_embedded)
            {
                IPluginContext context2 = _plugin.Context;
                if (context2 != null)
                {
                    context2.Log("在线观众：嵌入模式，跳过窗口位置/锁定处理");
                }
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
        _timer.Start();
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
                IPluginContext context2 = _plugin.Context;
                if (context2 != null)
                {
                    context2.Log("前台有其他应用，忽略锁定操作");
                }
            }
            else
            {
                _pinned = !_pinned;
                Window window2 = Window.GetWindow((DependencyObject)(object)this);
                if (window2 != null)
                {
                    ApplyLockState(window2, _pinned);
                }
                ApplyPinStyle(pinBtn, _pinned);
                IPluginContext context3 = _plugin.Context;
                if (context3 != null)
                {
                    context3.Log(_pinned ? "窗口已锁定：固定在最前，且不能拖动" : "窗口已解锁：可以拖动，会被其他窗口盖住");
                }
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
                    Window window = Window.GetWindow((DependencyObject)(object)this);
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
                IPluginContext context = _plugin.Context;
                if (context != null)
                {
                    context.LogError("打开设置失败: " + ex.Message, (Exception)null);
                }
            }
        }));
        stackPanel.Children.Add(_closeBtn = MakeIconButton("✕", "关闭", delegate
        {
            try
            {
                Window.GetWindow((DependencyObject)(object)this)?.Close();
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
            SaveWindowGeometry(Window.GetWindow((DependencyObject)(object)this));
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
            }
            if (_settingsBtn != null)
            {
                _settingsBtn.IsHitTestVisible = !locked;
                _settingsBtn.Cursor = (locked ? Cursors.Arrow : Cursors.Hand);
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
            IPluginContext context = _plugin.Context;
            if (context != null)
            {
                context.LogError("观众右键菜单失败", ex);
            }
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
                IPluginContext context2 = _plugin.Context;
                if (context2 != null)
                {
                    context2.Log($"{what} {row.Name}: {item2}");
                }
                if (!item)
                {
                    MessageBox.Show(item2, "操作失败", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                }
            }
        }
        catch (Exception ex)
        {
            IPluginContext context3 = _plugin.Context;
            if (context3 != null)
            {
                context3.LogError("禁言失败", ex);
            }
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
                IPluginContext context2 = _plugin.Context;
                if (context2 != null)
                {
                    context2.Log("解除禁言 " + row.Name + ": " + item2);
                }
                if (!item)
                {
                    MessageBox.Show(item2, "操作失败", MessageBoxButton.OK, MessageBoxImage.Exclamation);
                }
            }
        }
        catch (Exception ex)
        {
            IPluginContext context3 = _plugin.Context;
            if (context3 != null)
            {
                context3.LogError("解除禁言失败", ex);
            }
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
                IPluginContext context = _plugin.Context;
                if (context != null)
                {
                    context.Log("上次的窗口位置已不在屏幕内，改为居中显示");
                }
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
            IPluginContext context2 = _plugin.Context;
            if (context2 != null)
            {
                context2.Log($"恢复窗口位置: {config.WindowLeft:F0},{config.WindowTop:F0} {config.WindowWidth:F0}x{config.WindowHeight:F0}");
            }
        }
        catch (Exception ex)
        {
            IPluginContext context3 = _plugin.Context;
            if (context3 != null)
            {
                context3.Log("恢复窗口位置失败: " + ex.Message);
            }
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

    /// <summary>
    /// 应用锁定状态：只控制窗口置顶，不控制内容交互。
    /// 列表本来就不可交互（IsHitTestVisible=false），锁定与否都一样。
    /// </summary>
    private void ApplyLockState(Window w, bool locked)
    {
        if (w == null)
        {
            return;
        }
        if (_embedded && locked)
        {
            IPluginContext context = _plugin.Context;
            if (context != null)
            {
                context.Log("在线观众：嵌入模式，忽略置顶请求");
            }
            return;
        }
        w.Topmost = locked;
        _locked = locked;
        try
        {
            _setResizable?.Invoke(obj: true);
        }
        catch
        {
        }
        try
        {
            if (_titleBar != null)
            {
                _titleBar.Tag = (locked ? null : "interactive");
            }
        }
        catch
        {
        }
        ApplyButtonLockState(locked: false);
    }

    private void TryDragWindow(MouseButtonEventArgs e)
    {
        if (_embedded || _locked)
        {
            return;
        }
        object originalSource = e.OriginalSource;
        DependencyObject value = (DependencyObject)((originalSource is DependencyObject) ? originalSource : null);
        if (value == null || FindButtonAncestor(value) == null)
        {
            Window window = Window.GetWindow((DependencyObject)(object)this);
            if (window != null)
            {
                StartDrag(window, e);
            }
        }
    }

    private void DetachDragFrameHandler()
    {
        try
        {
            if (_dragFrameHandler != null)
            {
                CompositionTarget.Rendering -= _dragFrameHandler;
                _dragFrameHandler = null;
            }
        }
        catch
        {
        }
    }

    private void StartDrag(Window win, MouseButtonEventArgs e)
    {
        try
        {
            IntPtr handle = new WindowInteropHelper(win).Handle;
            if (handle == IntPtr.Zero || !GetWindowRect(handle, out var rect))
            {
                return;
            }
            _drag = new DragState
            {
                Hwnd = handle,
                StartMouse = win.PointToScreen(e.GetPosition(win)),
                StartL = rect.Left,
                StartT = rect.Top,
                Active = true
            };
            try
            {
                if (_frame != null)
                {
                    _frame.Effect = null;
                }
            }
            catch
            {
            }
            DispatcherTimer dragTimer = _dragTimer;
            if (dragTimer != null)
            {
                dragTimer.Stop();
            }
            _dragTimer = null;
            DetachDragFrameHandler();
            _dragFrameHandler = delegate
            {
                POINT pt;
                if (_drag == null || !_drag.Active)
                {
                    DetachDragFrameHandler();
                }
                else if (!GetCursorPos(out pt))
                {
                    EndDrag(win);
                }
                else if ((GetAsyncKeyState(1) & 0x8000) == 0)
                {
                    EndDrag(win);
                }
                else
                {
                    int offset = pt.X - (int)Math.Round(_drag.StartMouse.X);
                    int topDelta = pt.Y - (int)Math.Round(_drag.StartMouse.Y);
                    SetWindowPos(_drag.Hwnd, IntPtr.Zero, _drag.StartL + offset, _drag.StartT + topDelta, 0, 0, 21);
                }
            };
            CompositionTarget.Rendering += _dragFrameHandler;
        }
        catch
        {
        }
    }

    private void EndDrag(Window win)
    {
        try
        {
            DispatcherTimer dragTimer = _dragTimer;
            if (dragTimer != null)
            {
                dragTimer.Stop();
            }
        }
        catch
        {
        }
        DetachDragFrameHandler();
        if (_drag != null)
        {
            _drag.Active = false;
        }
        try
        {
            if (_frame != null && !_embedded)
            {
                _frame.Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    BlurRadius = 12.0,
                    ShadowDepth = 0.0,
                    Opacity = _configuredShadowOpacity,
                    RenderingBias = RenderingBias.Performance
                };
            }
        }
        catch
        {
        }
        _lastGeometrySave = DateTime.MinValue;
        SaveWindowGeometry(win);
    }

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private static Button FindButtonAncestor(DependencyObject node)
    {
        int offset = 0;
        while (node != null && offset++ < 20)
        {
            if (node is Button result)
            {
                return result;
            }
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }

    private void ApplyPinStyle(Button btn, bool pinned)
    {
        if (btn == null)
        {
            return;
        }
        try
        {
            if (btn.Content is TextBlock textBlock)
            {
                textBlock.Text = (pinned ? "\ue72e" : "\ue785");
            }
            if (pinned)
            {
                Brush brush2 = (btn.Foreground = Comm("AccentBrush"));
                if (brush2 is SolidColorBrush solidColorBrush)
                {
                    btn.Background = new SolidColorBrush(Color.FromArgb(40, solidColorBrush.Color.R, solidColorBrush.Color.G, solidColorBrush.Color.B));
                }
                btn.BorderThickness = new Thickness(1.0);
                btn.BorderBrush = brush2;
                btn.ToolTip = "已锁定：内容不可操作 — 点击解锁";
            }
            else
            {
                btn.Foreground = Comm("SubTextBrush");
                btn.Background = Brushes.Transparent;
                btn.BorderThickness = new Thickness(0.0);
                btn.ToolTip = "锁定面板 — 点击开启";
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
        _onRank = delegate(object? s, List<OnlineViewerInfo> list)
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
        if (_wasFullscreen && !full)
        {
            IPluginContext context = _plugin.Context;
            if (context != null)
            {
                context.Log("退出全屏，补刷观众列表");
            }
            await RefreshAsync();
        }
        _wasFullscreen = full;
    }

    private async Task RefreshAsync()
    {
        if (_fetching || (!_pinned && _plugin.Config.PauseOnFullscreen && IsFullscreenSafe()))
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
            _countLabel.Text = ((offset > 0) ? $"{offset} 人在线" : "—");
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
            IPluginContext context3 = _plugin.Context;
            if (context3 != null)
            {
                context3.LogError("刷新在线观众失败: " + ex.Message, (Exception)null);
            }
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
        Dictionary<long, ViewerRow> dictionary = new Dictionary<long, ViewerRow>();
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
            value.Apply(item.Name, item.Face, item.MedalName, item.MedalLevel, item.GuardLevel, item.Score, item.MedalColor, item.MedalColorStart, item.MedalColorEnd, item.MedalBorderColor);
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
        if (_rows.Count == sorted.Count)
        {
            bool flag = true;
            for (int i = 0; i < sorted.Count; i++)
            {
                if (_rows[i] != sorted[i])
                {
                    flag = false;
                    break;
                }
            }
            if (flag)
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
        if (_embedded)
        {
            return;
        }
        try
        {
            w.Opacity = 1.0;
            if (_frame != null)
            {
                double offset = Math.Clamp(_plugin.Config.BackgroundOpacity, 0.0, 1.0);
                _frame.Background = new SolidColorBrush(WithAlpha(_pal.Bg, offset));
                if (offset > 0.02)
                {
                    _frame.BorderThickness = new Thickness(1.0);
                    _frame.BorderBrush = new SolidColorBrush(WithAlpha(_pal.Border, offset));
                }
                else
                {
                    _frame.BorderThickness = new Thickness(0.0);
                    _frame.BorderBrush = Brushes.Transparent;
                }
            }
            ApplyTextBackdrop(_plugin.Config.BackgroundOpacity < 0.25);
            IPluginContext context = _plugin.Context;
            if (context != null)
            {
                context.Log($"透明度: 设置={_plugin.Config.BackgroundOpacity:P0} 实际背景={Math.Max(_plugin.Config.BackgroundOpacity, 0.12):P0}（文字始终不透明）");
            }
        }
        catch (Exception ex)
        {
            IPluginContext context2 = _plugin.Context;
            if (context2 != null)
            {
                context2.Log("应用透明度失败: " + ex.Message);
            }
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
                        IPluginContext context = _plugin.Context;
                        if (context != null)
                        {
                            context.Log($"刷新间隔已更新为 {timeSpan.TotalSeconds:F0} 秒");
                        }
                    }
                }
            }
            catch
            {
            }
            Window window = Window.GetWindow((DependencyObject)(object)this);
            if (window != null)
            {
                ApplyOpacity(window);
            }
            IPluginContext context2 = _plugin.Context;
            if (context2 != null)
            {
                context2.Log("面板已按新配置刷新");
            }
        }
        catch (Exception ex)
        {
            IPluginContext context3 = _plugin.Context;
            if (context3 != null)
            {
                context3.LogError("刷新配置失败: " + ex.Message, (Exception)null);
            }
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
        _configuredShadowOpacity = ((_pal.Text.R > 128) ? 0.45 : 0.22);
        if (_frame != null && !_embedded)
        {
            _frame.Background = new SolidColorBrush(_pal.Bg);
            _frame.BorderBrush = new SolidColorBrush(_pal.Border);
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
        if (_embedded)
        {
            return PluginPalette.FromHost((FrameworkElement)this);
        }
        string text = "auto";
        try
        {
            text = _plugin.Config.ColorScheme ?? "auto";
        }
        catch
        {
        }
        return _chrome = ((text == "light") ? PluginPalette.LightTheme() : ((text == "dark") ? PluginPalette.DarkTheme() : PluginPalette.FromHost((FrameworkElement)this)));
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
            SaveWindowGeometry(Window.GetWindow((DependencyObject)(object)this));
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
        Stop();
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
        Brush fill = Comm("TextBrush");
        Brush value = Comm("SubTextBrush");
        FrameworkElementFactory frameworkElementFactory = new FrameworkElementFactory(typeof(Grid));
        frameworkElementFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(10.0, 2.0, 10.0, 2.0));
        GridLength[] array = new GridLength[4]
        {
            new GridLength(14.0),
            new GridLength(34.0),
            new GridLength(1.0, GridUnitType.Star),
            GridLength.Auto
        };
        for (int i = 0; i < 4; i++)
        {
            FrameworkElementFactory frameworkElementFactory2 = new FrameworkElementFactory(typeof(ColumnDefinition));
            frameworkElementFactory2.SetValue(ColumnDefinition.WidthProperty, array[i]);
            frameworkElementFactory.AppendChild(frameworkElementFactory2);
        }
        FrameworkElementFactory frameworkElementFactory3 = new FrameworkElementFactory(typeof(TextBlock));
        frameworkElementFactory3.SetValue(TextBlock.FontSizeProperty, 12.0);
        frameworkElementFactory3.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frameworkElementFactory3.SetValue(TextBlock.ForegroundProperty, value);
        frameworkElementFactory3.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        frameworkElementFactory3.SetValue(Grid.ColumnProperty, 0);
        frameworkElementFactory3.SetValue(FrameworkElement.NameProperty, "RankText");
        frameworkElementFactory3.SetValue(TextBlock.TextProperty, new Binding("RankText"));
        frameworkElementFactory.AppendChild(frameworkElementFactory3);
        FrameworkElementFactory frameworkElementFactory4 = new FrameworkElementFactory(typeof(Ellipse));
        frameworkElementFactory4.SetValue(FrameworkElement.WidthProperty, 22.0);
        frameworkElementFactory4.SetValue(FrameworkElement.HeightProperty, 22.0);
        frameworkElementFactory4.SetValue(Grid.ColumnProperty, 1);
        frameworkElementFactory4.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frameworkElementFactory4.SetValue(Shape.FillProperty, new Binding("Avatar")
        {
            Converter = new AvatarToBrushConverter()
        });
        if (!_plugin.Config.ShowAvatar)
        {
            frameworkElementFactory4.SetValue(FrameworkElement.WidthProperty, 0.0);
            frameworkElementFactory4.SetValue(UIElement.VisibilityProperty, Visibility.Collapsed);
        }
        frameworkElementFactory.AppendChild(frameworkElementFactory4);
        FrameworkElementFactory frameworkElementFactory5 = new FrameworkElementFactory(typeof(StackPanel));
        frameworkElementFactory5.SetValue(FrameworkElement.MarginProperty, new Thickness(8.0, 0.0, 0.0, 0.0));
        frameworkElementFactory5.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frameworkElementFactory5.SetValue(Grid.ColumnProperty, 2);
        FrameworkElementFactory child = BuildOutlinedText("Name", 12.0, fill, null);
        frameworkElementFactory5.AppendChild(child);
        FrameworkElementFactory frameworkElementFactory6 = new FrameworkElementFactory(typeof(Border));
        frameworkElementFactory6.SetValue(FrameworkElement.MarginProperty, new Thickness(0.0, 2.0, 0.0, 0.0));
        frameworkElementFactory6.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Left);
        frameworkElementFactory6.SetValue(Border.CornerRadiusProperty, new CornerRadius(3.0));
        frameworkElementFactory6.SetValue(Border.PaddingProperty, new Thickness(4.0, 0.0, 4.0, 0.0));
        frameworkElementFactory6.SetValue(Border.BorderThicknessProperty, new Thickness(1.0));
        frameworkElementFactory6.SetValue(Border.BackgroundProperty, new Binding("MedalBackground"));
        frameworkElementFactory6.SetValue(Border.BorderBrushProperty, new Binding("MedalBorder"));
        frameworkElementFactory6.SetValue(UIElement.VisibilityProperty, new Binding("HasMedal")
        {
            Converter = new BoolToVisibility()
        });
        FrameworkElementFactory frameworkElementFactory7 = new FrameworkElementFactory(typeof(TextBlock));
        frameworkElementFactory7.SetValue(TextBlock.FontSizeProperty, 9.0);
        frameworkElementFactory7.SetValue(TextBlock.ForegroundProperty, Brushes.White);
        frameworkElementFactory7.SetValue(TextBlock.TextProperty, new Binding("MedalBadgeText"));
        frameworkElementFactory6.AppendChild(frameworkElementFactory7);
        frameworkElementFactory5.AppendChild(frameworkElementFactory6);
        frameworkElementFactory.AppendChild(frameworkElementFactory5);
        FrameworkElementFactory frameworkElementFactory8 = new FrameworkElementFactory(typeof(TextBlock));
        frameworkElementFactory8.SetValue(TextBlock.FontSizeProperty, 11.0);
        frameworkElementFactory8.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        frameworkElementFactory8.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
        frameworkElementFactory8.SetValue(TextBlock.ForegroundProperty, value);
        frameworkElementFactory8.SetValue(Grid.ColumnProperty, 3);
        frameworkElementFactory8.SetValue(TextBlock.TextProperty, new Binding("ScoreText"));
        frameworkElementFactory.AppendChild(frameworkElementFactory8);
        return new DataTemplate(typeof(ViewerRow))
        {
            VisualTree = frameworkElementFactory
        };
    }
}
internal sealed class BoolToVisibility : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = default(bool);
        int offset;
        if (value is bool)
        {
            flag = (bool)value;
            offset = 1;
        }
        else
        {
            offset = 0;
        }
        return (((uint)offset & (flag ? 1 : 0)) == 0) ? Visibility.Collapsed : Visibility.Visible;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        return value is Visibility visibility && visibility == Visibility.Visible;
    }
}
internal sealed class AvatarToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        try
        {
            if (!(value is ImageSource image))
            {
                return new SolidColorBrush(Color.FromArgb(48, 136, 136, 136));
            }
            return new ImageBrush(image)
            {
                Stretch = Stretch.UniformToFill,
                AlignmentX = AlignmentX.Center,
                AlignmentY = AlignmentY.Center
            };
        }
        catch
        {
            return new SolidColorBrush(Color.FromArgb(48, 136, 136, 136));
        }
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotSupportedException();
    }
    }
public sealed class ViewerRow : INotifyPropertyChanged
{
    private string _name = "";

    private string _medalText = "";

    private string _scoreText = "";

    private string _rankText = "";

    private ImageSource _avatar;

    private string _faceUrl = "";

    private string _medal = "";

    private int _medalLevel;

    private int _guardLevel;

    private int _medalColor;

    private int _medalColorStart;

    private int _medalColorEnd;

    private int _medalBorder;

    private static readonly Dictionary<string, ImageSource> AvatarCache = new Dictionary<string, ImageSource>();

    private static readonly HttpClient Http = CreateHttp();

    private Dispatcher _dispatcher;

    private Func<long, Task<string>> _faceResolver;

    private bool _faceRequested;

    public long Uid { get; set; }

    public string Name
    {
        get
        {
            return _name;
        }
        private set
        {
            _name = value;
            Raise("Name");
        }
    }

    public string MedalText
    {
        get
        {
            return _medalText;
        }
        private set
        {
            _medalText = value;
            Raise("MedalText");
        }
    }

    public string ScoreText
    {
        get
        {
            return _scoreText;
        }
        private set
        {
            _scoreText = value;
            Raise("ScoreText");
        }
    }

    public string RankText
    {
        get
        {
            return _rankText;
        }
        private set
        {
            _rankText = value;
            Raise("RankText");
        }
    }

    public ImageSource Avatar
    {
        get
        {
            return _avatar;
        }
        set
        {
            _avatar = value;
            Raise("Avatar");
        }
    }

    public long Score { get; private set; }

    public int Rank { get; private set; }

    public DateTime LastSeen { get; private set; } = DateTime.Now;


    public string FaceUrl => _faceUrl;

    public string MedalName => _medal;

    public int MedalLevel => _medalLevel;

    public int GuardLevel => _guardLevel;

    public Brush MedalBackground
    {
        get
        {
            var (offset, topDelta) = MedalGradientColors();
            return new LinearGradientBrush(Color.FromRgb((byte)(offset >> 16), (byte)((uint)(offset >> 8) & 0xFFu), (byte)((uint)offset & 0xFFu)), Color.FromRgb((byte)(topDelta >> 16), (byte)((uint)(topDelta >> 8) & 0xFFu), (byte)((uint)topDelta & 0xFFu)), new Point(0.0, 0.0), new Point(1.0, 0.0));
        }
    }

    public Brush MedalBorder
    {
        get
        {
            int offset = _medalBorder;
            if (offset == 0)
            {
                offset = _medalColor;
            }
            if (offset == 0)
            {
                return Brushes.Transparent;
            }
            return new SolidColorBrush(Color.FromRgb((byte)(offset >> 16), (byte)((uint)(offset >> 8) & 0xFFu), (byte)((uint)offset & 0xFFu)));
        }
    }

    public string MedalBadgeText
    {
        get
        {
            if (!string.IsNullOrEmpty(_medal))
            {
                return $"{_medal} {_medalLevel}";
            }
            return "";
        }
    }

    public bool HasMedal
    {
        get
        {
            if (!string.IsNullOrEmpty(_medal))
            {
                return _medalLevel > 0;
            }
            return false;
        }
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private (int start, int end) MedalGradientColors()
    {
        int offset = ((_medalColorStart != 0) ? _medalColorStart : _medalColor);
        int topDelta = ((_medalColorEnd != 0) ? _medalColorEnd : _medalColor);
        if (offset == 0)
        {
            offset = 8947882;
        }
        if (topDelta == 0)
        {
            topDelta = offset;
        }
        if (offset == topDelta)
        {
            topDelta = Lighten(offset, 0.25);
        }
        return (start: offset, end: topDelta);
    }

    private static int Lighten(int rgb, double amount)
    {
        int offset = (rgb >> 16) & 0xFF;
        int topDelta = (rgb >> 8) & 0xFF;
        int rectRight = rgb & 0xFF;
        offset = (int)Math.Min(255.0, (double)offset + (double)(255 - offset) * amount);
        topDelta = (int)Math.Min(255.0, (double)topDelta + (double)(255 - topDelta) * amount);
        rectRight = (int)Math.Min(255.0, (double)rectRight + (double)(255 - rectRight) * amount);
        return (offset << 16) | (topDelta << 8) | rectRight;
    }

    private void UpdateMedal(int color, int colorStart, int colorEnd, int border)
    {
        if (_medalColor != color || _medalColorStart != colorStart || _medalColorEnd != colorEnd || _medalBorder != border)
        {
            _medalColor = color;
            _medalColorStart = colorStart;
            _medalColorEnd = colorEnd;
            _medalBorder = border;
            Raise("MedalBackground");
            Raise("MedalBorder");
            Raise("MedalBadgeText");
            Raise("HasMedal");
        }
    }

    public void Apply(string name, string face, string medalName, int medalLevel, int guardLevel, long? score, int medalColor = 0, int medalColorStart = 0, int medalColorEnd = 0, int medalBorder = 0)
    {
        LastSeen = DateTime.Now;
        if (!string.IsNullOrWhiteSpace(name))
        {
            Name = name;
        }
        if (!string.IsNullOrWhiteSpace(medalName))
        {
            _medal = medalName;
            _medalLevel = medalLevel;
        }
        if (guardLevel >= 1 && guardLevel <= 3)
        {
            _guardLevel = guardLevel;
        }
        UpdateMedal(medalColor, medalColorStart, medalColorEnd, medalBorder);
        Score = score.GetValueOrDefault();
        ScoreText = Score.ToString("N0");
        UpdateMedal();
        UpdateRank();
        if (!string.IsNullOrEmpty(face) && face != _faceUrl)
        {
            _faceUrl = face;
            LoadAvatar(face);
        }
        else if (string.IsNullOrEmpty(_faceUrl))
        {
            RequestFaceByUid();
        }
    }

    public void Restore(string name, string face, string medal, int medalLevel, int guardLevel, long score, DateTime lastSeen)
    {
        _name = name ?? "";
        _faceUrl = face ?? "";
        _medal = medal ?? "";
        _medalLevel = medalLevel;
        _guardLevel = guardLevel;
        Score = score;
        ScoreText = Score.ToString("N0");
        LastSeen = lastSeen;
        UpdateMedal();
        UpdateRank();
        if (!string.IsNullOrEmpty(_faceUrl))
        {
            LoadAvatar(_faceUrl);
        }
        else
        {
            RequestFaceByUid();
        }
    }

    private void UpdateMedal()
    {
        List<string> list = new List<string>();
        if (_guardLevel > 0)
        {
            List<string> list2 = list;
            list2.Add(_guardLevel switch
            {
                1 => "总督", 
                2 => "提督", 
                3 => "舰长", 
                _ => "", 
            });
        }
        if (!string.IsNullOrEmpty(_medal))
        {
            list.Add($"{_medal} {_medalLevel}");
        }
        MedalText = string.Join("  ", list.Where((string p) => !string.IsNullOrEmpty(p)));
    }

    private void UpdateRank()
    {
    }

    public void SetRank(int rank)
    {
        Rank = rank;
        RankText = ((rank > 0) ? rank.ToString() : "-");
    }

    private void LoadAvatar(string url)
    {
        if (AvatarCache.TryGetValue(url, out var value))
        {
            Avatar = value;
            return;
        }
        ViewerRow self = this;
        Task.Run(delegate
        {
            try
            {
                byte[] array = DownloadBytes(url);
                if (array != null && array.Length != 0)
                {
                    BitmapImage bmp = new BitmapImage();
                    using (MemoryStream streamSource = new MemoryStream(array))
                    {
                        bmp.BeginInit();
                        bmp.StreamSource = streamSource;
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 56;
                        bmp.EndInit();
                    }
                    ((Freezable)bmp).Freeze();
                    lock (AvatarCache)
                    {
                        if (AvatarCache.Count > 400)
                        {
                            AvatarCache.Clear();
                        }
                        AvatarCache[url] = bmp;
                    }
                    Dispatcher dispatcher = self._dispatcher;
                    if (dispatcher != null)
                    {
                        dispatcher.Invoke<ImageSource>((Func<ImageSource>)(() => self.Avatar = bmp));
                    }
                }
            }
            catch
            {
            }
        });
    }

    private static HttpClient CreateHttp()
    {
        HttpClient httpClient = new HttpClient();
        httpClient.Timeout = TimeSpan.FromSeconds(10.0);
        httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 Chrome/120 Safari/537.36");
        httpClient.DefaultRequestHeaders.TryAddWithoutValidation("Referer", "https://live.bilibili.com/");
        return httpClient;
    }

    private static byte[] DownloadBytes(string url)
    {
        try
        {
            using HttpRequestMessage request = new HttpRequestMessage(HttpMethod.Get, url);
            using HttpResponseMessage httpResponseMessage = Http.Send(request, HttpCompletionOption.ResponseHeadersRead);
            if (!httpResponseMessage.IsSuccessStatusCode)
            {
                return null;
            }
            using Stream stream = httpResponseMessage.Content.ReadAsStream();
            using MemoryStream memoryStream = new MemoryStream();
            stream.CopyTo(memoryStream);
            return memoryStream.ToArray();
        }
        catch
        {
            return null;
        }
    }

    internal void SetDispatcher(Dispatcher d)
    {
        _dispatcher = d;
    }

    internal void SetFaceResolver(Func<long, Task<string>> r)
    {
        _faceResolver = r;
    }

    private void RequestFaceByUid()
    {
        if (_faceRequested || _faceResolver == null)
        {
            return;
        }
        _faceRequested = true;
        ViewerRow self = this;
        Task.Run(async delegate
        {
            try
            {
                string text = await _faceResolver(self.Uid);
                if (!string.IsNullOrEmpty(text))
                {
                    self._faceUrl = text;
                    self.LoadAvatar(text);
                }
            }
            catch
            {
            }
        });
    }

    private void Raise(string name)
    {
        this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    public override string ToString()
    {
        if (!string.IsNullOrEmpty(Name))
        {
            return Name;
        }
        return Uid.ToString();
    }
}

}

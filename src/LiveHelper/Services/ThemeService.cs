using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

using LiveHelper.Core;
namespace LiveHelper.Services
{
    /// <summary>
    /// 主题：跟随系统亮色/暗色。
    /// 用代码直接改资源字典，避免维护两套 XAML。
    /// </summary>
    public static class ThemeService
    {
        public enum ThemeMode { System, Light, Dark }

        private static ThemeMode _mode = ThemeMode.System;

        private static readonly Color[] LightPalette =
        {
            /* 0 Bg           */ Color.FromRgb(0xF6, 0xF7, 0xF9),
            /* 1 PanelBg      */ Color.FromRgb(0xFF, 0xFF, 0xFF),
            /* 2 Border       */ Color.FromArgb(0x16, 0x0F, 0x17, 0x2A),
            /* 3 Text         */ Color.FromRgb(0x14, 0x16, 0x1B),
            /* 4 SubText      */ Color.FromRgb(0x64, 0x6B, 0x78),
            /* 5 Accent       */ Color.FromRgb(0xE0, 0x4E, 0x78),
            /* 6 AccentHov    */ Color.FromRgb(0xEC, 0x5E, 0x87),
            /* 7 Success      */ Color.FromRgb(0x15, 0x99, 0x62),
            /* 8 Danger       */ Color.FromRgb(0xDC, 0x3E, 0x4E),
            /* 9 Warn         */ Color.FromRgb(0xD9, 0x82, 0x0B),
            /* 10 HoverBg     */ Color.FromArgb(0x0D, 0x0F, 0x17, 0x2A),
            /* 11 PillBg      */ Color.FromArgb(0x0A, 0x0F, 0x17, 0x2A),
            /* 12 CardAltBg   */ Color.FromArgb(0x88, 0xFF, 0xFF, 0xFF),
            /* 13 GiftTint    */ Color.FromArgb(0x16, 0xD9, 0x82, 0x0B),
            /* 14 GuardTint   */ Color.FromArgb(0x14, 0x23, 0xAD, 0xE5),
            /* 15 ScTint      */ Color.FromArgb(0x16, 0xDC, 0x3E, 0x4E),
            /* 16 DangerTint  */ Color.FromArgb(0x14, 0xDC, 0x3E, 0x4E),
            /* 17 SuccessTint */ Color.FromArgb(0x14, 0x15, 0x99, 0x62),
            /* 18 ControlBg   */ Color.FromArgb(0x09, 0x0F, 0x17, 0x2A),
            /* 19 SidebarBg   */ Color.FromArgb(0x01, 0xFF, 0xFF, 0xFF),
            /* 20 AccentTint  */ Color.FromArgb(0x14, 0xE0, 0x4E, 0x78),
        };

        private static readonly Color[] DarkPalette =
        {
            /* 0 Bg           */ Color.FromRgb(0x11, 0x12, 0x16),
            /* 1 PanelBg      */ Color.FromRgb(0x1B, 0x1D, 0x22),
            /* 2 Border       */ Color.FromArgb(0x15, 0xFF, 0xFF, 0xFF),
            /* 3 Text         */ Color.FromRgb(0xF5, 0xF6, 0xFA),
            /* 4 SubText      */ Color.FromRgb(0x8A, 0x90, 0x9E),
            /* 5 Accent       */ Color.FromRgb(0xE0, 0x52, 0x7B),
            /* 6 AccentHov    */ Color.FromRgb(0xED, 0x63, 0x8B),
            /* 7 Success      */ Color.FromRgb(0x34, 0xC7, 0x84),
            /* 8 Danger       */ Color.FromRgb(0xE5, 0x4D, 0x5A),
            /* 9 Warn         */ Color.FromRgb(0xE5, 0xA9, 0x3B),
            /* 10 HoverBg     */ Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
            /* 11 PillBg      */ Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF),
            /* 12 CardAltBg   */ Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF),
            /* 13 GiftTint    */ Color.FromArgb(0x1A, 0xE5, 0xA9, 0x3B),
            /* 14 GuardTint   */ Color.FromArgb(0x18, 0x38, 0xBD, 0xF8),
            /* 15 ScTint      */ Color.FromArgb(0x1A, 0xE5, 0x4D, 0x5A),
            /* 16 DangerTint  */ Color.FromArgb(0x1C, 0xE5, 0x4D, 0x5A),
            /* 17 SuccessTint */ Color.FromArgb(0x1A, 0x34, 0xC7, 0x84),
            /* 18 ControlBg   */ Color.FromArgb(0x0C, 0xFF, 0xFF, 0xFF),
            /* 19 SidebarBg   */ Color.FromArgb(0x01, 0x00, 0x00, 0x00),
            /* 20 AccentTint  */ Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF),
        };

        private static readonly string[] Keys =
        {
            "BgBrush", "PanelBgBrush", "BorderBrush", "TextBrush", "SubTextBrush",
            "AccentBrush", "AccentHoverBrush", "SuccessBrush", "DangerBrush", "WarnBrush",
            "HoverBgBrush", "PillBgBrush", "CardAltBgBrush",
            "GiftTintBrush", "GuardTintBrush", "SuperChatTintBrush",
            "DangerTintBrush", "SuccessTintBrush", "ControlBgBrush",
            "SidebarBgBrush", "AccentTintBrush"
        };

        public static ThemeMode Mode => _mode;

        public static bool IsDark { get; private set; }

        public static bool IsBackdropSupported =>
            Environment.OSVersion.Version.Major >= 10 && Environment.OSVersion.Version.Build >= 22621;

        public static event Action ThemeChanged;

        public static void Apply(ThemeMode mode)
        {
            _mode = mode;
            bool dark = mode switch
            {
                ThemeMode.Dark => true,
                ThemeMode.Light => false,
                _ => IsSystemDark()
            };
            ApplyPalette(dark);
        }

        /// <summary>系统主题变化时（由 SystemEvents 触发）重新应用</summary>
        public static void Reapply()
        {
            if (_mode == ThemeMode.System) Apply(ThemeMode.System);
        }

        private static void ApplyPalette(bool dark)
        {
            IsDark = dark;
            var palette = dark ? DarkPalette : LightPalette;
            var app = Application.Current;
            if (app == null) return;

            for (int i = 0; i < Keys.Length && i < palette.Length; i++)
            {
                var brush = new SolidColorBrush(palette[i]);
                // 冻结画刷：避免 WPF 为每个引用它的控件维护 Changed 监听，显著降低渲染线程开销
                if (brush.CanFreeze) brush.Freeze();
                app.Resources[Keys[i]] = brush;
            }

            // 窗口底色：Win11 22H2+ 用透明承托系统 Mica Alt 云母，旧系统优雅回退实色
            var windowBg = IsBackdropSupported
                ? Brushes.Transparent
                : (Brush)app.Resources["BgBrush"];
            app.Resources["WindowBgBrush"] = windowBg;

            // 右侧主工作区轻雾幕布：让左侧云母更通透，右侧内容区阅读更稳重
            var contentSurface = new SolidColorBrush(
                IsBackdropSupported
                    ? (dark ? Color.FromArgb(0x46, 0x0C, 0x0D, 0x11) : Color.FromArgb(0x96, 0xFF, 0xFF, 0xFF))
                    : palette[0]);
            if (contentSurface.CanFreeze) contentSurface.Freeze();
            app.Resources["ContentSurfaceBrush"] = contentSurface;

            // Linear 极简卡片：极细玻璃发丝边（几乎隐形）+ 极轻半透明白叠层
            var rimBrush = new LinearGradientBrush(
                dark ? Color.FromArgb(0x1D, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1A, 0x0F, 0x17, 0x2A),
                dark ? Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x0E, 0x0F, 0x17, 0x2A),
                90.0);
            if (rimBrush.CanFreeze) rimBrush.Freeze();
            app.Resources["CardRimBrush"] = rimBrush;

            var cardSurface = new SolidColorBrush(
                dark ? Color.FromArgb(0x0B, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xC8, 0xFF, 0xFF, 0xFF));
            if (cardSurface.CanFreeze) cardSurface.Freeze();
            app.Resources["CardSurfaceBrush"] = cardSurface;

            // 次要按钮：无硬框轻盈微透面
            var btnSurface = new SolidColorBrush(
                dark ? Color.FromArgb(0x11, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
            if (btnSurface.CanFreeze) btnSurface.Freeze();
            app.Resources["ButtonSurfaceBrush"] = btnSurface;

            // Linear / Vercel 高对比纯净主按钮（深色纯白黑字 / 浅色炭黑白字）
            var primaryBg = new SolidColorBrush(
                dark ? Color.FromRgb(0xF3, 0xF4, 0xF7) : Color.FromRgb(0x16, 0x18, 0x1D));
            if (primaryBg.CanFreeze) primaryBg.Freeze();
            app.Resources["PrimaryBtnBgBrush"] = primaryBg;

            var primaryFg = new SolidColorBrush(
                dark ? Color.FromRgb(0x0F, 0x11, 0x15) : Color.FromRgb(0xFF, 0xFF, 0xFF));
            if (primaryFg.CanFreeze) primaryFg.Freeze();
            app.Resources["PrimaryBtnFgBrush"] = primaryFg;

            // 输入框聚焦柔光边
            var focusBorder = new SolidColorBrush(
                dark ? Color.FromArgb(0x48, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x48, 0x14, 0x16, 0x1B));
            if (focusBorder.CanFreeze) focusBorder.Freeze();
            app.Resources["ControlFocusBrush"] = focusBorder;

            ThemeChanged?.Invoke();

            // 同步所有非透明窗口的原生标题栏与 Win11 云母深/浅色
            try
            {
                foreach (Window w in app.Windows)
                {
                    ApplyTitleBarTheme(w, dark);
                    if (w is MainWindow)
                        ApplyBackdrop(w, dark);
                }
            }
            catch (Exception ex) { Log.Ignore("UI", "同步标题栏主题", ex); }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

        /// <summary>启用 Windows 11 原生圆角 + Mica Alt 云母材质（旧系统自动静默跳过）</summary>
        public static void ApplyBackdrop(Window win, bool? forceDark = null)
        {
            if (win == null || !IsBackdropSupported) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;

                int dark = (forceDark ?? IsDark) ? 1 : 0;
                const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));

                // 原生 Win11 顺滑圆角与系统级投影
                const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(hwnd, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));

                // Win11 Mica Alt (4: DWMSBT_TABBEDWINDOW)，若返回失败回退标准 Mica (2)
                const int DWMWA_SYSTEMBACKDROP_TYPE = 38;
                int backdrop = 4;
                if (DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) != 0)
                {
                    backdrop = 2;
                    DwmSetWindowAttribute(hwnd, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int));
                }
            }
            catch (Exception ex) { Log.Ignore("UI", "启用 Win11 云母材质", ex); }
        }

        /// <summary>让 Windows 原生标题栏跟随深色/浅色主题</summary>
        public static void ApplyTitleBarTheme(Window win, bool? forceDark = null)
        {
            if (win == null) return;
            try
            {
                IntPtr hwnd = new WindowInteropHelper(win).Handle;
                if (hwnd == IntPtr.Zero) return;
                int dark = (forceDark ?? IsDark) ? 1 : 0;
                const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;
                DwmSetWindowAttribute(hwnd, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
            }
            catch (Exception ex) { Log.Ignore("UI", "设置标题栏深色模式", ex); }
        }

        /// <summary>读注册表判断系统是否深色</summary>
        public static bool IsSystemDark()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                var v = key?.GetValue("AppsUseLightTheme");
                if (v is int i) return i == 0;
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
            return false;
        }
    }
}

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
            /* 0 Bg           */ Color.FromRgb(0xFF, 0xFF, 0xFF),
            /* 1 PanelBg      */ Color.FromRgb(0xF8, 0xF9, 0xFB),
            /* 2 Border       */ Color.FromRgb(0xE6, 0xE8, 0xEC),
            /* 3 Text         */ Color.FromRgb(0x16, 0x18, 0x1D),
            /* 4 SubText      */ Color.FromRgb(0x69, 0x70, 0x7D),
            /* 5 Accent       */ Color.FromRgb(0xDF, 0x4D, 0x76),
            /* 6 AccentHov    */ Color.FromRgb(0xEC, 0x5D, 0x85),
            /* 7 Success      */ Color.FromRgb(0x16, 0x9C, 0x65),
            /* 8 Danger       */ Color.FromRgb(0xDC, 0x3E, 0x4E),
            /* 9 Warn         */ Color.FromRgb(0xD9, 0x82, 0x0B),
            /* 10 HoverBg     */ Color.FromArgb(0x0C, 0x16, 0x18, 0x1D),
            /* 11 PillBg      */ Color.FromRgb(0xF1, 0xF3, 0xF6),
            /* 12 CardAltBg   */ Color.FromRgb(0xFA, 0xFB, 0xFC),
            /* 13 GiftTint    */ Color.FromArgb(0x18, 0xD9, 0x82, 0x0B),
            /* 14 GuardTint   */ Color.FromArgb(0x16, 0x23, 0xAD, 0xE5),
            /* 15 ScTint      */ Color.FromArgb(0x18, 0xDC, 0x3E, 0x4E),
            /* 16 DangerTint  */ Color.FromArgb(0x14, 0xDC, 0x3E, 0x4E),
            /* 17 SuccessTint */ Color.FromArgb(0x14, 0x16, 0x9C, 0x65),
            /* 18 ControlBg   */ Color.FromRgb(0xF6, 0xF7, 0xF9),
            /* 19 SidebarBg   */ Color.FromRgb(0xF6, 0xF7, 0xF9),
            /* 20 AccentTint  */ Color.FromArgb(0x14, 0xDF, 0x4D, 0x76),
        };

        private static readonly Color[] DarkPalette =
        {
            /* 0 Bg           */ Color.FromRgb(0x11, 0x12, 0x15),
            /* 1 PanelBg      */ Color.FromRgb(0x1B, 0x1D, 0x22),
            /* 2 Border       */ Color.FromRgb(0x2B, 0x2E, 0x36),
            /* 3 Text         */ Color.FromRgb(0xF4, 0xF5, 0xF8),
            /* 4 SubText      */ Color.FromRgb(0x84, 0x8A, 0x96),
            /* 5 Accent       */ Color.FromRgb(0xE0, 0x52, 0x7B),
            /* 6 AccentHov    */ Color.FromRgb(0xED, 0x63, 0x8B),
            /* 7 Success      */ Color.FromRgb(0x32, 0xB6, 0x7A),
            /* 8 Danger       */ Color.FromRgb(0xE0, 0x52, 0x5D),
            /* 9 Warn         */ Color.FromRgb(0xE0, 0xA4, 0x32),
            /* 10 HoverBg     */ Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
            /* 11 PillBg      */ Color.FromRgb(0x22, 0x25, 0x2C),
            /* 12 CardAltBg   */ Color.FromRgb(0x1F, 0x21, 0x27),
            /* 13 GiftTint    */ Color.FromArgb(0x1C, 0xE0, 0xA4, 0x32),
            /* 14 GuardTint   */ Color.FromArgb(0x1A, 0x38, 0xBD, 0xF8),
            /* 15 ScTint      */ Color.FromArgb(0x1C, 0xE0, 0x52, 0x5D),
            /* 16 DangerTint  */ Color.FromArgb(0x1A, 0xE0, 0x52, 0x5D),
            /* 17 SuccessTint */ Color.FromArgb(0x18, 0x32, 0xB6, 0x7A),
            /* 18 ControlBg   */ Color.FromRgb(0x10, 0x11, 0x14),
            /* 19 SidebarBg   */ Color.FromRgb(0x15, 0x17, 0x1B),
            /* 20 AccentTint  */ Color.FromArgb(0x1E, 0xE0, 0x52, 0x7B),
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

            // 卡片极微弱顶部受光边（克制柔和，不发白不拟物）
            var rimBrush = new LinearGradientBrush(
                dark ? Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xFF, 0xE6, 0xE8, 0xEC),
                dark ? Color.FromArgb(0x0A, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xFF, 0xDC, 0xE0, 0xE6),
                90.0);
            if (rimBrush.CanFreeze) rimBrush.Freeze();
            app.Resources["CardRimBrush"] = rimBrush;

            // 次要按钮现代极简纯平底色（无渐变、无拟物感）
            var btnSurface = new SolidColorBrush(
                dark ? Color.FromRgb(0x22, 0x25, 0x2C) : Color.FromRgb(0xFF, 0xFF, 0xFF));
            if (btnSurface.CanFreeze) btnSurface.Freeze();
            app.Resources["ButtonSurfaceBrush"] = btnSurface;

            // 哑光卡片极微 2% 漫反射底面（肉眼看不出渐变，但消除纯色死板感）
            var cardSurface = new LinearGradientBrush(
                dark ? Color.FromRgb(0x1E, 0x20, 0x26) : Color.FromRgb(0xFF, 0xFF, 0xFF),
                dark ? Color.FromRgb(0x19, 0x1B, 0x20) : Color.FromRgb(0xFA, 0xFB, 0xFD),
                90.0);
            if (cardSurface.CanFreeze) cardSurface.Freeze();
            app.Resources["CardSurfaceBrush"] = cardSurface;

            ThemeChanged?.Invoke();

            // 同步所有窗口的原生标题栏深/浅色（Windows 10 20H1+ / Windows 11）
            try
            {
                foreach (Window w in app.Windows)
                    ApplyTitleBarTheme(w, dark);
            }
            catch (Exception ex) { Log.Ignore("UI", "同步标题栏主题", ex); }
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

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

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
            /* 0 Bg           */ Color.FromRgb(0xF3, 0xF5, 0xF9),
            /* 1 PanelBg      */ Color.FromRgb(0xFF, 0xFF, 0xFF),
            /* 2 Border       */ Color.FromRgb(0xE2, 0xE7, 0xF0),
            /* 3 Text         */ Color.FromRgb(0x14, 0x18, 0x21),
            /* 4 SubText      */ Color.FromRgb(0x6B, 0x74, 0x85),
            /* 5 Accent       */ Color.FromRgb(0x00, 0xA6, 0xE6),
            /* 6 AccentHov    */ Color.FromRgb(0x00, 0x8E, 0xC7),
            /* 7 Success      */ Color.FromRgb(0x1D, 0xA3, 0x64),
            /* 8 Danger       */ Color.FromRgb(0xE5, 0x48, 0x3A),
            /* 9 Warn         */ Color.FromRgb(0xE0, 0x96, 0x28),
            /* 10 HoverBg     */ Color.FromArgb(0x10, 0x14, 0x18, 0x21),
            /* 11 PillBg      */ Color.FromRgb(0xEE, 0xF1, 0xF6),
            /* 12 CardAltBg   */ Color.FromRgb(0xF8, 0xFA, 0xFD),
            /* 13 GiftTint    */ Color.FromArgb(0x18, 0xE0, 0x96, 0x28),
            /* 14 GuardTint   */ Color.FromArgb(0x16, 0x00, 0xA6, 0xE6),
            /* 15 ScTint      */ Color.FromArgb(0x18, 0xE5, 0x48, 0x3A),
            /* 16 DangerTint  */ Color.FromArgb(0x18, 0xE5, 0x48, 0x3A),
            /* 17 SuccessTint */ Color.FromArgb(0x18, 0x1D, 0xA3, 0x64),
            /* 18 ControlBg   */ Color.FromRgb(0xF6, 0xF8, 0xFB),
            /* 19 SidebarBg   */ Color.FromRgb(0xFA, 0xFB, 0xFD),
            /* 20 AccentTint  */ Color.FromArgb(0x18, 0x00, 0xA6, 0xE6),
        };

        private static readonly Color[] DarkPalette =
        {
            /* 0 Bg           */ Color.FromRgb(0x0C, 0x0F, 0x15),
            /* 1 PanelBg      */ Color.FromRgb(0x14, 0x19, 0x23),
            /* 2 Border       */ Color.FromRgb(0x23, 0x2B, 0x3B),
            /* 3 Text         */ Color.FromRgb(0xEE, 0xF2, 0xF8),
            /* 4 SubText      */ Color.FromRgb(0x88, 0x94, 0xA8),
            /* 5 Accent       */ Color.FromRgb(0x00, 0xB8, 0xF4),
            /* 6 AccentHov    */ Color.FromRgb(0x36, 0xC8, 0xFF),
            /* 7 Success      */ Color.FromRgb(0x2E, 0xCC, 0x85),
            /* 8 Danger       */ Color.FromRgb(0xF2, 0x5C, 0x4B),
            /* 9 Warn         */ Color.FromRgb(0xF2, 0xB3, 0x4C),
            /* 10 HoverBg     */ Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF),
            /* 11 PillBg      */ Color.FromRgb(0x1B, 0x22, 0x30),
            /* 12 CardAltBg   */ Color.FromRgb(0x18, 0x1E, 0x2B),
            /* 13 GiftTint    */ Color.FromArgb(0x1F, 0xF2, 0xB3, 0x4C),
            /* 14 GuardTint   */ Color.FromArgb(0x1D, 0x00, 0xB8, 0xF4),
            /* 15 ScTint      */ Color.FromArgb(0x22, 0xF2, 0x5C, 0x4B),
            /* 16 DangerTint  */ Color.FromArgb(0x24, 0xF2, 0x5C, 0x4B),
            /* 17 SuccessTint */ Color.FromArgb(0x22, 0x2E, 0xCC, 0x85),
            /* 18 ControlBg   */ Color.FromRgb(0x0F, 0x13, 0x1B),
            /* 19 SidebarBg   */ Color.FromRgb(0x10, 0x14, 0x1D),
            /* 20 AccentTint  */ Color.FromArgb(0x1E, 0x00, 0xB8, 0xF4),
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
                app.Resources[Keys[i]] = new SolidColorBrush(palette[i]);
            }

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

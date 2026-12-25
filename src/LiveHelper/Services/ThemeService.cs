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
            /* 0 Bg           */ Color.FromRgb(0xF8, 0xF6, 0xFA),
            /* 1 PanelBg      */ Color.FromRgb(0xFF, 0xFF, 0xFF),
            /* 2 Border       */ Color.FromRgb(0xE8, 0xE2, 0xEE),
            /* 3 Text         */ Color.FromRgb(0x22, 0x1F, 0x2B),
            /* 4 SubText      */ Color.FromRgb(0x78, 0x73, 0x8A),
            /* 5 Accent       */ Color.FromRgb(0xFB, 0x72, 0x99),
            /* 6 AccentHov    */ Color.FromRgb(0xFF, 0x88, 0xAA),
            /* 7 Success      */ Color.FromRgb(0x22, 0xB5, 0x73),
            /* 8 Danger       */ Color.FromRgb(0xF0, 0x4E, 0x5E),
            /* 9 Warn         */ Color.FromRgb(0xF5, 0x9E, 0x0B),
            /* 10 HoverBg     */ Color.FromArgb(0x12, 0xFB, 0x72, 0x99),
            /* 11 PillBg      */ Color.FromRgb(0xF3, 0xEF, 0xF7),
            /* 12 CardAltBg   */ Color.FromRgb(0xFC, 0xFA, 0xFD),
            /* 13 GiftTint    */ Color.FromArgb(0x1C, 0xF5, 0x9E, 0x0B),
            /* 14 GuardTint   */ Color.FromArgb(0x18, 0x23, 0xAD, 0xE5),
            /* 15 ScTint      */ Color.FromArgb(0x1C, 0xF0, 0x4E, 0x5E),
            /* 16 DangerTint  */ Color.FromArgb(0x1C, 0xF0, 0x4E, 0x5E),
            /* 17 SuccessTint */ Color.FromArgb(0x1A, 0x22, 0xB5, 0x73),
            /* 18 ControlBg   */ Color.FromRgb(0xF9, 0xF7, 0xFB),
            /* 19 SidebarBg   */ Color.FromRgb(0xFC, 0xFA, 0xFE),
            /* 20 AccentTint  */ Color.FromArgb(0x1E, 0xFB, 0x72, 0x99),
        };

        private static readonly Color[] DarkPalette =
        {
            /* 0 Bg           */ Color.FromRgb(0x12, 0x13, 0x1C),
            /* 1 PanelBg      */ Color.FromRgb(0x1A, 0x1C, 0x29),
            /* 2 Border       */ Color.FromRgb(0x2B, 0x2E, 0x42),
            /* 3 Text         */ Color.FromRgb(0xF4, 0xF3, 0xF8),
            /* 4 SubText      */ Color.FromRgb(0x98, 0x96, 0xB0),
            /* 5 Accent       */ Color.FromRgb(0xFB, 0x72, 0x99),
            /* 6 AccentHov    */ Color.FromRgb(0xFF, 0x8A, 0xAC),
            /* 7 Success      */ Color.FromRgb(0x34, 0xD3, 0x99),
            /* 8 Danger       */ Color.FromRgb(0xF8, 0x62, 0x72),
            /* 9 Warn         */ Color.FromRgb(0xFB, 0xBF, 0x24),
            /* 10 HoverBg     */ Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF),
            /* 11 PillBg      */ Color.FromRgb(0x23, 0x26, 0x38),
            /* 12 CardAltBg   */ Color.FromRgb(0x1F, 0x22, 0x32),
            /* 13 GiftTint    */ Color.FromArgb(0x22, 0xFB, 0xBF, 0x24),
            /* 14 GuardTint   */ Color.FromArgb(0x20, 0x38, 0xBD, 0xF8),
            /* 15 ScTint      */ Color.FromArgb(0x24, 0xF8, 0x62, 0x72),
            /* 16 DangerTint  */ Color.FromArgb(0x24, 0xF8, 0x62, 0x72),
            /* 17 SuccessTint */ Color.FromArgb(0x22, 0x34, 0xD3, 0x99),
            /* 18 ControlBg   */ Color.FromRgb(0x14, 0x16, 0x22),
            /* 19 SidebarBg   */ Color.FromRgb(0x16, 0x18, 0x24),
            /* 20 AccentTint  */ Color.FromArgb(0x26, 0xFB, 0x72, 0x99),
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

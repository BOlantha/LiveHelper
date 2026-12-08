using System;
using System.Windows;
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
            /* 0 Bg        */ Color.FromRgb(0xFF, 0xFF, 0xFF),
            /* 1 PanelBg   */ Color.FromRgb(0xF4, 0xF5, 0xF7),
            /* 2 Border    */ Color.FromRgb(0xE1, 0xE4, 0xEA),
            /* 3 Text      */ Color.FromRgb(0x18, 0x1A, 0x1C),
            /* 4 SubText   */ Color.FromRgb(0x8A, 0x8F, 0x99),
            /* 5 Accent    */ Color.FromRgb(0x00, 0xAE, 0xEC),
            /* 6 AccentHov */ Color.FromRgb(0x00, 0x93, 0xC4),
            /* 7 Success   */ Color.FromRgb(0x21, 0xA3, 0x66),
            /* 8 Danger    */ Color.FromRgb(0xE7, 0x4C, 0x3C),
            /* 9 Warn      */ Color.FromRgb(0xE8, 0xA3, 0x3D),
        };

        private static readonly Color[] DarkPalette =
        {
            Color.FromRgb(0x18, 0x19, 0x1C),
            Color.FromRgb(0x21, 0x23, 0x27),
            Color.FromRgb(0x2E, 0x31, 0x36),
            Color.FromRgb(0xE8, 0xEA, 0xED),
            Color.FromRgb(0x9A, 0x9F, 0xA8),
            Color.FromRgb(0x00, 0xBB, 0xF5),
            Color.FromRgb(0x3C, 0xC7, 0xFF),
            Color.FromRgb(0x2E, 0xC4, 0x7E),
            Color.FromRgb(0xF2, 0x5B, 0x4A),
            Color.FromRgb(0xF0, 0xB0, 0x50),
        };

        private static readonly string[] Keys =
        {
            "BgBrush", "PanelBgBrush", "BorderBrush", "TextBrush", "SubTextBrush",
            "AccentBrush", "AccentHoverBrush", "SuccessBrush", "DangerBrush", "WarnBrush"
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

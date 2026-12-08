using System;
using System.Windows;
using System.Windows.Media;

namespace LiveHelper.PluginApi
{
    /// <summary>
    /// 插件配色 —— **完全来自主程序主题**。
    ///
    /// ⚠ 插件不许自己定义颜色。
    ///   主程序的 ThemeService 会动态改资源字典里的
    ///   BgBrush / PanelBgBrush / TextBrush / SubTextBrush / BorderBrush / AccentBrush，
    ///   插件直接读这些资源，就能自动跟随亮色/暗色切换。
    ///
    ///   之前插件自己写了一套固定的深色/浅色值，
    ///   结果主程序是浅色、插件是深色，界面完全对不上。
    /// </summary>
    public sealed class PluginPalette
    {
        public Color Bg;           // 面板背景（用 PanelBgBrush）
        public Color BgAlt;        // 卡片/交替行
        public Color Text;
        public Color SubText;
        public Color Accent;
        public Color Border;
        public Color Hover;

        /// <summary>
        /// 从主程序资源里取配色。
        /// 取不到时退回一组中性值，保证不会崩。
        /// </summary>
        public static PluginPalette FromHost(FrameworkElement host)
        {
            Color Get(string key, Color fallback)
            {
                try
                {
                    if (host != null && host.TryFindResource(key) is SolidColorBrush b)
                        return b.Color;
                    if (Application.Current?.TryFindResource(key) is SolidColorBrush ab)
                        return ab.Color;
                }
                catch (Exception ex) { ApiDiag.Ignore("PluginPalette", "忽略的异常", ex); }
                return fallback;
            }

            var panel = Get("PanelBgBrush", Color.FromRgb(0x21, 0x23, 0x27));
            var bg = Get("BgBrush", panel);
            var border = Get("BorderBrush", Color.FromRgb(0x2E, 0x31, 0x36));
            var text = Get("TextBrush", Color.FromRgb(0xE8, 0xEA, 0xED));
            var sub = Get("SubTextBrush", Color.FromRgb(0x9A, 0x9F, 0xA8));
            var accent = Get("AccentBrush", Color.FromRgb(0x00, 0xBB, 0xF5));

            return new PluginPalette
            {
                Bg = panel,
                BgAlt = bg,
                Text = text,
                SubText = sub,
                Accent = accent,
                Border = border,
                Hover = BlendProps(border, text, 0.12)
            };
        }

        /// <summary>取不到宿主时用的保底配色（跟着系统亮暗走）</summary>
        public static PluginPalette Fallback()
        {
            bool dark = IsSystemDark();
            return dark
                ? new PluginPalette
                {
                    Bg = Color.FromRgb(0x21, 0x23, 0x27),
                    BgAlt = Color.FromRgb(0x18, 0x19, 0x1C),
                    Text = Color.FromRgb(0xE8, 0xEA, 0xED),
                    SubText = Color.FromRgb(0x9A, 0x9F, 0xA8),
                    Accent = Color.FromRgb(0x00, 0xBB, 0xF5),
                    Border = Color.FromRgb(0x2E, 0x31, 0x36),
                    Hover = Color.FromRgb(0x33, 0x36, 0x3C)
                }
                : new PluginPalette
                {
                    Bg = Color.FromRgb(0xF4, 0xF5, 0xF7),
                    BgAlt = Color.FromRgb(0xFF, 0xFF, 0xFF),
                    Text = Color.FromRgb(0x18, 0x1A, 0x1C),
                    SubText = Color.FromRgb(0x8A, 0x8F, 0x99),
                    Accent = Color.FromRgb(0x00, 0xAE, 0xEC),
                    Border = Color.FromRgb(0xE1, 0xE4, 0xEA),
                    Hover = Color.FromRgb(0xE8, 0xEA, 0xEE)
                };
        }

        /// <summary>系统是不是深色主题</summary>
        private static bool IsSystemDark()
        {
            try
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                var v = k?.GetValue("AppsUseLightTheme");
                if (v is int i) return i == 0;
            }
            catch (Exception ex) { ApiDiag.Ignore("PluginPalette", "忽略的异常", ex); }

            return true;
        }

        /// <summary>
        /// 深色主题：深底 + 白字。
        /// 背景和文字成对定义，不可能出现深底深字。
        /// </summary>
        public static PluginPalette DarkTheme() => new PluginPalette
        {
            Bg = Color.FromRgb(0x21, 0x23, 0x27),
            BgAlt = Color.FromRgb(0x2B, 0x2E, 0x33),
            Text = Color.FromRgb(0xF0, 0xF2, 0xF5),        // 白字
            SubText = Color.FromRgb(0xB4, 0xB9, 0xC2),
            Accent = Color.FromRgb(0x00, 0xBB, 0xF5),
            Border = Color.FromRgb(0x3A, 0x3E, 0x44),
            Hover = Color.FromRgb(0x33, 0x36, 0x3C)
        };

        /// <summary>
        /// 浅色主题：白底 + 黑字。
        /// 背景和文字成对定义，不可能出现白底白字。
        /// </summary>
        public static PluginPalette LightTheme() => new PluginPalette
        {
            Bg = Color.FromRgb(0xFA, 0xFB, 0xFC),
            BgAlt = Color.FromRgb(0xF0, 0xF2, 0xF5),
            Text = Color.FromRgb(0x18, 0x1A, 0x1C),        // 黑字
            SubText = Color.FromRgb(0x5A, 0x60, 0x68),
            Accent = Color.FromRgb(0x00, 0xAE, 0xEC),
            Border = Color.FromRgb(0xDD, 0xE1, 0xE7),
            Hover = Color.FromRgb(0xE8, 0xEA, 0xEE)
        };

        /// <summary>旧名字，保留兼容</summary>
        public static PluginPalette FallbackDarkText() => DarkTheme();
        public static PluginPalette FallbackLightText() => LightTheme();

        /// <summary>
        /// 文字是亮色还是暗色（判断该反转还是加深）
        /// </summary>
        /// <summary>背景是不是深色（按背景亮度判断，不是按文字反推）</summary>
        public bool IsDarkBg => Luma(Bg) < 140;

        /// <summary>
        /// 原有语义保留：文字是不是亮色。
        /// 但判断背景请用 IsDarkBg。
        /// </summary>
        public bool IsDark => Text.R > 128;

        /// <summary>亮度（0-255）</summary>
        private static double Luma(Color c)
            => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;

        /// <summary>
        /// 强制让文字和背景形成对比。
        ///
        /// ⚠ 这是最后一道防线：不管配色怎么来的（主题、用户选择、代码拼的），
        ///   调用一次就能保证「深底白字 / 白底黑字」。
        ///
        ///   之前的 bug 都出在「背景和文字分别来自不同地方」，
        ///   导致深底配深字 —— 有了这个方法就不用到处判断了。
        /// </summary>
        public PluginPalette EnsureContrast()
        {
            double bgLuma = Luma(Bg);

            if (bgLuma < 140)
            {
                // 深色背景 → 文字必须亮
                bool textTooDark = Luma(Text) < 150;
                if (textTooDark)
                {
                    Text = Color.FromRgb(0xF0, 0xF2, 0xF5);
                    SubText = Color.FromRgb(0xB4, 0xB9, 0xC2);
                }
            }
            else
            {
                // 浅色背景 → 文字必须深
                bool textTooLight = Luma(Text) > 120;
                if (textTooLight)
                {
                    Text = Color.FromRgb(0x18, 0x1A, 0x1C);
                    SubText = Color.FromRgb(0x5A, 0x60, 0x68);
                }
            }

            return this;
        }

        public SolidColorBrush TextBrush => new SolidColorBrush(Text);
        public SolidColorBrush SubTextBrush => new SolidColorBrush(SubText);
        public SolidColorBrush BgBrush => new SolidColorBrush(Bg);
        public SolidColorBrush BgAltBrush => new SolidColorBrush(BgAlt);
        public SolidColorBrush BorderBrush => new SolidColorBrush(Border);
        public SolidColorBrush AccentBrush => new SolidColorBrush(Accent);

        /// <summary>给颜色套 alpha（0~1）</summary>
        public static Color WithAlpha(Color c, double opacity)
        {
            if (opacity >= 1.0) return c;
            byte a = (byte)Math.Clamp((int)Math.Round(opacity * 255), 0, 255);
            return Color.FromArgb(a, c.R, c.G, c.B);
        }

        /// <summary>两个颜色按比例混合，用来算 hover 色</summary>
        private static Color BlendProps(Color a, Color b, double t)
        {
            return Color.FromRgb(
                (byte)(a.R + (b.R - a.R) * t),
                (byte)(a.G + (b.G - a.G) * t),
                (byte)(a.B + (b.B - a.B) * t));
        }
    }
}

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace LiveHelper.PluginApi
{
    /// <summary>
    /// 面板外观的公共实现：配色选择 + 背景透明度。
    ///
    /// 为什么要有这个类：
    ///   「房间观众」和「直播互动」两个插件各自写了一套配色和透明度逻辑，
    ///   结果修一个漏一个 —— 在线观众修好了透明度，直播互动还是坏的。
    ///   统一到这里之后，两边调同样的方法，出问题也只出一处。
    ///
    /// 用法：
    ///   1. 用 <see cref="Choose"/> 拿配色
    ///   2. 用 <see cref="ApplyBackground"/> 设置外框背景（自动带透明度）
    /// </summary>
    public static class PanelAppearance
    {
        /// <summary>
        /// 按用户选的方案拿配色。
        ///
        /// 嵌入模式下强制跟随主程序（那时面板没有自己的底）。
        /// </summary>
        public static PluginPalette Choose(
            FrameworkElement host, string scheme, bool embedded)
        {
            try
            {
                if (embedded)
                    return PluginPalette.FromHost(host);

                return scheme == "light" ? PluginPalette.LightTheme()
                     : scheme == "dark" ? PluginPalette.DarkTheme()
                     : PluginPalette.FromHost(host);
            }
            catch
            {
                return PluginPalette.Fallback();
            }
        }

        /// <summary>
        /// 把「背景色 + 透明度」应用到外框上。
        ///
        /// ⚠ 边框和背景必须一起处理：
        ///   只设 BorderThickness=0 而留着深色 BorderBrush，
        ///   WPF 仍会画出边框 —— 用户看到的就是「一圈纯黑的框」。
        /// </summary>
        public static void ApplyBackground(
            Border frame, PluginPalette pal, double opacity, bool embedded)
        {
            if (frame == null) return;

            try
            {
                if (embedded)
                {
                    // 嵌进主程序时不画自己的底
                    frame.Background = Brushes.Transparent;
                    frame.BorderThickness = new Thickness(0);
                    return;
                }

                double alpha = Math.Clamp(opacity, 0.0, 1.0);

                // 背景带透明度
                frame.Background = new SolidColorBrush(
                    PluginPalette.WithAlpha(pal.Bg, alpha));

                // 边框跟着一起淡（宽度和颜色一起处理）
                if (alpha > 0.02)
                {
                    frame.BorderThickness = new Thickness(1);
                    frame.BorderBrush = new SolidColorBrush(
                        PluginPalette.WithAlpha(pal.Border, alpha));
                }
                else
                {
                    frame.BorderThickness = new Thickness(0);
                    frame.BorderBrush = Brushes.Transparent;
                }
            }
            catch (Exception ex) { ApiDiag.Ignore("PanelAppearance", "忽略的异常", ex); }
        }

        /// <summary>
        /// 背景叠在浅色桌面上实际显示的颜色。
        ///
        /// 用于判断「文字该用什么颜色」—— 面板半透明时，
        /// 用户看到的不是配置里的颜色，而是它和桌面混合后的结果。
        /// </summary>
        public static Color EffectiveBg(Color bg, double opacity)
        {
            try
            {
                double a = Math.Clamp(opacity, 0.0, 1.0);

                // 桌面按浅色估（最常见情况）
                const int deskR = 245, deskG = 245, deskB = 247;

                return Color.FromRgb(
                    (byte)Math.Clamp(bg.R * a + deskR * (1 - a), 0, 255),
                    (byte)Math.Clamp(bg.G * a + deskG * (1 - a), 0, 255),
                    (byte)Math.Clamp(bg.B * a + deskB * (1 - a), 0, 255));
            }
            catch { return bg; }
        }

        /// <summary>背景是不是接近全透明（此时文字浮在任意画面上）</summary>
        public static bool IsNearlyTransparent(double opacity)
            => opacity < 0.25;

        /// <summary>
        /// 文字要不要描边。
        ///
        /// 背景越透明越需要：文字浮在任意画面上，
        /// 白字遇到白桌面就没了，靠一圈反色边才读得出来。
        /// </summary>
        public static bool NeedsTextOutline(double opacity, bool embedded)
        {
            if (embedded) return false;      // 嵌入时底由主程序提供
            return opacity < 0.6;
        }

        // ── 排版尺寸（和主程序 Styles.xaml 保持一致）──
        //
        // 以前每个插件各写各的：内边距 16/20 混用、控件高 34/36 混用。
        // 统一到这里，改一处全部生效。

        /// <summary>设置页四周留白</summary>
        public static readonly Thickness PagePadding = new Thickness(20, 18, 12, 20);

        /// <summary>卡片/区块之间的间距</summary>
        public static readonly Thickness SectionGap = new Thickness(0, 0, 0, 16);

        /// <summary>表单标签到输入框的间距</summary>
        public static readonly Thickness LabelGap = new Thickness(0, 0, 0, 6);

        /// <summary>控件统一高度</summary>
        public const double ControlHeight = 34;

        /// <summary>控件圆角</summary>
        public const double ControlRadius = 6;

        /// <summary>设置页内容最大宽度（避免拉太宽）</summary>
        public const double ContentMaxWidth = 620;

        /// <summary>创建与主程序完全同源的 Linear 极简卡片容器</summary>
        public static Border CreateSettingsCard(UIElement child, Thickness? margin = null, Thickness? padding = null)
        {
            var card = new Border
            {
                Child = child,
                Margin = margin ?? new Thickness(0, 0, 0, 14),
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = padding ?? new Thickness(18, 16, 18, 16),
                SnapsToDevicePixels = true
            };
            card.SetResourceReference(Border.BackgroundProperty, "CardSurfaceBrush");
            card.SetResourceReference(Border.BorderBrushProperty, "CardRimBrush");
            return card;
        }

        /// <summary>创建卡片内统一的区块标题</summary>
        public static TextBlock CreateSectionHeader(string title, Thickness? margin = null)
        {
            var tb = new TextBlock
            {
                Text = title,
                FontSize = 14.5,
                FontWeight = FontWeights.SemiBold,
                Margin = margin ?? new Thickness(0, 0, 0, 12)
            };
            tb.SetResourceReference(TextBlock.ForegroundProperty, "TextBrush");
            return tb;
        }

        /// <summary>创建与主程序同源的高对比主按钮（深色雪白黑字 / 浅色炭黑白字）</summary>
        public static Button CreatePrimaryButton(string text, double height = 36, Thickness? padding = null)
        {
            var btn = new Button
            {
                Content = text,
                Height = height,
                Padding = padding ?? new Thickness(20, 0, 20, 0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            if (Application.Current?.TryFindResource("PrimaryButton") is Style st)
                btn.Style = st;
            return btn;
        }

        /// <summary>创建与主程序同源的 Linear 无硬框次要按钮</summary>
        public static Button CreateGhostButton(string text, double height = 34, Thickness? padding = null)
        {
            var btn = new Button
            {
                Content = text,
                Height = height,
                Padding = padding ?? new Thickness(14, 0, 14, 0),
                Cursor = System.Windows.Input.Cursors.Hand
            };
            if (Application.Current?.TryFindResource("GhostButton") is Style st)
                btn.Style = st;
            return btn;
        }

        /// <summary>
        /// 无选中/无悬停高亮的 ListBoxItem 样式。
        ///
        /// ⚠ 插件跑在独立 AssemblyLoadContext 里，拿不到主程序样式；
        ///   而且主程序 Styles.xaml 的 ListBoxItem 也没有重写 ControlTemplate，
        ///   默认 Aero2 模板会在点击/右键/焦点时画出刺眼的白/蓝选中框。
        ///   统一用极简透明模板，彻底杜绝白框。
        /// </summary>
        public static Style CreatePlainListBoxItemStyle(Thickness? padding = null)
        {
            var border = new FrameworkElementFactory(typeof(Border));
            border.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            border.SetValue(Border.BorderThicknessProperty, new Thickness(0));
            border.SetValue(Border.PaddingProperty,
                new TemplateBindingExtension(Control.PaddingProperty));
            border.SetValue(Border.SnapsToDevicePixelsProperty, true);

            var cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(FrameworkElement.HorizontalAlignmentProperty,
                new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
            cp.SetValue(FrameworkElement.VerticalAlignmentProperty,
                new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
            cp.SetValue(UIElement.SnapsToDevicePixelsProperty,
                new TemplateBindingExtension(UIElement.SnapsToDevicePixelsProperty));
            border.AppendChild(cp);

            var tpl = new ControlTemplate(typeof(ListBoxItem)) { VisualTree = border };

            var style = new Style(typeof(ListBoxItem));
            style.Setters.Add(new Setter(UIElement.FocusableProperty, false));
            style.Setters.Add(new Setter(FrameworkElement.FocusVisualStyleProperty, null));
            style.Setters.Add(new Setter(Control.BackgroundProperty, Brushes.Transparent));
            style.Setters.Add(new Setter(Control.BorderThicknessProperty, new Thickness(0)));
            style.Setters.Add(new Setter(Control.PaddingProperty, padding ?? new Thickness(4, 1, 4, 1)));
            style.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty, HorizontalAlignment.Stretch));
            style.Setters.Add(new Setter(Control.TemplateProperty, tpl));
            return style;
        }
    }
}

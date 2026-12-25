using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LiveHelper.Core;

namespace LiveHelper.Services
{
    /// <summary>
    /// 轻量现代界面动画（ExponentialEase 出场 + 方向感知 + 阶梯入场 + 轻回弹）。
    ///
    /// 原则：利落、有层次、不碍事。
    ///   · 主交互 140~240ms，起步利落、落点丝滑
    ///   · 只动 Opacity 与 RenderTransform，绝不碰布局尺寸或紧凑悬浮窗 Window.Opacity
    /// </summary>
    public static class UiMotion
    {
        private static IEasingFunction SnappyOut =>
            new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 4.5 };

        private static IEasingFunction SoftPop =>
            new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.32 };

        /// <summary>页面/面板切换：淡入 + 从下方轻推上来</summary>
        public static void FadeInUp(UIElement el, double offset = 10,
            int ms = 210, int delayMs = 0)
        {
            if (el == null) return;

            try
            {
                // 清理上一次残留时钟，避免快速连续切页时属性卡住
                el.BeginAnimation(UIElement.OpacityProperty, null);
                el.Opacity = 0;

                var translate = EnsureTranslateTransform(el);
                translate.BeginAnimation(TranslateTransform.YProperty, null);
                translate.Y = offset;

                var ease = SnappyOut;

                var fade = new DoubleAnimation
                {
                    From = 0, To = 1, Duration = Ms(ms), EasingFunction = ease
                };

                var slide = new DoubleAnimation
                {
                    From = offset, To = 0, Duration = Ms(ms), EasingFunction = ease
                };

                if (delayMs > 0)
                {
                    fade.BeginTime = TimeSpan.FromMilliseconds(delayMs);
                    slide.BeginTime = TimeSpan.FromMilliseconds(delayMs);
                }

                el.BeginAnimation(UIElement.OpacityProperty, fade);
                translate.BeginAnimation(TranslateTransform.YProperty, slide);
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>方向感知切页：水平轻滑入 + 微缩放景深（direction: +1 从右入, -1 从左入）</summary>
        public static void SlideInDirectional(UIElement el, int direction,
            double offset = 22, int ms = 230)
        {
            if (el == null) return;
            try
            {
                double startX = direction == 0 ? 0 : (direction > 0 ? offset : -offset);
                double startY = direction == 0 ? 10 : 0;

                el.BeginAnimation(UIElement.OpacityProperty, null);
                el.Opacity = 0;

                var (translate, scale) = EnsureTranslateAndScale(el);
                translate.BeginAnimation(TranslateTransform.XProperty, null);
                translate.BeginAnimation(TranslateTransform.YProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

                translate.X = startX;
                translate.Y = startY;
                scale.ScaleX = 0.985;
                scale.ScaleY = 0.985;

                var ease = SnappyOut;

                el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
                {
                    From = 0, To = 1, Duration = Ms(ms - 20), EasingFunction = ease
                });
                translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation
                {
                    From = startX, To = 0, Duration = Ms(ms), EasingFunction = ease
                });
                translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
                {
                    From = startY, To = 0, Duration = Ms(ms), EasingFunction = ease
                });
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation
                {
                    From = 0.985, To = 1, Duration = Ms(ms), EasingFunction = ease
                });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation
                {
                    From = 0.985, To = 1, Duration = Ms(ms), EasingFunction = ease
                });
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>状态变更轻回弹（如顶部状态胶囊连接/开播切换）</summary>
        public static void Pop(FrameworkElement el, double fromScale = 0.88, int ms = 220)
        {
            if (el == null) return;
            try
            {
                var (_, scale) = EnsureTranslateAndScale(el);
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);

                var ease = SoftPop;
                scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation
                {
                    From = fromScale, To = 1, Duration = Ms(ms), EasingFunction = ease
                });
                scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation
                {
                    From = fromScale, To = 1, Duration = Ms(ms), EasingFunction = ease
                });
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>Toast 进场：上浮 + 淡入</summary>
        public static void ToastIn(UIElement el, int ms = 200)
        {
            if (el == null) return;
            try
            {
                el.BeginAnimation(UIElement.OpacityProperty, null);
                el.Opacity = 0;

                var translate = EnsureTranslateTransform(el);
                translate.BeginAnimation(TranslateTransform.YProperty, null);
                translate.Y = 10;

                var ease = SnappyOut;
                el.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
                {
                    From = 0, To = 1, Duration = Ms(ms), EasingFunction = ease
                });
                translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
                {
                    From = 10, To = 0, Duration = Ms(ms), EasingFunction = ease
                });
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>Toast 退场：下沉 + 淡出后隐藏</summary>
        public static void ToastOutAndCollapse(UIElement el, int ms = 180)
        {
            if (el == null || el.Visibility != Visibility.Visible) return;
            try
            {
                var ease = SnappyOut;
                var translate = EnsureTranslateTransform(el);
                translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation
                {
                    From = translate.Y, To = 8, Duration = Ms(ms), EasingFunction = ease
                });

                var anim = new DoubleAnimation
                {
                    From = el.Opacity, To = 0, Duration = Ms(ms), EasingFunction = ease
                };
                anim.Completed += (_, _) =>
                {
                    if (el.Opacity <= 0.05)
                        el.Visibility = Visibility.Collapsed;
                };
                el.BeginAnimation(UIElement.OpacityProperty, anim);
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>只淡入，不位移（适合整块内容或提示刷新）</summary>
        public static void FadeIn(UIElement el, int ms = 140)
        {
            if (el == null) return;
            try
            {
                el.BeginAnimation(UIElement.OpacityProperty, null);
                el.Opacity = 0;
                var anim = new DoubleAnimation
                {
                    From = 0,
                    To = 1,
                    Duration = Ms(ms),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                el.BeginAnimation(UIElement.OpacityProperty, anim);
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>淡出后隐藏（适合 Toast 等轻提示退出，避免硬切）</summary>
        public static void FadeOutAndCollapse(UIElement el, int ms = 160)
        {
            if (el == null || el.Visibility != Visibility.Visible) return;
            try
            {
                var anim = new DoubleAnimation
                {
                    From = el.Opacity,
                    To = 0,
                    Duration = Ms(ms),
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                anim.Completed += (_, _) =>
                {
                    // 若中途又触发了 FadeIn，此时 Opacity 已回升，不误隐藏
                    if (el.Opacity <= 0.05)
                        el.Visibility = Visibility.Collapsed;
                };
                el.BeginAnimation(UIElement.OpacityProperty, anim);
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>列表新行插入：从右侧轻轻滑入</summary>
        public static void SlideInRow(FrameworkElement row, double offset = 8, int ms = 180)
        {
            if (row == null) return;
            try
            {
                var translate = new TranslateTransform(offset, 0);
                row.RenderTransform = translate;
                row.Opacity = 0;

                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

                row.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation
                {
                    From = 0, To = 1, Duration = Ms(ms), EasingFunction = ease
                });

                translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation
                {
                    From = offset, To = 0, Duration = Ms(ms), EasingFunction = ease
                });
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        /// <summary>缩放一点（按钮点击反馈用）</summary>
        public static void Pulse(FrameworkElement el, double scale = 0.96, int ms = 90)
        {
            if (el == null) return;
            try
            {
                var st = el.RenderTransform as ScaleTransform;
                if (st == null || el.RenderTransform is not ScaleTransform)
                {
                    st = new ScaleTransform(1, 1);
                    el.RenderTransformOrigin = new Point(0.5, 0.5);
                    el.RenderTransform = st;
                }

                var anim = new DoubleAnimationUsingKeyFrames();
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(scale,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms / 2.0)),
                    new CubicEase { EasingMode = EasingMode.EaseOut }));
                anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0,
                    KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms))));

                st.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
                st.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
            }
            catch (Exception ex) { Log.Ignore("UI", "忽略的异常", ex); }
        }

        private static TranslateTransform EnsureTranslateTransform(UIElement el)
        {
            if (el.RenderTransform is TranslateTransform tt) return tt;
            if (el.RenderTransform is TransformGroup tg)
            {
                foreach (var child in tg.Children)
                {
                    if (child is TranslateTransform existing) return existing;
                }
                var added = new TranslateTransform();
                tg.Children.Add(added);
                return added;
            }
            var created = new TranslateTransform();
            el.RenderTransform = created;
            return created;
        }

        private static (TranslateTransform translate, ScaleTransform scale) EnsureTranslateAndScale(UIElement el)
        {
            if (el is FrameworkElement fe)
                fe.RenderTransformOrigin = new Point(0.5, 0.5);

            if (el.RenderTransform is TransformGroup tg)
            {
                TranslateTransform t = null;
                ScaleTransform s = null;
                foreach (var child in tg.Children)
                {
                    if (child is TranslateTransform tt) t = tt;
                    else if (child is ScaleTransform st) s = st;
                }
                if (s == null) { s = new ScaleTransform(1, 1); tg.Children.Insert(0, s); }
                if (t == null) { t = new TranslateTransform(); tg.Children.Add(t); }
                return (t, s);
            }

            var newScale = el.RenderTransform as ScaleTransform ?? new ScaleTransform(1, 1);
            var newTranslate = el.RenderTransform as TranslateTransform ?? new TranslateTransform();
            var group = new TransformGroup();
            group.Children.Add(newScale);
            group.Children.Add(newTranslate);
            el.RenderTransform = group;
            return (newTranslate, newScale);
        }

        private static Duration Ms(int ms) => new Duration(TimeSpan.FromMilliseconds(ms));
    }
}

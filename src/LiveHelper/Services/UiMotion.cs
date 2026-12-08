using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using LiveHelper.Core;

namespace LiveHelper.Services
{
    /// <summary>
    /// 轻量界面动画。
    ///
    /// 原则：快、短、不碍事。
    ///   · 时长 120~200ms（再长就拖沓，用户会烦）
    ///   · 只用淡入 + 极小的位移（8px 以内）
    ///   · 不做弹跳、旋转、缩放 —— 那是玩具感
    /// </summary>
    public static class UiMotion
    {
        /// <summary>页面/面板切换：淡入 + 从下方轻推上来</summary>
        public static void FadeInUp(UIElement el, double offset = 8,
            int ms = 160, int delayMs = 0)
        {
            if (el == null) return;

            try
            {
                el.Opacity = 0;

                var translate = el.RenderTransform as TranslateTransform;
                if (translate == null || el.RenderTransform is not TranslateTransform)
                {
                    translate = new TranslateTransform();
                    el.RenderTransform = translate;
                }
                translate.Y = offset;

                var ease = new CubicEase { EasingMode = EasingMode.EaseOut };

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

        /// <summary>只淡入，不位移（适合整块内容刷新）</summary>
        public static void FadeIn(UIElement el, int ms = 140)
        {
            if (el == null) return;
            try
            {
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

        private static Duration Ms(int ms) => new Duration(TimeSpan.FromMilliseconds(ms));
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LiveHelper.Core;
using LiveHelper.PluginApi;

namespace LiveHelper.Views
{
    /// <summary>
    /// 弹幕渲染：把消息转成带颜色的富文本片段，以及列表滚动相关工具。
    ///
    /// 从 DanmakuView.xaml.cs 拆出来（原文件 1600+ 行）。
    /// 这块逻辑和内联样式强相关，改动前先看清楚粉丝牌/昵称/正文各自的取色规则。
    /// </summary>
    public partial class DanmakuView
    {
        private string FormatDanmaku(DanmakuMessage m)
        {
            // 格式：[时间] 昵称 说: 内容
            // 不带粉丝牌 —— 实战里那一串 [主播名 等级] 挡在前面反而碍眼，
            // 昵称和内容才是要看的。
            string name = string.IsNullOrWhiteSpace(m.UserName) ? "***" : m.UserName;
            return $"[{Now()}] {name} 说: {m.Text}";
        }

        // ── 富文本渲染 ────────────────────────
        //
        // 弹幕渲染成：[粉丝牌] [舰长] 昵称: 内容
        //   粉丝牌 = 带背景色的小牌子
        //   舰长   = 带边框的徽章
        //   昵称   = 彩色加粗
        //   内容   = 普通颜色
        //
        // 这些都由 Spans 表达，模板里逐段渲染。

        /// <summary>把一条弹幕转成富文本片段</summary>
        private List<LineSpan> BuildDanmakuSpans(DanmakuMessage m)
        {
            var spans = new List<LineSpan>();

            // 粉丝牌（有牌才显示）
            if (!string.IsNullOrEmpty(m.FanMedalName) && m.FanMedalLevel > 0)
            {
                spans.Add(new LineSpan
                {
                    Text = $"{m.FanMedalName} {m.FanMedalLevel}",
                    FontSize = 11,
                    Foreground = Brushes.White,
                    Background = MedalBrush(m),      // 粉丝牌背景色
                    BorderBrush = MedalBorderBrush(m)
                });
            }

            // 舰队徽章（总督/提督/舰长）
            string guard = m.GuardLevel switch
            {
                1 => "总督",
                2 => "提督",
                3 => "舰长",
                _ => null
            };

            if (guard != null)
            {
                var accent = (Brush)FindResource("AccentBrush");
                spans.Add(new LineSpan
                {
                    Text = guard,
                    FontSize = 10,
                    Foreground = accent,
                    BorderBrush = accent
                });
            }

            // 昵称（彩色加粗）
            string name = string.IsNullOrWhiteSpace(m.UserName) ? "***" : m.UserName;
            spans.Add(new LineSpan
            {
                Text = name + ": ",
                Foreground = NickBrush(m),
                Bold = true
            });

            // 内容：有表情就切分成「文字 + 图片」片段
            var textBrush = (Brush)FindResource("TextBrush");

            if (m.HasEmoticon)
            {
                var segs = SplitByEmoticon(m.Text, m.Emoticons);
                Log.Info("Danmaku", $"[表情段] 文本='{m.Text}' 表情数={m.Emoticons.Count} 切分出={segs.Count} 段");

                foreach (var seg in segs)
                {
                    if (seg.IsEmoticon)
                    {
                        Log.Info("Danmaku", $"[表情段] → 图片片段 {seg.Width}x{seg.Height} {seg.Url}");
                        spans.Add(new LineSpan
                        {
                            EmoticonUrl = seg.Url,
                            EmoticonWidth = seg.Width,
                            EmoticonHeight = seg.Height
                        });
                    }
                    else
                    {
                        spans.Add(new LineSpan
                        {
                            Text = seg.Text,
                            Foreground = textBrush,
                            Themed = true
                        });
                    }
                }
            }
            else
            {
                spans.Add(new LineSpan
                {
                    Text = m.Text ?? "",
                    Foreground = textBrush,
                    Themed = true
                });
            }

            // 诊断：把最终 span 列表打出来
            var dbg = new System.Text.StringBuilder();
            dbg.Append($"[Span列表] user='{m.UserName}' spans={spans.Count}: ");
            foreach (var sp in spans)
            {
                if (sp.IsEmoticon) dbg.Append($"[图片] ");
                else dbg.Append($"[text='{sp.Text}' badge={sp.IsBadge} bold={sp.Bold}] ");
            }
            Log.Info("Danmaku", dbg.ToString());

            return spans;
        }
        private sealed class ContentSeg
        {
            public string Text;
            public bool IsEmoticon;
            public string Url;
            public int Width = 20;
            public int Height = 20;
        }

        /// <summary>
        /// 把弹幕文本按表情占位符切开。
        ///
        /// 例如文本 "开心[tv_doge]啊" + 表情 { Placeholder="[tv_doge]", Url=... }
        ///   → ["开心"(文字), 表情, "啊"(文字)]
        ///
        /// 占位符可能不存在于文本里（B 站某些消息），这时整条当文字处理。
        /// </summary>
        private static List<ContentSeg> SplitByEmoticon(
            string text, List<DanmakuEmoticon> emoticons)
        {
            var result = new List<ContentSeg>();
            text ??= "";

            if (string.IsNullOrEmpty(text) || emoticons == null || emoticons.Count == 0)
            {
                result.Add(new ContentSeg { Text = text });
                return result;
            }

            // 找所有占位符出现的位置
            var hits = new List<(int Index, int Length, DanmakuEmoticon Emo)>();
            foreach (var emo in emoticons)
            {
                if (string.IsNullOrEmpty(emo.Placeholder)) continue;

                int idx = text.IndexOf(emo.Placeholder, StringComparison.Ordinal);
                while (idx >= 0)
                {
                    hits.Add((idx, emo.Placeholder.Length, emo));
                    idx = text.IndexOf(emo.Placeholder, idx + emo.Placeholder.Length,
                                        StringComparison.Ordinal);
                }
            }

            if (hits.Count == 0)
            {
                // 占位符不在文本里 —— 别硬插图片，当普通文字显示
                result.Add(new ContentSeg { Text = text });
                return result;
            }

            hits.Sort((a, b) => a.Index.CompareTo(b.Index));

            int pos = 0;
            foreach (var h in hits)
            {
                if (h.Index < pos) continue;      // 重叠，跳过

                if (h.Index > pos)
                {
                    result.Add(new ContentSeg { Text = text.Substring(pos, h.Index - pos) });
                }

                result.Add(new ContentSeg
                {
                    IsEmoticon = true,
                    Url = h.Emo.Url,
                    Width = h.Emo.Width,
                    Height = h.Emo.Height
                });

                pos = h.Index + h.Length;
            }

            if (pos < text.Length)
            {
                result.Add(new ContentSeg { Text = text.Substring(pos) });
            }

            return result;
        }

        /// <summary>粉丝牌背景色（按等级取一套渐变色）</summary>
        private Brush MedalBrush(DanmakuMessage m)
        {
            // B 站粉丝牌按等级变色：低等级偏蓝灰，高等级偏金
            int lv = m.FanMedalLevel;
            string hex = lv >= 40 ? "#E8A33D"   // 金
                       : lv >= 30 ? "#D97706"   // 橙金
                       : lv >= 20 ? "#9333EA"   // 紫
                       : lv >= 10 ? "#2563EB"   // 蓝
                       : "#5A6472";             // 灰蓝

            try { return (Brush)new BrushConverter().ConvertFromString(hex); }
            catch { return Brushes.Gray; }
        }

        /// <summary>粉丝牌边框色</summary>
        private Brush MedalBorderBrush(DanmakuMessage m)
        {
            try
            {
                var bg = MedalBrush(m) as SolidColorBrush;
                if (bg == null) return Brushes.Transparent;

                // 同色稍亮一点做边框
                var c = bg.Color;
                return new SolidColorBrush(Color.FromRgb(
                    (byte)Math.Min(255, c.R + 40),
                    (byte)Math.Min(255, c.G + 40),
                    (byte)Math.Min(255, c.B + 40)));
            }
            catch { return Brushes.Transparent; }
        }

        /// <summary>昵称颜色（按 uid 稳定取色，同一个人永远同一个颜色）</summary>
        private Brush NickBrush(DanmakuMessage m)
        {
            // 用 uid 做哈希保证稳定 —— 同一个人每次都是同一个颜色
            string[] palette =
            {
                "#5CB0FF", "#52D9A6", "#FFB03A", "#FF7B9C",
                "#B08CFF", "#4DD0E1", "#FF9F68", "#A5D65C"
            };

            try
            {
                int idx = (int)(Math.Abs(m.UserId) % palette.Length);
                return (Brush)new BrushConverter().ConvertFromString(palette[idx]);
            }
            catch { return (Brush)FindResource("TextBrush"); }
        }

        private static string Now() => DateTime.Now.ToString("HH:mm:ss");

        // 静态冻结画刷，避免每条消息都 new 一个（内存泄漏源）
        private static readonly Brush BrushDarkGift = Frozen(0x7A, 0xD9, 0xFF);
        private static readonly Brush BrushDarkGuard = Frozen(0xFF, 0xC8, 0x6B);
        private static readonly Brush BrushDarkSc = Frozen(0xFF, 0x8A, 0x8A);
        private static readonly Brush BrushDarkEnter = Frozen(0x9A, 0xA0, 0xAA);
        private static readonly Brush BrushDarkNormal = Frozen(0xE8, 0xEA, 0xED);
        private static readonly Brush BrushLight = Brushes.Black;

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private ScrollViewer _listScroll;

        /// <summary>用户是否在底部（决定要不要自动滚动）</summary>
        private bool IsAtBottom()
        {
            if (_listScroll == null)
            {
                _listScroll = FindScrollViewer(DanmakuList);
                if (_listScroll == null) return true;
            }
            return _listScroll.VerticalOffset >= _listScroll.ScrollableHeight - 24;
        }

        private static ScrollViewer FindScrollViewer(DependencyObject d)
        {
            if (d is ScrollViewer sv) return sv;
            int n = VisualTreeHelper.GetChildrenCount(d);
            for (int i = 0; i < n; i++)
            {
                var r = FindScrollViewer(VisualTreeHelper.GetChild(d, i));
                if (r != null) return r;
            }
            return null;
        }

    }
}

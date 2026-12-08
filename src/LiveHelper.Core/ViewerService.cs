using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace LiveHelper.Core
{
    public sealed class OnlineViewer
    {
        public long Uid { get; set; }
        public string Name { get; set; } = "";
        public string Face { get; set; } = "";
        public long Score { get; set; }
        public int GuardLevel { get; set; }
        public int MedalLevel { get; set; }
        public string MedalName { get; set; } = "";

        /// <summary>粉丝牌主色（B 站给的十进制 RGB，0 表示没有）</summary>
        public int MedalColor { get; set; }

        /// <summary>粉丝牌起始色（渐变的起点，0 表示用 MedalColor）</summary>
        public int MedalColorStart { get; set; }

        /// <summary>粉丝牌结尾色</summary>
        public int MedalColorEnd { get; set; }

        /// <summary>粉丝牌边框色</summary>
        public int MedalBorderColor { get; set; }

        public int Rank { get; set; }

        /// <summary>财富等级（用户等级）</summary>
        public int WealthLevel { get; set; }
    }

    public sealed class OnlineSnapshot
    {
        public int OnlineNum { get; set; }
        public List<OnlineViewer> Viewers { get; set; } = new List<OnlineViewer>();
        public DateTime Time { get; set; } = DateTime.Now;
    }

    /// <summary>
    /// 在线观众（高能榜）。
    ///
    /// ⚠ 这是「高能榜」不是「全部观众」：只包含发过弹幕/投过心/送过礼的人。
    ///   只听不动的观众不会出现在列表里。
    ///
    /// 需要主播 UID（ruid），不是房间号 —— 必须缓存，否则每次多两次请求。
    /// </summary>
    public sealed class ViewerService
    {
        private readonly BiliApi _api;
        private long _cachedRoomId;
        private long _cachedAnchorUid;

        public ViewerService(BiliApi api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
        }

        /// <summary>缓存主播 UID，避免每次查榜都多打两次请求</summary>
        public async Task<long> EnsureAnchorUidAsync(long roomId)
        {
            if (_cachedRoomId == roomId && _cachedAnchorUid > 0)
                return _cachedAnchorUid;

            var (realRoom, anchorUid) = await _api.GetRealRoomAsync(roomId.ToString());
            _cachedRoomId = realRoom;
            _cachedAnchorUid = anchorUid;
            return anchorUid;
        }

        /// <summary>
        /// 拉一次在线榜。
        ///
        /// ⚠ 用 queryContributionRank，不是老的 getOnlineGoldRank。
        ///   实测差别巨大：
        ///     getOnlineGoldRank     → 只返回贡献过的人（你那房间只有 1 条，就是你自己）
        ///     queryContributionRank → 返回当前在线的全部人（你那房间 4 条，和网页一致）
        ///
        /// 参数是 room_id（下划线），不是 roomid —— 用错直接 code=-400。
        /// </summary>
        public async Task<OnlineSnapshot> FetchAsync(long roomId, int pageSize = 50)
        {
            var snap = new OnlineSnapshot();
            try
            {
                long anchorUid = await EnsureAnchorUidAsync(roomId);

                var json = await _api.GetStringAsync(
                    "https://api.live.bilibili.com/xlive/general-interface/v1/rank/queryContributionRank" +
                    $"?ruid={anchorUid}&room_id={roomId}&type=online&page=1&page_size={Math.Max(pageSize, 100)}");

                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;
                int code = root.GetProperty("code").GetInt32();

                if (code != 0)
                {
                    Log.Warn("Viewers", $"获取在线榜失败 code={code}");
                    return snap;
                }

                var d = root.GetProperty("data");

                // count = 榜上人数；真正的在线人数还要看房间信息
                if (d.TryGetProperty("count", out var cnt) && cnt.ValueKind == JsonValueKind.Number)
                    snap.OnlineNum = cnt.GetInt32();

                if (d.TryGetProperty("item", out var items) && items.ValueKind == JsonValueKind.Array)
                {
                    var seen = new HashSet<long>();   // ⚠ B 站分页会重复，必须去重

                    foreach (var it in items.EnumerateArray())
                    {
                        var v = ParseViewer(it);
                        if (v == null || !seen.Add(v.Uid)) continue;
                        snap.Viewers.Add(v);
                    }

                    // 按贡献值降序
                    snap.Viewers.Sort((a, b) => b.Score.CompareTo(a.Score));
                }

                Log.Debug("Viewers", $"在线榜: {snap.OnlineNum} 人，拉取 {snap.Viewers.Count} 条");
            }
            catch (Exception ex)
            {
                Log.Error("Viewers", "获取在线榜异常", ex);
            }
            return snap;
        }

        /// <summary>
        /// 解析一条观众数据。
        /// 兼容两种结构：
        ///   扁平（文档说的）：name / face / score / guard_level / medalInfo
        ///   嵌套（实际返回的）：name / face / score / guard_level / uinfo.medal
        /// </summary>
        private static OnlineViewer ParseViewer(JsonElement it)
        {
            if (it.ValueKind != JsonValueKind.Object) return null;

            long uid = GetNum(it, "uid");
            if (uid <= 0) return null;

            var v = new OnlineViewer
            {
                Uid = uid,
                Name = GetStr(it, "name"),
                Face = GetStr(it, "face"),
                Score = GetNum(it, "score"),
                GuardLevel = (int)GetNum(it, "guard_level"),
                // queryContributionRank 用 rank，老接口用 userRank
                Rank = (int)Math.Max(GetNum(it, "rank"), GetNum(it, "userRank"))
            };

            // 老结构：medalInfo
            if (it.TryGetProperty("medalInfo", out var md) && md.ValueKind == JsonValueKind.Object)
            {
                v.MedalName = GetStr(md, "medal_name");
                v.MedalLevel = (int)GetNum(md, "level");
                ReadMedalColors(md, v);
            }

            // 新结构：uinfo.medal
            if (it.TryGetProperty("uinfo", out var ui) && ui.ValueKind == JsonValueKind.Object)
            {
                if (ui.TryGetProperty("medal", out var mm) && mm.ValueKind == JsonValueKind.Object)
                {
                    if (string.IsNullOrEmpty(v.MedalName))
                        v.MedalName = GetStr(mm, "name");
                    if (v.MedalLevel == 0)
                        v.MedalLevel = (int)GetNum(mm, "level");
                    ReadMedalColors(mm, v);
                }

                if (ui.TryGetProperty("wealth", out var wl) && wl.ValueKind == JsonValueKind.Object)
                {
                    v.WealthLevel = (int)GetNum(wl, "level");
                }

                if (ui.TryGetProperty("guard", out var gd) && gd.ValueKind == JsonValueKind.Object)
                {
                    int gl = (int)GetNum(gd, "level");
                    if (gl > 0) v.GuardLevel = gl;
                }

                // uinfo.base 里可能有更准确的名字/头像
                if (ui.TryGetProperty("base", out var bs) && bs.ValueKind == JsonValueKind.Object)
                {
                    if (string.IsNullOrEmpty(v.Name)) v.Name = GetStr(bs, "name");
                    if (string.IsNullOrEmpty(v.Face)) v.Face = GetStr(bs, "face");
                }
            }

            return v;
        }

        /// <summary>
        /// 从勋章节点里读颜色。
        ///
        /// B 站给的颜色字段名不统一，不同接口分别是
        /// medal_color / color / border_color / color_start / color_end，
        /// 这里全都试一遍，取到就用。
        /// </summary>
        private static void ReadMedalColors(JsonElement m, OnlineViewer v)
        {
            int c1 = (int)GetNum(m, "medal_color");
            if (c1 == 0) c1 = (int)GetNum(m, "color");
            if (c1 != 0) v.MedalColor = c1;

            int cs = (int)GetNum(m, "medal_color_start");
            if (cs == 0) cs = (int)GetNum(m, "color_start");
            if (cs != 0) v.MedalColorStart = cs;

            int ce = (int)GetNum(m, "medal_color_end");
            if (ce == 0) ce = (int)GetNum(m, "color_end");
            if (ce != 0) v.MedalColorEnd = ce;

            int bc = (int)GetNum(m, "medal_color_border");
            if (bc == 0) bc = (int)GetNum(m, "border_color");
            if (bc != 0) v.MedalBorderColor = bc;
        }

        private static string GetStr(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

        private static long GetNum(JsonElement e, string name)
            => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
    }

    /// <summary>
    /// 全屏检测：用户在全屏应用里时，暂停主动轮询。
    /// </summary>
    public static class FullscreenDetector
    {
        private enum UserNotificationState
        {
            NotPresent = 1,
            Busy = 2,
            RunningD3DFullScreen = 3,
            PresentationMode = 4,
            AcceptsNotifications = 5,
            QuietTime = 6,
            App = 7
        }

        [System.Runtime.InteropServices.DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int state);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern int GetClassName(IntPtr hWnd, System.Text.StringBuilder name, int max);

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        private const int MONITOR_DEFAULTTONEAREST = 2;

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public int dwFlags;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, int flags);

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO mi);

        /// <summary>
        /// 前台是否有全屏应用（游戏、全屏视频等）。
        ///
        /// 三层判断，任意一层命中就算全屏：
        ///   1. 系统通知状态（D3D 全屏 / 忙碌 / 演示模式）
        ///   2. 前台窗口尺寸覆盖整个屏幕
        ///   3. 前台窗口是全屏的且不是桌面/任务栏
        /// </summary>
        public static bool IsFullscreen()
        {
            // 方式 1：官方 API（最准）
            try
            {
                if (SHQueryUserNotificationState(out int s) == 0)
                {
                    var st = (UserNotificationState)s;
                    if (st == UserNotificationState.RunningD3DFullScreen ||
                        st == UserNotificationState.Busy ||
                        st == UserNotificationState.PresentationMode)
                        return true;
                }
            }
            catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }

            // 方式 2+3：看前台窗口的尺寸
            try
            {
                IntPtr hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero) return false;

                var sb = new System.Text.StringBuilder(256);
                GetClassName(hwnd, sb, 256);
                string cls = sb.ToString();

                // 这些不是游戏：桌面、任务栏、开始菜单
                if (cls == "Progman" || cls == "WorkerW" ||
                    cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd" ||
                    cls == "Windows.UI.Core.CoreWindow")
                    return false;

                if (!GetWindowRect(hwnd, out RECT r)) return false;

                // ⚠ 必须用「窗口所在的那块显示器」的尺寸，
                //   不能用 VirtualScreen（多屏时是所有屏的总和）。
                //
                //   之前的 bug：单屏机器上 VirtualScreen 恰好等于屏幕尺寸，
                //   而普通最大化的浏览器窗口（1294×829）如果屏幕就是 1294×829，
                //   就会被判成 100% 覆盖 → 误判为全屏 → 程序只留托盘打不开。
                var mon = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
                if (mon == IntPtr.Zero) return false;

                var mi = new MONITORINFO
                {
                    cbSize = System.Runtime.InteropServices.Marshal.SizeOf<MONITORINFO>()
                };
                if (!GetMonitorInfo(mon, ref mi)) return false;

                int mw = mi.rcMonitor.Right - mi.rcMonitor.Left;
                int mh = mi.rcMonitor.Bottom - mi.rcMonitor.Top;

                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;

                // 要求「几乎完全覆盖显示器」并且「贴在左上角」。
                // 98% 比 95% 更严：普通最大化窗口会被任务栏占掉一部分，
                // 真正全屏的应用才是 100%。
                bool covers = w >= mw * 0.98 && h >= mh * 0.98;

                // 还要排除「窗口小于显示器但正好等于虚拟屏幕」的情况
                bool alignedToMonitor = r.Left <= mi.rcMonitor.Left + 2 &&
                                        r.Top <= mi.rcMonitor.Top + 2;

                return covers && alignedToMonitor;
            }
            catch { return false; }
        }
    }
}

using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiveHelper.Core;
using LiveHelper.PluginApi;

namespace CoreTest
{
    internal static class Program
    {
        private const string TestRoot = @"C:\Users\Administrator\Desktop\sdk\_testdata";

        private static async Task<int> Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            AppPaths.RootOverride = TestRoot;
            AppPaths.EnsureCreated();

            string cmd = args.Length > 0 ? args[0].ToLowerInvariant() : "all";
            string room = args.Length > 1 ? args[1] : "5050";

            // seed 命令不需要初始化日志
            if (cmd == "seed")
            {
                if (args.Length < 3) { Console.WriteLine("用法: CoreTest seed <SESSDATA> <bili_jct>"); return 1; }
                AppPaths.EnsureCreated();
                new LoginService().Save(new LoginService.SavedLogin { SessData = args[1], BiliJct = args[2] });
                Console.WriteLine("已写入: " + AppPaths.CookieFile);
                return 0;
            }

            var config = new ConfigService();
            config.Load();

            Log.Init(AppPaths.Root, ParseLevel(config.Current.LogLevel), config.Current.LogKeepDays);
            Console.WriteLine($"数据目录: {AppPaths.Root}");
            Console.WriteLine($"配置: 房间={config.Current.RoomId} 主题={config.Current.Theme}");
            Console.WriteLine(new string('-', 64));

            using var session = new LiveSession(config);

            bool restored = await session.TryRestoreLoginAsync();
            Console.WriteLine(restored
                ? $"登录: {session.UserName} (uid={session.Uid})"
                : "无有效登录态");

            try
            {
                switch (cmd)
                {
                    case "area": await TestArea(session); break;
                    case "stream": await TestStream(session, room); break;
                    case "viewers": await TestViewers(session, room); break;
                    case "session": await TestSession(session, room); break;
                    default: await TestAll(session, room); break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("异常: " + ex);
                return 2;
            }

            Console.WriteLine($"\n日志: {Log.LogDirectory}");
            return 0;
        }

        private static LogLevel ParseLevel(string s) => s?.ToLowerInvariant() switch
        {
            "trace" => LogLevel.Trace,
            "debug" => LogLevel.Debug,
            "warn" => LogLevel.Warn,
            "error" => LogLevel.Error,
            _ => LogLevel.Info
        };

        private static async Task TestArea(LiveSession s)
        {
            Console.WriteLine("\n【分区列表】");
            var areas = await s.Stream.GetAreasAsync();
            Console.WriteLine($"共 {areas.Count} 个子分区");
            int n = 0;
            foreach (var a in areas)
            {
                if (!a.ParentName.Contains("单机")) continue;
                Console.WriteLine($"  [{a.ParentName}] {a.Name} (id={a.Id})");
                if (++n >= 8) break;
            }
        }

        private static async Task TestStream(LiveSession s, string room)
        {
            Console.WriteLine("\n【推流码】");
            var (realRoom, anchorUid) = await s.Api.GetRealRoomAsync(room);
            Console.WriteLine($"房间 {room} → {realRoom}, 主播 {anchorUid}");
            var key = await s.Stream.GetStreamKeyAsync(realRoom);
            Console.WriteLine(key.Success
                ? $"  地址: {key.Address}\n  推流码: ****"
                : $"  失败: {key.Message}");
        }

        private static async Task TestViewers(LiveSession s, string room)
        {
            Console.WriteLine("\n【在线观众】");
            var (realRoom, _) = await s.Api.GetRealRoomAsync(room);
            var snap = await s.Viewers.FetchAsync(realRoom);
            Console.WriteLine($"在线 {snap.OnlineNum} 人，列出 {snap.Viewers.Count} 位：");
            for (int i = 0; i < Math.Min(5, snap.Viewers.Count); i++)
            {
                var v = snap.Viewers[i];
                string medal = string.IsNullOrEmpty(v.MedalName) ? "" : $"[{v.MedalName} {v.MedalLevel}]";
                Console.WriteLine($"  {i + 1}. {v.Name,-16} {medal,-16} 贡献 {v.Score}");
            }
        }

        private static async Task TestSession(LiveSession s, string room)
        {
            Console.WriteLine("\n【完整会话 + 插件】");

            s.LoadPlugins();
            Console.WriteLine($"插件数: {s.Plugins.Plugins.Count}");
            foreach (var p in s.Plugins.Plugins)
                Console.WriteLine($"  - {p.DisplayName} v{p.Manifest?.Version} " +
                                  $"{(p.Instance != null ? "✓" : "✗ " + p.Error)}");

            int dm = 0, gift = 0, enter = 0, guard = 0, sc = 0;
            s.DanmakuReceived += _ => dm++;
            s.GiftReceived += _ => gift++;
            s.EnterReceived += _ => enter++;
            s.GuardReceived += _ => guard++;
            s.SuperChatReceived += _ => sc++;

            s.ConnectionChanged += (ok, msg) => Console.WriteLine($"[连接] {(ok ? "✓" : "✗")} {msg}");

            await s.ConnectAsync(room);

            Console.WriteLine("\n运行 20 秒...\n" + new string('-', 64));
            await Task.Delay(20_000);
            Console.WriteLine(new string('-', 64));
            Console.WriteLine($"统计: 弹幕={dm} 礼物={gift} 进房={enter} 上舰={guard} SC={sc}");

            s.Disconnect();
        }

        private static async Task TestAll(LiveSession s, string room)
        {
            await TestArea(s);
            await TestStream(s, room);
            await TestViewers(s, room);
            await TestSession(s, room);
        }
    }
}

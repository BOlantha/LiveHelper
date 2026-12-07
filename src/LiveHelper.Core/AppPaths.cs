using System;
using System.IO;

namespace LiveHelper.Core
{
    /// <summary>
    /// 应用路径管理。
    /// 所有数据都在 %LOCALAPPDATA%\LiveHelper\ 下，程序本身可以放任何位置。
    /// </summary>
    public static class AppPaths
    {
        public const string AppName = "LiveHelper";

        /// <summary>
        /// 可选的根目录覆盖。设为 null 时用 %LOCALAPPDATA%\LiveHelper。
        /// 测试或绿色版可以用它改到别处。
        /// </summary>
        public static string RootOverride { get; set; }

        /// <summary>%LOCALAPPDATA%\LiveHelper</summary>
        public static string Root { get; private set; }

        public static string ConfigFile => Path.Combine(Root, "config.json");
        public static string CookieFile => Path.Combine(Root, "cookie.dat");
        public static string AreaCacheFile => Path.Combine(Root, "areas.json");
        public static string PluginsDir => Path.Combine(Root, "plugins");
        public static string LogsDir => Path.Combine(Root, "logs");
        public static string CacheDir => Path.Combine(Root, "cache");

        /// <summary>首次启动时创建目录结构。可重复调用。</summary>
        public static void EnsureCreated()
        {
            if (Root != null) return;   // 已初始化

            Root = !string.IsNullOrEmpty(RootOverride)
                ? RootOverride
                : Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    AppName);

            // 如果用户目录不可写（权限受限/便携使用），退回程序目录
            try
            {
                Directory.CreateDirectory(Root);
                var probe = Path.Combine(Root, ".write_probe");
                File.WriteAllText(probe, "x");
                File.Delete(probe);
            }
            catch
            {
                string exeDir = AppContext.BaseDirectory;
                string fallback = Path.Combine(exeDir, AppName + "Data");
                try
                {
                    Directory.CreateDirectory(fallback);
                    Root = fallback;
                }
                catch { /* 实在不行就用原路径，让后续操作报错 */ }
            }

            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(PluginsDir);
            Directory.CreateDirectory(LogsDir);
            Directory.CreateDirectory(CacheDir);

            // 插件目录里放一个说明，方便用户知道怎么装插件
            var readme = Path.Combine(PluginsDir, "readme.txt");
            if (!File.Exists(readme))
            {
                File.WriteAllText(readme,
                    "把插件文件夹放到这里即可。\r\n" +
                    "每个插件是一个子文件夹，里面包含 xxx.dll 和 plugin.json。\r\n" +
                    "程序启动时会自动扫描加载。\r\n",
                    System.Text.Encoding.UTF8);
            }
        }

        /// <summary>某个插件自己的数据目录</summary>
        public static string PluginDataDir(string pluginId)
        {
            var dir = Path.Combine(PluginsDir, pluginId);
            Directory.CreateDirectory(dir);
            return dir;
        }
    }
}

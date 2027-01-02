using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LiveHelper.Core
{
    /// <summary>
    /// 主程序配置。存在 %LOCALAPPDATA%\LiveHelper\config.json
    /// </summary>
    public sealed class AppConfig
    {
        /// <summary>房间号（可以是短号）</summary>
        public string RoomId { get; set; } = "";

        /// <summary>
        /// 控制台模式：只连直播间看弹幕，不提供开播/下播。
        ///
        /// 用途：主推流机在另一台电脑上开播时，这台只用来读弹幕、看数据。
        /// 开着它的时候，「推流码」页的开播按钮会被禁用，
        /// 避免误操作把正在进行的直播搞断。
        /// </summary>
        public bool ConsoleMode { get; set; }

        /// <summary>主题：system / light / dark</summary>
        public string Theme { get; set; } = "system";

        /// <summary>开机自启</summary>
        public bool AutoStart { get; set; }

        /// <summary>最小化到托盘</summary>
        public bool MinimizeToTray { get; set; } = true;

        /// <summary>
        /// 启动时只驻留托盘，不显示主窗口。
        /// true  = 后台静默运行（开机自启推荐）
        /// false = 显示窗口（默认）
        /// </summary>
        public bool StartInTray { get; set; }

        /// <summary>
        /// 焦点诊断：记录主窗口每次被激活的时间和调用栈。
        ///
        /// 用来查「主窗口莫名抢焦点」。默认关闭 ——
        /// 只记录激活事件，平时不产生任何开销和日志。
        /// 在 config.json 里设 true 后重启生效，问题复现后看日志里的 [焦点] 行。
        /// </summary>
        public bool DiagnoseFocus { get; set; }

        /// <summary>
        /// 用户是否已阅读并同意免责声明（DISCLAIMER.md）。
        ///
        /// 首次启动时弹窗确认，点了「同意并继续」才置 true。
        /// 为 false 时不允许使用程序 —— 这不是形式主义，
        /// 而是让用户真的知道自己在用什么、承担什么风险。
        /// </summary>
        public bool DisclaimerAccepted { get; set; }

        /// <summary>同意时的程序版本（换了大版本可以要求重新确认）</summary>
        public string DisclaimerVersion { get; set; } = "";

        /// <summary>
        /// 启动时是否「不抢前台焦点」。
        ///
        /// ⚠ 默认必须为 false（正常激活）。
        ///
        ///   之前默认 true，导致窗口显示出来但没有焦点 ——
        ///   从任务栏点它会先缩回去（系统认为你在切到非活动窗口）。
        ///
        ///   「不抢前台」只在检测到全屏应用时由程序自动处理，
        ///   不需要用户开这个开关。
        /// </summary>
        public bool NoFocusOnStartup { get; set; } = false;

        /// <summary>日志级别：Trace/Debug/Info/Warn/Error</summary>
        public string LogLevel { get; set; } = "Info";

        /// <summary>日志保留天数</summary>
        public int LogKeepDays { get; set; } = 7;

        /// <summary>弹幕列表最多保留条数</summary>
        public int MaxDanmakuLines { get; set; } = 2000;

        /// <summary>在线观众刷新间隔（秒）</summary>
        public int ViewerRefreshSeconds { get; set; } = 5;

        /// <summary>全屏时暂停在线观众刷新</summary>
        public bool PauseViewersOnFullscreen { get; set; } = true;

        /// <summary>开播时自动同步开始/停止 OBS 本地录制</summary>
        public bool AutoRecordWithStream { get; set; } = false;

        /// <summary>收到违规/全屏遮罩告警时自动切换的 OBS 安全场景名（留空不自动切换）</summary>
        public string ViolationSafeScene { get; set; } = "";

        /// <summary>开播时自动切换的 OBS 场景名（留空不切换）</summary>
        public string LiveStartScene { get; set; } = "";

        /// <summary>下播时自动切换的 OBS 场景名（留空不切换）</summary>
        public string LiveEndScene { get; set; } = "";

        /// <summary>启用全局快捷键（Ctrl+Alt+S 切安全场景 / Ctrl+Alt+M 清空朗读 / Ctrl+Alt+H 打高能点）</summary>
        public bool EnableGlobalHotkeys { get; set; } = true;

        /// <summary>主窗口弹幕快捷短语胶囊列表</summary>
        public List<string> QuickPhrases { get; set; } = new()
        {
            "欢迎新来的小伙伴～",
            "喜欢可以点个关注",
            "马上开下一把",
            "稍等切一下画面"
        };

        /// <summary>开播信息快捷预设（分区 + 标题 + 封面路径）</summary>
        public List<StreamPreset> StreamPresets { get; set; } = new();

        public sealed class StreamPreset
        {
            public string Name { get; set; } = "";
            public int AreaId { get; set; }
            public string AreaDisplay { get; set; } = "";
            public string Title { get; set; } = "";
            public string CoverPath { get; set; } = "";
        }

        /// <summary>
        /// 被停用的插件 id 列表。
        ///
        /// 只存「停用的」而不是「启用的」：
        /// 新装的插件默认就是启用，存启用列表的话每次都得往里加，
        /// 忘了加就会被误当成停用。
        /// </summary>
        public List<string> DisabledPlugins { get; set; } = new List<string>();

        /// <summary>缓存的登录用户名（仅显示用）</summary>
        public string LastUserName { get; set; } = "";

        /// <summary>上次使用的分区 id</summary>
        public int LastAreaId { get; set; }

        /// <summary>上次使用的标题</summary>
        public string LastTitle { get; set; } = "";

        [JsonIgnore]
        public string FilePath { get; set; }
    }

    /// <summary>
    /// 配置读写。失败不抛异常，返回默认值。
    /// </summary>
    public sealed class ConfigService
    {
        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        public AppConfig Current { get; private set; } = new AppConfig();

        public void Load(string path = null)
        {
            path ??= AppPaths.ConfigFile;
            try
            {
                if (!File.Exists(path))
                {
                    Current = new AppConfig { FilePath = path };
                    Save();
                    Log.Info("Config", "未发现配置，已创建默认配置");
                    return;
                }

                string json = File.ReadAllText(path, System.Text.Encoding.UTF8);
                Current = JsonSerializer.Deserialize<AppConfig>(json, Options) ?? new AppConfig();
                Current.FilePath = path;
                Log.Info("Config", $"配置已加载: {path}");
            }
            catch (Exception ex)
            {
                Log.Error("Config", "读取配置失败，使用默认值", ex);
                Current = new AppConfig { FilePath = path };
            }
        }

        public void Save()
        {
            try
            {
                string path = Current.FilePath ?? AppPaths.ConfigFile;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, JsonSerializer.Serialize(Current, Options),
                    System.Text.Encoding.UTF8);
                Log.Debug("Config", "配置已保存");
            }
            catch (Exception ex)
            {
                Log.Error("Config", "保存配置失败", ex);
            }
        }
    }
}

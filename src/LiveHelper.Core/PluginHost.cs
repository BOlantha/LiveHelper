using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using LiveHelper.PluginApi;

namespace LiveHelper.Core
{
    /// <summary>plugin.json 的结构</summary>
    public sealed class PluginManifest
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Version { get; set; } = "";
        public string Author { get; set; } = "";
        public string Description { get; set; } = "";
        /// <summary>实现 IPlugin 的完整类名。留空则自动查找</summary>
        public string Entry { get; set; } = "";
        public string ApiVersion { get; set; } = "1.0";
    }

    /// <summary>已加载的插件</summary>
    public sealed class LoadedPlugin
    {
        public PluginManifest Manifest { get; set; }
        public IPlugin Instance { get; set; }
        public string Directory { get; set; }
        public bool Enabled { get; set; } = true;
        public string Error { get; set; } = "";

        public string DisplayName =>
            !string.IsNullOrEmpty(Manifest?.Name) ? Manifest.Name
            : Instance?.Name ?? Path.GetFileName(Directory);
    }

    /// <summary>
    /// 插件宿主：扫描 plugins/ 目录，加载每个插件。
    ///
    /// 关键设计：
    ///  - 一个插件 = 一个文件夹（或单个 dll）
    ///  - 插件只依赖 LiveHelper.PluginApi，宿主把 PluginApi 解析到自己的版本
    ///  - 任何插件失败都不影响其他插件和主程序
    /// </summary>
    public sealed class PluginHost
    {
        public const string CurrentApiVersion = "1.0";

        private readonly List<LoadedPlugin> _plugins = new List<LoadedPlugin>();
        private readonly List<PluginLoadContext> _contexts = new List<PluginLoadContext>();
        private readonly Func<string, IPluginContext> _contextFactory;

        /// <summary>插件 id → 上下文，用于运行时启用/停用</summary>
        private readonly Dictionary<string, IPluginContext> _ctxById = new();

        public IReadOnlyList<LoadedPlugin> Plugins => _plugins;

        /// <summary>
        /// 启用或停用插件。
        ///
        /// 停用 = 让插件不再接收弹幕/礼物等事件，它的窗口会被关掉，
        /// 「打开」「设置」按钮变灰。但插件本体、配置、数据全部保留，
        /// 重新勾上就立刻恢复工作 —— 不是删除，也不是隔离。
        ///
        /// 状态会写进 config.json，重启后保持。
        /// </summary>
        public void SetEnabled(LoadedPlugin plugin, bool enabled)
        {
            if (plugin?.Instance == null) return;

            try
            {
                string id = PluginKeyOf(plugin);
                plugin.Enabled = enabled;

                if (_ctxById.TryGetValue(id, out var ctx) && ctx is PluginContext pc)
                {
                    pc.IsPaused = !enabled;
                }

                SaveEnabledState(id, enabled);

                Log.Info("Plugin", $"{plugin.DisplayName} 已{(enabled ? "启用" : "停用")}");
            }
            catch (Exception ex)
            {
                Log.Warn("Plugin", "切换插件启用状态失败: " + ex.Message);
            }
        }

        /// <summary>
        /// 插件的稳定标识（停用状态就是按它存的）。
        ///
        /// ⚠ 优先用 manifest 的 id，退化才用目录名，并且统一转小写。
        ///   之前直接取 Manifest.Id ?? 目录名，结果 Stats 插件拿到的是目录名 "Stats"，
        ///   和 config.json 里存的 "stats" 大小写不匹配 → 恢复状态永远失败。
        /// </summary>
        private static string PluginKeyOf(LoadedPlugin plugin)
        {
            string id = plugin?.Manifest?.Id;
            if (string.IsNullOrWhiteSpace(id))
                id = Path.GetFileName(plugin?.Directory ?? "");
            return (id ?? "").Trim().ToLowerInvariant();
        }

        /// <summary>把启用状态写进配置并落盘</summary>
        private void SaveEnabledState(string id, bool enabled)
        {
            try
            {
                if (string.IsNullOrEmpty(id)) return;

                var cfg = ConfigService?.Current;
                if (cfg == null) return;

                cfg.DisabledPlugins ??= new System.Collections.Generic.List<string>();
                bool listed = cfg.DisabledPlugins.Contains(id);

                if (enabled)
                {
                    if (listed) cfg.DisabledPlugins.Remove(id);
                }
                else
                {
                    if (!listed) cfg.DisabledPlugins.Add(id);
                }

                ConfigService.Save();
            }
            catch (Exception ex)
            {
                Log.Warn("Plugin", "保存插件启用状态失败: " + ex.Message);
            }
        }

        /// <summary>按上次保存的状态恢复（加载完插件后调用）</summary>
        public void RestoreEnabledStates()
        {
            try
            {
                var cfg = ConfigService?.Current;
                if (cfg?.DisabledPlugins == null || cfg.DisabledPlugins.Count == 0) return;

                foreach (var p in Plugins)
                {
                    if (p?.Instance == null) continue;

                    string id = PluginKeyOf(p);
                    if (string.IsNullOrEmpty(id)) continue;

                    if (!cfg.DisabledPlugins.Contains(id)) continue;

                    p.Enabled = false;
                    if (_ctxById.TryGetValue(id, out var ctx) && ctx is PluginContext pc)
                        pc.IsPaused = true;

                    Log.Info("Plugin", $"{p.DisplayName} 按上次保存的状态保持停用");
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Plugin", "恢复插件启用状态失败: " + ex.Message);
            }
        }

        /// <summary>插件当前是否启用</summary>
        public bool IsEnabled(LoadedPlugin plugin) => plugin?.Enabled == true;

        public PluginHost(Func<string, IPluginContext> contextFactory)
        {
            _contextFactory = contextFactory;
        }

        /// <summary>
        /// 配置服务（用来持久化插件启用状态）。
        /// 由 LiveSession 在构造后注入 —— 没有它也能跑，只是状态不落盘。
        /// </summary>
        public ConfigService ConfigService { get; set; }

        /// <summary>扫描并加载所有插件</summary>
        public void LoadAll(string pluginsRoot = null)
        {
            pluginsRoot ??= AppPaths.PluginsDir;
            _plugins.Clear();
            _contexts.Clear();

            if (!Directory.Exists(pluginsRoot))
            {
                Log.Warn("Plugin", $"插件目录不存在: {pluginsRoot}");
                return;
            }

            // 1) 子文件夹形式：plugins/<插件名>/*.dll + plugin.json
            foreach (var dir in Directory.GetDirectories(pluginsRoot))
            {
                try { LoadFromDirectory(dir); }
                catch (Exception ex) { Log.Error("Plugin", $"加载目录失败: {dir}", ex); }
            }

            // 2) 单文件形式：plugins/*.dll
            foreach (var dll in Directory.GetFiles(pluginsRoot, "*.dll"))
            {
                try { LoadFromFile(dll, Path.GetDirectoryName(dll)); }
                catch (Exception ex) { Log.Error("Plugin", $"加载文件失败: {dll}", ex); }
            }

            Log.Info("Plugin", $"插件加载完成: {_plugins.Count(p => p.Instance != null)} 个可用，" +
                               $"{_plugins.Count(p => p.Instance == null)} 个失败");
        }

        private void LoadFromDirectory(string dir)
        {
            var manifestPath = Path.Combine(dir, "plugin.json");
            PluginManifest manifest = null;

            if (File.Exists(manifestPath))
            {
                try
                {
                    manifest = JsonSerializer.Deserialize<PluginManifest>(
                        File.ReadAllText(manifestPath, System.Text.Encoding.UTF8));
                }
                catch (Exception ex)
                {
                    Log.Warn("Plugin", $"plugin.json 解析失败: {manifestPath} - {ex.Message}");
                }
            }

            // 主 dll：优先选和目录名同名的，否则取第一个
            var dlls = Directory.GetFiles(dir, "*.dll");
            if (dlls.Length == 0)
            {
                Log.Warn("Plugin", $"目录里没有 dll: {dir}");
                return;
            }

            string dirName = Path.GetFileName(dir);
            string dllPath = dlls.FirstOrDefault(d =>
                                  Path.GetFileNameWithoutExtension(d)
                                      .Equals(dirName, StringComparison.OrdinalIgnoreCase))
                              ?? dlls[0];

            LoadFromFile(dllPath, dir, manifest);
        }

        private void LoadFromFile(string dllPath, string pluginDir, PluginManifest manifest = null)
        {
            var loaded = new LoadedPlugin
            {
                Directory = pluginDir,
                Manifest = manifest ?? new PluginManifest { Id = Path.GetFileNameWithoutExtension(dllPath) }
            };

            try
            {
                // 版本检查
                if (manifest != null && !string.IsNullOrEmpty(manifest.ApiVersion) &&
                    manifest.ApiVersion != CurrentApiVersion)
                {
                    loaded.Error = $"apiVersion 不匹配（需要 {CurrentApiVersion}，实际 {manifest.ApiVersion}）";
                    Log.Warn("Plugin", $"{loaded.Manifest.Id}: {loaded.Error}");
                    _plugins.Add(loaded);
                    return;
                }

                var alc = new PluginLoadContext(dllPath, pluginDir);
                _contexts.Add(alc);

                Assembly asm = alc.LoadFromAssemblyPath(Path.GetFullPath(dllPath));

                // 找 IPlugin 实现
                Type entryType = null;
                if (!string.IsNullOrEmpty(manifest?.Entry))
                    entryType = asm.GetType(manifest.Entry);

                entryType ??= asm.GetTypes().FirstOrDefault(t =>
                    typeof(IPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface);

                if (entryType == null)
                {
                    loaded.Error = "未找到 IPlugin 实现类";
                    Log.Warn("Plugin", $"{loaded.Manifest.Id}: {loaded.Error}");
                    _plugins.Add(loaded);
                    return;
                }

                var instance = (IPlugin)Activator.CreateInstance(entryType);
                loaded.Instance = instance;

                // 补全 manifest 信息
                if (string.IsNullOrEmpty(loaded.Manifest.Name)) loaded.Manifest.Name = instance.Name;
                if (string.IsNullOrEmpty(loaded.Manifest.Version)) loaded.Manifest.Version = instance.Version;
                if (string.IsNullOrEmpty(loaded.Manifest.Id))
                    loaded.Manifest.Id = Path.GetFileNameWithoutExtension(dllPath);

                Log.Info("Plugin", $"已加载: {loaded.DisplayName} v{loaded.Manifest.Version}");
            }
            catch (Exception ex)
            {
                loaded.Error = ex.Message;
                Log.Error("Plugin", $"加载失败: {dllPath}", ex);
            }

            _plugins.Add(loaded);
        }

        /// <summary>调用所有插件的 OnLoad</summary>
        public void InitializeAll()
        {
            foreach (var p in _plugins)
            {
                if (p.Instance == null || !p.Enabled) continue;

                try
                {
                    string id = p.Manifest.Id ?? Path.GetFileName(p.Directory);
                    var ctx = _contextFactory(id);
                    _ctxById[id] = ctx;                 // 记下来，供启停切换
                    p.Instance.OnLoad(ctx);
                    Log.Info("Plugin", $"{p.DisplayName} 已初始化");
                }
                catch (Exception ex)
                {
                    p.Error = ex.Message;
                    p.Enabled = false;
                    Log.Error("Plugin", $"{p.DisplayName} 初始化失败，已禁用", ex);
                }
            }
        }

        /// <summary>调用所有插件的 OnUnload</summary>
        public void UnloadAll()
        {
            foreach (var p in _plugins)
            {
                if (p.Instance == null) continue;
                try { p.Instance.OnUnload(); }
                catch (Exception ex) { Log.Error("Plugin", $"{p.DisplayName} 清理失败", ex); }
            }
            // onUnload 里插件只退订自己的事件；PluginContext 在 LiveSession 上
            // 的转发 lambda 也必须解绑，否则重扫后旧上下文会一直转发事件。
            foreach (var ctx in _ctxById.Values)
            {
                try { (ctx as PluginContext)?.Detach(); }
                catch (Exception ex) { Log.Ignore("Plugin", "解绑插件上下文失败", ex); }
            }
            _plugins.Clear();
            _ctxById.Clear();
            _contexts.Clear();
        }
    }

    /// <summary>
    /// 每个插件独立的 AssemblyLoadContext。
    /// 关键：把 LiveHelper.PluginApi 解析到宿主已加载的那一份，
    ///       否则插件里的 IPlugin 和宿主的 IPlugin 会是两个不同的类型。
    /// </summary>
    internal sealed class PluginLoadContext : AssemblyLoadContext
    {
        private readonly string _dllPath;
        private readonly string _pluginDir;
        private static Assembly _speechAsm;

        public PluginLoadContext(string dllPath, string pluginDir)
            : base($"Plugin:{Path.GetFileNameWithoutExtension(dllPath)}", isCollectible: false)
        {
            _dllPath = dllPath;
            _pluginDir = pluginDir;
        }

        protected override Assembly Load(AssemblyName name)
        {
            // 1) 契约程序集必须用宿主的那一份，否则 IPlugin 会是两个不同类型
            if (name.Name == "LiveHelper.PluginApi")
                return null;

            // System.Speech 必须由宿主目录加载，且只加载一次
            if (name.Name == "System.Speech")
            {
                if (_speechAsm != null) return _speechAsm;

                var p = Path.Combine(AppContext.BaseDirectory, "System.Speech.dll");
                if (!File.Exists(p))
                    p = Path.Combine(_pluginDir, "System.Speech.dll");

                if (File.Exists(p))
                {
                    _speechAsm = LoadFromAssemblyPath(Path.GetFullPath(p));
                    return _speechAsm;
                }

                return null;
            }

            // 2) 插件自己目录里的依赖优先
            var local = Path.Combine(_pluginDir, name.Name + ".dll");
            if (File.Exists(local))
                return LoadFromAssemblyPath(Path.GetFullPath(local));

            // 4) 宿主目录（AppDomain 基础目录）里找 —— 关键是这里
            try
            {
                var baseDir = AppContext.BaseDirectory;
                var inHost = Path.Combine(baseDir, name.Name + ".dll");
                if (File.Exists(inHost))
                    return LoadFromAssemblyPath(Path.GetFullPath(inHost));

                // 也试试宿主 Core 的目录
                var coreDir = Path.GetDirectoryName(typeof(PluginHost).Assembly.Location);
                if (!string.IsNullOrEmpty(coreDir))
                {
                    var inCore = Path.Combine(coreDir, name.Name + ".dll");
                    if (File.Exists(inCore))
                        return LoadFromAssemblyPath(Path.GetFullPath(inCore));
                }
            }
            catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }

            // 5) 回退到默认上下文（框架自带程序集走这里）
            return null;
        }
    }
}

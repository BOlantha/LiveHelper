using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LiveHelper.Core
{
    /// <summary>
    /// 把推流地址和推流码直接写进 OBS 的配置文件。
    ///
    /// 为什么需要：
    ///   推流码是一长串带 &amp; 和 ? 的参数字符串，手动复制极易漏字符。
    ///   而 OBS 的推流设置就存在
    ///     %APPDATA%\obs-studio\basic\profiles\&lt;profile&gt;\service.json
    ///   直接改这个文件最可靠。
    ///
    /// 注意：
    ///   OBS 运行时会缓存配置，改完必须重启 OBS 才生效，
    ///   或者在 OBS 里重新打开一次设置让它重读。
    /// </summary>
    public static class ObsConfigWriter
    {
        /// <summary>OBS 配置根目录（不存在返回 null）</summary>
        public static string GetObsRoot()
        {
            try
            {
                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(roaming)) return null;

                string root = Path.Combine(roaming, "obs-studio", "basic", "profiles");
                return Directory.Exists(root) ? root : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>列出所有 OBS 配置档名字</summary>
        public static List<string> ListProfiles()
        {
            var list = new List<string>();
            string root = GetObsRoot();
            if (root == null) return list;

            try
            {
                foreach (var dir in Directory.GetDirectories(root))
                {
                    // 只认含 service.json 或 basic.ini 的目录
                    if (File.Exists(Path.Combine(dir, "service.json")) ||
                        File.Exists(Path.Combine(dir, "basic.ini")))
                        list.Add(Path.GetFileName(dir));
                }
            }
            catch (Exception ex)
            {
                Log.Warn("Obs", "枚举 OBS 配置档失败: " + ex.Message);
            }
            return list;
        }

        /// <summary>OBS 是否正在运行（运行中改配置需要重启才生效）</summary>
        public static bool IsObsRunning()
        {
            try
            {
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("obs64"))
                    return true;
                foreach (var p in System.Diagnostics.Process.GetProcessesByName("obs32"))
                    return true;
            }
            catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
            return false;
        }

        /// <summary>obs-websocket 的配置目录</summary>
        public static string GetWebSocketConfigPath()
        {
            try
            {
                string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (string.IsNullOrEmpty(roaming)) return null;

                string dir = Path.Combine(roaming, "obs-studio", "plugin_config", "obs-websocket");
                return Directory.Exists(dir) ? Path.Combine(dir, "config.json") : null;
            }
            catch { return null; }
        }

        /// <summary>
        /// 检查 obs-websocket 是否已启用，没启用就打开它。
        ///
        /// 为什么要自动做：OBS 默认不开启 WebSocket 服务端，
        /// 用户得去「工具 → WebSocket 服务器设置」手动勾，
        /// 大部分人到这一步就卡住了。
        ///
        /// 返回 (是否已启用, 给用户看的说明)。
        /// </summary>
        public static (bool Enabled, string Message) EnsureWebSocketEnabled()
        {
            string path = GetWebSocketConfigPath();
            if (path == null || !File.Exists(path))
                return (false, "没找到 obs-websocket 配置（OBS 版本太旧？请手动在「工具 → WebSocket 服务器设置」里启用）");

            try
            {
                string json = File.ReadAllText(path);
                var node = JsonNode.Parse(json) as JsonObject;
                if (node == null)
                    return (false, "obs-websocket 配置格式异常，请手动启用");

                bool enabled = node["server_enabled"]?.GetValue<bool>() ?? false;
                if (enabled)
                    return (true, "obs-websocket 已启用");

                // 顺手记下端口和密码（后面连 OBS 要用）
                node["server_enabled"] = true;

                // 如果配置里没有端口，补一个默认值
                if (node["server_port"] == null)
                    node["server_port"] = 4455;

                File.WriteAllText(path, node.ToJsonString(new JsonSerializerOptions
                {
                    WriteIndented = true
                }));

                Log.Info("Obs", "已自动启用 obs-websocket（server_enabled = true）");

                bool running = IsObsRunning();
                return (true, running
                    ? "已自动启用 OBS 的 WebSocket，但 OBS 正在运行 —— 需要重启 OBS 才生效"
                    : "已自动启用 OBS 的 WebSocket，下次启动 OBS 即可连上");
            }
            catch (Exception ex)
            {
                Log.Warn("Obs", "启用 obs-websocket 失败: " + ex.Message);
                return (false, "自动启用 WebSocket 失败，请手动在「工具 → WebSocket 服务器设置」里勾选启用");
            }
        }

        /// <summary>
        /// 写入推流地址 + 推流码。
        /// profile 为空时自动选第一个。
        /// 返回 (成功, 消息)。
        /// </summary>
        public static (bool Ok, string Message, string ProfileUsed) Write(
            string server, string key, string profile = null)
        {
            if (string.IsNullOrWhiteSpace(server))
                return (false, "推流地址为空", null);
            if (string.IsNullOrWhiteSpace(key))
                return (false, "推流码为空", null);

            string root = GetObsRoot();
            if (root == null)
                return (false, "没有找到 OBS 配置目录（可能没装过 OBS 或没启动过）", null);

            try
            {
                var profiles = ListProfiles();
                if (profiles.Count == 0)
                    return (false, "OBS 里还没有任何配置档", null);

                if (string.IsNullOrEmpty(profile) || !profiles.Contains(profile))
                    profile = profiles[0];

                string dir = Path.Combine(root, profile);
                Directory.CreateDirectory(dir);

                string file = Path.Combine(dir, "service.json");

                // 读出原有内容，保留其它字段，只改 server / key / type
                JsonObject obj = null;
                if (File.Exists(file))
                {
                    try
                    {
                        var text = File.ReadAllText(file);
                        if (!string.IsNullOrWhiteSpace(text))
                            obj = JsonNode.Parse(text) as JsonObject;
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("Obs", "原 service.json 解析失败，将重建: " + ex.Message);
                    }
                }

                obj ??= new JsonObject();

                // OBS 要求自定义推流用 rtmp_custom
                obj["type"] = "rtmp_custom";

                if (obj["settings"] is not JsonObject settings)
                {
                    settings = new JsonObject();
                    obj["settings"] = settings;
                }

                settings["server"] = server.Trim();
                settings["key"] = key.Trim();

                // 这两个字段保持原值，没有就补默认（否则 OBS 可能显示异常）
                if (!settings.ContainsKey("use_auth")) settings["use_auth"] = false;
                if (!settings.ContainsKey("bwtest")) settings["bwtest"] = false;

                var options = new JsonSerializerOptions { WriteIndented = false };
                string json = obj.ToJsonString(options);

                // 先备份，出错能还原
                if (File.Exists(file))
                {
                    try { File.Copy(file, file + ".livehelper.bak", true); } catch (Exception ex) { Log.Ignore("Core", "忽略的异常", ex); }
                }

                File.WriteAllText(file, json);

                Log.Info("Obs", $"已写入 OBS 配置档「{profile}」的推流设置");

                string msg = $"已写入 OBS 配置档「{profile}」";
                if (IsObsRunning())
                    msg += "。OBS 正在运行，需要重启 OBS 才生效";

                return (true, msg, profile);
            }
            catch (Exception ex)
            {
                Log.Error("Obs", "写入 OBS 配置失败", ex);
                return (false, "写入失败: " + ex.Message, null);
            }
        }
    }
}

# LiveHelper

自己可控的 B 站直播助手。

**定位**：一个「获取推流码」的软件，附带回读弹幕能力。念弹幕是插件。

---

## 当前状态

**Core 层已完成并验证通过。**

| 模块 | 状态 | 说明 |
|---|---|---|
| `LiveHelper.PluginApi` | ✅ | 插件契约 |
| `LiveHelper.Core` | ✅ | 服务层 |
| WPF 主程序 | ⬜ 未开始 | |
| 三个插件 | ⬜ 未开始 | |

---

## 项目结构

```
LiveHelper/
├── LiveHelper.sln
├── tools/
│   ├── build.bat          构建
│   └── run-test.bat       跑测试
└── src/
    ├── LiveHelper.PluginApi/     插件契约（插件只引用这个）
    │   ├── IPlugin.cs            IPlugin / IPluginContext / IPlayerService / ILiveWriter
    │   └── Messages.cs           消息类型
    ├── LiveHelper.Core/          服务层
    │   ├── AppPaths.cs           数据目录管理
    │   ├── Log.cs                日志（按天分文件）
    │   ├── ConfigService.cs      配置读写
    │   ├── LoginService.cs       扫码登录 + 凭据持久化
    │   ├── BiliApi.cs            HTTP 封装
    │   ├── DanmakuProtocol.cs    二进制包编解码
    │   ├── ProtoReader.cs        通用 protobuf 解析
    │   ├── MessageParser.cs      JSON → 强类型
    │   ├── DanmakuClient.cs      WebSocket + 重连
    │   ├── StreamService.cs      推流码 / 分区 / 标题 / 封面
    │   ├── ViewerService.cs      在线观众 + 全屏检测
    │   ├── LiveWriter.cs         发弹幕（限速）
    │   ├── AudioPlayer.cs        音频队列播放
    │   ├── PluginHost.cs         插件加载
    │   ├── PluginContext.cs      插件上下文
    │   └── LiveSession.cs        ⭐ 编排层（UI 只跟这个打交道）
    ├── CoreTest/                 集成测试
    └── plugins/
        └── TestPlugin/           测试插件
```

---

## 数据目录

```
%LOCALAPPDATA%\LiveHelper\
├── config.json      主程序配置
├── cookie.dat       登录态（混淆存储）
├── areas.json       分区缓存
├── logs\            日志（保留 7 天）
├── cache\           TTS 音频缓存
└── plugins\         插件
    └── <插件名>\
        ├── xxx.dll
        ├── plugin.json
        └── config.json
```

---

## 构建

```bat
tools\build.bat
```

**必须用 SDK 8.0.100**（8.0.404 的 Workload 解析器有缺陷，会静默失败）。

SDK 在 `..\_setup\dotnet100\`，脚本会自动配好环境变量。

---

## 测试

```bat
tools\run-test.bat area              # 分区列表
tools\run-test.bat viewers 5050      # 在线观众
tools\run-test.bat session 5050      # 完整会话 + 插件
tools\run-test.bat all 5050          # 全测
```

---

## 插件开发

插件只引用 `LiveHelper.PluginApi`，**不要**把 `PluginApi.dll` 一起发布。

```csharp
public sealed class MyPlugin : IPlugin
{
    private IPluginContext _ctx;

    public string Name => "我的插件";
    public string Version => "1.0.0";

    public void OnLoad(IPluginContext context)
    {
        _ctx = context;
        _ctx.DanmakuReceived += (s, m) => _ctx.Log($"{m.UserName}: {m.Text}");
    }

    public void OnUnload() { }
    public object CreateSettingsView() => null;
}
```

`plugin.json`：

```json
{
  "id": "my-plugin",
  "name": "我的插件",
  "version": "1.0.0",
  "entry": "MyPlugin.MyPlugin",
  "apiVersion": "1.0"
}
```

项目文件里引用要加 `<Private>false</Private>`：

```xml
<ProjectReference Include="..\..\LiveHelper.PluginApi\LiveHelper.PluginApi.csproj">
  <Private>false</Private>
</ProjectReference>
```

---

## 关键实现要点（踩过的坑）

| 问题 | 说明 |
|---|---|
| **弹幕认证 `uid`** | 必须是**登录用户自己的 UID**，不是主播 UID，传错会直接断开 |
| **`getDanmuInfo` 已失效** | 返回 `-352`（风控）。改用老的 `room/v1/Danmu/getConf` |
| **`INTERACT_WORD_V2`** | 进房消息已是 V2 格式，用户名在 `data.pb`（base64 protobuf）里。已实现通用解析，无需 `.proto` |
| **分区列表 `id` 是字符串** | `"id": "236"` 不是数字，按数字取会抛异常 |
| **发弹幕 `rnd` 参数** | 必须带秒级时间戳，否则冷却 90 秒（带了是 5 秒） |
| **在线榜分页重叠** | B 站分页会重复返回，必须按 uid 去重 |
| **推流码接口** | 只能查自己的直播间，查别人返回 `-400` |
| **SDK 版本** | 8.0.404 有 Workload 缺陷，用 **8.0.100** |
| **中文路径** | MSBuild 处理含中文的 ProjectReference 会出错，项目放纯英文路径 |

---

## 下一步

1. WPF 主程序（4 个 Tab：登录 / 推流码 / 弹幕 / 设置）
2. 插件① 弹幕朗读（DanmakuTts）
3. 插件② 直播互动（LivePanel）
4. 插件③ 在线观众（Viewers）

详见 `../新项目/架构设计.md`。

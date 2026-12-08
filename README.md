# LiveHelper

自己可控的 B 站直播助手 —— 拿推流码、看弹幕、管观众，插件可扩展。

> ⚠️ **免责声明**
>
> 本项目通过 B 站（bilibili.com）的**私有接口**获取数据，这些接口**未公开、未授权**，
> 随时可能变化或被限制。仅供个人学习和自用，请勿用于商业用途。
>
> 使用本项目的风险由使用者自行承担。作者不对账号异常、数据丢失等承担责任。

---

## 它能做什么

### 核心

- **扫码登录** —— 手机客户端扫一下就登录，凭据本地加密保存
- **推流码** —— 获取 RTMP 地址和推流码，可直接交给 OBS
- **弹幕** —— 实时接收弹幕、礼物、舰长、醒目留言、进房消息
- **在线观众** —— 高能榜排名，含粉丝牌、等级、贡献值
- **房管** —— 右键弹幕即可删除、禁言、解除禁言

### 插件

| 插件 | 作用 |
|---|---|
| 在线观众 | 悬浮面板显示观众列表 |
| 直播互动 | 悬浮弹幕流 + 发送弹幕 |
| 弹幕朗读 | 语音朗读弹幕（可过滤、可调语速） |
| 关键词提醒 | 命中关键词时提示/自动回复 |
| 开播统计 | 记录弹幕量、礼物收入、在线人数曲线 |

插件支持**启用/停用**（状态会保存），面板支持**锁定**防误触。

---

## 运行环境

- Windows 10 / 11
- [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0)（Runtime，不是 SDK）

---

## 从源码构建

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```bash
git clone https://github.com/<你的用户名>/LiveHelper.git
cd LiveHelper

# 方式一：命令行
dotnet build LiveHelper.sln -c Release

# 方式二：双击（Windows）
tools/build.bat
```

产物在 `src/LiveHelper/bin/Release/net8.0-windows/`。

---

## 数据存放位置

```
%LOCALAPPDATA%\LiveHelper\
├── config.json          主配置
├── logs\                日志（按天分文件，默认保留 7 天）
└── plugins\<插件名>\     各插件自己的配置
```

登录凭据保存在 `config.json` 里，**不会上传、不会同步**。

---

## 插件开发

插件只需引用 `LiveHelper.PluginApi`，不依赖主程序。

```csharp
public sealed class MyPlugin : IPlugin
{
    public string Id => "my-plugin";
    public string Name => "我的插件";
    public string Version => "0.1.0";

    private IPluginContext _ctx;

    public void Initialize(IPluginContext ctx)
    {
        _ctx = ctx;
        ctx.DanmakuReceived += m =>
            _ctx.Log($"{m.UserName}: {m.Text}");
    }

    public void OnUnload() { }

    public FrameworkElement CreateMainView() => new TextBlock { Text = "Hello" };
    public FrameworkElement CreateSettingsView() => null;
}
```

编译成 DLL，放进 `%LOCALAPPDATA%\LiveHelper\plugins\你的插件\`，
再放一份 `plugin.json`：

```json
{
  "id": "my-plugin",
  "name": "我的插件",
  "version": "0.1.0",
  "entry": "MyNamespace.MyPlugin"
}
```

详细契约见 [`src/LiveHelper.PluginApi/IPlugin.cs`](src/LiveHelper.PluginApi/IPlugin.cs)。

---

## 项目结构

```
LiveHelper/
├── src/
│   ├── LiveHelper.PluginApi/    插件契约（插件只引用这个）
│   ├── LiveHelper.Core/         服务层（API、协议、配置、日志）
│   ├── LiveHelper/              WPF 主程序
│   └── plugins/                 内置插件
│       ├── Viewers/             在线观众
│       ├── LivePanel/           直播互动
│       ├── DanmakuTts/          弹幕朗读
│       ├── AutoReply/           关键词提醒
│       └── Stats/               开播统计
└── tools/
    ├── build.bat                构建 + 部署
    └── run-test.bat             冒烟测试
```

---

## 技术要点（给想改代码的人）

- **弹幕协议**：16 字节大端头 + body，protover 2 走 zlib、3 走 brotli
- **WBI 签名**：`getDanmuInfo` 等接口需要，密钥从 `nav` 接口的 `wbi_img` 临时换取
- **分层窗口**：面板用 `AllowsTransparency=true`，因此 `WindowChrome` 缩放失效，
  改为自己处理边缘命中（`WM_NCHITTEST` 等价逻辑）
- **鼠标穿透**：空白区用 `WS_EX_TRANSPARENT`，靠轮询光标位置决定何时开关，
  但窗口四周 8px 缩放带必须保持可交互
- **插件隔离**：每个插件一个 `AssemblyLoadContext`，`PluginApi` 解析到宿主版本

更多踩坑记录见 [`RULES.md`](RULES.md)。

---

## 许可证

MIT —— 见 [LICENSE](LICENSE)。

注意：许可证只覆盖**本仓库的代码**，
不构成对 B 站接口、服务条款的任何授权。

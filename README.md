# LiveHelper

一个自己可控的 B 站直播助手 —— 拿推流码、看弹幕、管观众。

---

## ⚠️ 免责声明（请先读完）

**这个项目用的是 B 站的私有接口，不是官方开放 API。**

| 风险 | 说明 |
|---|---|
| **接口可能失效** | B 站随时可能改接口，改了就本程序就废了，作者不一定能及时修 |
| **账号风险** | 高频操作理论上可能触发风控。程序内做了限速，但**不能保证 100% 安全** |
| **无任何担保** | 出了任何问题（账号异常、直播事故、数据丢失）**作者不承担责任** |
| **不是官方产品** | 和哔哩哔哩官方无任何关系，请勿向 B 站客服反馈本程序的 bug |
| **仅供个人自用** | 请勿用于商业用途、请勿大规模分发、请勿二次售卖 |

**如果你不能接受以上任何一条，请不要使用。**

---

## 这个程序解决什么问题

想在自己电脑上开播，通常会遇到两个麻烦：

1. **拿推流码太麻烦** —— 每次都要去 B 站后台点开播、复制一串带 `&` 和 `?` 的地址、粘进 OBS，手一抖就漏字符
2. **看弹幕不方便** —— B 站直播姬占资源，网页弹幕只能开在浏览器里，打游戏时看不到

LiveHelper 做的是：

- 点一下「开播」→ 自动拿推流码 → 自动填进 OBS → 自动开始推流
- 常驻托盘，随时看弹幕、在线观众、礼物、舰长
- 支持右键禁言、删弹幕（房管操作）

**它自己不推流** —— 推流始终是 OBS 在做，LiveHelper 只负责「指挥」。

---

## 主要功能

### 开播

| 功能 | 说明 |
|---|---|
| 扫码登录 | 手机 B 站客户端扫一下就行，凭据本地保存 |
| 一键开播 | 点一下自动完成：申请推流码 → 写进 OBS → 开始推流 |
| 自动配置 OBS | 检测到 OBS 没开 WebSocket 会自动帮你打开（需重启 OBS 生效） |
| 自动写推流码 | OBS 连不上时，退而求其次：直接把推流码写进 OBS 配置文件 |
| 推流监控 | 显示时长、码率、丢帧，断线自动重试 |

### 弹幕

- 实时接收弹幕、礼物、舰长、醒目留言、进房消息
- 按类型过滤、关键词搜索
- 导出为文本
- **超管警告 / 直播间封禁会有系统通知 + 提示音**（不弹窗打扰）
- 被封禁时**自动停止 OBS 推流**（继续推是白费电）

### 在线观众

- 显示高能榜（发过弹幕、投过心、送过礼的人）
- 含粉丝牌、等级、贡献值、头像
- **注意**：纯围观的观众 B 站不提供名单，这里看不到

### 房管

右键任意一条弹幕：
- 删除这条弹幕
- 禁言 1 小时 / 24 小时 / 永久
- 解除禁言

需要你有房管权限。

### 插件

| 插件 | 作用 |
|---|---|
| 在线观众 | 悬浮小窗显示观众列表 |
| 直播互动 | 悬浮弹幕流 + 发送弹幕 |
| 弹幕朗读 | 语音朗读弹幕（可过滤、可调语速） |
| 关键词提醒 | 命中关键词时提示或自动回复 |
| 开播统计 | 记录弹幕量、礼物收入、在线人数；下播后生成小结 |

插件可以勾选启用/停用（状态会保存），面板支持锁定防误触。

---

## 怎么用

### 一、安装

**方式 A：安装包（推荐）**

1. 下载 `LiveHelper-x.x.x-setup.exe`（约 59MB，**已内置 .NET 8 运行时**）
2. 双击运行
3. 一路下一步

系统要求：**Windows 10 / 11 (64 位)**

> 安装包自带 .NET 8 桌面运行时。如果你的电脑已经装了，会自动跳过这一步；
> 没装的话会在安装过程中静默装好，**不用你自己去下载**。

**方式 B：免安装版**

解压 `LiveHelper-x.x.x-portable.zip` 到任意目录，双击 `LiveHelper.exe` 即可。

> ⚠️ 免安装版**不含运行时**，需要你自己先装
> [.NET 8 桌面运行时](https://dotnet.microsoft.com/download/dotnet/8.0/runtime)。

### 二、登录

1. 打开程序 → 「登录」页
2. 手机 B 站客户端扫二维码
3. 登录成功后会自动读取你的直播间号

### 三、开播

**前提：先打开 OBS**

1. 切到「推流码」页
2. 检查「直播间」号对不对（会自动填）
3. 填标题、选分区、可选传封面
4. 点 **「开播」**

程序会自动：
- 向 B 站申请推流码
- 检查 OBS 的 WebSocket（没开就帮你开）
- 把推流码写进 OBS
- 让 OBS 开始推流

**如果提示「需要重启 OBS」**：因为 OBS 已经在运行了，改配置不会立即生效。关掉 OBS 重新打开，再点一次开播。

**如果 OBS 就是连不上**：程序会把推流码写进 OBS 配置文件，你打开 OBS 手动点「开始推流」即可 —— 不用手动复制那串参数。

### 四、看弹幕

切到「弹幕」页，填房间号（默认是你自己的直播间，也可以填别人的）→ 点「连接」。

推流中会在页面顶部显示一条推流状态（时长、码率、丢帧）。

### 五、插件

「插件」页 → 勾选启用 → 点「打开」打开悬浮窗。

悬浮窗可以：
- 拖动到任意位置（位置会记住）
- 点 🔓 锁定（防止游戏中误触，锁定时 X 按钮会禁用）
- 点 ⚙ 打开该插件的设置

### 六、关闭

点窗口右上角 X → **程序最小化到系统托盘继续运行**（不会退出）。

要真正退出：右键托盘图标 → 「退出」。

---

## 数据存放在哪

```
%LOCALAPPDATA%\LiveHelper\
├── config.json          你的配置（含登录凭据）
├── logs\                日志（按天分文件，默认保留 7 天）
└── plugins\<插件名>\     各插件自己的配置
```

**卸载程序默认不会删这些**，会问你要不要一起删。

登录凭据只存在本地，**不会上传任何服务器**。

---

## 常见问题

**Q：点开播提示「OBS 没有连接」**

OBS 没开，或者 WebSocket 没启用。程序会自动尝试启用，但**需要重启 OBS 才生效**。

**Q：提示「推流码已写入 OBS，重启后生效」**

说明 OBS 正在运行。关掉 OBS 重新打开，推流码就在里面了，直接点「开始推流」。

**Q：在线观众列表是空的**

那是「高能榜」，只显示发过弹幕、投过心、送过礼的人。纯围观的看不到 —— B 站不提供。

**Q：弹幕连不上**

先确认网络正常。B 站接口偶尔会抽风，过会儿再试。

**Q：程序占多少资源**

空闲时内存约 60-100MB，CPU 接近 0。弹幕刷屏时 CPU 会涨一点。

---

## 从源码构建

需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)。

```bash
git clone https://github.com/BOlantha/LiveHelper.git
cd LiveHelper
tools/build.bat          # 编译 + 部署到桌面
tools/publish.bat        # 生成安装包（需要 Inno Setup）
```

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
        ctx.DanmakuReceived += m => _ctx.Log($"{m.UserName}: {m.Text}");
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
├── installer/                   Inno Setup 打包配置
└── tools/                       构建和发布脚本
```

---

## 技术要点（给想改代码的人）

- **弹幕协议**：16 字节大端头 + body，protover 2 走 zlib、3 走 brotli
- **WBI 签名**：`getDanmuInfo` 等接口需要，密钥从 `nav` 接口临时换取
- **分层窗口**：面板用 `AllowsTransparency=true`，因此 `WindowChrome` 缩放失效，
  改为自己处理边缘命中
- **鼠标穿透**：空白区用 `WS_EX_TRANSPARENT`，靠轮询光标位置决定何时开关，
  但窗口四周 8px 缩放带必须保持可交互
- **插件隔离**：每个插件一个 `AssemblyLoadContext`，`PluginApi` 解析到宿主版本

更多踩坑记录见 [`RULES.md`](RULES.md)。

---

## 许可证

MIT —— 见 [LICENSE](LICENSE)。

**注意**：许可证只覆盖本仓库的代码，
不构成对 B 站接口、服务条款的任何授权。

---

## 最后再说一遍

这个程序**未经 B 站授权**，使用的是逆向得到的私有接口。

用得开心，但**风险自负**。

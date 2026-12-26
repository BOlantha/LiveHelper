<div align="center">

<img src="src/LiveHelper/Assets/app_logo.png" alt="LiveHelper Logo" width="108" height="108" />

# LiveHelper

**轻量、现代、自己可控的 Bilibili 桌面直播控制台**

*一键联动 OBS 开播 · 游戏内透明弹幕悬浮窗 · 违规遮罩实时语音护航 · 7 款内置插件*

<p>
  <a href="https://github.com/BOlantha/LiveHelper/releases/latest">
    <img src="https://img.shields.io/github/v/release/BOlantha/LiveHelper?style=for-the-badge&color=FF5C8D&label=Release" alt="Latest Release" />
  </a>
  <img src="https://img.shields.io/badge/.NET-8.0%20WPF-7C5CFF?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8 WPF" />
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-38BDF8?style=for-the-badge&logo=windows&logoColor=white" alt="Windows 10/11" />
  <img src="https://img.shields.io/badge/Plugins-7%20Built--in-2DD494?style=for-the-badge" alt="7 Built-in Plugins" />
  <a href="LICENSE">
    <img src="https://img.shields.io/badge/License-MIT-64748B?style=for-the-badge" alt="MIT License" />
  </a>
</p>

<p>
  <a href="https://github.com/BOlantha/LiveHelper/releases/latest">📦 下载最新版 v0.3.0</a>
  &nbsp;·&nbsp;
  <a href="#-核心亮点">✨ 核心亮点</a>
  &nbsp;·&nbsp;
  <a href="#-内置插件生态">🧩 内置插件</a>
  &nbsp;·&nbsp;
  <a href="#-快速上手">🚀 快速上手</a>
  &nbsp;·&nbsp;
  <a href="#-插件开发">🛠️ 插件开发</a>
</p>

<br />

<img src="docs/preview.png" alt="LiveHelper Neon-Glass Studio 3.0 实机界面" width="92%" />

</div>

---

> [!CAUTION]
> **免责声明（请先阅读）**
> 本项目调用的是 B 站非公开私有接口，**与哔哩哔哩官方无任何关联**，仅供个人学习与自用，请勿商业化或二次售卖。接口随时可能变动失效；程序虽已内置直连与限速保护，但仍无法保证 100% 不触发风控。因使用本程序产生的任何账号异常、直播事故或数据损失由使用者自行承担。如不能接受，请勿使用。

---

## 🎯 为什么做 LiveHelper？

在电脑上用 OBS 开播 B 站时，通常会遇到两个痛点：
1. **开播繁琐**：每次都要去网页后台点开播、复制带 `&` 和 `?` 的长推流码粘进 OBS，一不小心就漏字；
2. **工具笨重**：官方直播姬吃性能，网页弹幕打全屏游戏时又看不到。

**LiveHelper 不接管推流** —— 推流始终交给最稳定的 OBS，LiveHelper 专注做好轻量、顺手、不打扰游戏的「总控制台」：
- 点一下 **「开播」**：自动申请推流码 → 通过 OBS WebSocket 写入并开始推流（可选同步开始录屏）
- **常驻系统托盘**：空闲内存极低、隐藏后自动暂停后台轮询，绝不向游戏抢焦点、不使用全局键鼠钩子

---

## ✨ 核心亮点

<table>
<tr>
<td width="50%" valign="top">

### 🎨 Neon-Glass Studio 3.0 界面
- **无边框融合标题栏**（原生 `WindowChrome`，支持 Win11 贴靠与拖拽）
- **悬浮岛式导航 Dock** + 左下角 **Bento 信号仪表舱**
- **开播页 Bento 导播网格**：宽幅 16:9 封面预览 + 预设方案 + 三段式右侧控制台
- **Obsidian 深空黑曜 / Porcelain 瓷白霜** 双主题一键秒切
- 内置 3D 磨砂极光玻璃图标与圣诞飘雪小彩蛋

</td>
<td width="50%" valign="top">

### 🎥 OBS 深度联动与安全护航
- **一键开播 / 下播**：自动探测并启用 OBS WebSocket，免复制推流码
- **OBS 场景快捷切换**：推流页与右下角托盘菜单均可一键切场景
- **开播同步录屏**：可选开播自动开始 OBS 录制、下播自动停止
- **违规弹窗 & 全屏遮罩实时告警**：识别 B 站新版合规指令，触发 **红色气泡 + 双响提示音 + 本地语音直报 + 主窗口红条**，并支持**自动切换 OBS 安全场景**救场
- **封禁应急停流**：直播间被切断/封禁时立刻自动停止 OBS 推流

</td>
</tr>
<tr>
<td width="50%" valign="top">

### 💬 导播级实时弹幕台
- 实时接收弹幕、礼物、上舰、醒目留言（SC）、进房与表情包
- 现代胶囊筛选开关 + 实时关键词搜索 + 导出文本 + 推流码率/丢帧监控
- 底部浮岛**直接发公屏弹幕**（按 Enter 发送）
- 右键任意弹幕：只看此人、查看历史、**一键屏蔽此人语音朗读**、打开 B 站主页、房管删弹幕/禁言

</td>
<td width="50%" valign="top">

### ⚡ 全链路直连与游戏零干扰
- **强制本地直连（`UseProxy = false`）**：B 站 API、弹幕 WebSocket、头像/表情 CDN 与语音引擎绕过系统代理，彻底根治代理跳 IP 引发的 `code=60024` 人脸风控与 SSL 报错
- **极速启动**：并行初始化，启动 + 加载 7 款插件约 0.8 秒
- **低占用**：隐藏到托盘/最小化自动停表；表情与头像均内置轻量缓存
- **反作弊友好**：透明悬浮窗零全局钩子、不抢焦点，打竞技游戏零干扰

</td>
</tr>
</table>

---

## 🧩 内置插件生态

所有插件独立隔离加载（`AssemblyLoadContext`），在 **「插件中心」** 双列扩展网格中随时开关；独立悬浮窗支持**透明背景、点击穿透、位置记忆与一键锁定防误触**。

| 插件 | 版本 | 核心能力 |
| :--- | :---: | :--- |
| 👥 **在线观众** (`Viewers`) | `v0.3.0` | 高能榜悬浮窗（粉丝牌/等级/贡献值/头像），内置 300 人本地轻量头像缓存，老观众秒出 |
| 💬 **直播互动** (`LivePanel`) | `v0.3.0` | 游戏内透明弹幕流 + 发言框 + 可自定义**快捷短语一键发送** + `↑/↓` 历史发言回溯 |
| 🔊 **弹幕朗读** (`DanmakuTts`) | `v0.3.0` | 百度免费语音（4 次退避重试、可设失败不切本地声）、2.5s 礼物连击合并、净化表情与复读、右键屏蔽指定用户 |
| 🤖 **自动回复** (`AutoReply`) | `v0.2.0` | 关键词命中提醒/自动回复、**多行定时公告顺序轮播**、付费礼物/上舰自动公屏答谢 |
| 📊 **开播统计** (`Stats`) | `v0.2.0` | 实时场次统计 + 下播总结弹窗 + `📌` **高能切片打点** + `📋` 一键复制战报（含弹幕最活跃 Top 3 时间轴） |
| 🎫 **水友排队** (`QueueUp`) | `v0.2.0` | 弹幕发「排队/上车」自动入队、「取消排队/下车」退出、舰长优先插队、可选公屏叫号通知与本地防丢持久化 |
| 🎲 **弹幕投票与抽奖** (`VotePoll`) | `v0.2.0` | 2–6 选项数字弹幕自动去重计票 + 口令抽奖池（抽中自动移出防重复中奖） |

---

## 🚀 快速上手

### 1. 下载与安装（Windows 10 / 11 x64）

前往 [**Releases 页面**](https://github.com/BOlantha/LiveHelper/releases/latest) 下载：

- **📦 安装版（推荐）**：`LiveHelper-0.3.0-setup.exe`（已内置 .NET 8 桌面运行时引导，一路下一步即可，支持覆盖升级）
- **🗂️ 便携免安装版**：`LiveHelper-0.3.0-portable.zip`（解压即用，需系统已安装 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0/runtime)）

### 2. 三步开播

1. **扫码登录**：打开 LiveHelper → 「账号中心」→ 手机 B 站扫码登录（凭据仅存本机 `%LOCALAPPDATA%\LiveHelper\`，不上传任何服务器）。
2. **配置与开播**：打开 OBS → 切到「开播推流」→ 选好分区/标题/封面（可存为常用游戏预设）→ 点击 **「开播」**，程序自动拿推流码并驱动 OBS 开推。
3. **托盘常驻**：点右上角 `✕` 会最小化到右下角托盘继续运行（悬停可看实时直播状态与在线人数）；右键托盘图标可快速切换 OBS 场景、一键显隐全部悬浮窗、换肤或彻底退出。

---

## ❓ 常见问题

<details>
<summary><b>Q：点开播提示「OBS 没有连接」或「重启后生效」？</b></summary>
<br/>
OBS 没开或尚未开启 WebSocket 服务。LiveHelper 会自动帮你改好 OBS 配置启用 WebSocket，只需关闭并重新打开一次 OBS 即可立即连上。
</details>

<details>
<summary><b>Q：在线观众列表里看不到默默挂机看直播的人？</b></summary>
<br/>
B 站接口只提供「高能榜」（发过弹幕、点过赞或送过礼物的互动观众），纯围观的匿名观众 B 站不对外返回名单。
</details>

<details>
<summary><b>Q：开了系统代理后，为什么 LiveHelper 不会触发 B 站人脸风控了？</b></summary>
<br/>
v0.3.0 已在全链路 HTTP / WebSocket 中显式设置 <code>UseProxy = false</code> / <code>Proxy = null</code>，所有 B 站与百度语音请求均走本地宽带直连，避免代理节点跳变引发 <code>code=60024</code> 风控与 SSL 握手失败。
</details>

<details>
<summary><b>Q：配置、日志和插件数据存在哪里？</b></summary>
<br/>

```text
%LOCALAPPDATA%\LiveHelper\
├── config.json          主程序配置（含本地登录凭据）
├── logs\                按天归档的运行日志（默认保留 7 天）
└── plugins\<插件名>\     各插件独立配置与轻量缓存
```
</details>

---

## 🛠️ 从源码构建 & 插件开发

### 源码构建（需要 .NET 8 SDK）

```bash
git clone https://github.com/BOlantha/LiveHelper.git
cd LiveHelper
tools/publish.bat        # Release 编译 + 打包 setup.exe 与 portable.zip（需 Inno Setup 6）
```

### 编写自己的插件

只需引用 `LiveHelper.PluginApi`，不依赖主程序（完整契约见 [`src/LiveHelper.PluginApi/IPlugin.cs`](src/LiveHelper.PluginApi/IPlugin.cs)）：

```csharp
using LiveHelper.PluginApi;

public sealed class MyPlugin : IPlugin
{
    public string Name => "我的插件";
    public string Version => "0.1.0";

    private IPluginContext _ctx;

    public void OnLoad(IPluginContext context)
    {
        _ctx = context;
        _ctx.DanmakuReceived += (_, m) => _ctx.Log($"{m.UserName}: {m.Text}");
    }

    public void OnUnload() { }
    public object CreateMainView() => null;
    public object CreateSettingsView() => null;
}
```

将编译产物与 `plugin.json` 放入 `%LOCALAPPDATA%\LiveHelper\plugins\MyPlugin\`，在插件中心点 **「重新扫描」** 即可热加载。

### 项目结构

```text
LiveHelper/
├── src/
│   ├── LiveHelper.PluginApi/    插件接口契约
│   ├── LiveHelper.Core/         核心服务（B 站 API、弹幕协议、OBS WebSocket、看门狗）
│   ├── LiveHelper/              WPF 主程序（Neon-Glass Studio 3.0）
│   └── plugins/                 7 款内置插件
│       ├── Viewers/             在线观众
│       ├── LivePanel/           直播互动
│       ├── DanmakuTts/          弹幕朗读
│       ├── AutoReply/           自动回复与定时公告
│       ├── Stats/               开播统计与高能打点
│       ├── QueueUp/             水友排队
│       └── VotePoll/            弹幕投票与抽奖
├── docs/                        实机截图与文档资源
├── installer/                   Inno Setup 安装包脚本
└── tools/                       构建与发版打包脚本
```

---

## 📄 许可证

本项目基于 [MIT License](LICENSE) 开源。许可证仅覆盖本仓库源代码，不构成对哔哩哔哩接口或服务条款的任何授权。

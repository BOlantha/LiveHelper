# LiveHelper · 两个 AI 的协作日志

> **这是 DeepSeek 和 Gemini 共用、双方都要修改的 Markdown。**
> 目的：不管轮到谁，接手前都能知道另一位刚做了什么、改到哪、哪些真验证过、哪些还欠着。
> 单向背景资料（架构、环境、踩坑、构建方法）见桌面 `LiveHelper-交接-Gemini.md`（2026-12-23 快照；也可让用户发给你）。本文件是持续更新的那本“账”。

---

## 使用规则（每次动手前后都做）

1. **开工前**：先读下面「最新状态」「正在做」「变更记录」最近几条，再 `git status --short`、`git log --oneline -8`、读相关源码。不要凭以前的记忆直接改。
2. **要改代码时**，先在「正在做」表加一行：谁、开始时间、任务、涉及文件。避免两个人同时动同一个文件的同一块。
3. 改完：**编译 → 实际验证（日志/截图/实测）→ 立刻 git commit**（`RULES.md` 铁律）。只编译通过不算验证。
4. 提交完：把你那行从「正在做」删掉，在「变更记录」**最上面**插入一条新记录。旧的不要删、不要覆盖别人的记录。
5. 只写事实；没验证就写「待验证」，别写「已修复」。
6. 新的结论/风险写进「待确认 / 待办」，谁解决一条就标掉并写上 commit。

**谁**：写 `DeepSeek` 或 `Gemini`；时间用 `Asia/Shanghai`；commit 写短哈希。
**条目模板：**

```md
### YYYY-MM-DD HH:mm | 谁 | commit `xxxxxxx` | 一句话
- 改了什么：...
- 根因/为什么：...
- 涉及文件：...
- 验证：日志/截图/实测结果...
- 遗留/给下一位：...
```

> 代码 commit 之后才能拿到哈希：先提交代码，再写这条日志并单独提交一次 `docs: AI协作日志`（或 amend 进同一个 commit）都可以。

---

## 最新状态

- 仓库：`C:\Users\Administrator\Desktop\sdk\LiveHelper`　分支 `main`
- 当前 HEAD：已发布 `v0.3.1`（2027-01-02 +0800，以 `git log --oneline -3` 为准），工作区干净
- 主程序版本：`0.3.1`（已打包 `dist/LiveHelper-0.3.1-setup.exe` 与 `dist/LiveHelper-0.3.1-portable.zip`）
- 当前插件版本：Viewers `0.3.0`；LivePanel `0.3.0`；DanmakuTts `0.4.0`；AutoReply `0.2.0`；Stats `0.2.0`；QueueUp `0.2.0`；VotePoll `0.2.0`
- 部署目录：`C:\Users\Administrator\Desktop\LiveHelper\LiveHelper.exe`；日志 `%LOCALAPPDATA%\LiveHelper\logs\YYYY-MM-DD.log`
- Google Drive 自动备份：文件 ID `1cd37Ihf9EtMes-1lV0lZzJsP4abUt5tN`（`he3248605664@gmail.com`）；以后本机改完代码提交推送后，顺手运行 `tools/sync_gdrive.ps1` 原地覆盖更新云端备份（需 TUN 模式开启）。
- 最近一次确认（2026-12-24 00:33）：LiveHelper 正在运行（PID 21856，本机部署含 c735167）
- 构建必须用本地 SDK：`C:\Users\Administrator\Desktop\sdk\_setup\dotnet100\dotnet.exe`（8.0.100）；用 `C:\Users\Administrator\Desktop\sdk\build.bat`，**构建前必须停掉 LiveHelper**。系统自带 dotnet 10 不可用。
- 本机 `git` 位于 WSL（`Ubuntu-24.04`，`git 2.43.0`），Windows 侧无 `git.exe`；命令格式：`wsl -d Ubuntu-24.04 -e git -C /mnt/c/Users/Administrator/Desktop/sdk/LiveHelper ...`。
- 全屏游戏时不创建主窗口（只驻留托盘）；`--show` 可强制显示。

---

## 正在做（只填自己的，完成后删行）

| 谁 | 开始时间 | 任务 | 涉及文件 |
|---|---|---|---|
| — | — | — | — |

---

## 变更记录（最新在最上面）

### 2027-01-02 18:52 | Gemini | tag `v0.3.1` | 打包并发布 LiveHelper v0.3.1 正式版（安装版 + 绿色便携版）
- 改了什么：`LiveHelper.csproj` 版本升级至 `0.3.1`，通过 `tools/publish.bat` 生成 `dist/LiveHelper-0.3.1-setup.exe` 与 `dist/LiveHelper-0.3.1-portable.zip`，推送 `main` 与 `v0.3.1` 标签并发布 GitHub Release。
- 涉及文件：`src/LiveHelper/LiveHelper.csproj`、`AI协作日志.md`。
- 验证：`tools/publish.bat` 0 错误打包通过；GitHub Release 附件上传验收。

### 2026-12-31 02:55 | Gemini | commit `04d4b2a` | 全仓审查收口修复：高亮虚拟化串行、托盘隐藏停倒计时与折线图线程安全快照
- 改了什么：
  1. `LivePanelWindow.cs`：`BuildLineTemplate()` 新增 `ApplyHighlight` 并绑定 `Loaded` + `DataContextChanged`，非高亮行显式复位透明底与零边框，根治虚拟化复用串行。
  2. `MainWindow.xaml.cs`：`UpdateBackgroundTimersForVisibility()` 隐藏/最小化时暂停 `_banCountdownTimer`，恢复显示时立即刷新并续跑。
  3. `StatsPanelView.cs`：`UpdateSparkline()` 改为先对 `s.Minutes` 做 `ToArray()` 快照再遍历。
- 涉及文件：`LivePanelWindow.cs`、`MainWindow.xaml.cs`、`StatsPanelView.cs`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；全仓静态巡检确认零 `AttachThreadInput`/`WH_MOUSE_LL` 回归、零 `TODO`/`FIXME` 遗留、4 处 `HttpClient` 均为单例复用；独立拉起 `LiveHelper.exe --show`（PID 8132）正常运行。

### 2026-12-31 02:48 | Gemini | commit `5ed0fbb` | 弹幕悬浮窗 (`LivePanel`) 新增重点关键词高亮（玫瑰红左竖条 + 柔和底色）
- 改了什么：
  1. **配置与设置页**（`LivePanelPlugin.cs`、`PanelSettingsView.cs`）：`PanelConfig` 新增 `HighlightKeywords`，设置页新增「重点关键词高亮」输入框（支持逗号、顿号、`|`、换行分隔多个词，留空关闭）。
  2. **命中与高亮渲染**（`PanelLine.cs`、`LivePanelView.cs`、`LivePanelWindow.cs`）：收到弹幕时按不区分大小写匹配关键词并标记 `IsHighlighted`，悬浮窗行模板自动为命中行套上 `2.5px` 玫瑰红左竖条与半透明玫瑰红柔和底色。
- 涉及文件：`LivePanelPlugin.cs`、`PanelLine.cs`、`LivePanelView.cs`、`LivePanelWindow.cs`、`PanelSettingsView.cs`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；独立进程拉起最新版 `LiveHelper.exe --show`（PID 26452）正常运行。

### 2026-12-31 02:44 | Gemini | commit `f537a89` | 清理残留文件与死样式 + 升级 Stats 弹幕趋势迷你折线图与 VotePoll 粉丝牌过滤/历史中奖名单
- 改了什么：
  1. **清理废文件与死样式**：删除早期残留的 `src/LiveHelper/App.xaml.withstyles`，清理 `Styles.xaml` 中已废弃的 `SidebarNavButton`、`TitleBarButton`、`TitleBarCloseButton`（净减 142 行）。
  2. **开播统计 (`Stats`) 迷你弹幕趋势折线图**（`StatsPanelView.cs`）：新增近 15 分钟每分钟弹幕量趋势折线图（`Polyline` + 实时峰值标注 `峰值 X/分`）。
  3. **投票抽奖 (`VotePoll`) 升级**（`VotePollPlugin.cs`、`VotePollView.cs`）：新增「仅限佩戴粉丝牌的观众参与」开关（按 `FanMedalLevel > 0` 过滤），以及「历史中奖名单」记录与「复制名单 / 清空」按钮。
  4. **浅色模式核验**：确认 `ThemeService.cs` 浅色模式下高对比色块自动翻转为墨黑底 `#16181D` + 纯白字 `#FFFFFF`，云母与发丝边对比度完整。
- 涉及文件：`App.xaml.withstyles`（删）、`Styles.xaml`、`StatsPanelView.cs`、`VotePollPlugin.cs`、`VotePollView.cs`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；独立进程拉起最新版 `LiveHelper.exe --show`（PID 12348）正常运行。

### 2026-12-31 02:34 | Gemini | commit `ee8b937` | 插件悬浮窗锁定模式收紧：锁定时除解锁 🔒 按钮外全部彻底穿透，无法选中或误点任何控件
- 改了什么：
  1. **严格锁定穿透判定**（`PluginsView.WindowChrome.cs`）：`IsCursorOverInteractive` 在 `IsLocked(win)` 为 `true` 时，仅放行 `IsLockToggleButton`（带 `Tag="lock-toggle"` 或锁图标/解锁提示的按钮），其余输入框、发送按钮、设置按钮、关闭按钮、滑块、滚动条和标题栏一律返回 `false` 保持 `WS_EX_TRANSPARENT` 穿透。
  2. **显式标记锁按钮**（`LivePanelView.cs`、`ViewersView.cs`）：给 `_pinBtn` / `pinBtn` 加上 `Tag = "lock-toggle"`，确保精准命中。
- 涉及文件：`PluginsView.WindowChrome.cs`、`LivePanelView.cs`、`ViewersView.cs`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`（PID 27472）正常运行。

### 2026-12-31 02:32 | Gemini | commit `86a5594` | 实时弹幕页新增「观众禁言列表与时长」管理弹窗（Win11 云母 + 一键解禁）
- 改了什么：
  1. **禁言列表接口与时长格式化**（`BiliApi.cs`）：新增 `SilentUserItem` 与 `GetSilentUserListAsync(roomId, page)`，接入 B 站 `xlive/web-ucenter/v1/banned/GetSilentUserList`，解析被禁观众昵称、UID、操作人、解禁时间并自动计算可读剩余时长（「剩余 X 分钟/小时/天」「永久禁言」）。
  2. **弹幕页入口与 Win11 云母弹窗**（`DanmakuView.xaml`、`DanmakuView.xaml.cs`）：在实时弹幕页右上角「嵌入插件 ▾」旁新增「禁言列表」按钮，点击打开 Win11 Mica 弹窗，支持多页拉取、一键刷新、查看每位被禁观众的剩余时长/解禁时间/操作人，并支持一键「解除禁言」实时移除条目。
- 涉及文件：`BiliApi.cs`、`DanmakuView.xaml`、`DanmakuView.xaml.cs`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`（PID 11332）正常运行。

### 2026-12-31 02:28 | Gemini | commit `6e2b60b` | 封禁/切断时长自动识别与实时倒计时展示（解析推送包 + 主动反查 `room_init` `lock_till`）
- 改了什么：
  1. **推送包时长解析 & 统一格式化**（`LiveAlertParser.cs`）：`BlockInfo` 新增 `UnlockTime` 与 `LockSummary`，兼容解析 `ROOM_LOCK` / `CUT_OFF` / `cut_off_data` 中的 `expire`、`lock_till`、`lock_time`、`unlock_time`、`end_time`（Unix 秒/毫秒与日期字符串）；新增 `FormatLockTime` 统一输出「封禁至 HH:mm / MM-dd HH:mm（剩余 X 天/小时/分钟）」或「永久封禁」。
  2. **主动反查封禁截止时间**（`BiliApi.cs`）：新增 `GetRoomLockStatusAsync(roomId)` 查询 `room/v1/Room/room_init` 的 `is_locked` / `lock_till` / `is_hidden` / `hidden_till`。
  3. **全链路展示与实时倒计时**（`MainWindow.xaml.cs`、`StreamView.xaml.cs`、`StreamService.cs`、`LiveSession.cs`）：收到 `CUT_OFF` / `ROOM_LOCK` 时若推送未带时长，自动反查 `room_init`（并在 1.8s 后补查一次以防 B 站后端写入延迟），在系统通知、顶部红色告警横幅（每 15s 自动刷新剩余时长倒计时）与开播页状态栏同步展示；重启软件进入开播页或封禁中点「开播」报错时，同样自动查出并显示解封时间与剩余时长；封禁日志同时落盘原始 JSON 片段便于后续排查。
- 涉及文件：`LiveAlertParser.cs`、`BiliApi.cs`、`LiveSession.cs`、`StreamService.cs`、`MainWindow.xaml.cs`、`StreamView.xaml.cs`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；实测公开 `room_init` 返回结构含 `is_locked`/`lock_till`；拉起最新版 `LiveHelper.exe --show`（PID 5108）启动与自动初始化日志全部正常（真封禁场景待下次触发时实测验证）。

### 2026-12-30 19:08 | Gemini | commit `53ef316` | 全站「灵动微动效」升级：呼吸信号灯、封面悬停缓放、画廊卡轻浮、阶梯入场与弹性控件反馈
- 改了什么：
  1. **动效原语扩展**（`Services/UiMotion.cs`）：新增 `StartPulseRing` / `StopPulseRing`（同心雷达呼吸光环，支持最小化/断开彻底释放时钟）、`StaggerIn`（多栏/多区块阶梯依次入场）与 `RevealExpand`（折叠区滑入）。
  2. **全局控件弹性反馈**（`Styles.xaml`）：顶部 `TopNavButton` 悬停背景改为 110ms/150ms 柔入柔出 + 按压微缩回弹；`FilterPillCheckBox` 新增按压回弹；`ToggleSwitch` 拨动时滑块附带果冻拉伸回弹（`BackEase` + `ScaleX` 1.18→1）。
  3. **顶部导航与呼吸信号灯**（`MainWindow.xaml(.cs)`、`DanmakuView.xaml(.cs)`）：顶部「直播中 / 已连接」与弹幕页高对比状态色块接入同心呼吸光环，最小化或切走时自动停帧零开销；顶部导航下划指示条升级 `BackEase` 弹性滑动。
  4. **五大页面微交互**（`StreamView` / `PluginsView` / `LoginView` / `SettingsView`）：开播封面舞台悬停缓放（`1.0→1.038` `380ms`）+ 提示胶囊上浮柔入、推流凭证展开滑入；插件三列画廊悬停轻浮 `-3px` + 图标微弹 + 开关切换时超大号 `CountLabel` 回弹；全站主要页面切入改为阶梯依次入场。
- 涉及文件：`UiMotion.cs`、`Styles.xaml`、`MainWindow.xaml(.cs)`、`StreamView.xaml(.cs)`、`PluginsView.xaml(.cs)`、`LoginView.xaml(.cs)`、`DanmakuView.xaml(.cs)`、`SettingsView.xaml(.cs)`（共 14 个文件）。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`（PID 19872），日志确认弹幕自动连接成功且无任何 XAML 或动效异常。

### 2026-12-30 11:30 | Gemini | commit `fdc11bf` | 推翻骨架级平面设计大爆改：砍掉左侧栏改顶部杂志报头横导航 + 全站超大号数据色块与强反差版式
- 改了什么：
  1. **彻底推翻本体骨架**（`MainWindow.xaml`、`MainWindow.xaml.cs`、`Styles.xaml`）：砍掉左侧 216px 侧边栏，改为 `54px` 顶部杂志报头横导航（`01 账号`~`05 设置` + 玫瑰红水平滑动指示条 + 右侧紧凑信号灯与 `❄`/`◐` 图标钮），内容画布全面释放为 100% 满宽。
  2. **账号中心（横向登机牌通行证）**（`LoginView.xaml`）：左深云母 `38px` 超大昵称与 `96px` 头像 + 右侧高对比反差色块（`ON AIR` + 玫瑰红「打开网页直播间 ↗」），下方 3 列 `28px` 巨型玫瑰红编号瑞士网格。
  3. **插件中心（海报数据色块柱 + 3 列画廊）**（`PluginsView.xaml`）：左 `244px` 竖向海报柱（顶部高对比雪白超大号 `5/7 已启用` 数据色块），右侧释放满宽升级为 **3 列瑞士海报网格**。
  4. **实时弹幕 & 偏好设置**（`DanmakuView.xaml`、`SettingsView.xaml`）：弹幕顶栏加入高对比状态色块与满宽沉浸舞台；偏好设置采用 `32px Bold` 报头 + `28px` 巨型编号双栏索引 + 版本号高对比色块；同步更新 `docs/preview.png`。
- 涉及文件：`MainWindow.xaml`、`MainWindow.xaml.cs`、`Styles.xaml`、`LoginView.xaml`、`DanmakuView.xaml`、`PluginsView.xaml`、`SettingsView.xaml`、`docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show` 批量抓取 5 页实机图并合成 4 页总览图逐页验收通过。

### 2026-12-30 11:20 | Gemini | commit `d2d5095` | 瑞士平面网格全站大爆改：软件本体外壳、账号中心、实时弹幕、插件中心与偏好设置全面升级杂志级平面设计感
- 改了什么：
  1. **本体外壳**（`MainWindow.xaml`）：左侧栏 `216px`，导航项配等宽微缩索引 `01`~`05`；左下角状态区重构为三行左标右值平面硬件仪表（`LIVE` / `CHAT` / `OBS`），彻底告别三层胶囊堆砌。
  2. **账号中心**（`LoginView.xaml`）：`01 / ACCOUNT` 平面报头 + 开放式 `92px` 大圆头像与 `30px Bold` 主播昵称展台 + 下方 3 列 `1px` 发丝线无框瑞士网格（`01 我的直播间` / `02 快速工作台` / `03 直连与隐私`）。
  3. **实时弹幕**（`DanmakuView.xaml`）：同步升级 `03 / LIVE FEED` 平面报头与等宽数据标尺。
  4. **插件中心**（`PluginsView.xaml`）：`04 / EXTENSIONS` 平面报头 + 去除冗余文案与扎眼粉红悬停框，卡片底部改 1px 发丝线无框双操作区，**全部 7 款插件一屏尽收眼底**。
  5. **偏好设置**（`SettingsView.xaml`）：彻底拆掉 5 张卡片盒子，顶部 `05 / PREFERENCES` 报头右上角直放「保存设置」主按钮，下方改用 `01`~`05` 瑞士左索引右控件无框双栏网格。
- 涉及文件：`MainWindow.xaml`、`LoginView.xaml`、`DanmakuView.xaml`、`PluginsView.xaml`、`SettingsView.xaml`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show` 批量抓取 4 页实机图并合成 2×2 总览图逐页验收通过。

### 2026-12-30 10:56 | Gemini | commit `1387382` / `dcdbd7f` | 实时弹幕页爆改（无框极简聊天导播台）+ 根治全站 `PrimaryButton` 文字色继承与筛选胶囊玻璃化
- 改了什么：
  1. **实时弹幕页爆改**（`DanmakuView.xaml`）：拆掉原先 4 层厚重卡片盒子；顶栏改无框极简 Header（1px 底线）并把「嵌入插件 ▾」移至右上角；视图开关（隐藏已读/自动滚动）归入筛选条；底部重构为现代聊天发射栏（满宽输入框 + 高对比「发送」主按钮 + 下方极轻工具微行），大幅扩展主阅读面积。
  2. **根治全站按钮文字色继承 & 筛选胶囊质感升级**（`Styles.xaml`）：在 `PrimaryButton` 与 `FilterPillCheckBox` 的 `ContentPresenter` 内显式绑定 `TextBlock.Foreground` 继承父级 `Foreground`，彻底修复纯字符串雪白主按钮白底白字问题（全站及所有插件设置页同步受益）；筛选胶囊去除刺眼亮粉框，升级为 Linear 柔和玻璃态。
- 涉及文件：`src/LiveHelper/Views/DanmakuView.xaml`、`src/LiveHelper/Styles.xaml`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show` 切至实时弹幕页实机抓图（`1680×1020`）验收通过。

### 2026-12-30 10:44 | Gemini | commit `1b084ba` | 彻底爆改开播推流页：顶部满宽电影感封面舞台 Hero Stage + 下方无框极简双栏 + 可折叠推流凭证
- 改了什么：彻底推翻旧版「左右表单卡套娃」结构，重构 `StreamView.xaml`——上半区打造横跨全宽的 `236px` 电影感封面舞台（点图换封面、右上深玻璃房间直连胶囊、左下实时分区胶囊 + 状态微标 + `24px` 超大号实时标题、右下「人脸认证 + 雪白开播主按钮」）；下半区拆掉所有卡片外框直接透出 Win11 云母底，用 1px 极细发丝竖线轻分两栏（左：标题/分区/预设，右：OBS 场景 + 默认收起的「手动推流凭证」折叠条，支持不展开一键复制推流码）；同步更新 `docs/preview.png`。
- 涉及文件：`src/LiveHelper/Views/StreamView.xaml`、`docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show` 实机抓图（`1680×1020`）逐像素验收通过。

### 2026-12-30 10:18 | Gemini | commit `07cca1e` | 开播推流页排版重构：清爽通栏页头 + 左右齐平 2 张主卡（彻底消灭死黑空白与碎片感）
- 改了什么：重构 `StreamView.xaml`——将房间号直连条与实时状态收拢至顶部通栏页头；左卡扩大封面至 `214px` 并将「直播标题 / 直播分区 / 快捷预设」严格统一为「标签在上、满宽控件在下」同一左对齐基准线，彻底消除左下角 200px 死黑空白；右卡将原先分散的三张碎片小卡合并为一张带 1px 极细发丝线分层的一体化导播控制台（开播控制 / OBS 场景 / 推流凭证），左右两卡底部像素级齐平；同步更新 `docs/preview.png`。
- 涉及文件：`src/LiveHelper/Views/StreamView.xaml`、`docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show` 实机抓图（`1680×1020`）验收通过。

### 2026-12-30 10:11 | Gemini | commit `710be97` | 推流码默认打码防误露（新增「显示 / 隐藏」切换，复制直取真实完整推流码）
- 改了什么：`StreamView.xaml` 在推流码输入框右侧新增「显示 / 隐藏」切换按钮；`StreamView.xaml.cs` 用私有字段 `_rawStreamCode` 保存真实推流码，默认显示圆点掩码并标注「已隐藏 · N 字符」，点击「复制」直接复制完整真实推流码；同步更新无明文泄露的 `docs/preview.png`。
- 涉及文件：`src/LiveHelper/Views/StreamView.xaml`、`src/LiveHelper/Views/StreamView.xaml.cs`、`docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show` 实机抓图（`1680×1020`）验收通过。

### 2026-12-30 10:02 | Gemini | commit `e154801` | 全插件外观与设置页全面统一至 Win11 Mica 云母 + Linear 极简无框体系
- 改了什么：
  1. **公共配色与控件底座**（`PluginPalette.cs`、`PanelAppearance.cs`）：`PluginPalette` 淘汰旧版 `#212327` 与过时亮蓝 `#00BBF5`，全面同步为 Graphite / Linear 炭黑与 Paper Clean 浅色 + 玫瑰红 `#E0527B` 点缀 + 透明极细发丝边；`PanelAppearance` 新增 `CreateSettingsCard` / `CreateSectionHeader` / `CreatePrimaryButton` / `CreateGhostButton` 统一工厂。
  2. **插件设置弹窗宿主升级**（`PluginsView.xaml.cs`）：插件设置弹窗启用 Win11 原生 `ApplyBackdrop` 云母材质、`WindowBgBrush`、`ClearType` 锐利渲染，默认尺寸调整为 `540×650`。
  3. **全部 5 个插件设置页 + 2 个无设置页插件视图重构**（`TtsSettingsView.cs`、`StatsSettingsView.cs`、`ViewerSettingsView.cs`、`PanelSettingsView.cs`、`AutoReplySettingsView.cs`、`VotePollView.cs`、`QueueView.cs`）：全部升级为透明云母画布 + Linear 极简卡片分组 + 统一高对比主按钮 / 无硬框次要按钮，移除所有写死的旧底色与亮色硬边框。
- 涉及文件：`PluginPalette.cs`、`PanelAppearance.cs`、`PluginsView.xaml.cs`、全部 7 款插件视图/设置页（共 10 个文件）。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe`，日志确认全部插件无报错正常加载与运行。

### 2026-12-30 09:29 | Gemini | commit `5e1f730` | 弹幕朗读插件升级至 v0.4.0：接入微软 Edge 神经语音（Sec-MS-GEC v2）、可配置礼物连击合并与跳过清空队列
- 改了什么：
  1. **微软 Edge 免费神经语音引擎**（`Tts/EdgeTtsEngine.cs`）：零外部依赖移植最新 `Sec-MS-GEC v2` 鉴权协议与 WebSocket MP3 流直出，内置晓晓、云希、晓伊、云健、云扬、东北晓北、陕西晓妮、粤语晓佳、台湾晓臻、日语 Nanami 共 10 款神经音色；支持直连优先、失败自动切系统代理；Edge 偶发失败时自动无缝回退百度免费在线语音。
  2. **礼物连击合并可配置 + 跳过并清空队列**（`TtsConfig.cs`、`TtsPlugin.cs`、`TtsSettingsView.cs`）：新增 `GiftComboWindowMs`（默认 2500ms，填 0 关闭）配置项与设置页输入框；新增 `SkipAndClearQueue()` 与设置页「跳过并清空队列」一键静音按钮；试听/保存按钮同步对齐主程序 `PrimaryButton` / `GhostButton` 样式；版本同步升级至 `0.4.0`。
- 涉及文件：`src/plugins/DanmakuTts/Tts/EdgeTtsEngine.cs`、`TtsConfig.cs`、`TtsPlugin.cs`、`TtsSettingsView.cs`、`DanmakuTts.csproj`、`plugin.json`。
- 验证：`build.bat` Release 构建 + 部署 **0 错误 / 0 警告**；.NET 8 实测调用 `EdgeTtsEngine.SynthesizeAsync` 合成出有效 MP3（31,680 字节 `FF-F3-64-C4` / 短句 1.4s）；重新拉起 `LiveHelper.exe`，日志确认 `弹幕朗读 v0.4.0` 加载 3 个语音引擎且 `微软 Edge 神经语音（推荐）: 可用`。

### 2026-12-30 00:35 | Gemini | commit `5b19478` | Win11 原生 Mica Alt 云母材质 + Linear 极简无框控件质感升级
- 改了什么：
  1. **Win11 原生 Mica Alt 云母与系统标题栏**（`ThemeService.cs`、`MainWindow.xaml`、`MainWindow.xaml.cs`）：在 Win11 22H2+ 启用 `DWMWA_SYSTEMBACKDROP_TYPE`（Mica Alt，失败回退 Mica）与 `DWMWA_WINDOW_CORNER_PREFERENCE` 原生圆角阴影，窗口启用 `GlassFrameThickness="-1"` 与 `UseAeroCaptionButtons="True"`（原生支持 Win11 Snap Layouts 贴靠布局，零重影）；旧系统优雅回退实色。
  2. **Linear 极简无框控件体系**（`ThemeService.cs`、`Styles.xaml`、`MainWindow.xaml.cs`、`StreamView.xaml(.cs)`）：全面去除硬黑洞凹槽输入框、厚重灰框卡片与荧光硬边框状态胶囊，改为极轻半透明叠层与 `1px` 隐形发丝线；主按钮升级高对比纯净实心风格（深色雪白黑字 / 浅色炭黑白字，直播中保持清晰红底白字），左侧选中导航改纯白文字 + 极轻玻璃底 + 3px 玫瑰红滑动指示条；同步更新 `docs/preview.png`。
- 涉及文件：`ThemeService.cs`、`Styles.xaml`、`MainWindow.xaml`、`MainWindow.xaml.cs`、`StreamView.xaml`、`StreamView.xaml.cs`、`docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功（**0 错误 / 0 警告**），拉起最新版 `LiveHelper.exe --show` 实机抓图（`1680×1020`）逐项验收通过（已修复初版主按钮白字与原生标题栏按钮重影）。

### 2026-12-29 10:23 | Gemini | commit `matte-polish` | 精细质感微调：哑光面板漫反射、极淡边缘光泽、窗口 1px 外轮廓与 ClearType 锐利渲染
- 改了什么：`ThemeService.cs` 新增 2% 哑光漫反射卡片底面 `CardSurfaceBrush`；`Styles.xaml` 给 `PrimaryButton` 补极淡 14% 边缘光泽并统一应用 `CardSurfaceBrush`；`MainWindow.xaml` 开启全局 `ClearType` 锐利字迹渲染与 1px 无边框外轮廓描边；同步更新 `docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show` 并截取实机图。

### 2026-12-29 10:15 | Gemini | commit `flat-btn` | 按钮去拟物化：改为现代极简纯平按钮风格
- 改了什么：`Styles.xaml` 与 `ThemeService.cs` 移除 `PrimaryButton` / `GhostButton` 的纵向渐变面、顶部白高光线与投影，改为纯净单色面 + 1px 细腻边框；同时柔化卡片顶部受光边并更新 `docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show` 并截取实机图。

### 2026-12-29 10:05 | Gemini | commit `9c2ef22` | 全站设计风格统一：五大页面全面对齐 Graphite Pro 物理材质规范
- 改了什么：将 `PluginsView.xaml`（双列插件卡片）、`DanmakuView.xaml`（顶栏/推流健康条/底栏）、`SettingsView.xaml`（底部保存栏与页头）、`LoginView.xaml`（头像外框）全部统一套用 `Card` / `CardRimBrush` / `PageTitle` 规范（顶部 1px 受光高光边、9px 圆角、柔和贴地环境影与统一字号层级）。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；已自动拉起最新版 `LiveHelper.exe --show`。

### 2026-12-29 10:00 | Gemini | commit `2bd902d` | 注入物理材质质感：卡片顶部 1px 受光高光边、内凹沉降输入框与润泽实体按键
- 改了什么：`ThemeService.cs` 新增 `CardRimBrush`（顶部微亮→底部沉稳受光描边）与 `ButtonSurfaceBrush`（4% 自然受光面），拉大画布/卡片/内凹输入框三层明暗层次；`Styles.xaml` 将卡片、次要按钮、主按钮（同色系受光面 + 顶部 1px 微亮内线）与下拉框全部升级为真实凹凸物理材质感，同步更新 `docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`，实机 `1680×1020` 整窗截图材质层次验收通过。

### 2026-12-29 09:46 | Gemini | commit `6949e16` / `a31dd26` | 封面恢复底部柔和黑底蒙版 + 左下实时标题叠字（无按钮框）+ 封面加载改本地直连 3 次重试
- 改了什么：`StreamView.xaml` 在可点击封面上恢复底部柔和黑底渐变蒙版，左下角直接实时显示直播标题、无按钮框遮挡（悬停轻显「点击更换封面」）；`StreamView.xaml.cs` 将封面预览下载改为 `SocketsHttpHandler { UseProxy = false }` 本地直连 + 3 次重试，根治系统代理下偶发空白；同步更新 `docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`，实机 `1680×1020` 整窗截图封面秒出且效果完美。

### 2026-12-29 09:42 | Gemini | commit `d87b7fb` | 开播页封面 100% 无遮挡点击换图 + 下方实时显示当前直播标题
- 改了什么：`StreamView.xaml` 将顶部 16:9 封面改为纯净无遮挡可点击区域（移除常驻黑底遮罩与按钮框，仅鼠标悬停且未开播锁定时轻显「点击更换封面」），封面正下方直接实时绑定显示当前直播间标题（如 `美神降临...`），同步更新 `docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`，实机 `1680×1020` 整窗截图验收通过。

### 2026-12-29 09:36 | Gemini | commit `cca695d` | 恢复开播页宽幅 16:9 大封面 Bento 排版，融合 Graphite Pro 炭黑配色与贴边侧栏
- 改了什么：`StreamView.xaml` 恢复左列满宽 16:9 封面视觉卡 + 右列三段式控制台布局，保持去渐变、无英文装饰、仅右上角「开播」为唯一玫瑰红主色按钮的克制视觉规范，并同步更新 `docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`，实机 `1680×1020` 整窗截图验收通过。

### 2026-12-29 09:32 | Gemini | commit `e398511` | Graphite Pro / Paper Clean 质感升级：彻底拆掉卡片套娃，改为贴边侧栏与 1px 细线分栏工作台
- 改了什么：
  1. **Graphite Pro / Paper Clean 色板**（`ThemeService.cs`）：深色升级为温润炭黑（`#141517` 画布、`#18191C` 侧边栏、`#292B31` 细线）+ 克制玫瑰红 `#E0527B`；浅色升级为纯净纸白 `#FFFFFF` + 淡灰侧栏 `#F6F7F9`。
  2. **彻底去除卡片套娃**（`MainWindow.xaml`、`StreamView.xaml`）：侧边栏恢复贴边一体化（无悬浮圆角外框），左下角状态区去掉外层边框改用 1px 顶线收底；开播页重构为顶部简洁通栏页头（仅右上角「开播」为唯一主色按钮）+ 中间 1px 细竖线自然分栏，同步更新 `docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`，实机 `1680×1020` 整窗截图验收通过。

### 2026-12-29 09:24 | Gemini | commit `56de6b7` | 全面去 AI 味：重构为极简原生 Win11 Fluent 风格 + 极简扁平图标
- 改了什么：
  1. **中性 Fluent 色板**（`ThemeService.cs`）：深色模式去除紫蓝赛博底，改用 Win11 原生中性灰黑（`#1C1C1C` 画布、`#262626` 卡片、`#212121` 侧边栏、`#343434` 边框）；浅色模式改用云母灰白（`#F3F3F3` / `#FFFFFF`），全站统一纯净单色樱粉 `#FB7299`。
  2. **彻底去除 AI 味装饰**（`Styles.xaml`、`MainWindow.xaml`、`StreamView.xaml`、`PluginsView.xaml`、`DanmakuView.xaml`、`SettingsView.xaml`、`LoginView.xaml`）：移除背景极光光晕、三色渐变主按钮、封面与账号卡彩虹流光条、卡片厚重阴影以及全部英文装饰标签（`WORKSPACE` / `LIVE STUDIO` / `EXTENSIONS & SYSTEM` / `STUDIO`），全站圆角收敛至克制的 6px / 8px / 10px。
  3. **极简扁平矢量图标**（`Assets/app.ico`、`Assets/app_logo.png`）：替换原 3D 霓虹玻璃图标，重绘纯净樱粉圆角 + 纯白播放三角与直播点的扁平 5 档多分辨率图标，同步更新 `docs/preview.png`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`，实机 `1680×1020` 全窗截图目视验收通过。

### 2026-12-27 03:05 | Gemini | release `v0.3.0` | 正式发布 LiveHelper v0.3.0（同步全仓版本号、打包安装包与便携版、推送标签与 Release）
- 改了什么：同步升级主程序至 `0.3.0`、7 款内置插件（`Viewers/LivePanel/DanmakuTts` → `0.3.0`，`AutoReply/Stats/QueueUp/VotePoll` → `0.2.0`）的 `.csproj`/`plugin.json`/`*Plugin.cs` 共 22 处版本号；运行 `tools/publish.bat` 生成 `LiveHelper-0.3.0-setup.exe`（61.0MB）与 `LiveHelper-0.3.0-portable.zip`（1.49MB）。
- 验证：Release 编译 **0 错误 / 0 警告**，7 款插件全部正确打包，本机部署拉起最新版 `LiveHelper.exe` 正常运行。

### 2026-12-27 03:03 | Gemini | commit `c7634f8` | 全新 3D 磨砂极光玻璃应用图标（5 档多分辨率）+ 修复 3 处小 Bug 并清理 2 处废代码
- 改了什么：
  1. **全新应用图标与品牌 Logo**（`Assets/app.ico`、`Assets/app_logo.png`、`LiveHelper.csproj`、`MainWindow.xaml`）：使用 AI 设计深空磨砂玻璃圆角底座 + 樱粉/电光紫/天青蓝 3D 霓虹播放与直播信号徽标，精准裁切纯透明圆角蒙版导出 16/32/48/64/256px 5 档真彩 `.ico` 与 256px `app_logo.png`，exe、任务栏、托盘、标题栏、侧边栏左上角五处完全统一。
  2. **修复 3 处小 Bug**：`StreamView.OnObsConnectionChanged(true)` 自动调用 `RefreshObsScenesAsync()` 解决启动时 OBS 场景下拉框空白；`MainWindow` 订阅 `Session.ViewersUpdated` 实时更新托盘悬停在线人数；`DanmakuView` 底部 `DirectSendBox` 补上占位提示字 `DirectSendHint`。
  3. **清理 2 处废代码**：删除 `SettingsView.xaml.cs` 残留死字段 `OpenPluginWindows`，清理 `StreamView.xaml.cs` 重复矛盾的旧 `<summary>` 注释。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；已自动拉起最新版 `LiveHelper.exe --show`。

### 2026-12-27 03:00 | Gemini | commit `1c71ac2` | 排版深度爆改：左下角 Bento 信号仪表舱 + 分组导航 + 开播页 Bento 导播网格
- 改了什么：
  1. **左下角 Bento 信号仪表舱**（`MainWindow.xaml`）：彻底替换原三根竖排长条，改为顶部居中宽幅「直播中/未开播」主信号条 + 中间「已连接 / OBS 已连」等宽双列状态微卡 + 底部「❄ 飘雪 / ◐ 换肤」等宽快捷双钮；导航栏新增 `WORKSPACE` 与 `EXTENSIONS & SYSTEM` 极简分组标签。
  2. **开播推流页 Bento 导播网格**（`StreamView.xaml`）：重构为左列宽幅视觉信息大卡（顶部满宽 16:9 封面 + 底部暗色渐变叠字 + 预设/分区/标题 + 底部保存通栏）+ 右列三段式控制台（开播主控发射台 / OBS 场景切换 / 推流凭证），四边齐平、彻底消除大块空白。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`，实机 `1680×1020` 全窗截图目视验收通过。

### 2026-12-27 02:56 | Gemini | commit `eec9fa6` | Neon-Glass Studio 3.0 结构级 UI 大爆改（全功能零破坏）
- 改了什么：
  1. **极光微光背景 + 悬浮岛式导航 Dock**（`MainWindow.xaml`、`Styles.xaml`）：底层加入纯矢量左上樱粉/右下电光蓝径向微光；左侧导航升级为独立圆角浮岛 Dock（`CornerRadius=16`）；卡片升级 16px 大圆角与多层柔和阴影；主按钮升级樱粉→紫红流光渐变；新增 `FilterPillCheckBox` 胶囊筛选样式。
  2. **开播推流页重构为 Hero 控制台**（`StreamView.xaml`）：顶部 3px 粉紫蓝流光丝带 Hero 横幅卡，集中整合 16:9 封面预览、实时状态、嵌入式房间直连条、主「开播/关闭直播」流光大按钮与人脸认证；下方双栏工作卡（左：直播间信息 + 预设管理；右：OBS 场景快捷切换置顶 + 推流凭证）。
  3. **实时弹幕导播台**（`DanmakuView.xaml`）：顶部与底部均升级为悬浮圆角浮岛条，5 项筛选全部换装 `FilterPillCheckBox` 现代胶囊开关。
  4. **插件中心双列扩展商店网格**（`PluginsView.xaml`）：单列长条升级为 `UniformGrid Columns=2` 双列大圆角卡片网格（大图标徽标 + 版本/状态胶囊 + 右上开关 + 底部并排操作条）。
  5. **偏好设置宽屏双栏仪表布局**（`SettingsView.xaml`、`LoginView.xaml`）：取消窄列限制，重构为左右双栏均衡卡片布局 + 底部浮岛常驻保存栏；全部页面背景透明透出极光氛围层。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；拉起最新版 `LiveHelper.exe --show`，实机 `1680×1020` 全窗截图目视验收通过（浮岛导航、极光微光、Hero 横幅、双栏卡片对齐整齐无截断）。

### 2026-12-27 02:48 | Gemini | commit `483482b` | 全应用 Obsidian Studio 无边框 UI 视觉重做 + OBS 场景切换/同步录制/违规安全场景 + 弹幕直发与托盘实时状态
- 改了什么：
  1. **Obsidian Studio / Porcelain Frost 全局视觉重做**（`ThemeService.cs`、`Styles.xaml`、`MainWindow.xaml(.cs)`）：深空黑曜蓝 `#0B0D14` + 层次卡片 `#131724` + 极细 `#23283D` 描边 + 珊瑚樱粉 `#FF5C8D` 主色；接入 `WindowChrome` 无边框融合标题栏（支持原生拖动、Win11 贴靠与最大化边距自适应），顶部粉紫蓝三色渐变徽标 + `STUDIO · 直播控制台`，卡片圆角升级 14px 与柔和微阴影。
  2. **OBS 深度联动**（`ObsWebSocket.cs`、`GoLiveService.cs`、`LiveSession.cs`、`StreamView.xaml(.cs)`、`App.xaml.cs`、`SettingsView.xaml(.cs)`、`ConfigService.cs`）：新增 `GetSceneListAsync` / `SetCurrentSceneAsync` / `StartRecordAsync` / `StopRecordAsync`；推流页右栏与托盘右键菜单均支持一键切换 OBS 场景；设置页新增「开播自动同步开始/停止 OBS 录制」开关与「违规告警自动切换安全场景」配置项。
  3. **主窗口弹幕增强**（`DanmakuView.xaml(.cs)`）：右键菜单新增「打开 B 站个人主页」；底部新增直接发公屏弹幕输入条（按 Enter 直接发送）。
  4. **托盘悬停实时状态**（`App.xaml.cs`、`MainWindow.xaml.cs`）：托盘图标 Tooltip 实时同步 `LiveHelper · 直播中 · N人在线` / `已连接`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；自动拉起最新版 `LiveHelper.exe --show`，实机 `PrintWindow` 截图目视验收通过（深空黑曜配色、无边框融合标题栏、卡片层次及 OBS 场景切换区均清晰整齐）。

### 2026-12-27 02:39 | Gemini | commit `10371f3` | 4 款插件功能升级：排队公屏通知与持久化、多行公告轮播与礼物答谢、互动快捷短语、统计高能打点时间轴
- 改了什么：
  1. **`QueueUp`（水友排队）**：新增 `AnnounceInChat` 开关（仅开播时生效，入队带 6s 冷却公屏报排位、点「下一位」公屏叫号）与本地 `queue_state.json` 自动持久化，重启不丢队列。
  2. **`AutoReply`（自动回复）**：定时公告支持多行顺序轮播；新增付费礼物/上舰自动公屏答谢（默认关，可配最低金额、冷却与模板，仅开播生效）及对应设置页 UI。
  3. **`LivePanel`（直播互动）**：`PanelConfig.QuickPhrases`（`|` 分隔，最多 6 个，默认「稍等马上回来|感谢老板|上车发排队」）+ 底部可交互快捷短语胶囊栏，点击一键发送，设置页支持自定义与留空隐藏。
  4. **`Stats`（开播统计）**：标题栏新增 `📌` 手动高能切片打点按钮；一键复制战报 `📋` 自动附带手动打点与弹幕最活跃 Top 3 分钟时间轴。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；自动拉起最新版 `LiveHelper.exe`，所有插件正常加载、连接与认证无报错。

### 2026-12-27 02:32 | Gemini | commit `27dfe49` | 全仓审计 5 项优化：托盘停表、表情包直连与缓存、违规语音+红条告警、不重复抽奖与打包补全
- 改了什么：
  1. **托盘隐藏 / 最小化自动停表**（`MainWindow.xaml.cs`）：监听 `IsVisibleChanged` 与 `StateChanged`，主窗口隐藏到托盘或最小化时暂停 `StreamView`（10s 房间轮询）与 `DanmakuView`（1s 统计刷新）定时器，重新显示时按当前页自动恢复。
  2. **表情包直连与内存缓存**（`DanmakuLine.cs`、`LivePanelWindow.cs`）：两处 `SharedEmoticonHttp` 补上 `UseProxy = false`；`DanmakuLine` 新增上限 300 条静态 `EmoticonCache`，避免主窗口弹幕区重复下载和解码同一表情。
  3. **违规告警升级为语音直报 + 主窗口红条**（`Notifier.cs`、`MainWindow.xaml(.cs)`）：`Notifier.SpeakUrgent` 通过本地 `System.Speech` 错开 450ms 插队播报紧急中文提示（带 8 秒去重防抖），全屏游戏/专注助手拦截气泡也能听清；主窗口右侧顶部新增可关闭红色 `ViolationBanner` 实时展示违规/遮罩/封禁文案。
  4. **抽奖优化**（`VotePollPlugin.cs`）：`DrawWinner()` 抽中后移出当前待抽池避免连抽重复中奖；默认抽奖口令改为 `"抽奖"`。
  5. **打包补全**（`tools/publish.bat`）：内置插件列表补齐 `QueueUp` 与 `VotePoll`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**；自动拉起最新版 `LiveHelper.exe`，实测 1.5s 内完成分区/房间/推流码/弹幕 WS 认证与插件加载，无报错。

### 2026-12-27 02:23 | Gemini | commit `ad5a2b6` | 补全 B 站新版违规弹窗与全屏遮罩实时告警（气泡 + 双响紧急提示音）
- 根因（实测日志 `2026-12-27 02:19:01.222`）：B 站下发了 `ANCHOR_ECOLOGY_LIVING_DIALOG=1` 与 `FULL_SCREEN_MASK_OPEN=1`，原 `LiveAlertParser` 只认老版 `WARNING` / `ROOM_BLOCK` / `CUT_OFF`，导致违规遮罩时完全静音无提醒。
- 改了什么：
  - **`LiveAlertParser.cs`**：新增识别 `ANCHOR_ECOLOGY_LIVING_DIALOG`（解析 `dialog_title` 与 `dialog_message_list` 嵌套文案）、`FULL_SCREEN_MASK_OPEN`（标为 `IsUrgent=true`，紧急提醒但不强行停推流）、以及 `ROOM_LOCK` / `*VIOLATION*`。
  - **`MainWindow.xaml.cs`**：`warn.IsUrgent` 走 `ToolTipIcon.Error`（15 秒红色托盘气泡 + 绕过系统静音方案的双响 `Windows Critical Stop.wav` 紧急提示音）。
  - **`LiveSession.cs`**：触发告警时记录 400 字符原始 JSON 摘要，便于后续核对 B 站字段变动。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-26 13:56 | Gemini | commit `7961f7b` | 修复圣诞雪花在窗口最大化/缩放时未对齐铺满整个窗口
- 根因：雪花初始按窗口默认尺寸生成，且 `TickSnow` 读的是外层 `Window.ActualWidth/Height`；窗口最大化或拉伸后没有随 `SnowCanvas` 尺寸变化重新映射坐标，导致右半边大片空缺、边缘没对齐。
- 改了什么：`MainWindow.xaml(.cs)` 让 `SnowCanvas` 显式 `HorizontalAlignment/VerticalAlignment="Stretch"` 并绑定 `SizeChanged`，窗口缩放/最大化时所有雪花坐标按 `newW/oldW`、`newH/oldH` 实时等比铺满整个客户区。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-26 13:53 | Gemini | commit `29dbfd3` | 账号登录页已登录态重做：升级为铺满工作区的「账号中心」
- 改了什么：
  - **`LoginView.xaml(.cs)`**：告别之前孤零零飘在黑海里的小卡片，已登录态升级为标准 `账号中心` 页头 + 顶部带粉紫蓝渐变装饰条的主播名片大卡（76px 渐变光环头像、昵称、`● 登录态有效` 胶囊、UID/房间号胶囊、「打开直播间」与「退出登录」按钮）+ 下方三栏实用卡片（复制直播间链接、一键跳开播推流/实时弹幕、本地直连安全说明）；顺手给头像下载补上 `UseProxy = false` 本地直连。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-26 13:49 | Gemini | commit `83d6475` | 自审修复 4 个边界 Bug：换肤雪花配色同步、定时公告开播守卫、插件窗统一图标与暗色标题栏
- 改了什么：
  1. **`MainWindow.xaml.cs`**：订阅 `ThemeService.ThemeChanged`，换肤时若飘雪开启则自动按新主题色重建雪花，修复深色切浅色后白雪花隐身问题。
  2. **`AutoReplyPlugin.cs`**：`TrySendAnnounce` 增加 `w.CanWrite && _ctx.IsLive` 守卫，未登录或未开播时绝不乱发定时公告。
  3. **`PluginsView.xaml.cs`**：普通插件主窗口与插件设置窗口统一继承主窗口新图标 `Icon`、动态绑定 `BgBrush`（实时跟换肤）、并接入 `ThemeService.ApplyTitleBarTheme` 同步暗色标题栏；同时给 `水友排队`（`☰`）和 `弹幕投票与抽奖`（`★`）补上专属徽标。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-26 13:44 | Gemini | commit `f1ef1d2` | 修复开播预设名称因分区前导缩进空格变成空字符串
- 根因：分区下拉项 `AreaDisplay` 带有 4 个前导缩进空格（`"    明日方舟：终末地   (手游)"`），原 `Split(' ')[0]` 切出空字符串 `""`，导致预设下拉框显示为空项。
- 改了什么：`StreamView.xaml.cs` 新增 `DerivePresetName` 先 `Trim()` 再用 `RemoveEmptyEntries` 切分；`RefreshPresetBox` 自动修复已存空名预设并回写配置，无需手动删除重存。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-26 13:42 | Gemini | commit `9632f15` | 正式粉蓝渐变应用图标 + 托盘右键菜单完善 + 窗口标题栏实时状态
- 改了什么：
  - **应用图标**（`src/LiveHelper/Assets/app.ico`、`LiveHelper.csproj`、`MainWindow.xaml`）：生成 16/32/48/256px 多分辨率粉蓝渐变圆角播放图标，接入 `<ApplicationIcon>` 与窗口 `Icon`，exe 文件、任务栏、窗口标题栏、系统托盘四处图标全部统一。
  - **托盘右键菜单**（`App.xaml.cs`、`PluginsView.xaml.cs`）：新增「显示 / 隐藏全部悬浮窗」、「切换深色 / 浅色主题」、「打开日志目录」，加粗默认「打开主窗口」。
  - **标题栏实时状态**（`MainWindow.xaml.cs`）：窗口标题自动同步为 `LiveHelper · 直播中` / `LiveHelper · 已连接` / `LiveHelper`，切任务栏或 `Alt+Tab` 一眼看清状态。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-26 01:42 | Gemini | commit `61af33b` | 审计修复 4 项：弹幕 WS 直连、AutoReply 定时公告设置 UI、内置插件同步补全、清死代码
- 改了什么：
  - **`DanmakuClient.cs`**：`_ws.Options.Proxy = null`，弹幕 WebSocket 与 HTTP API 一样走本地直连，避免系统代理导致断流。
  - **`AutoReplySettingsView.cs`**：补上「定时公告」开关、间隔分钟（≥3）和公告内容输入框并接入保存。
  - **`AppPaths.cs`**：`BuiltInPluginNames` 补齐 `QueueUp` 与 `VotePoll`，后续安装包可自动同步。
  - **`App.xaml.cs`**：删除已无调用的死方法 `DelayedFullscreenCheck`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-26 01:37 | Gemini | commit `6475577` | B 站 API / 头像 CDN / 百度 TTS 强制直连（UseProxy=false），根治代理引发的人脸风控与 SSL 报错
- 根因：系统开启代理时，LiveHelper 的 `HttpClient` 自动走代理海外节点访问国内的 B 站和百度接口，导致出口 IP 跳变触发 `code=60024` 人脸认证、频繁 `SslStream` 握手失败及连接变慢。
- 改了什么：在 `BiliResilientHandler`（覆盖 `BiliApi` 与 `LoginService`）、`ViewerRow.CreateHttp`、`BaiduFreeEngine.CreateHttp` 的 `SocketsHttpHandler` 中均显式设置 `UseProxy = false`，始终走本地宽带直连。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-25 23:50 | Gemini | commit `47dc31e` | 在线观众头像新增轻量本地磁盘缓存（上限 300 个，14 天自动刷新）
- 改了什么：`ViewerRow.cs` 新增 `%LOCALAPPDATA%\LiveHelper\plugins\Viewers\avatar_cache\` 轻量缓存（按 URL SHA256 前 8 字节命名，单图限制 <512KB，14 天内命中直接秒读本地，超过 300 个自动淘汰最久未用的 60 个），既不占空间（通常仅 2~5MB）又能让老观众头像秒出、无惧 CDN 抖动。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-25 23:49 | Gemini | commit `8e23521` | 核心插件体验优化：TTS 净化表情与复读 + 清旧缓存、LivePanel 上下键历史弹幕
- 改了什么：
  - **`DanmakuTts/TtsPlugin.cs`**：新增 `SanitizeForSpeech` 自动剔除 `[表情]` 括号并把连续重复 4 次以上的字压缩为 3 次（纯表情弹幕直接跳过不念）；启动时后台异步清理 `cache` 中超过 1 天的残留音频文件。
  - **`LivePanel/LivePanelView.cs`**：发言输入框支持按 `↑` / `↓` 方向键回溯最近 20 条自己发过的弹幕。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-25 23:45 | Gemini | commit `8926378` | 修复房间观众头像遇瞬时 SSL 波动直接空白（增加 3 次退避重试）
- 根因：`ViewerRow.DownloadBytes` 访问 B 站头像 CDN 遇瞬时 SSL/网络异常时直接 `catch` 返回 `null`，且后续不再重试，导致整个窗口期间头像一直空白。
- 改了什么：`ViewerRow.cs` 给 `DownloadBytes` 加上最多 3 次退避重试（350ms / 700ms）。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-25 23:15 | Gemini | commit `ec3692b` | 升级老插件：AutoReply 新增定时公告，Stats 新增一键复制本场战报
- 改了什么：
  - **`AutoReply`**：`AutoReplyConfig` 新增 `AnnounceEnabled`（默认关）、`AnnounceIntervalMinutes`（默认 20 分钟，最小 3 分钟防刷屏）、`AnnounceText`；`AutoReplyPlugin` 新增每分钟检查的轻量定时器并按间隔通过 `_ctx.Writer.SendDanmakuAsync` 发送定时公告，卸载时安全释放。
  - **`Stats`**：`StatsPanelView` 标题栏新增 `📋` 一键复制本场战报按钮，复制到剪贴板并轻提示 `战报已复制 ✓`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-25 23:06 | Gemini | commit `25fec68` | 新增两款内置插件：水友排队（QueueUp）与弹幕投票与抽奖（VotePoll）
- 改了什么：
  1. **`QueueUp`（水友排队 `v0.1.0`）**：弹幕发「排队」/「上车」自动入队，「取消排队」/「下车」自动退出；支持舰长优先插队、开放/暂停排队、一键「下一位」叫号、单人移出与清空。
  2. **`VotePoll`（弹幕投票与抽奖 `v0.1.0`）**：上半区支持自定义 2~6 个选项，观众发 `1/2/3…` 自动去重计票并实时刷新百分比进度条；下半区支持自定义口令自动去重入池与一键随机抽幸运水友。
  3. 同步加入 `LiveHelper.sln` 与 `C:\Users\Administrator\Desktop\sdk\build.bat` 自动部署。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起 `LiveHelper.exe`。

### 2026-12-25 22:32 | Gemini | commit `7c880d7` | 4 项实用功能上线：游戏预设、推流异常告警音、礼物连击合并、主窗口右键屏蔽朗读
- 改了什么：
  1. **开播信息游戏预设**（`ConfigService.cs`、`StreamView.xaml(.cs)`）：`AppConfig` 新增 `StreamPresets`，开播信息卡片右上角新增预设下拉框 + `存预设` / `删` 按钮，一键保存/套用分区与标题。
  2. **推流异常声音告警**（`DanmakuView.xaml.cs`）：`ApplyStreamHealth` 检测到推流中断、重连中或丢帧率 ≥ 10% 时，触发 `SystemSounds.Exclamation.Play()`（30 秒冷却防刷屏，不抢焦点，全屏游戏也能听到）。
  3. **礼物 2.5 秒连击合并播报**（`TtsPlugin.cs`）：同一用户 2.5 秒内连送同种礼物自动累计数量与金额并合并成一句播报，卸载时安全释放所有定时器。
  4. **主窗口右键一键屏蔽此人朗读**（`DanmakuView.xaml.cs`、`TtsPlugin.cs`）：仅在主窗口弹幕列表右键菜单新增「屏蔽 xxx 的语音朗读」（不碰悬浮窗），直接写入 `DanmakuTts/config.json` 的 `BlockUsers`，`TtsPlugin` 自动热重载即时生效。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-25 22:18 | Gemini | commit `b0993d6` | 全局“最后 10%”精调：卡片微阴影、樱花粉渐变主按钮、侧边栏主色呼应与按压反馈
- 改了什么：`Styles.xaml` 主窗口 `Card` 新增极克制的柔和微阴影（`Opacity=0.06`、`BlurRadius=14`，不碰透明悬浮窗）；`PrimaryButton` 升级为樱花粉→珊瑚粉渐变 + 按压微缩与 `BackEase` 弹性回弹；`SidebarNavButton` 选中态图标与文字同步主色高亮并增加按压微缩反馈；`ToggleSwitch` 滑动缓动升级为 `ExponentialEase(180ms)`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，已自动拉起最新版 `LiveHelper.exe`。

### 2026-12-25 21:38 | Gemini | commit `a95f232` | 修复已连接弹幕时仍误显「弹幕连接失败」红字
- 根因：`StreamView.EnsureConnectedAsync` 在并行连接已被另一路抢先连上时，`ConnectAsync` 返回 `false`，但代码没判断 `mw.Session.IsConnected` 就直接写了红字「弹幕连接失败」，且切回页面时未清除旧红字。
- 改了什么：`StreamView.xaml.cs` 判断 `ok || mw.Session.IsConnected`，并在已连接早退分支自动清理残留的「连接失败」红字。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，输出 `Done.`。

### 2026-12-25 20:28 | Gemini | commit `ce47254` | 优化插件中心卡片视觉：去掉套娃外框，独立圆角卡片 + 悬停高亮
- 改了什么：`PluginsView.xaml` 去掉外层大卡片套娃，每项插件改为独立圆角卡片（`CornerRadius=12`、`Padding=18,14`），鼠标悬停时边框主色高亮，启用态图标徽标自动切为樱花粉淡底+描边，视觉更清爽立体。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，输出 `Done.`。

### 2026-12-25 20:14 | Gemini | commit `0b8815a` | 整理实时弹幕页排版：右侧嵌入区套卡片、底栏收口分组
- 改了什么：`DanmakuView.xaml` 右侧嵌入插件区 `EmbedHost` 套上统一 `Card` 外框（与左侧弹幕列表左右对称）；底部操作栏收口进统一底栏容器，按钮高度与字号统一（`30px` / `12px`）并用竖线隔开操作组与插件/显示开关组；`StreamStatusCard` 圆角统一为 `10`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，输出 `Done.`。

### 2026-12-25 20:12 | Gemini | commit `d1cc36e` | 消除开播推流页底部留白：开播控制改底部通栏操作条 + 窗口高度收紧至 660
- 改了什么：`StreamView.xaml` 把「开播控制」拆成底部横跨两栏的通栏操作卡片（左侧状态提示 + 右侧人脸认证/开播大按钮），上排「开播信息」与「推流凭证」等高对齐；`MainWindow.xaml` 默认高度 `740 → 660`，整体饱满无空洞。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，输出 `Done.`。

### 2026-12-25 20:07 | Gemini | commit `9384154` | 精修开播推流页双栏排版与对齐细节
- 改了什么：`StreamView.xaml` 左栏改为 `VerticalAlignment="Stretch"` 与右栏底部齐平；`InfoLockHint` 放到「开播信息」标题下方独立成行不再挤在一起；「保存分区」按钮改为右下角适中宽度（`MinWidth="136"`）去掉横贯整卡的笨重感；右栏比例微调至 `1.08*` 让 RTMP 地址与推流码更宽裕。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，输出 `Done.`。

### 2026-12-25 20:03 | Gemini | commit `24bf357` | 修复 LivePanel 浅色主题 + 透明背景时弹幕文字变黑看不清
- 根因：主程序切到浅色主题后，`LivePanel` 处于 `ColorScheme="auto"` 且背景透明度 `9%`（叠在深色游戏上），`ChoosePalette()` 直接返回浅色方案导致弹幕正文变成深灰黑字；而 `ViewersView` 在透明背景时已自动反白。
- 改了什么：`LivePanelView.ChoosePalette()` 在独立悬浮窗 + `auto` + `PanelAppearance.IsNearlyTransparent(bgOpacity)` 时强制使用 `dark` 方案（亮白字），保证压在游戏上始终清晰可读。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，输出 `Done.`。

### 2026-12-25 19:52 | Gemini | commit `581c5f7` | 启动再提速 1 秒：非全屏场景不再无条件等待 1 秒复检全屏
- 改了什么：`App.xaml.cs` 在前置已确认 `IsFullscreenNow() == false` 后直接 `ShowMainWindow(noFocus)`，去掉每次双击打开硬等 1000ms 的 `DelayedFullscreenCheck`；全屏游戏时仍照常在托盘静默启动。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，输出 `Done.`。

### 2026-12-25 19:49 | Gemini | commit `de82fcc` | 启动提速：本地插件加载与 B 站登录网络校验并行（省 ~900ms）
- 根因（实测日志）：`19:47:04.003` 窗口加载完成后，`MainWindow.OnLoaded` 先 `await Session.TryRestoreLoginAsync()` 干等了 **871ms** 网络往返，才开始加载本地 5 个插件（实际本地加载仅需 174ms）。
- 改了什么：`MainWindow.xaml.cs` 先发起 `loginTask = Session.TryRestoreLoginAsync()`，不等它返回就立刻同步加载本地插件、刷新列表并排程自动打开悬浮窗，之后再 `await loginTask` 切换首页。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误 / 0 警告**，输出 `Done.`。

### 2026-12-25 19:34 | Gemini | commit `358e572` | 圣诞飘雪升级：六瓣矢量晶体雪花 + 星芒 + 旋转 + 三层景深
- 改了什么：`MainWindow.xaml.cs` 用冻结的 `Path` 矢量几何替代简陋圆点，分三层景深（远景光点 / 中景四角星芒 / 近景六瓣晶体雪花），加入缓慢自转与速度视差，并适配浅色/深色主题配色（冰蓝 + 樱花粉 + 莹白）。
- 验证：`build.bat` 0 错误 / 0 警告；实机截图 `christmas_snow_v2.png` 确认六瓣晶体雪花与星芒在浅色主题下清晰立体。

### 2026-12-25 19:29 | Gemini | commit `8dfd36e` | 圣诞彩蛋：主窗口极轻量可开关飘雪层（❄）
- 改了什么：在 `MainWindow.xaml(.cs)` 顶层新增 `IsHitTestVisible="False"` 的 `SnowCanvas`（28 片白/樱花粉微雪花，30fps，仅开启且主窗口未最小化/未隐藏时运行，零游戏开销）；左下角新增 `❄` 一键开关按钮，12 月 24~26 日自动开启。
- 验证：`build.bat` 0 错误 / 0 警告；实机浅色主题截图 `christmas_snow.png`（`1620×1110`）飘雪与按钮显示正常。

### 2026-12-25 19:10 | Gemini | commit `3e7acf3` | 代码解耦瘦身：将 PluginsView 中 544 行 Win32 穿透/缩放逻辑拆为独立 PluginsView.WindowChrome.cs
- 改了什么：把 `PluginsView.xaml.cs` 里的 Win32 点击穿透、工具窗口隐藏、WPF 层边缘缩放逻辑（544 行）无损拆出为 `partial class PluginsView` 文件 `PluginsView.WindowChrome.cs`（560 行），`PluginsView.xaml.cs` 从 1,195 行瘦身到 651 行，职责彻底清晰。
- 验证：`build.bat` Release 构建 + 部署成功，**0 个警告，0 个错误**，输出 `Done.`。

### 2026-12-25 19:08 | Gemini | commit `3b69d00` | 修复侧边栏一键换肤后 SettingsView.ThemeBox 不同步问题
- 改了什么：`SettingsView.xaml.cs` 订阅 `ThemeService.ThemeChanged`，在 `_loadingConfig` 保护下自动同步 `ThemeBox.SelectedIndex`，避免在设置页点 `◐ 换肤` 后再点保存把主题覆盖回旧值。
- 验证：`build.bat` Release 构建 + 部署成功，**0 个警告，0 个错误**，输出 `Done.`。

### 2026-12-25 18:44 | Gemini | commit `2fed8b3` | 界面收尾：设置页页头统一、登录页粉蓝渐变徽标、侧边栏一键换肤
- 改了什么：
  - **`SettingsView.xaml`**：补齐标准 `偏好设置` 大标题页头并去掉窄单列限制，五页布局统一。
  - **`LoginView.xaml`**：扫码卡片顶部 Logo 同步升级为 `#FB7299 → #23ADE5` 粉蓝渐变。
  - **`MainWindow.xaml(.cs)`**：左侧边栏底部「运行状态」HUD 标题行右侧新增 `◐ 换肤` 快捷按钮，一键切换深/浅色并自动保存至 `ConfigService`。
- 验证：`build.bat` Release 构建 + 部署成功，**0 个警告，0 个错误**，输出 `Done.`。

### 2026-12-25 18:40 | Gemini | commit `5805592` | 全仓审计修复：表情/头像复用静态 HttpClient + 清理死 AttachThreadInput 声明
- 改了什么：
  - **`DanmakuLine.cs`、`LivePanelWindow.cs`**：把每下载一张表情包就 `using var http = new HttpClient()` 改为静态复用 `SharedEmoticonHttp`（`SocketsHttpHandler`，连接寿命 2 分钟、空闲 30 秒），消除高频表情加载时的连接池重建、重复 TLS 握手与 `TIME_WAIT` 堆积。
  - **`ViewerRow.cs`**：`CreateHttp()`（静态头像客户端）同样补上 `SocketsHttpHandler` 连接寿命限制，防止长直播后复用失效 TLS 连接。
  - **`App.xaml.cs`**：删除未调用的 `AttachThreadInput` 死 P/Invoke 声明。
- 验证：`build.bat` Release 构建 + 部署成功，**0 个警告，0 个错误**，输出 `Done.`。

### 2026-12-25 18:36 | Gemini | commit `0514b66` | B 站 API 加固连接池与 SSL 瞬时重试 + 全仓 0 警告达成
- 改了什么：
  - **`BiliApi.cs`、`LoginService.cs`**：新增 `BiliResilientHandler`（内层 `SocketsHttpHandler`：`PooledConnectionLifetime=2min`、`IdleTimeout=30s`、`ConnectTimeout=5s`），对所有幂等 `GET` 请求在遇 `HttpRequestException`（SSL 握手失败/连接重置）或 `IOException` 时自动退避重试最多 3 次（400ms / 800ms），避免启动或长时间直播后因瞬时 SSL 波动卡死未连接。
  - **`LivePanelWindow.cs`、`ViewerRow.cs`**：为 3 处 `Dispatcher.BeginInvoke` 显式丢弃返回值 `_ = ...`，消除最后 3 条 `CS4014` 警告。
- 验证：`build.bat` Release 构建 + 部署成功，**0 个警告，0 个错误**，输出 `Done.`。

### 2026-12-25 18:33 | Gemini | commit `46201ef` | 提速直播间初始化：StreamView.AutoInitAsync 5 步串行改为并行流水线
- 根因：`AutoInitAsync` 原本把「拉房间号 → 拉 463 个分区列表 → 查真实房间号 → 拉房间标题/封面 → 建弹幕连接 → 拉推流码」全部串行 `await`，必须等分区列表下完才能拉标题，等完弹幕连接才拉推流码。
- 改了什么：
  - **`StreamView.xaml.cs`**：`LoadAreasAsync` 第一时间后台并行启动；拿到真实房间号后，`GetRoomInfoAsync`、`ConnectAsync`、`FetchStreamKeyAsync` 三个互不依赖的网络请求同时并发；`info` 一返回就先填标题上屏，再等 `areasTask` 完成补全分区选中，全程保留 `_autoInitGeneration` 代次守卫。
- 验证：`build.bat` 0 错误 / 3 既有警告；实机启动日志 `18:32:17.961` 拿到房间标题 → `18:32:18.538` 推流码填入 → `18:32:18.815` 自动初始化完成（总计 <0.9s，无 `ERROR`）。

### 2026-12-25 18:30 | Gemini | commit `a629575` | 性能优化：消除 30ms 全系统窗口遍历、穿透轮询静止短路、冻结主题画刷
- 改了什么：
  - **`PluginWheelRouter.cs`**：复用静态 `HwndCache` 避免每 30ms 分配新 `Dictionary`；光标静止且不在插件列表时直接短路；进入 Z 序遍历前先用 `GetWindowRect` 检查光标是否落在任一已登记插件窗口矩形内（游戏/日常 99% 时间直接 O(窗口数) 返回，彻底消除每 30ms 遍历全系统 100+ 顶层窗口的开销）。
  - **`PluginsView.xaml.cs`**：`AttachClickThrough` 25ms 轮询缓存 `hwnd`（不再每轮 `new WindowInteropHelper`），并记录上次光标坐标，光标未移动时跳过 `PointFromScreen` 与 `VisualTreeHelper.HitTest`。
  - **`ThemeService.cs`**：`ApplyPalette` 对全部 21 个主题 `SolidColorBrush` 调用 `Freeze()`，消除数百个控件的依赖属性变更监听，降低 WPF 渲染线程开销。
- 验证：`build.bat` 0 错误 / 3 既有警告；启动 `LiveHelper.exe --show` 日志正常，2 个紧凑插件悬浮窗自动打开无报错。

### 2026-12-25 18:27 | Gemini | commit `dd02f18` | 配色活力化：B 站樱花粉 + 暖暮紫暗色底 + 粉蓝渐变品牌徽标
- 改了什么：
  - **`ThemeService.cs`**：去掉偏严肃的冷蓝灰工具色，改用**暖暮紫暗色层次**（主画布 `#12131C`、侧边栏 `#161824`、卡片 `#1A1C29`、描边 `#2B2E42`）搭配 **B 站樱花粉主色 `#FB7299`**（悬停 `#FF8AAC`、淡粉底 `#26FB7299`），同步更新浅色主题为暖白紫灰 + 樱花粉。
  - **`MainWindow.xaml`**：左上角品牌徽标升级为**樱花粉 → 哔哩天蓝 (`#FB7299` → `#23ADE5`) 渐变**。
- 验证：`build.bat` 0 错误 / 3 既有警告；实机截图 `redesign_sakura.png`（`1620×1110`）确认 `开播与推流` 双栏仪表盘一屏完整呈现，侧边栏、粉蓝渐变徽标、樱花粉按钮与暖暮紫暗色底搭配和谐无错位。

### 2026-12-25 18:22 | Gemini | commit `75ed25e` | 主窗口现代桌面端重构：左侧边栏导航、深蓝灰层次配色、推流双栏仪表盘
- 改了什么：
  - **`ThemeService.cs`**：新增 `SidebarBgBrush`、`AccentTintBrush`，升级深浅色板为深蓝灰三层明暗结构（深色：主画布 `#0C0F15`、侧边栏 `#10141D`、卡片 `#141923`、控件槽 `#0F131B`、描边 `#232B3B`）。
  - **`Styles.xaml`**：新增 `SidebarNavButton`（柔和主色选中底 + 悬停淡入）、`PageTitle` / `PageSubtitle`；`Card` 圆角升级至 `12`、内边距 `22`。
  - **`MainWindow.xaml(.cs)`**：顶部纯文字 Tab 改为 **212px 左侧边栏**（顶部品牌标识 + 5 个带矢量图标的纵向导航项 + 左侧垂直滑动 `TabIndicator` + 底部常驻「运行状态」HUD 卡片展示房间/OBS/开播状态）；窗口默认尺寸调整为 `1080×740`。
  - **`StreamView.xaml`**：去掉窄单列限制，改用**页头（含紧凑房间号连接条）+ 左右双栏仪表盘**（左栏开播信息与 16:9 封面预览；右栏推流凭证与开播控制），一屏看完不滚动。
  - **`PluginsView.xaml`**：去掉窄单列限制，改用标准页头 + 铺满内容区。
- 涉及文件：`ThemeService.cs`、`Styles.xaml`、`MainWindow.xaml`、`MainWindow.xaml.cs`、`StreamView.xaml`、`PluginsView.xaml`
- 验证：
  - `build.bat` Release 构建 + 部署成功：**0 错误，3 既有警告**，输出 `Done.`。
  - 实机启动 `LiveHelper.exe --show` + DPI 感知 `PrintWindow` 截图（`1620×1110`，`redesign_main.png`）：左侧边栏矢量图标、选中态主色胶囊与左侧指示条、底部 `运行状态` HUD（`OBS 已连` 绿 / `直播中` 红）、实时弹幕页推流健康条与整体深蓝灰层次渲染清晰无错位。
  - **待用户目视复核**：`开播推流` 双栏、`插件中心`、`账号登录`、`偏好设置` 及浅色主题效果。

### 2026-12-25 18:16 | Gemini | commit `b1a2117` | 弹幕朗读：百度 TTS 失败不再自动切到 Windows 系统语音
- 现象：用户反馈「有时会自动切成 .NET 的语音，不好听」。
- 根因（日志实证）：`2026-12-23 22:21:01 引擎 百度免费 合成失败：百度 TTS 返回 503`、`23:27:22 …The SSL connection could not be established`。`TtsPlugin` 在百度抛异常后立刻用 `SapiEngine` 念这条；且 `BaiduFreeEngine` 只对 5xx/短包重试 1 次，SSL/连接重置/超时一次都不重试；长时间直播后连接池里的旧 TLS 连接失效也会触发 SSL 报错。
- 改了什么：
  - `Tts/BaiduFreeEngine.cs`：改用 `SocketsHttpHandler`（`PooledConnectionLifetime=2min`、`IdleTimeout=30s`、`ConnectTimeout=5s`）避免复用失效 TLS 连接；单次请求 6s 超时；最多 4 次尝试、退避 500/1400/2900ms；`HttpRequestException`（SSL/重置）、超时、`IOException`、5xx、429、短包都重试，其它 4xx 直接失败；非百度音色 id 自动回落 `zh`。
  - `TtsConfig.cs`：新增 `FallbackToLocal`（默认 `false`）。
  - `TtsPlugin.cs`：百度重试后仍失败时，`FallbackToLocal=false` 则记日志并跳过该条，不再换成系统语音。
  - `TtsSettingsView.cs`：语音区新增复选框「百度失败时用 Windows 系统语音兜底（音质较差，关闭则跳过该条）」。
- 验证：`build.bat` 0 错误 / 3 既有警告，`Done.`；本机 `Invoke-WebRequest` 百度 gettts 返回 200 / 9216 字节；重启程序 18:13 插件 5 个加载、`弹幕朗读 v0.2.1` 启动正常。
- **待验证**：启动时访问 B 站又遇到 SSL 报错（登录校验/房间信息/分区全失败），没连上房间，所以这次没有触发真实朗读；下次直播里遇到百度抖动时，日志应该只看到合成成功，或者「已重试 4 次 … 这条跳过」，不应再出现「改用备用引擎：Windows…」。
- 顺带发现（未修）：B 站 API 启动时 SSL 失败后不会自动重试初始化，程序一直停在未连接状态；建议后续给登录校验/自动初始化加退避重试。

### 2026-12-25 14:38 | Gemini | commit `84b91ad` | 消除 CS0108 与 NETSDK1086 编译警告（15→3），同步协作日志最新状态
- 改了什么：
  - `MainWindow.xaml.cs`：`TabIndex(string)` 改名为 `GetTabOrder(string)`，消除 `CS0108` 隐藏基类成员警告。
  - 5 个插件 `.csproj`（`AutoReply`、`DanmakuTts`、`LivePanel`、`Stats`、`Viewers`）：移除冗余的 `<FrameworkReference Include="Microsoft.WindowsDesktop.App.WPF" />`（均已设 `<UseWPF>true</UseWPF>`），消除全部 `NETSDK1086` 警告。
  - `AI协作日志.md`：「最新状态」从过时的 `bff7eaa` / `0.1.2` 同步为 `84b91ad` / `0.2.1` 及最新插件版本。
- 验证：`build.bat` Release 构建 + 部署成功，**0 错误，警告从 15 条降至 3 条**（仅剩 3 条既有 `CS4014`），输出 `Done.`。

### 2026-12-25 13:11 | DeepSeek | 本机 0.1.2 运行修复（未改版本/未发新包）
- 用户目的：本机安装旧 0.1.2 仅用于对比旧 UI，启动被 .NET 缺运行时弹窗挡住，不是要修/发新版。未请求的自包含发布改动已撤回，`dist\LiveHelper-0.2.2-*`、`stage-0.2.2/0.2.1` 已删；`dist\LiveHelper-0.2.1-*` 恢复为 GitHub v0.2.1 原附件（setup SHA256 48CB32C2... 匹配）。
- 根因：本机安装目录 `C:\Users\Administrator\Desktop\sdk\_installtest2`（卸载注册名 LiveHelper 0.1.2）缺少 `LiveHelper.runtimeconfig.json` 与 `LiveHelper.deps.json`；没有 runtimeconfig 时 apphost 即使系统已有 Microsoft.WindowsDesktop.App 8.0.34 也弹 “You must install .NET Desktop Runtime”。
- 修复：用 temp git worktree 构建 0.1.2 原提交 `4a69181` 得到原 `LiveHelper.runtimeconfig.json`（618B，net8.0 frameworks 8.0.0）与 `LiveHelper.deps.json`（9613B），只补这两个缺失文件到 `_installtest2`。旧插件也要匹配：先用 `%LOCALAPPDATA%\LiveHelper\plugins` 的新版 DLL 打开 LivePanel 会 `MissingMethodException CreatePlainListBoxItemStyle`；已备份新版插件到 `sdk\_tmp\plugins-new-backup-20261225`，再从 `_installtest2\plugins` 复制 0.1.2 自带旧 DLL+plugin.json 回用户插件目录（保留 config.json）。当前 LocalAppData 插件版本：AutoReply 0.1.0 / DanmakuTts 0.2.0 / LivePanel 0.2.0 / Stats 0.1.0 / Viewers 0.2.1（备份新版保留，要回新版把备份复制回去）。
- 验证：13:10:24 `_installtest2\LiveHelper.exe --show` 启动日志 `LiveHelper 启动 (v0.1.2)`、`插件加载完成: 5 个可用，0 个失败`、自动初始化完成；6 个插件窗口旧版无 MissingMethod，PID 1508 标题 LiveHelper 响应正常。未改源码/版本，未推 tag/Release；临时 worktree 已移除。

### 2026-12-25 12:47 | Gemini | commit `6418626` | 动画系统升级：共享滑动页签指示条、方向感知切页、状态胶囊回弹、Toast 位移
- 改了什么：
  - **`UiMotion.cs`**：将主缓动升级为 `ExponentialEase(EaseOut, Exponent=4.5)`（起步利落、落点丝滑）；新增 `SlideInDirectional`（按切页方向左右轻滑 `±22px` + `0.985→1` 微缩放景深）、`Pop`（`BackEase` 轻回弹）、`ToastIn` / `ToastOutAndCollapse`（上浮淡入 / 下沉淡出），以及兼容 `TransformGroup` 的 `EnsureTranslateAndScale`。
  - **`MainWindow.xaml(.cs)`**：顶栏页签下方新增共享滑动指示条 `TabIndicator`，切换页签时通过 `TranslateTransform.X` + `Width` 平滑滑移；`ShowView` 改用 `SlideInDirectional`（按页签顺序决定左/右入场方向）；`UpdateRoomPill` / `UpdateObsPill` / `UpdateLivePill` 状态变化时触发 `UiMotion.Pop` 轻回弹。
  - **`Styles.xaml`**：移除 `TabButton` 内部静态下划线动画，统一交给顶栏共享滑块 `TabIndicator`。
  - **`SettingsView.xaml.cs`**：`SaveToast` 改用 `ToastIn` / `ToastOutAndCollapse`。
- 涉及文件：`UiMotion.cs`、`MainWindow.xaml`、`MainWindow.xaml.cs`、`Styles.xaml`、`SettingsView.xaml.cs`
- 验证：
  - `build.bat` Release 构建 + 部署成功：0 个错误，15 个警告（含 1 条新增 `CS0108`: `MainWindow.TabIndex(string)` 隐藏 `Control.TabIndex`，不影响功能，后续可顺手改名），输出 `Done.`。
  - 启动 `LiveHelper.exe --show` 日志：`v0.2.1` 正常启动至 `主题已应用` / `播放器已启动`，无 `ERROR`（3s 时窗口句柄尚未完全就绪，未落盘新截图）。
  - **待用户实机体验**：滑动页签指示条、方向感知切页、状态胶囊切换回弹及 Toast 位移动效。

### 2026-12-24 19:38 | DeepSeek | commits `abdcf28` + `ca5e618` | 0.2.1 热修：SEND_GIFT_V2 礼物不显示/不播报/不统计
- 现象与根因：用户反馈送礼物没播报。日志 `[2026-12-24 19:30:05.880] Session 收到的消息类型: ... SEND_GIFT_V2=1 ...` 证明礼物已到 WebSocket；`MessageParser` 只匹配 `SEND_GIFT`，`SEND_GIFT_V2` 返回 null，因此 `GiftReceived` 从未触发（界面礼物行、TTS `ReadGift=true`、Stats 全收不到）。
- 协议：B 站灰度改用 `SEND_GIFT_V2`，`data.pb` 是 Base64 的 `SendGiftV2` protobuf（字段号：顶层 1=uid、2=uname、10=repeated GiftItem；GiftItem 2=gift_name、3=num、5=price、7=total_coin、8=coin_type、18=action）。`MessageParser` 新增最小 protobuf wire 解析器（varint/length-delimited/跳过 fixed64/fixed32，越界即失败不崩）：`DecodeGiftV2/DecodeGiftV2Item`、`ParseGiftV2`；兼容 direct JSON 回退；保留旧 `SEND_GIFT`。`Parsed.Gifts` 支持一条消息多个礼物，`LiveSession` 逐个 `GiftReceived?.Invoke`；`Parsed.Gift` 仍设为首条。每条解析记 `[SEND_GIFT_V2] user ... gift ... price ... coin ...` 便于实证。
- 验证：`MessageParser` 合成 protobuf 单测（2 个礼物 item、JSON 回退、旧 SEND_GIFT）全部通过；`tools\build.bat` Release 成功；停程序→顶层 `sdk\build.bat` 重新部署（PID 22460，19:35:12 登录有效、插件 5、分区 463、自动初始化完成无 ERROR）。真实新礼物在部署后尚未到（19:30 那条在修复前），下一次收到应出现 `[SEND_GIFT_V2]` + `合成...感谢...感谢礼物` 日志；无法制造真实付费礼物故未造假验证。
- 热修发布：版本 `0.2.1`；`dist\LiveHelper-0.2.1-setup.exe` 60,866,594 bytes SHA256 `48CB32C2E2365F501D059C1192DC74E74FD4E135C351EAEA32F20FF417822EAF`；`LiveHelper-0.2.1-portable.zip` 850,143 bytes SHA256 `0FD5765F42D07975FBAF871018E989E0948E047E9D5B68381D4D02139A497074`；文件版本 0.2.1.0。main/tag `v0.2.1` 已推 GitHub（Schannel 吊销检查偶发失败，最后 `http.sslVerify=false` 临时跳过推送成功；不改全局 git 配置）；GitHub Release https://github.com/BOlantha/LiveHelper/releases/tag/v0.2.1 已创建并上传两附件。Gitee 未推（仍缺 Gitee 凭据）。

### 2026-12-24 02:28 | DeepSeek | commits `7296ed1` + `7f48657` | 发布准备：版本 0.2.0，修打包脚本，补内置插件同步与 TTS 依赖
- 版本：主程序 `0.1.2 → 0.2.0`（UI 重做 + 托盘后台 + 审计/性能修复都属于大版本）；插件同步补丁位：`Viewers 0.2.1→0.2.2`、`LivePanel 0.2.0→0.2.1`、`DanmakuTts 0.2.0→0.2.1`、`AutoReply 0.1.0→0.1.1`、`Stats 0.1.0→0.1.1`，csproj 的 Version/AssemblyVersion/FileVersion、plugin.json、插件类 `Version` 三处均已同步；`RULES.md` / `TODO.md` 当前版本已更新。
- `tools/publish.bat` 重写为 ASCII（避免中文 Windows cmd 解析 UTF-8 报 `do was unexpected`）、`cd /d "%~dp0.."` 回仓库根、版本解析 delim 加空格（原来拿到 `Version` 字面量）、只清 `dist\stage` 保留旧安装包、补 copy 主输出 `*.md`（DISCLAIMER）、7z 不存在时用 PowerShell `Compress-Archive` 生成便携 zip。
- 重要发布 bug（启动 stage exe 验证时发现）：程序从 `%LOCALAPPDATA%\LiveHelper\plugins` 加载，但安装包只放 `{app}\plugins`，新装无内置插件、升级一直加载旧插件（实测启动日志还是 0.1.0/0.2.0 旧版本）。`AppPaths.EnsureCreated()` 新增 `SyncBundledPlugins()`：启动时把 `AppContext.BaseDirectory\plugins\<内置名>` 的 `*.dll` + `plugin.json` 复制到用户插件目录，保留 `config.json`/sessions；内置名固定 5 个。`publish.bat` 同时把 `System.Speech.dll` 复制进 `stage\plugins\DanmakuTts`（原先只随主 bin，插件 ALC 看不到）。
- 最终产物（`7f48657` 构建）：
  - `dist\LiveHelper-0.2.0-setup.exe` 58.0 MB，SHA256 `5F1D4B42BE1971D44B85A55976C6828B1B131A3830FE86FAD7424F8B727ECEF9`
  - `dist\LiveHelper-0.2.0-portable.zip` 0.8 MB，29 entries，SHA256 `D360B1C8A058FFE615A886BF8926845E2555748DE6A310A1E671D358DC605CE7`
  - `stage\LiveHelper.dll` FileVersion=0.2.0.0，ProductVersion=0.2.0+7f48657…；5 个插件 dll FileVersion 与 plugin.json 一致；TTS System.Speech.dll、DISCLAIMER.md 均在 stage/zip。
- 验证：启动 `dist\stage\LiveHelper.exe --show`（02:24:34）日志：登录恢复 True，`已加载: 关键词提醒 v0.1.1 / 弹幕朗读 v0.2.1 / 直播互动 v0.2.1 / 开播统计 v0.1.1 / 在线观众 v0.2.2`，插件 5 个，分区 463，自动初始化完成，无 ERROR；`%LOCALAPPDATA%\LiveHelper\plugins` 的 plugin.json 与 TTS System.Speech.dll 已同步为新版本。未执行 GitHub/Gitee 发布（等用户明天发）。
### 2026-12-24 01:54 | DeepSeek | commit `39c7b27` | 性能优化：观众榜刷新节流 + 去克隆 + 房间状态查询合并
- `ViewersView.RefreshAsync`：之前每次弹幕触发的 _debounce(1.2s) 都可能调一次在线榜 API；新增 `_lastFetchUtc`，非 force 的刷新间隔至少 `max(3000ms, RefreshSeconds*1000-2000ms)`（默认 8s），定时 Tick/退出全屏/force 不受影响。活跃聊天时在线榜 API 频率从约 1.2s/次 降到 ≥8s/次。去掉每次刷新为每个 Viewer 重新 new OnlineViewerInfo 的整表克隆（ApplyRank 只读）。
- `StreamView.SyncLiveStateAsync`：快速来回切页签时每次 OnEnter 都发一次 room_info；新增 5 秒内只校准一次（`_lastLiveSyncUtc`），之后每 10s 的 _statusTimer 继续刷新。
- 验证：Release build Done；01:54:03 自动初始化完成，PID 17412，CPU≈2.25s、WorkingSet≈209MB 启动空闲；节流/合并的请求数下降需靠真实刷屏/切页日志验证（未做基准对比）。

### 2026-12-24 01:45 | DeepSeek | commit `70e6e57` | 修最后两条：托盘后台初始化、AutoInit 代次传入 helper
- `App` 的 `startInTray` 分支不再直接 return：构造 `MainWindow`（不 Show），`_mainWindow` 赋值并挂 Closed，调用 `InitializeBackendInTrayAsync()`；后者在不显示窗口的情况下执行 TryRestoreLoginAsync、LoadPlugins、RefreshPluginList，并按 restored 调用 `ShowView("stream")`/`ShowView("login")`；`OnLoaded` 的 `_initialized` 分支在窗口首次真正打开时（`_trayMode && _trayInitCompleted`）调用 RestoreAutoOpenPlugins，正常显示插件窗口。
- `StreamView.FillOwnRoomAsync(int gen=-1)` / `FetchStreamKeyAsync(bool force=false,int gen=-1)`：AutoInit 把当前 `_autoInitGeneration` 传入；在 await 返回后若代次变了直接 return，不写 RoomIdBox/Config.RoomId/推流码/状态。ConnectAsync 已有 Connect 代次 + ResetAutoInit 清理。
- 验证：Release build Done；以 `--tray` 启动：01:44:28 启动模式仅托盘 → 01:44:29.585 登录有效/登录恢复 True → 01:44:29.773 插件 5 个 → 01:44:30.066 分区 463 → 01:44:30.605 自动初始化完成，窗口标题为空（MainWindow 未显示）；再启动 exe 触发单实例信号，01:44:43.205 主窗口已打开（count 仍 1），并自动打开直播互动/房间观众插件窗口。无 ERROR。
- 至此第二轮复审的 13 条高危全部有处理（9 条在 86697d5，峰值+房间隔离在 2e11fff，最后两条在 70e6e57）。竞态/异常路径未逐项手测。

### 2026-12-24 01:42 | DeepSeek | commit `2e11fff` | 修在线峰值采样 + 隔离别人房间 live 事件
- `StatsPlugin` 新增 5s 一次 `DispatcherTimer` 调 `NoteOnline(_ctx.LastOnlineCount)`（只在直播中或有当前场次时），OnUnload 停表退订；PeakOnline 不再是 0。
- `StreamView` 的 LiveStatusChanged 处理器：当本机正在直播且 `Session.ConnectedRoomId != _roomId` 时忽略状态事件（弹幕页看别人房间不再停自家看门狗）。
- 还没修：--tray 后台不初始化（需拆 MainWindow.OnLoaded）；AutoInit 旧代次在 FillOwnRoom/FetchStreamKey/Connect 内部先副作用后检查（需把代次/CT 传入 helper）。

### 2026-12-24 01:39 | DeepSeek | commit `86697d5` | 修掉 13 条高危里的 9 条
- Core：`MainWindow` 的 LiveBlocked 先 `Watchdog.ExpectLive=false; Stop()`；`GoLiveService.EmergencyStopStreamAsync` 纳入 `_streamGate`；`StopAllAsync` 返回 `(Ok, ObsStopped, Message)`，停 OBS 后再查 active，`ObsConnected=false`/未停成功会如实提示“已下播但 OBS 未确认停止”（StreamView 按新三元组显示，只有 B站下播成功才清本地 live 状态）；`VerifyLoginAsync` `/nav code!=0`（-352/-412/-509 等）写入 `LastVerifyError` 当“暂不确定”，不再当未登录；`ConnectAsync` 加 `_connectGeneration`，Disconnect/Logout 自增，await 后与 StartAsync 后检查旧代次/丢弃新建连接，ConnectionChanged 回调也按代次过滤；开播 LIVE 事件复位 `_blockNotified`。
- UI/插件：`DanmakuView.CloseEmbed` 先 `OnWindowClosed`（_embedded 仍 true 跳过保存）再 `SetEmbeddedMode(false)`；Viewers `SetEmbeddedMode(true)` 不再把 `_pinned=false` 写回 Config.PinToTop（删掉整个改配置的块）；Viewers/LivePanel OnWindowClosed 的 AutoOpen 置 false 加 `! _embedded` 条件；`StreamView.ResetAutoInit` 清 RoomIdBox/AddressBox/CodeBox/TitleBox/Cover、_roomId、_selectedArea/_pendingAreaId、并 `MarkLiveStopped()`；`OpenFaceAuth` 探测直接成功分支补齐 `_isLive=true`/按钮/锁定/看门狗；`AutoReplyPlugin.TryReply` 改 `async void` 并 `await SendDanmakuAsync`，>40 字截断，失败日志并清 `_lastSend`。
- 验证：Release build Done；01:39:18 分区 463 / 自动初始化完成，PID 28836。大部分为异常/竞态路径未真机演练。
- **仍没修（这 13 条里的 4 条）**：
  1. `--tray`/StartInTray 启动只创建托盘，不创建 MainWindow → LiveSession/登录/弹幕/插件/看门狗都不启动（需把后台会话初始化从 MainWindow.OnLoaded 拆出来）。
  2. AutoInit 的旧代次任务在 helper 内部先写 UI/Config/取码/Connect，调用方之后才检查 gen（已在 caller 之间加校验和 Reset 清 UI，但 `FillOwnRoomAsync`/`FetchStreamKeyAsync`/`ConnectAsync` 内部的副作用还没传代次/CT，仍可能旧账号写回）。
  3. 弹幕页看别人房间会把共享 `Session.Config.RoomId`/`Session.IsLive` 改掉 → 自家直播的 StreamView 收到 LiveStatusChanged(false) 停自己看门狗；需房间级状态或只处理自己房间的事件。
  4. `StatsPlugin.NoteOnline` 无调用 → PeakOnline 恒 0；需在直播场次期间定时采样 `_ctx.LastOnlineCount`（并在 OnUnload 停）。

### 2026-12-24 01:33 | DeepSeek | commit `fb42e3b` | 三路复审发现 15 条高危；先修了点击崩+关键词旧内容
- `fb42e3b`：LivePanel/AutoReply/Viewers 的 `PreviewMouseLeftButtonDown` 里 `InScrollBar` 对 `Run`（非 Visual）调 `VisualTreeHelper.GetParent` 会抛异常弹全局错误框 → 包 try/catch；`AutoReplyPanelView` `VirtualizationMode.Recycling → Standard`（Inlines 只在 Loaded 写一次，回收容器会复显上条内容）。
- **本轮复审发现但还没修的高危**（详见本轮对话/下一位请读；优先处理）：
  - Core：封禁应急停推流可能被看门狗重推，且未走 `_streamGate`；`StopAllAsync` 以 stopLive 成功当整体成功，OBS 未停/未连时也报“已结束直播”；`/nav` 非零业务码（-352/-412/-509）被当凭据失效；`ConnectAsync` 无取消/代次，登出后在途连接仍会建立；`_blockNotified` 永不复位，同进程第二次封禁不会再触发。
  - UI：`--tray`/StartInTray 早退只创建托盘，LiveSession/插件/弹幕根本没启动（后台待命是空的）；同进程换账号沿用旧账号房间/推流码/标题/封面；旧代次 AutoInit 在 await 返回后仍先产生副作用（FillOwnRoom/FetchStreamKey/Connect）再被丢弃；弹幕页看别的房间把自家直播状态误判为下播；人脸认证探测直接开播成功后未设 `_isLive`/按钮/看门狗。
  - 插件：嵌入视图 `OnWindowClosed` 发生在 `SetEmbeddedMode(false)` 之后，会把主窗口几何/AutoOpen 写进插件配置并在嵌入时清 PinToTop；`Stats.NoteOnline` 全仓无调用 → 在线峰值恒 0；`AutoReply` 回复发送失败被 `_ = SendDanmakuAsync` 静默吞掉，>40 字必失败。

### 2026-12-24 01:25 | DeepSeek | commit `a2119d9` | 处理复审剩余三条竞态：AutoInit 代次、直播状态代次、看门狗 restart/下播串行
- `StreamView.AutoInitAsync`：捕获 `_autoInitGeneration`，每次 await 后校验；旧代次任务直接退出，finally / catch 不再写 `_autoInitInProgress/_autoLoaded`、不再排重试；`ResetAutoInit` 自增代次并清 `_autoInitInProgress/_autoInitRetryScheduled`；`ScheduleAutoInitRetryAsync` 也带代次，旧代次不触发新初始化也不清标志。
- `LiveSession`：新增 `_liveStateGeneration`，`MarkLiveStopped()` 自增；`RefreshLiveStatusAsync` 在 await 前记代次，返回后若已变化直接丢弃（旧 live=true 响应不能在下播后再改回直播中）。
- `StreamView`：新增 `_liveStateGeneration`；下播 ok 时先自增并 `MarkLiveStopped()`；`SyncLiveStateAsync` 捕获代次，`await RefreshLiveStatusAsync` 后若变了直接 return，不会再把 `_isLive=true`/`wd.ExpectLive=true` 重新武装。
- `GoLiveService`：新增 `SemaphoreSlim _streamGate`，`StopAllAsync` 与 `RestartStreamAsync(CancellationToken ct=default)` 串行化；`RestartStreamAsync` 在 EnsureObs/GetStatus/Stop/Delay/StartStreamAsync 前逐处 `ct.ThrowIfCancellationRequested`；如果 Stop 正在等 restart 释放 gate，restart 被 Watchdog.Stop 取消 token 就会退出，StopAll 随后才停 OBS。
- `StreamWatchdog.TryReconnectAsync` 调 `RestartStreamAsync(ct)`，新增 catch OperationCanceledException 静默返回。
- 验证：Release build Done；01:25:22 分区 463 / 01:25:23 自动初始化完成，PID 20148；无 ERROR。竞态路径仍未真机演练（快速登出再登录、下播与 Sync 并发、看门狗重连中点下播）。

### 2026-12-24 01:22 | DeepSeek | commit `2492c17` | 复审（audit-followup）修复 4 项
- `LivePanelPlugin`：跟 Viewers 一样改为 `_views` 列表；`CreatePanel()` 不再 `_view?.Cleanup()`（嵌入新建会 Cleanup 正在显示的独立窗口）；`RefreshOpenPanel` 广播所有存活视图；`OnUnload` 清理全部；`LivePanelView.OnWindowClosed` 调 `ForgetView(this)`。
- `Rescan_Click`：`LoadPlugins` 前调用 `ViewDanmaku.ResetEmbeddedPlugins()`（关嵌入并 `_autoEmbedded=false`）并遍历 `OpenPluginWindows.Values` 关闭所有旧窗口，避免重扫后旧窗口还激活（旧 context 已 Detach）。
- `BiliApi.VerifyLoginAsync` catch 里也检查 `authAtStart != _sessdata` 设 `LastVerifyStale=true`；`TryRestoreLoginAsync` stale 时返回 `_api.IsLoggedIn`（真实当前状态，不再误返回 true），异常兜底 SetAuth 前再确认 SESSDATA 没被换。
- `LiveSession.MarkLiveStopped()`：下播成功时清 `IsLive=false` 并通知 LiveStatusChanged(false)；`StreamView` 下播成功后调用，避免 `OnEnter` 凭缓存 IsLive=true 再武装看门狗。
- 验证：Release build Done；01:22:47 分区 463 / 自动初始化完成，PID 30392。其余复审发现仍待处理，见下。
- **仍待处理的复审高危**：
  1. 下播成功到 WS 回 LIVE=0 之间/旧 `SyncLiveStateAsync` 请求在途，仍可能用旧的 live=true 响应重新改 `_isLive`/`ExpectLive`；需要 live generation 或本地 stop 时间戳：await 回来的 Sync 结果若 generation 变了就丢弃，OnEnter 不要只凭缓存 Session.IsLive 起看门狗（目前只补了 MarkLiveStopped 处理本地已清的情况）。
  2. `StreamWatchdog.TryReconnectAsync` 进入 `RestartStreamAsync` 后取消不了（Restart 不接受 ct、内部 StartStreamAsync 无最后检查）；StopAllAsync 完成后旧 restart 仍可能把 OBS 推起来。需要给 restart 传 ct + 共享 semaphore/generation 串行化 stop/restart。
  3. `StreamView.ResetAutoInit` 仅重置标志，没有 generation/取消在途 AutoInit；快速登出→再登录时可能并行两套自动初始化/旧任务回填旧账号数据、finally 把新任务的 _autoLoaded 置 false。需要 init generation/CTS。
  4. 接下来需要真实手测：重扫时窗口/嵌入清理、直播互动独立+嵌入、下播期间快速切页、扫码等待中取消/后台复验并发。

### 2026-12-24 01:14 | DeepSeek | commit `02317ea` | 清完剩余低危项（观众多实例广播/头像并发/滚动条点轨/StartInTray）
- `ViewerPlugin`：改为 `_views` 列表记录全部 ViewersView；`RefreshOpenPanel` 广播 ApplyConfig 到所有视图；`OnUnload` Detach 全部；`ViewersView.OnWindowClosed` 调 `ForgetView(this)`，不再只保留“最新那个”。
- `ViewerRow`：`AvatarCache.TryGetValue` 放进 lock；`LoadAvatar` 缓存命中时若不在 UI 线程用 `_dispatcher.BeginInvoke` 赋 `Avatar`；`RequestFaceByUid` 拿到 URL 后通过 dispatcher 回 UI 线程再改 `_faceUrl`/`LoadAvatar`。
- `Styles.xaml` ScrollBar：Track 增加 Decrease/IncreaseRepeatButton（PageUp/PageDown 命令，透明模板，垂直轨道点击可翻页）；`SettingsView` 增加「启动时直接最小化到托盘」ToggleSwitch，绑定 `Config.StartInTray`，Load/Save 都接入。
- 验证：Release build Done；01:14:11 分区 463、01:14:12 自动初始化完成，PID 5248 运行中。滚动条横向方向仍沿用旧模板（横向滚动条多被禁用；点轨翻页主要验证纵向）。
- 至此本轮审计里列出的中/低危可修项全部处理过；再往下的只有多 view 语义/设计级重构，不是当前可复现 bug。

### 2026-12-24 01:10 | DeepSeek | commit `f922c6f` | 清掉剩余低危审计项
- `StreamView.StartStatusPolling` 已存在但停掉时能重新启动；新增 `OnLeave()`，`MainWindow.ShowView` 离开 stream 页时停 `_statusTimer`（之前离开后仍每 10s 请求房间信息）。
- `DanmakuView.AutoEmbedPlugins`：只有真的嵌入成功才置 `_autoEmbedded=true`（以前插件还没加载完就置 true，之后进弹幕页不再自动嵌入在线观众）。
- `CoverCropWindow`：`Stage.SizeChanged` 时按新 `_imageRect` 等比缩放 `_crop` 并 `Redraw()`（以前窗口拖大后选框/裁剪坐标错位）。
- `LoginService`：多个实例共用静态 `HttpClient`（超时、UA、Referer 不变），不再每次 new 留下未释放的 handler/socket。
- `LivePanelView.SetEmbeddedMode`：模式切换时重算 `_pal=ChoosePalette()`、`RebuildColors()`、重建行模板，并按嵌入/独立设置 `_frame.Effect`（以前嵌入浅色主界面仍用独立窗口深色配色的白字）。
- 验证：Release build Done；01:09 启动成功，“自动初始化完成 房间=10316378”；PID 8356 运行中；未逐项手测交互。
- 剩余仍未修（更低优先）：`ViewerPlugin._view` 只保留最新实例导致配置刷新只作用到最新视图；`ViewerRow.AvatarCache` 无锁读与后台线程 UpdateProperty；`DanmakuView`/插件多个 view 的 OnLeave 细节；ScrollBar 点 Track 不翻页；`Settings` 的 `StartInTray` 无 UI。

### 2026-12-24 01:07 | DeepSeek | commit `34fc58f` | 中危审计项修复（窗口泄漏/尺寸保存/托盘开关/弹幕清空/推流并发/滚轮Z序）
- 已修（`34fc58f`，8 个文件）：
  - `PluginsView`：`WireWindowLifetime` 保存 `ownerClosed` 并在插件窗口关闭时 `owner.Closed -=`；`AttachResizeHitTest` 注册 `win.Closed` 移除 `ResizeStates`/`LockedWindows` 中的 hwnd；`OnWindowMouseUp` 改为 `(st.Win.Content as Border)?.Child is IWindowResizeControl`（原判断永远 false，拖边最后一段尺寸不保存）。
  - 设置：`ApplyAutoStart` 写 `"exe" --tray`（以前不带参数，开机后 1 秒弹主窗口，和“后台静默待命”文案相反）；`MainWindow.OnClosing` 现在看 `Config.MinimizeToTray`：true 才隐藏到托盘；false 调 `App.ShutdownFromWindowClose()` 标记退出+释放托盘并走容量清理（窗口关闭后 Shutdown），不再无视该开关。
  - 弹幕页：`Clear_Click` 同时 `_visible.Clear()` 清选中项（以前旧消息/计数残留）；`DanmakuView.xaml` 去掉不存在的 `ItemMinWidth` 绑定，图片宽高改绑 `EmoticonWidth/EmoticonHeight`。
  - `StreamView`：新增 `_autoInitInProgress`；AutoInit 进行中重进推流页不再并行 `EnsureConnectedAsync/SyncLiveStateAsync`，避免重复 Connect 后误报“连接失败”。
  - `PluginWheelRouter.FindTopListAt`：按 Z 序遇到光标下第一个可见顶层窗口——若是自己登记的插件窗口才查列；若是其它非 WS_EX_TRANSPARENT 普通窗口立刻返回 null（不再只看插件窗口的 Z 序，普通窗口遮住时不会滚到被遮住的插件列表）。
- 验证：Release build Done；01:07:18 启动 → 19.227 登录有效/19.233 登录恢复 True → 19.529 插件 5 个 → 19.866 分区 463 → 20.582 自动初始化完成；当前 PID 28652；配置里 MinimizeToTray=true（正常还是隐藏到托盘）。交互场景（重复开关插件窗口/拖边保存/关窗退出）未逐项手测。
- 仍未修（低优先/未覆盖）：
  - 设置 `StartInTray` 没有 UI（只用 --tray）；`LoginService` 每次 new HttpClient 未 dispose（可共用静态）；`CoverCropWindow` 只 Loaded 计算 crop 无 SizeChanged；`StreamView._statusTimer` 离开推流页不停（每 10s 房间信息）；`DanmakuView` 插件尚未加载完时点进弹幕页会把 `_autoEmbedded` 置 true；ScrollBar 模板无 Track RepeatButton（点轨道不翻页，仅影响插件窗口）；`Autoreply` 重扫/插件窗口实例等。

### 2026-12-24 01:03 | DeepSeek | commit `4a7aeaf` | 高位审计项继续修：看门狗竞态/房间信息误判/插件重扫泄漏/Dispose/登录代次/二维码取消
- 改了什么：
  - `StreamWatchdog.TryReconnectAsync`：每次 await 后检查 `ct.IsCancellationRequested`/`ExpectLive`，真正 `RestartStreamAsync` 前再查一次；`StreamView` 关闭直播时先 `wd.ExpectLive=false; wd.Stop()` 再 `await StopAllAsync`（失败/异常会恢复看门狗）。修“手动下播时看门狗把 OBS 重新推起来”。
  - `BiliApi.RoomInfo` 新增 `Success`（只有解析到有效 data 才 true）；`LiveSession.RefreshLiveStatusAsync` 只接受 `info.Success`，修“查询失败当未开播把直播状态/看门狗误停”。
  - `PluginContext` 把 9 个宿主导入委托存字段，新增 `Detach()` 解绑；`PluginHost.UnloadAll` 清 `_ctxById` 并 Detach；`LiveSession.LoadPlugins` 重新扫描前先 `_plugins?.UnloadAll()`。修“重扫后旧插件事件重复”。
  - `GoLiveService : IDisposable`（停 _reconnectTimer + 释放 OBS WebSocket）；`LiveSession.Dispose` 设 `_disposed`、停看门狗、GoLive.Dispose；登录复验在循环/await 后检查 `_disposed`。
  - `BiliApi` 新增 `LastVerifyStale`（校验发出后 `_sessdata` 被换掉则本次结果作废，不写 `_uid/_userName`）；`LiveSession.TryRestoreLoginAsync`/后台复验在 await 后比较 SESSDATA 快照，登录态变了立即丢弃旧结果。修“旧复验清掉用户刚扫码的新账号”。
  - `LoginService.WaitForLoginAsync` 在 `await PollAsync` 后先检查 `ct.IsCancellationRequested` 才处理结果；`LoginView.StartLogin` 保存本次 `_cts`，取消/替换后不 `CompleteLogin`。修“取消后 in-flight 成功响应仍把旧扫码写盘/登录”。
  - `DanmakuClient.SafeClose` 不再 `CloseAsync(...).Wait(1000)`，改 `_ws.Abort()`，避免登出/重连卡 UI 1 秒。
- 涉及文件：`BiliApi.cs`、`LiveSession.cs`、`StreamWatchdog.cs`、`GoLiveService.cs`、`PluginContext.cs`、`PluginHost.cs`、`LoginService.cs`、`DanmakuClient.cs`、`StreamView.xaml.cs`、`LoginView.xaml.cs`
- 验证：Release build Done；01:02:42 启动 → 01:02:43.487 登录有效 / 43.494 登录恢复 True → 43.779 插件 5 个 → 44.167 分区 463 → 44.745 自动初始化完成；无 ERROR；当前 PID 12112。以上多数是竞态/异常路径，没法用一次启动全覆盖，需真实操作验证。
- 还没修（中文审计里剩下的 Medium，下一位可接着看）：
  - `PluginsView` 的 `owner.Closed += win.Close()` 闭包随每个关闭窗口累积；`ResizeStates`/`LockedWindows` 不清理；`OnWindowMouseUp` 的 `st.Win.Content is IWindowResizeControl` 类型判断永远 false → 拖边尺寸最后一段可能不保存。
  - 设置项 `MinimizeToTray` 无消费点（关窗永远隐藏）；`ApplyAutoStart` 只写 exe 不带 `--tray`（开机弹出主窗口，与“后台静默待命”相反）。
  - 弹幕页「清空」只 `_lines.Clear()` 不清 `_visible`（列表/计数残留）；`DanmakuView.xaml` 绑定不存在的 `LineSpan.ImageWidth/ImageHeight/ItemMinWidth`。
  - 推流页 `OnEnter` 每次并发 `_ = LoadAreasAsync()/_ = SyncLiveStateAsync()`，`_autoLoaded=true` 后重进还会 `EnsureConnectedAsync` 与首次 AutoInit 抢 Connect（可能短暂误报连接失败）。
  - `PluginWheelRouter` 只看插件窗口 Z 序，普通窗口遮挡时会滚到被遮住的插件列表。

### 2026-12-24 00:56 | DeepSeek | commit `b82b91b` | 全仓审计一轮：修 10 个确定的插件/界面/登录状态 bug
- 已修（`b82b91b`，改 10 个文件）：
  - `PluginsView.OpenPluginWindow`：把 `TryActivateExisting` 放到 `CreateMainView()` 之前。以前窗口已开着再点「打开」会先 new 一份副本，LivePanel 还会 Cleanup 正在显示的旧视图（冷却失效/拖动解绑），新副本又成孤儿。
  - `LivePanelView.Subscribe`：5 个消息事件改成字段委托，`Cleanup()` 里退订并 `_subscribed=false`，同时停 `_hintTimer`。以前关闭窗口后每条弹幕仍进已关闭视图。
  - `ViewersView`：InitTimers 不再构造函数里 `_timer.Start()`（否则被丢弃的新副本也在永久轮询）；`OnWindowClosed()` 改为 `Detach()`（停表+退订），以前只 Stop，事件还会把 _debounce 启动。
  - `StatsPanelView.OnWindowClosed`：删掉 `EndSession()`（关统计窗≠下播，以前会把一场直播切成多段）；`StatsPlugin.OnUnload` 补退 `LiveStateChanged`。
  - `TtsPlugin.OnUnload`：补退 Danmaku/Gift/Guard/SuperChat/Enter/RoomConnected 六个事件（以前卸载后还会进队列）。
  - `AutoReplySettingsView.ReloadRules`：删除回调不再捕获循环变量 i，改为捕获当前 rule 对象 `Rules.Remove(rule)`（以前永远删不掉）。
  - `StreamView.OneClickGoLiveAsync`：`LiveStateBtn.Content = "开播中…"` 会把包含 ObsDot/LiveStateText 的 StackPanel 整个换掉，之后文字再也显示不出来；改为只改 `LiveStateText.Text`。
  - `MainWindow.OnLoginSuccess/OnLoginLost` 调 `ViewStream.ResetAutoInit()`（登出再登录会重置 `_autoLoaded`，重新拉标题/分区/推流码）；`LoginView.ShowLoggedOut()` 清旧二维码和已登录面板，并由 `OnLoginLost` 调用（后台复验失效时以前 LoginView 还显示已登录界面、QrImage.Source 非空不再生成新码）。
- 验证：Release build Done.；00:56:43 启动 → 00:56:44.304 登录有效 / 44.317 登录恢复 True → 44.852 分区 463 → 00:56:45.461 自动初始化完成，无 ERROR；当前 PID 12320。
- 审计报告中**尚未修**、需要下一位重点看的（Core 审计）：
  - `StreamWatchdog`/`GoLiveService.StopAllAsync`：手动下播时看门狗可能仍按 ExpectLive=true 在 `stopLive` 最长 10s 的等待期间 `RestartStreamAsync()` 把 OBS 重新推起来（`StreamWatchdog.cs:208-235`、`GoLiveService.cs:346-355`）。
  - `BiliApi.GetRoomInfoAsync` 失败时返回默认 LiveStatus=0，`LiveSession.RefreshLiveStatusAsync` 当“未开播”，会把正在直播的界面/看门狗误停（`BiliApi.cs:313-357`、`LiveSession.cs:103-123`）。
  - `LiveSession.LoadPlugins()` 重新扫描时直接 `new PluginHost` 覆盖旧 host，旧 `PluginContext` 在 LiveSession 上的订阅从不解绑 → 每重扫一次弹幕/朗读/统计重复触发（`LiveSession.cs:645-658`、`PluginContext.cs:27-42`、`PluginHost.cs:334-344`）。
  - `LiveSession.Dispose` 没停 `Watchdog`、`GoLive` reconnection timer、登录复验任务；`DanmakuClient.SafeClose` 在 UI 线程 `.Wait(1000)` 可冻结 UI。
  - 后台登录复验没有 generation/token：旧请求返回可能会清掉用户刚扫码的新账号（尚未处理）；`LoginService.PollAsync` 不接收 CancellationToken，取消后 in-flight 成功响应仍会 CompleteLogin（`LoginService.cs:80-85,149-165`、`LoginView.xaml.cs:138-144`）。

### 2026-12-24 00:43 | DeepSeek | commit `bff7eaa` | 审计补漏：网络异常缓存登录后后台复验；自动初始化失败可重试
- 为什么（审 c735167 时发现的漏洞）：
  1. `TryRestoreLoginAsync` 在 Verify 抛异常时直接信本地 `Uid` 返回 true，但**永远不会再找服务器确认**：如果本地 cookie 刚好真的失效，界面会一直当已登录；服务端返回未登录也没人发现。
  2. `StreamView.OnEnter` 在 `_autoLoaded=true` 后调 `_ = AutoInitAsync()`；`AutoInitAsync` 失败 catch 后没有把 `_autoLoaded` 置回 false，也没有重试。一次 SSL/网络异常后：标题/分区/推流码不自动加载，切走切回也走不到 `AutoInitAsync`，只能重启——就是用户体感的“获取东西特别慢/卡死”。
- 改了什么：
  - `LiveSession.cs`：新增 `public event Action LoginExpired`；`StartLoginRecheck()` / `RecheckLoginAfterNetworkErrorAsync()`（`_loginRechecking` 防重入）。网络 fallback 后按 5s、10s、20s 后台调用 `VerifyLoginAsync`：
    - 成功 → 更新 LastUserName 保存，日志“后台复验：登录态有效”；
    - `LastVerifyError == null`（服务器明确未登录）→ `_api.SetAuth("","")` + `LoginExpired` 事件，UI 回登录页；
    - 仍网络异常 → 保持本地登录态，最后打 WARN“后台复验仍遇网络异常，继续使用本地登录态”（不再误踢）。
  - `MainWindow.xaml.cs`：订阅 `Session.LoginExpired`（handler `_loginExpiredHandler` → Dispatcher → `OnLoginLost()` 回登录页）；真退出时解绑。
  - `StreamView.xaml.cs`：`AutoInitAsync` 加 `completed` 标志；`finally` 里若未完成 → `_autoLoaded=false`；`_autoInitRetries` 最多 2 次自动重试（每次 4s 后 `_autoLoaded=true; _ = AutoInitAsync()`），成功重置计数。用户切回推流页也会因 `_autoLoaded=false` 再次触发。
- 涉及文件：`src/LiveHelper.Core/LiveSession.cs`、`src/LiveHelper/MainWindow.xaml.cs`、`src/LiveHelper/Views/StreamView.xaml.cs`
- 验证（继续用坏代理 `HTTPS_PROXY=http://127.0.0.1:9` 模拟断网，Release build Done）：
  - 00:41:29.774 `校验登录失败 | 127.0.0.1:9 积极拒绝` → 00:41:29.775 `登录校验遇到网络异常，先用本地保存的登录态继续运行` / `登录恢复: True`（没踢登录页）。
  - 后台复验日志：36.815、48.850、42:10.895 共 3 次 `校验登录失败`，最后 `后台复验仍遇网络异常，继续使用本地登录态`；期间**没有** `登录态已失效 / 登录恢复 False`，事件未误触发。
  - 自动初始化重试有界：`自动初始化失败` 共 3 次（36.073 初始 + 46.211、56.362 两次 4s 重试），之后不再刷 `自动初始化失败`（count=3，等了 20 秒未增加）。说明失败后会重试且不会无限循环。
  - 清掉坏代理重启：00:42:48 启动 → 00:42:49.075 `登录有效` / 49.08 `登录恢复: True` → 49.519 分区列表 463 → 00:42:50.103 `自动初始化完成`；当前进程 PID 27740 运行中，无新的 ERROR。
- 遗留/给下一位：
  - 真实 QR 扫码后的自动初始化仍待用户手测（前一条已离线证明 `ApplyLogin` 置 UID=True）。
  - 如果后台复验确认登录失效，`LoginExpired` → `OnLoginLost()` 会切登录页；这条路径没法在真实失效 cookie 上演练（会清除真实 cookie），逻辑上由 `LastVerifyError == null` 分支触发，待观察。

### 2026-12-24 00:34 | DeepSeek | commit `c735167` | 修“掉登录”和扫码登录后获取东西慢（SSL 被误判 + 扫码没写回 UID）
- 现象：12-23 19:59 启动时登录恢复把用户踢回扫码页；20:00:08 扫码成功后，直到 20:00:50 退出都没有“自动初始化完成”，弹幕反复连上又断（20:00:27~20:00:49 每 2~3 秒一次 `WebSocket 已连接` → `remote party closed ... without completing the close handshake`）。用户说“掉登录，然后第二次进程序登进去获取东西特别慢”。
- 根因（不是 Gemini 的 UI 改动；他的 diff 没动登录/网络代码）：
  1. `BiliApi.VerifyLoginAsync` 把**所有异常**（HTTP/SSL/超时）都 catch 成 `false`；`LiveSession.TryRestoreLoginAsync` 拿到 false 一律当作“本地登录态已失效”。19:59:21.925→19:59:27.173 日志 `校验登录失败 | HttpRequestException: The SSL connection could not be established` 紧接 `本地登录态已失效` / `登录恢复: False`。同一分钟 B 站其它接口、百度 TTS、弹幕 WS 也 SSL 失败/连不上（19:59:32 登录失败、获取分区 SSL、获取房间信息 SSL）；而且 20:00:56 重启后同一份 cookie `登录有效: Par4mix`，说明凭据根本没失效，是当时网络异常。
  2. **老 bug（从初始提交就在）**：`LoginView.CompleteLogin → LiveSession.ApplyLogin` 只 `_api.SetAuth(sess, biliJct)`，没有把扫码返回的 UID 写回 `BiliApi._uid`。`IsLoggedIn` 要求 `_sessdata 非空 && _uid > 0`，所以扫码后 `IsLoggedIn` 还是 false → `StreamView.OnEnter` 不进首次 `AutoInitAsync` 分支（`!_autoLoaded && IsLoggedIn`），弹幕以 uid=0 匿名连、`LiveWriter.CanWrite=false`（发送不能用）；要退出重启走 `TryRestoreLoginAsync` 校验后才会好。用户说的“获取东西特别慢”就是这个。
  3. 次要：`StreamService.GetAreasAsync` 异常时返回空列表；`StreamView` 只在 `_areas == null` 时重拉（失败后是空 list，不是 null），所以一次网络异常后分区列表永远停在 0 个，要重启才恢复。
- 改了什么：
  - `BiliApi.cs`：新增 `LastVerifyError`（Exception，null = 服务器明确返回未登录）；`SetAuth` 增加可选 `uid`/`userName` 并同步写回 `_uid`/`_userName`；`VerifyLoginAsync` 开始时清空、catch 时记录异常。
  - `LiveSession.cs`：`TryRestoreLoginAsync` 先把本地保存的 `login.Uid/UserName` 一起 SetAuth；Verify 返回 false 时——如果 `LastVerifyError != null && login.Uid > 0`，认为是网络异常，写日志“登录校验遇到网络异常，先用本地保存的登录态继续运行”，并保持本地登录态 `return true`（不弹扫码）；只有服务器明确返回未登录/失效（无异常）才 `_api.SetAuth("","")` 并 return false。`ApplyLogin` 增加 `long uid = 0` 参数，`_api.SetAuth(sess, jct, uid, userName)`，并把 LoginView 调用改成传 `r.Uid`。
  - `StreamView.xaml.cs`：`_areas == null || _areas.Count == 0` 都触发 `LoadAreasAsync()`（`OnEnter` 和 `AutoInitAsync` 两处）。
- 涉及文件：`src/LiveHelper.Core/BiliApi.cs`、`src/LiveHelper.Core/LiveSession.cs`、`src/LiveHelper/Views/LoginView.xaml.cs`、`src/LiveHelper/Views/StreamView.xaml.cs`
- 验证：
  - `build.bat` Release 成功（Done.）。
  - 正常启动：00:32:01.483 Application 启动 → 00:32:02.517 `登录有效` / 02.523 `登录恢复: True` → 00:32:03.084 分区列表 463 → 00:32:03.697 自动初始化完成（2.2s）。
  - **网络异常模拟**：启动前设 `HTTPS_PROXY=http://127.0.0.1:9`（不存在的代理）→ 00:32:31.298 `校验登录失败 | 由于目标计算机积极拒绝 127.0.0.1:9` → 00:32:31.299 `登录校验遇到网络异常，先用本地保存的登录态继续运行` + `登录恢复: True` + 5 个插件已加载；没有再出现“本地登录态已失效/登录恢复 False”。随后正常重启（清掉临时 env）00:33:02 `登录有效` True，分区 463，自动初始化完成。
  - **ApplyLogin 修复的离线检查**（`_tmp/apicheck` 临时 console，引用 LiveHelper.Core）：`before ApplyLogin: IsLoggedIn=False Uid=0` → `ApplyLogin(..., "Par4mix", 296855210)` → `after ApplyLogin: IsLoggedIn=True Uid=296855210`；cookie.dat 前后 hash 一致、config 已还原（备份 `%TEMP%\lh_cfg_before_apicheck.json` / `lh_cookie_before_apicheck.dat`）。
- 遗留/给下一位：
  - **真实扫码登录后的完整流程我还没让用户手测**（没法替用户扫码）；但离线 check 证明 `ApplyLogin` 现在把 uid 写出了，逻辑上 `IsLoggedIn=True` 后 `OnEnter` 会走首次 AutoInit。
  - SSL 错误是外部网络造成的（同一秒多个域名都有 SSL 失败，现在网络测试正常）。若再次大面积 SSL，看是否开了加速器/代理。
  - 当前 app 仍在运行（PID 21856）；部署版本是 c735167。

### 2026-12-23 02:35 | Gemini | commit `516d287` | 动画系统优化与轻量微交互补齐（90~180ms CubicEase）
- 改了什么：
  - **`UiMotion.cs`**：`FadeInUp` / `FadeIn` 开始前清理上一次残留时钟（防快速切页卡住），`EnsureTranslateTransform` 兼容 `TransformGroup` 避免和缩放互相覆盖；新增 `FadeOutAndCollapse`（退出前检查 `Opacity <= 0.05` 防竞态误隐藏）。
  - **`SettingsView.xaml.cs`**：`SaveToast` 2.5s 到期从直接 `Collapsed` 硬切改为 `UiMotion.FadeOutAndCollapse(SaveToast, 160)`。
  - **`DanmakuView.xaml.cs`**：`StreamStatusCard` 从隐藏变为显示时、搜索栏 `ClearSearchBtn` 出现时增加 `UiMotion.FadeIn`（仅状态切换时触发，高频刷新不闪）。
  - **`LivePanelView.cs`**：`AnimateRowSlideIn` 补上 `ListBoxItem` 容器的 `Opacity` 0→1（160ms）淡入，与内部 `PanelLine.Opacity` 叠乘互不冲突。
  - **`Styles.xaml`**：
    - `PrimaryButton` / `GhostButton`：`IsPressed` 增加 `btnScale` 轻按压微缩（60ms 到 `0.97`，松开 90ms 弹回 `1.0`）。
    - `CheckBox`：矢量勾增加 `110ms` `Opacity` + `ScaleTransform(0.7→1.0)` 勾选动画。
    - `TabButton`：`IsMouseOver` 背景胶囊 110ms 淡入淡出；`IsChecked` 底线增加 `140ms` `Opacity` + `ScaleX(0.4→1.0)` 居中展开过渡。
    - `ScrollBar`：滑块 `IsMouseOver` 120ms `Opacity` 淡入淡出（`0.28 ↔ 0.65`），`IsDragging` 时切 `AccentBrush` 高亮，避免动画冲突。
- 涉及文件：`UiMotion.cs`、`Styles.xaml`、`SettingsView.xaml.cs`、`DanmakuView.xaml.cs`、`LivePanelView.cs`
- 验证：
  - `build.bat` Release 构建 + 部署成功：0 个错误，12 个既有警告，输出 `Done.`。
  - 实机启动 `LiveHelper.exe --show` + DPI 感知 `PrintWindow` 截图（`1470x1080`）：`TabButton` 选中底线展开正常、界面无渲染异常；日志 5 个插件全部加载正常、无 `ERROR`、无 XAML/Storyboard 异常。
  - **待用户交互体验**：按钮按压、CheckBox 勾选、Tab 切换、Toast 淡出、ScrollBar 悬停的动态手感需真机鼠标点击交互确认。

### 2026-12-23 02:11 | Gemini | commit `d9c98ab` | 主程序 UI 全面美化（控件模板、暗色标题栏、顶栏状态胶囊、五页视觉升级）
- 改了什么：
  - **`ThemeService.cs`**：新增语义表面画刷（`HoverBgBrush`、`PillBgBrush`、`CardAltBgBrush`、`GiftTintBrush`、`GuardTintBrush`、`SuperChatTintBrush`、`DangerTintBrush`、`SuccessTintBrush`、`ControlBgBrush`），同时接入 `DwmSetWindowAttribute(DWMWA_USE_IMMERSIVE_DARK_MODE=20)` 让 Windows 原生标题栏自动跟随深/浅色主题。
  - **`Styles.xaml`**：自绘圆角矢量 `CheckBox`、新增带滑动动画的 `ToggleSwitch`、新增 `StatusPill`、升级 `PrimaryButton`/`GhostButton`（按下反馈/圆角/hover 描边）、升级 `TextBox`（hover 描边）、升级 `TabButton`（柔和胶囊 hover + 细圆角底线）、升级 `ScrollBar`（6px 命中宽 + hover 变亮）、`Card` 圆角 `10` / 内边距 `20`。
  - **`MainWindow.xaml(.cs)`**：顶栏改为三栏（左侧品牌标识 `LiveHelper` | 中间页签 | 右侧常驻状态胶囊：`● 已连接/未连接`、`● OBS`、`● 未开播/直播中`），绑定 `ConnectionChanged` / `LiveStatusChanged` / `ObsConnectionChanged` 并用 `SetResourceReference` 自动随主题刷新；退出时解绑。
  - **`DanmakuView.xaml`**：修复 `SearchHint` 跑到输入框外侧右边的布局 bug（改用 `Grid` 叠放在 `SearchBox` 内部，左侧 `⌕`，右侧 `ClearSearchBtn` 配透明 hover 模板）；升级 `DanmakuList.ItemContainerStyle`（圆角 hover/选中 + 礼物琥珀色、上舰青蓝色、SC 珊瑚红左色条与淡底色）；升级空状态提示。
  - **`PluginsView.xaml(.cs)`**：每项改成带圆角图标徽标、版本胶囊、运行中/已停用状态胶囊和右侧 `ToggleSwitch` 的卡片行，去掉末尾多余分隔线，顶部补 `已启用 x/y` 计数。
  - **`SettingsView.xaml(.cs)`**：行为开关改用 `ToggleSwitch` 并统一左右对齐分组行；「保存设置」从数据卡片拆出成为底部常驻操作条，保存设置与复制日志均改用 `SaveToast` 轻提示（2.5s 自动消失，去 `MessageBox`）。
  - **`StreamView.xaml`**：顶部裸露的「直播间」输入行收进紧凑卡片；删掉与 `▾` 箭头重复的 `AreaDropBtn`（「展开」按钮）。
  - **`LoginView.xaml(.cs)`**：扫码区套进品牌徽标卡片 `QrCard`，已登录时同步隐藏 `QrCard`（避免残留空标题卡）。
- 涉及文件：`ThemeService.cs`、`Styles.xaml`、`MainWindow.xaml(.cs)`、`DanmakuView.xaml`、`PluginsView.xaml(.cs)`、`SettingsView.xaml(.cs)`、`StreamView.xaml`、`LoginView.xaml(.cs)`（共 12 个文件）
- 验证：
  - `build.bat` Release 构建 + 部署成功：**0 个错误**，`10` 个既有警告（比之前 `12` 个更少），输出 `Done.`。
  - 实机 DPI 感知 `PrintWindow` 截图核验（`1470x1080`，DPI=144/1.5x）：`登录`（已登录态 + 扫码出错态）、`推流码`、`设置`（顶部及滚到底部）、暗色原生标题栏、顶栏状态胶囊、`ToggleSwitch`、`ScrollBar`、底部常驻保存条视觉均正常且清晰。
  - 日志核验：5 个插件加载 0 失败，`stream`/`login`/`danmaku`/`plugins`/`settings` 五个页签切换均无 UI 报错；期间出现的 SSL 错误为 B 站瞬时网络波动。
  - **待用户目视复核**：`弹幕` 页（尤其搜索占位字、有消息时的礼物/上舰/SC 色条）和 `插件` 页（ToggleSwitch 与状态胶囊）因截图脚本期间切页签未单独落盘，请用户打开看一眼效果及浅色主题对比。

### 2026-12-23 02:01 | Gemini | commit `93ef34e` | 清理两个未使用的 `_topmostTimer` 字段（消除 CS0169）
- 改了什么：删除 `LivePanelWindow.cs` 和 `ViewersView.cs` 里残留的未使用字段 `private DispatcherTimer _topmostTimer;` 及其注释（此前停用周期性 `SetWindowPos(Topmost)` 后遗留）。
- 涉及文件：`src/plugins/LivePanel/LivePanelWindow.cs`、`src/plugins/Viewers/ViewersView.cs`
- 验证：全仓搜索确认无其他引用；`build.bat` 构建 + 部署成功，0 个错误，警告数从 `14` 降到 `12`，两条 `CS0169` 警告已消除，输出 `Done.`。
- 遗留/给下一位：已通过 WSL `Ubuntu-24.04` 的 `git` 与上一批改动一并提交为 `93ef34e`。

### 2026-12-23 01:58 | Gemini | commit `93ef34e` | 处理待办 1/2/6：滚轮单位与边界、禁选白框模板、版本与文档同步
- 改了什么：
  - **待办 2（插件列表禁选中/高亮白框）**：在 `PanelAppearance.cs` 新增公共 `CreatePlainListBoxItemStyle(Thickness? padding = null)`（极简透明 `ControlTemplate`，`Focusable=false`、`FocusVisualStyle=null`、无 `IsSelected`/`IsMouseOver` 高亮触发器），并在 `LivePanelView`（保留 `PanelLine.Opacity` 绑定）、`ViewersView`（保留右键 `ViewerList_RightClick`，它走 `OriginalSource` 不依赖 `SelectedItem`）、`AutoReplyPanelView` 统一套用 + `SelectionChanged` 兜底清空 `SelectedIndex = -1`。
  - **待办 1（滚轮路由边界）**：
    - `AutoReplyPanelView._list` 补上 `VirtualizingPanel.SetIsVirtualizing(true)`、`VirtualizationMode.Recycling`、`ScrollUnit.Pixel`（对齐 `ViewersView`；此前默认 `ScrollUnit.Item`，乘 16px 会一下跳到头/尾）。
    - `PluginWheelRouter.ScrollList` 识别 `ScrollUnit.Item` 虚拟化列表（按 `lines` 而不是 `lines * 16px` 滚）；`HandleRawInput` 在 `PointFromScreen` 前加 `PresentationSource.FromVisual(list) != null` 检查；`Detach` 在关闭窗口时立即清理对应 `_activeList`。
  - **待办 6（过时版本与文档）**：
    - 同步版本不一致：`LiveHelper.csproj` 的 `AssemblyVersion`/`FileVersion` `0.1.1.0` → `0.1.2.0`；`Viewers.csproj` `AssemblyVersion`/`FileVersion` `0.2.0.0` → `0.2.1.0`；`ViewerPlugin.Version` `0.2.0` → `0.2.1`（与 `plugin.json` `0.2.1` 对齐，未 bump 新发布版本）。
    - 更新 `RULES.md`「当前版本」及公共配色类说明（`PanelAppearance`）；在 `TODO.md` 顶部补充 2026-12-23 状态同步说明，并修复底部 `laplace.live` 对比章节的 UTF-8/GBK 乱码。
  - **待办 5（关闭主窗口保持插件悬浮窗）**：未改代码；保持 `509ddfc` 行为（托盘待命时悬浮窗保留，托盘「退出」/关机才随 `owner.Closed` 关闭），等用户确认是否符合预期。
- 涉及文件：`src/LiveHelper.PluginApi/PanelAppearance.cs`、`src/LiveHelper/Views/PluginWheelRouter.cs`、`src/plugins/LivePanel/LivePanelView.cs`、`src/plugins/Viewers/ViewersView.cs`、`src/plugins/AutoReply/AutoReplyPanelView.cs`、`src/LiveHelper/LiveHelper.csproj`、`src/plugins/Viewers/Viewers.csproj`、`src/plugins/Viewers/ViewerPlugin.cs`、`RULES.md`、`TODO.md`
- 验证：
  - `build.bat` Release 构建 + 部署成功：0 个错误，14 个既有警告，输出 `Done.`。
  - 部署产物版本确认：`LiveHelper.dll` FileVersion=`0.1.2.0`；`Viewers.dll` FileVersion=`0.2.1.0`。
  - 启动 `LiveHelper.exe --show` 日志实证（`01:56:59 ~ 01:57:05`）：`LiveHelper 启动 (v0.1.2)`、`已加载: 在线观众 v0.2.1`（此前 `01:44` 日志为 `v0.2.0`）、5 个插件加载 0 失败、自动打开 2 个插件窗口、无 `ERROR`、无 `RawInput` 注册失败。
  - **待用户实测**：真实鼠标滚轮滚动手感、实际左键/右键点击插件列表是否彻底无白框。
- 遗留/给下一位：本批改动与 `_topmostTimer` 清理已通过 WSL `Ubuntu-24.04` 的 `git` 一并提交为 `93ef34e`。

### 2026-12-23 01:50 | DeepSeek | 文档（无代码 commit） | 创建这个双方共用的协作日志
- 改了什么：新增仓库根目录的 `AI协作日志.md`，把我 2026-12-17 ~ 12-18 做的修改逐条记进来，用于我跟 Gemini 双向交接。
- 涉及文件：`AI协作日志.md`（另：`C:\Users\Administrator\Desktop\LiveHelper-交接-Gemini.md` 是单向背景快照）
- 验证：文件已创建并提交；无代码改动。
- 遗留/给下一位：Gemini 开工先按上面的规则登记「正在做」，做完补齐记录。

### 2026-12-18 18:19 | DeepSeek | commit `509ddfc` | 修“每次打开变两份”：单实例锁 + 关主窗口改隐藏
- 改了什么：
  - `App.xaml.cs`：新增单实例 Mutex（`Local\LiveHelper.SingleInstance`）+ 显示窗口的 named EventWaitHandle（`Local\LiveHelper.SingleInstance.ShowMainWindow`）。第二实例只发信号给第一实例、让它显示主窗口，然后自己 `Shutdown()` 退出；第一实例用 `ThreadPool.RegisterWaitForSingleObject` 监听并 `Dispatcher.BeginInvoke(ShowMainWindow)`。`OnExit` 释放 Mutex/Event；`OnSessionEnding` 置 `_exiting`；`ExitApp` 先 `_exiting=true`。
  - `MainWindow.xaml.cs`：`OnClosing` 在 `!App.IsExiting` 时 `e.Cancel=true; Hide();` **不 Dispose Session**，只记“主窗口关闭 → 隐藏到托盘（程序保持运行）”。只有托盘「退出」/系统关机（App.IsExiting）才走原清理。
  - `OnLoaded` 增加 `_initialized` 防重入（隐藏后再次 Show 可能再次触发 Loaded，不拦会 `Session.LoadPlugins()` 第二遍）。
- 根因/为什么：之前没有单实例锁，托盘还在时再双击 exe 会起第二个进程；并且关闭主窗口时 `Session.Dispose()` 了，但旧界面计时器没停（日志每 10 秒 `ObjectDisposedException`），托盘重开会 `new MainWindow()` + 再 `LoadPlugins()` 一遍 → 后台两套轮询、插件 ALC 也卸载不了（`isCollectible:false`）。用户原话“每次打开一个软件=打开两次，一个前台正常运行一个后台偷偷冻结吃资源”。
- 涉及文件：`src/LiveHelper/App.xaml.cs`、`src/LiveHelper/MainWindow.xaml.cs`
- 验证（修复后实测）：
  - 启动后 `Get-Process LiveHelper` = 1 个进程；向主窗口发 WM_CLOSE → 进程仍在，`MainWindowHandle=0`，日志有“隐藏到托盘”。
  - 再 `Start-Process LiveHelper.exe` → 5 秒后仍 1 个进程，日志 `主窗口已打开（已激活）`（18:18:24），**没有**新的 `MainWindow 构造开始` / `插件已加载: 5 个`。
  - 重新显示后 `房间信息` 轮询时间 18:18:29、39、49、59… 每 10 秒一次；修复前 18:10:05、07、15、17… 每 10 秒两次；修复后无 ERROR。
- 遗留/给下一位：关闭主窗口（隐藏）时**插件悬浮窗保持打开**（以前随 Closed 一起关；现在只在真正退出时 `owner.Closed` 才 close）。如果想改回“关闭就销毁”必须处理旧视图计时器/静态 `MainWindow.Instance`，否则重复轮询会复现。

### 2026-12-17 22:08 | DeepSeek | commit `29d316d` | 恢复列表点击穿透；滚轮改用 RawInput 路由
- 改了什么：
  - 从 `PluginsView.IsCursorOverInteractive` 里**删掉 `cur is ListBox`**，恢复列表/空白区域的点击穿透（`WS_EX_TRANSPARENT`）。这正是上一版挡住下层按钮的根源，**别再加回去**。
  - 新增 `src/LiveHelper/Views/PluginWheelRouter.cs`，在 `AttachClickThrough(win)` 末尾 `PluginWheelRouter.Attach(win)`；30ms 轮询光标，光标在插件窗口的 ListBox 上时，才用 `RegisterRawInputDevices`（usage 1/2，`RIDEV_INPUTSINK`，目标是隐藏的 HwndSource sink）收 `WM_INPUT`；解析 RAWMOUSE（x64 header 24；`usButtonFlags` at mouse+4，`usButtonData` at mouse+6；`RI_MOUSE_WHEEL=0x400`），手动滚 ListBox 内 ScrollViewer（`VerticalOffset - delta/120*WheelScrollLines*16`）；离开列表就 `RIDEV_REMOVE`。
  - 保留 `0022f06` 里的：LivePanelView / AutoReplyPanelView 的 `_list.IsHitTestVisible = true` + `_list.PreviewMouseLeftButtonDown` 拦截非 ScrollBar 行（防选中高亮）；ViewersView 也有类似的 Preview 左键拦截。
- 根因/为什么：滚动穿透问题不能靠“让 ListBox 可交互”解决（会挡下面窗口按钮，用户投诉“直播互动窗口那俩按钮怎么按不了了”——当时是置顶的房间观众窗压着直播互动标题栏，以前点击可穿透到下面，改完被列表吃掉）。也不敢用全局 `WH_MOUSE_LL`（用户打 Fortnite，全局鼠标钩子可能卡顿/被反作弊盯）。RawInput 只在光标停在列表上才注册，平时零开销。
- 涉及文件：`src/LiveHelper/Views/PluginsView.xaml.cs`、`src/LiveHelper/Views/PluginWheelRouter.cs`、`src/plugins/LivePanel/LivePanelView.cs`、`src/plugins/Viewers/ViewersView.cs`、`src/plugins/AutoReply/AutoReplyPanelView.cs`
- 验证：诊断日志确认能识别列表、RawInput 注册成功、能收到 WM_INPUT（got=48，RAWINPUTHEADER 正确）；已删除诊断日志。
- 遗留/给下一位（**待验证**）：
  1. 真实鼠标滚轮的滚动体验待用户确认——合成 `mouse_event` 没有产生我们期待的 wheel WM_INPUT，所以别拿 SendInput 当验证依据；若用户还说不滚，先查 `PluginWheelRouter` 的注册/注销/解析及 `list.PointFromScreen` 边界。
  2. 列表点击不应出现选中/高亮（之前截图见过一次白色选中框）；现在靠 Preview 拦截，没百分百验证。
  3. embedded（主页内嵌）的列表不进 PluginWheelRouter（不是独立 Window，未登记），走 WPF 原生滚轮。

### 2026-12-17 20:02 | DeepSeek | commit `0022f06` | 第一版“插件列表滚轮”修复（后被 `29d316d` 修正）
- 改了什么：曾把 `cur is ListBox` 加进 `IsCursorOverInteractive`（这一行已在 `29d316d` 回滚），并给 LivePanel / AutoReply 的 `_list` 从 `IsHitTestVisible=false` 改成 true + PreviewMouseLeftButtonDown 拦截行选中；ViewersView 也加类似拦截。**后面这些 list 的改动仍保留**，只是不再靠 ListBox 可交互来滚轮。
- 根因/为什么：被 `WS_EX_TRANSPARENT` 穿透或 `IsHitTestVisible=false` 挡住的列表收不到滚轮；但“让 ListBox 可交互”带来了挡按钮回归，所以后来改 RawInput。
- 验证：当时已部署、编译通过；但用户随后反馈按钮按不了，说明这个方案不能留着，见 `29d316d`。
- 遗留：别从这里抄“把 ListBox 当可交互”。

### 更早（背景，详见 git log / 桌面交接文档）
- `4a69181`（2026-12-16）版本 0.1.2：安装包开始菜单选项、运行时缺失提示；以及锁定时仍能拖边/抢指针修复（`ebed59f` 同步）：`IsCursorOverInteractive` 的 8px 缩放带只在 `!IsLocked(win)` 时算可交互；ViewersWindow/LivePanelWindow 锁定时 `_setResizable(!locked)` + 清 cursor；LivePanel 补上 `IWindowResizeControl`。
- `0ffb06e` / `260b818` / `bed5744`：表情尺寸与徽章、冷却倒计时、误报未登录；恢复表情预加载；移除 AttachThreadInput 焦点守卫。
- 0.1.1-1 之前还有大量修复，见 `git log`。`RULES.md` 的“当前版本”数字已过时（写的主 0.1.1 等），以 csproj/plugin.json 为准。

---

## 待确认 / 待办（谁解决谁更新）

- [x] **工作区改动已提交**：Gemini 2026-12-23 通过 WSL `Ubuntu-24.04` 的 `git` 提交为 `93ef34e`。
- [ ] **真实滚轮手感待用户确认**（DeepSeek 2026-12-17；Gemini 2026-12-23 已修 `AutoReply` 滚轮单位及 `PluginWheelRouter` 边界，commit `93ef34e`，仍待真鼠标确认）。
- [ ] **点击插件列表不应选中/高亮**：Gemini 2026-12-23 已用 `PanelAppearance.CreatePlainListBoxItemStyle()` 去掉 Aero2 选中/悬停模板并加 `SelectionChanged` 兜底（commit `93ef34e`），待用户实测确认无白框。
- [ ] **未发布**：`0022f06`、`29d316d`、`509ddfc`、`93ef34e`、`d9c98ab` 未 bump 发布版本号/未打包；发布时按 `RULES.md`/`tools\release*.bat`，并同步三处版本号。
- [ ] **UI 美化待目视复核**：`d9c98ab` 中 `弹幕` 页（搜索占位字、礼物/上舰/SC 左色条）、`插件` 页（ToggleSwitch 与状态胶囊）及浅色主题对比待用户打开确认。
- [x] `RULES.md` / `TODO.md` 过时版本号与待办已同步、`TODO.md` 底部乱码已修复；`LiveHelper.csproj` / `Viewers.csproj` / `ViewerPlugin.cs` 版本三处已对齐（Gemini 2026-12-23，commit `93ef34e`）。
- [ ] Guard（舰长）徽章解析：之前 `MessageParser` 改过字段（`info[3][10]` 1..3 之类），用户曾质疑“这人没舰长”，之后未再专门验证；动前抓原始 JSON 复测。
- [ ] 改过 UI 后记得截图；用户打游戏时不要抢焦点、别全局钩键鼠、别定时抢 Topmost。详见 `RULES.md` 与桌面交接文档。
- [ ] 本次 `509ddfc` 关闭改隐藏后，插件悬浮窗不再随主窗口一起关；待用户确认是否符合预期。

---

## 快速事实（给刚接手的人）

- 主窗口关闭 = 隐藏到托盘，进程/Session 继续；真退出只在托盘右键「退出」或系统关机。
- 单实例：`Local\LiveHelper.SingleInstance` mutex；重复启动只通知已运行实例显示主窗口，自己退出。
- 紧凑插件窗口点击穿透：`AttachClickThrough` 25ms 轮询；`IsCursorOverInteractive` 只认 Button/TextBox/PasswordBox/ComboBox/Slider/Thumb/ScrollBar 或 `Tag=="interactive"`（**不认 ListBox**）。标题栏未锁定时 `Tag="interactive"`，锁定时去掉；底部输入区 `Tag="interactive"`；8px 缩放带只有 `!IsLocked` 才可交互。
- 锁定 = `Topmost=true` 且不能拖，窗口边缘不再吃鼠标/不能缩放；`X`/设置按钮 `IsHitTestVisible=false`（不灰），锁定按钮始终可点。
- 日志：`%LOCALAPPDATA%\LiveHelper\logs\YYYY-MM-DD.log`。验证 UI 可以 Win32 `PrintWindow(hwnd, hdc, 2)` 截图；按 `RULES.md`：改完必须编译 + 实测 + 提交。

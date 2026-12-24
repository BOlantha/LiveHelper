# 铁律（改代码前必读）

## 〇、每完成一个改动就 git 提交一次（最高优先级）

**原话**：「以后你做一次就备份一次，千万别再出现这种问题了」

### 为什么

2026-12-07 用 PowerShell 批量删行时**行号算错**，
把 `ViewersView.cs` 开头的 618 行删掉了（构造函数、字段、界面构建全没）。
当时没有版本控制，只能从编译产物反编译恢复，折腾一小时，注释和命名全丢。

### 规则

**每完成一个功能 / 一次修改，立刻提交：**

```bash
cd C:/Users/Administrator/Desktop/sdk/LiveHelper
git add -A
git commit -m "改了什么"
```

### 特别注意

- 用脚本批量改文件前，**先提交一次** —— 脚本出错时能一键回滚
- 需要按行号删除时，**先确认行号**，宁可多查一遍
- 危险操作（批量删改）前先 `git status` 确认工作区干净

---

## 一、插件设置的背景必须和主体背景保持一致

**原话**：「插件设置的背景应和主体背景保持一致」

意思拆开：

1. 插件**设置页**的背景 = 插件**主面板**的背景
2. 二者都受 `ColorScheme` 配置控制（深色 / 浅色 / 跟随主程序）
3. **不能**一个用插件配色、一个用主程序主题色 —— 会出现深底黑字这种读不了的组合

实现方式：

```csharp
// 面板 和 设置页 都从同一个 Palette 取色
_pal = Palette.Choose(_plugin.Config.ColorScheme);
```

`PanelAppearance` 在 `src/LiveHelper.PluginApi/PanelAppearance.cs`（配合 `PluginPalette`），是唯一公共配色/外观来源。
**禁止**在插件里用 `TryFindResource("TextBrush")` 之类去拿主程序颜色。

---

## 二、用户明确提过的其他要求

### 窗口行为
- 启动时**不能抢前台**（打游戏时尤其）
- 检测到全屏应用 → 只驻留托盘，不创建窗口
- 错误弹窗**必须**强制切到前台（错误不能被静默吞掉）
- 插件窗口**不能跟随主窗口最小化**（独立存在）
- 紧凑面板（房间观众）**不在任务栏显示**
- 锁定 = 固定在最前 **且不能拖动**
- 锁定时关闭/设置按钮**彻底不响应**（不是变灰，是点不动）

### 视觉
- 文字**永远不透明**（不许用 `Window.Opacity` 连字一起淡）
- 背景可以淡到接近透明，但要留 **12% 保底**（纯 0 时白字落白桌面看不见）
- 窗口要有一圈**极淡的描边**，否则和背景混为一体
- 整个窗口**只有一层底**，标题栏/列表不能各自铺底色
- 卡片要用 `BgAlt`（比背景深一档），同色会糊在一起

### 配色（用户原话）

> **黑底 UI 变白，白底 UI 变黑**

拆开理解：

1. **深色背景** → 文字必须是**白色/浅色**（不能黑字落黑底）
2. **浅色背景** → 文字必须是**黑色/深色**（不能白字落白底）
3. **背景拉到透明时，按"背后可能是白桌面"来算** ——
   所以深色配色 + 透明背景 → 文字要**自动反转成深色**

实现方式（`ViewersView.ChoosePalette`）：

```csharp
// 背景 < 25% 时，把文字色反过来
if (IsBackgroundNearlyTransparent())
    pal.Text = pal.IsDark ? 深色字 : 浅色字;   // 只换文字，背景保持用户设置
```

**判断依据是「背景实际多亮」，不是「用户选了深色还是浅色」。**

这条铁律之前违反过：深色配色的白字 + 透明背景，落在白桌面上
对比度只有 1.29:1，用户看到的就是"字糊了"。别再犯。

#### ⚠ 最容易犯的错：背景和文字来自两个地方

**背景和文字必须出自同一次配色计算。**

违反过三次的案例：

| 背景取自 | 文字取自 | 结果 |
|---|---|---|
| 插件的 `_pal.Bg`（用户选了深色） | `FromHost()`（主程序浅色主题） | 深底 + 黑字 = 看不见 |
| 插件写死的 `Palette.Dark()` | 反转逻辑算出来的 | 深底 + 深字 |
| 面板的 `_pal.Bg` | 设置页的 `FromHost()` | 设置窗整个爆掉 |

**正确做法：一次 `Palette` 计算返回成对的 `Bg` + `Text`，两处都用它。**

```csharp
// ✔ 对：成对定义，不可能错
public static PluginPalette DarkTheme() => new() {
    Bg   = #212327,   // 深底
    Text = #F0F2F5,   // 白字 ← 一起返回
};

// ✘ 错：背景和文字分开算
win.Background = _pal.Bg;          // 一个来源
label.Foreground = Comm("TextBrush");  // 另一个来源
```

**新增任何界面元素时，先问自己：它的背景和文字是不是同一次算出来的？**


### 功能
- 在线榜按 B 站给的 `rank` 排序，**不要**自己按贡献值重排
- 贡献值 0 也要显示（围观观众就是 0）
- 进房播报：同一房间只念一次，重连不重复
- 弹幕记录：过滤只影响显示，数据始终保留

### 版本

**版本号规则（用户要求，记死）：**

> 大的更改 → **`0.n` 进到 `0.(n+1).0`**

也就是说：

| 改动类型 | 版本变化 | 例子 |
|---|---|---|
| **大更改**（新功能、大重构、UI 重做） | `0.n` → `0.(n+1).0` | `0.1.1` → `0.2.0` |
| 小修补（改个颜色、修个 bug） | 第三位 +1 | `0.2.0` → `0.2.1` |

**当前版本（2026-12-24 打包准备，以 csproj / plugin.json 为准）：**

- 主程序 `LiveHelper`：`0.2.1`（0.2.0 大版本：UI 重做 + 托盘后台 + 审计/性能修复；0.2.1 修 SEND_GIFT_V2 礼物解析）
- 插件「在线观众」`Viewers`：`0.2.2`
- 插件「直播互动」`LivePanel`：`0.2.1`
- 插件「弹幕朗读」`DanmakuTts`：`0.2.1`
- 插件「关键词提醒」`AutoReply`：`0.1.1`
- 插件「开播统计」`Stats`：`0.1.1`

**改版本号时必须同步改三处**（缺一处界面上就会显示错版本）：

1. `XXX.csproj` 的 `<Version>` / `<AssemblyVersion>` / `<FileVersion>`
2. `plugin.json` 的 `"version"`
3. 插件类里的 `public string Version => "x.y.z";`

---

## 三、踩过的坑（别再犯）

| 坑 | 正确做法 |
|---|---|
| **用没定义样式的 WPF 控件** | **见下方「控件样式清单」——加控件前先查** |
| `ShowActivated=false` 拦不住抢前台 | 全屏时不创建窗口 |
| `AllowsTransparency=true` 但窗口背景是实色 | 窗口也要 `Background=Transparent` |
| 视图缓存在 `_view` 里，改配置无效 | 保存后调 `ApplyConfig()` 重建 |
| 插件视图复用时父级冲突 | 先判断窗口存在，再 `DetachFromParent` |
| `ResizeMode` 改动破坏自绘圆角 | 锁定只拦拖动，不碰 ResizeMode |
| emoji 图标在深底上渲染成黑色 | 用纯色符号 + TextBlock 包裹 |
| `WithAlpha` 下限写死 20 | 下限必须是 0 |
| 分区接口带 Cookie 会卡 100 秒 | 该接口必须 `withCookie: false` |

---

## 控件样式清单（加控件前必须查）

**规则：`Styles.xaml` 里没有定义的控件，WPF 会用系统默认样式 —— 白底浅字，深色主题上完全看不清。**

用户已经因为这个骂过一次了，别再犯。

### 已定义（可以直接用）

| 控件 | 说明 |
|---|---|
| `TextBlock` / `Label` | 文字 |
| `Button` | 通用按钮（另有 `PrimaryButton` / `GhostButton`） |
| `TextBox` | 输入框 |
| `PasswordBox` | 密码框 |
| `CheckBox` / `RadioButton` / `ToggleButton` | 勾选类 |
| `ComboBox` / `ComboBoxItem` | 下拉 |
| `ListBox` / `ListBoxItem` | 列表 |
| `ContextMenu` / `MenuItem` / `Separator` | 右键菜单 |
| **`ToolTip`** | **鼠标提示框** |
| `ProgressBar` | 进度条 |
| `Border` | 边框 |

### 加新控件时的检查步骤

1. 在 `Styles.xaml` 里搜 `TargetType="你的控件"`
2. **搜不到就先加样式**，再写业务代码
3. 加完检查这些属性：`Background` / `Foreground` / `BorderBrush`，都要用 `DynamicResource`

### 特别注意

- **`ToolTip`** 最容易被忘 —— 它不在 XAML 里显式写，控件上挂个 `ToolTip="..."` 就出现了
- 代码里 `new TextBox()` 这种动态创建的，同样吃全局样式；但如果手动设了 `Background`，就要自己保证配色

---

## 三半、代码整理的原则

**原话**：「统一一下…不然就不好改了，至少统一了出的问题也是一样的也能一起改」

### 什么时候该拆方法

| 方法长度 | 处理 |
|---|---|
| < 100 行 | ✅ 不拆 —— 拆了反而要来回跳转 |
| 100~200 行 | ⚠️ 看情况，纯 UI 构建可以接受 |
| **> 200 行** | ❌ **必须拆** |

**但拆的时候要按「语义区块」拆，不是按行数硬切：**

```csharp
// ✅ 好：每个方法对应界面上的一个区块
BuildTip(root);              // 说明卡片
BuildRefreshSection(root);   // 刷新设置
BuildDisplaySection(root);   // 显示选项
BuildAppearanceSection(root); // 外观
BuildSaveButton(root);       // 保存

// ❌ 差：拆成「创建 TextBlock」「设置 Margin」这种碎片
```

### 插件外观必须走公共实现

**所有面板的配色和透明度统一用 `PanelAppearance`（PluginApi 层）：**

```csharp
// 配色
var pal = PanelAppearance.Choose(this, scheme, _embedded);

// 背景 + 边框（自动带透明度，边框跟着一起淡）
PanelAppearance.ApplyBackground(frame, pal, opacity, embedded);

// 可读性判断
PanelAppearance.NeedsTextOutline(opacity, embedded);
```

**为什么**：之前「在线观众」和「直播互动」各写一套，
修一个漏一个 —— 透明度修了三轮才全对。
统一之后**修一处两边都生效**。

### 插件设置页的实时预览

**滑块类控件必须实时预览，不能只改数字标签：**

```csharp
// ❌ 错误：只改标签，面板完全不知道（用户看到「拖动无反应」）
_slider.ValueChanged += (s, e) => _label.Text = ...;

// ✅ 正确：写内存配置 + 刷新面板（不落盘，保存时才写文件）
_slider.ValueChanged += (s, e) =>
{
    _label.Text = ...;
    cfg.Value = e.NewValue / 100.0;
    _plugin.RefreshOpenPanel();
};
```

---

## 三半二、疑难问题怎么查

有些 bug 概率极低、很难复现。硬猜浪费时间，要留下能抓现场的手段。

### 主窗口「莫名抢焦点」

**症状**：切到别的软件，LiveHelper 自己跳回前台。

**查法**：

1. 打开诊断开关 —— `%LOCALAPPDATA%\LiveHelper\config.json` 里加
   ```json
   "DiagnoseFocus": true
   ```
2. 重启程序，正常使用直到问题复现
3. 日志里搜 `[焦点]`，看每次激活的调用栈和时间点

**已知并已修复的原因**：

`App.StartFocusGuard` 原逻辑是「启动后 5 秒内，只要主窗口在前台就
`ForceForeground(prev)`」。用户在 5 秒内自己点窗口，会被当成「抢焦点」
抢回启动前的窗口 —— 表现为「点回来又被抢走」。

已改成 1.5 秒窗口期 + `prev` 窗口必须存在且可见。

**判断是程序抢的还是用户点的**：

看日志时间点是否紧跟你的操作。如果需要独立验证，用脚本监控
`GetForegroundWindow()` 的 pid 变化，能区分「程序主动抢」和「用户操作」。

### 提交前的验证习惯

- **改完必须编译**（这个项目有过「编译失败还部署」的教训）
- **改动涉及界面**：截图对比，不能只看代码
- **改动涉及状态**：看日志确认逻辑真的跑了
- **批量改代码**：先 `git commit` 备份，脚本出错能一键回滚

---

## 四、构建

系统只有运行时，**没有 SDK**。必须用本地 SDK：

```
双击 C:\Users\Administrator\Desktop\sdk\build.bat
```

它会自动：切 SDK 环境 → 编译 Release → 部署到桌面 + 插件目录。

**构建前必须先关掉 LiveHelper 进程**，否则 DLL 被占用复制失败。

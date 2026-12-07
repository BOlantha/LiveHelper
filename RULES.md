# 铁律（改代码前必读）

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

`Palette` 在 `src/plugins/Viewers/Palette.cs`，是唯一配色来源。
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

**当前版本：**

- 主程序 `LiveHelper`：0.1.1
- 插件「在线观众」`Viewers`：**0.2.0**
- 插件「直播互动」`LivePanel`：0.1.1
- 插件「弹幕朗读」`DanmakuTts`：0.1.1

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

## 四、构建

系统只有运行时，**没有 SDK**。必须用本地 SDK：

```
双击 C:\Users\Administrator\Desktop\sdk\build.bat
```

它会自动：切 SDK 环境 → 编译 Release → 部署到桌面 + 插件目录。

**构建前必须先关掉 LiveHelper 进程**，否则 DLL 被占用复制失败。

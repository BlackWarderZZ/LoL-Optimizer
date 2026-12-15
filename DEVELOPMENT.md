# LoL Optimizer 开发说明

当前版本 **1.0.5**。C# 5 / .NET Framework 4.8 x64，WinForms 宿主 + WebView2 界面，Inno Setup 安装包，GitHub Releases 自动更新。

## 目录

| 路径 | 内容 |
|---|---|
| `src/PreloadCore.cs` `src/PreloadWindowAutoCalibrate.cs` | 资源预读、对局监测、出帧线程识别与绑核（来自上游，改动保持最小） |
| `src/WebShell.cs` | WebView2 宿主：消息分发、状态推送、设置（`ui.ini`）、更新、界面恢复 |
| `src/ui/index.html` | 整个界面（HTML/CSS/JS 单文件），编译时作为资源 `ui.html` 嵌入 |
| `src/SystemTweaks.cs` `src/LocalOption.cs` | Windows 兼容性/图形设置，按 EXE 备份原值并安全还原 |
| `src/Nvidia*.cs` | NVAPI DRS 读写、NVIDIA App 界面控件读写 |
| `src/PowerPlans.cs` `src/OemPower.cs` | 电源计划与笔记本厂商性能工具入口 |
| `src/MousePollingWindow.cs` `src/MouseVendors.cs` | 鼠标回报率测量（Raw Input）与厂商识别 |
| `src/Updater.cs` | 检查、下载、校验、替换更新 |
| `installer/` | Inno Setup 脚本与简体中文语言包 |
| `lib/webview2/` | WebView2 SDK 1.0.4402.50（来自 nuget.org，微软签名） |
| `tests/` | 源码测试、成品回归、WebView2 交互测试 |

### 界面与宿主通信

- JS → C#：`chrome.webview.postMessage({t: ..., ...})`，C# 在 `OnWebMessage` 中 `BeginInvoke` 到 UI 线程后进入 `Dispatch`。不能在 WebView2 事件里直接弹对话框或读写剪贴板，会产生嵌套消息循环。
- C# → JS：`Post()` 调用 `PostWebMessageAsJson`，页面 `receive(m)` 按 `m.t` 分发。浏览器进程退出后，连访问 `CoreWebView2` 都会抛 `0x8007139F`，所以 `Post` 整体包在 try 里，出错时自动重建界面。
- 多语言：`translations` 以简体中文为键，值为 `[繁中, 日, 英]`，`null` 表示繁中直接做字形转换。`MutationObserver` 自动翻译文本以及 `data-tip`、`aria-label`、`title`。不要把「预读」「调整」这类两字短词加进表：替换会作用到所有包含它的句子，英文界面会出现中英混杂。
- 说明文字：`HELP_TEXT` 里每个键为 `[中, 英, 日]`。行用 `helpMark(key)` 加 ⓘ，按钮用 `data-help="key"`。所有说明共用一个 `#globalTip` 浮层。

### 界面约定

- 按钮：`.btn` 中性描边；`.btn.pri` 强调色实底，只给本行的主动作；`.btn.caution` 橙色；`.btn.danger` 红色；`.btn.ghost` 文字按钮，用于跳转或打开外部设置。
- 强调行：`.row.preset` 左侧强调色竖条，只用于一键优化里会被写入的项目；`.row.caution` 橙色竖条，用于 Cross 等需谨慎的项目。
- 折叠组用 `details.fold`，默认展开，摘要里写状态。
- 不加装饰性动画，默认浅色主题，任何开关都必须能还原。
- 窗口宽度 ≤900 px 时侧栏变窄，≤720 px 时只显示图标。设置里的界面缩放（90/100/110/125%）改的是 WebView2 `ZoomFactor`。

## 构建与运行

```powershell
.\build.ps1                       # dist\LoL-Optimize.exe + 3 个 WebView2 DLL + LICENSE.txt
.\dist\LoL-Optimize.exe           # 需要管理员；单实例，已有实例时只唤醒旧窗口
```

用户数据在 `%LOCALAPPDATA%\LoLOptimize`（`ui.ini`、`affinity.ini`、`verified-builds.ini`、WebView2 缓存、`error.log`、`ui-startup-error.txt`）。设置环境变量 `LOLOPTIMIZE_DATA` 可以换到隔离目录，测试都这样做。

浏览器里预览界面：直接打开 `src/ui/index.html`，没有宿主时会进入演示模式，带假数据。

## 测试

运行前退出游戏和正在运行的 LoL Optimizer。所有测试使用临时配置目录，不改正式设置。

```powershell
.\tests\Run.ps1                   # 源码测试 + 成品回归（预读开始后立即停止）
.\tests\Run.ps1 -Full             # 再加一次完整双图预读（约 5 GiB 读盘请求）
.\tests\Run.ps1 -PanelOnly        # 系统/工具/复盘页的数据读取
.\tests\Run.ps1 -Game 'D:\WeGameApps\英雄联盟\Game'   # 换机器时指定游戏目录
```

WebView2 交互测试（在真实 EXE 的界面里执行点击）：

```powershell
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc -nologo -platform:x64 "-out:$env:TEMP\WebSmoke.exe" -reference:lib\webview2\Microsoft.Web.WebView2.Core.dll -reference:lib\webview2\Microsoft.Web.WebView2.WinForms.dll tests\WebSmoke.cs
Copy-Item lib\webview2\*.dll $env:TEMP
& "$env:TEMP\WebSmoke.exe" "$PWD\dist\LoL-Optimize.exe" --settings     # 或 --resources / --preset / --ui-recovery / --startup-stall
```

`--rtss` 会短暂切换全局 RTSS 显示再恢复；`--nvidia-live`、`--battery` 会操作真实 NVIDIA App，只在确认可以改动时使用。

原始测试输出（`tests/*.txt`）含本机路径和硬件信息，只留在本地，不提交。

## 发布新版本

1. 改版本号（三处要一致）：`src/PreloadWindowAutoCalibrate.cs` 的 `AssemblyVersion`/`AssemblyFileVersion`、`src/app.manifest`、`src/WebShell.cs` 的 `Version`。安装包版本自动读取 EXE。
2. 退出程序，运行 `.\release.ps1`，在 `release\<版本>\` 得到：
   - `LoL-Optimize-<版本>.zip`：程序文件夹，自动更新下载的就是它；
   - `LoL-Optimize-<版本>.zip.sha256`：没有它或哈希不符，程序会拒绝安装；
   - `LoL-Optimize-Setup-<版本>.exe`：首次安装用。
3. 提交、推送后发布：

```powershell
gh release create v1.0.1 release\1.0.1\* --title "LoL Optimizer 1.0.1" --notes "更新内容…"
```

Tag 必须是 `v` 加版本号，不能标成 pre-release 或 draft，否则 `/releases/latest` 读不到。普通 `git push` 不会触发更新。

### 更新流程（`src/Updater.cs`）

- 启动后若开启自动更新且距上次检查满 20 小时，静默请求 `api.github.com/repos/BlackWarderZZ/LoL-Optimizer/releases/latest`，结果只显示在「设置 → 更新」，发现新版时右下角提示一次。
- 用户点「下载」：先取 `.sha256`，再下载 zip 到 `%LOCALAPPDATA%\LoLOptimize\update`，校验哈希、拦截路径穿越，解压到 `update\files`。
- 用户点「重启并安装」：写一个临时 cmd，等本进程退出后用 robocopy 覆盖程序目录，再启动新的 `LoL-Optimize.exe`。不会运行安装向导，配置目录不动。预读进行中会拒绝重启。
- 测试时可以设 `LOLOPTIMIZE_UPDATE_FEED` 指向本地的 release JSON。

## 安全规则（开发时也必须遵守）

- 不修改、不删除游戏文件；不读写游戏内存；不注入；不碰 ACE 反作弊目录（Cross、TFT 里都有 ACE 组件，只提供查看占用和定位）。
- 不替用户进匹配或排位；需要实机验证时只用训练模式或自定义对局。
- 测试不写正式的 NVIDIA、电源计划、Windows 图形设置，用隔离配置或假 EXE 路径。
- 程序以管理员运行，只从 Program Files 加载 RTSS 的 DLL。
- 未实测的项目不能写成通过；保留原始输出。

## 功能状态

| 功能 | 已验证 | 未验证 |
|---|---|---|
| 资源预读 | 国服、国际服各 8/8 包；双图约 5.1 GiB 约 3 秒；停止、资源缺失、锁冲突、重复启动 | 真实十人局的英雄名单时机；国际服非 en_US 语言包 |
| 出帧线程绑核 | 拓扑识别、选核状态机、核心比较、开关持久化 | 真实对局里识别到的线程、亲和性回读、退出还原 |
| Windows 三项 + 一键优化 | 隔离注册表写入/还原、保留其他标记、外部改动保护，见下方回放对照 | 中后期团战、跨设备复测和真实输入延迟 |
| 电源 | 机箱类型判断、计划读取、厂商工具检测 | 台式机实际切换；其他 OEM 笔记本 |
| NVIDIA | 驱动最高帧率读取；NVIDIA App 页面上低延迟与 Battery Boost 的读写往返 | 见下方「遗留问题」 |
| 鼠标 | Raw Input 测量、Razer 识别 | 罗技、无名品牌、蓝牙、多鼠标 |
| 托盘、自启、窗口 | 关闭/最小化到托盘并恢复、窗口缩放重排、四种语言 | 开机自启的实际重新登录；150% DPI 与双屏 |
| 界面恢复 | 强制结束 WebView2 浏览器进程后自动重建（1.6 秒）；一分钟内第二次失败显示「重新加载界面」 | — |
| 更新 | 用 0.9.0 构建对真实 GitHub v1.0.0：发现新版、下载、SHA-256 校验、替换后 EXE 哈希与发布一致、目录里的其他文件保留、重启脚本启动的是 `LoL-Optimize.exe` 而非安装包 | 重启这一步（测试进程未提权，跳过了启动）；安装版（Program Files）上的实际替换 |
| 安装包 | 当前用户测试安装与卸载、卸载时还原系统设置 | Program Files 正式安装与 UAC 流程的人工点击 |

## 遗留问题

1. **NVIDIA 低延迟读不到。**（1.0.2 起界面只显示推荐值和打开 NVIDIA 设置的按钮，不再代为写入；下面是原因记录。） NVAPI DRS 对低延迟两个字段返回缺失（读数 `-1/-1/1`），界面显示「未读取」并禁用直接写入。NVIDIA App 路径依赖它停在英雄联盟程序页才能读写，否则按钮灰显。需要在不同驱动/App 版本上找可靠的字段，或者明确只走 App 路径。
2. **Battery Boost** 只能通过 NVIDIA App 的全局设置页读写。1.0.2 起改为显示推荐值（关闭）和设置路径。
3. **国服与国际服共用驱动配置。** 1.0.1 起按用户要求视为正常情况：两端共用时只显示一行帧率，直接写这一个配置，原值存在 `fps-shared-restore.txt`。
4. **Cross / 海斗**：用户希望能清理并可还原。因为目录里有 ACE 组件，目前只做占用查看与定位，不做删除。
5. **实战验证**：预读、绑核对帧时间（P99、>16.67 ms 帧数）的收益还没有同场景对照数据。
6. **安装版更新**：程序在 Program Files 时，替换文件依赖进程本身是管理员（当前清单就是 requireAdministrator），需要在正式安装版上实测一次。

- WebView2 浏览器进程偶发访问冲突退出（0xC0000005），多在启动后约 5 秒。1.0.3 同样存在：`--settings` 测试 1.0.3 为 6 次中 1 次，当前代码 8 次中 3 次。程序会自动重载界面。进程内有 RTSS 钩子和第三方输入法的 DLL，挂调试器 6 次均未复现，原因未定位。

## 用户需求记录（待持续核对）

- 界面统一、好看，按钮说明要详细；设置页补充常用项。（1.0.0 完成）
- 四种界面语言，所有选项随语言切换。（完成）
- 操作反馈统一在右下角提示。（完成）
- 窗口可调整大小，界面随之重排。（完成，150% DPI 待测）
- Windows 电源计划：台式机可切换，笔记本给厂商性能模式入口。（完成）
- 鼠标：识别不同品牌的驱动软件，不能只适配本机的 Razer。（部分）
- NVIDIA：国服、国际服分开设置驱动最高帧率，默认 240，可调；低延迟模式；笔记本 Battery Boost 快捷开关；兼顾没有 NVIDIA App、只有旧控制面板的电脑。（部分，见遗留问题）
- Cross：推荐清理、可还原、注意更新补回。（暂缓，见遗留问题）
- 首次启动自检，确认在不同电脑上都能检测到相关软件。（完成基础自检）
- 一键优化，重要项目用强调色标出。（完成）
- 开机自启，关闭默认缩到托盘。（完成）
- 自动更新：不重复弹安装向导，日常静默检查，确认后下载、校验、替换、重启。（完成）

## 版本记录

### 1.0.5（2026-12-15）

- 新增「更新说明」弹窗。更新后主页标题旁出现小按钮「已更新到 x」，点开后不再出现，首次安装不显示。设置 → 更新 → 更新说明可随时查看。
- 内容写在 `src/ui/index.html` 的 `CHANGES`（中、英、日），已读版本存在 `ui.ini` 的 `seenVersion`。**每次发布都要加一条**，缺少时 `release.ps1` 会停止。

### 1.0.4（2026-12-15）

- 新增「滤镜优先给英雄联盟」开关（硬件设备页）。QQ 会占住 NVIDIA 滤镜的唯一通道，开关在驱动里只关闭占用程序的滤镜组件，关闭即还原。原因与验证见「NVIDIA 游戏滤镜间歇失效」。
- 新增 Cross「只停录制，保留海斗助手」。
- 修复：手动打开程序时也会直接进托盘。现在只有开机自启（`--startup`）会，设置改名为「开机自启时最小化到托盘」，键名 `trayOnStartup`，旧键 `startMinimized` 不再读取。
- 修复：启动时先出现空白窗口再渐变成界面。窗口用 DWM cloak 隐藏到首帧画好再显示，最长等 2.5 秒。
- 修复：启动后「总览」出现黑框。这是浏览器的键盘焦点框，现在只在按 Tab 时显示，颜色跟随主题。
- 界面进程异常退出时，日志增加原因和退出码。

### 1.0.3（2026-12-15）

- 开机自启：任务原先没写优先级，Windows 按默认值 7（低于正常的 CPU 和磁盘优先级）运行，会拖慢自启后的预读。现在写入 5（正常）。旧任务在程序下次启动时自动补上，只改指向本程序自己的那个任务。
- 没有 NVIDIA 显卡的电脑：硬件设备页的 NVIDIA 部分和一键优化页的「NVIDIA 建议值」置灰、不可点，并提示去 AMD / Intel 的驱动软件设置。改为按显卡厂商 ID（`VEN_10DE`）判断，不再看有没有装 NVIDIA 软件。AMD 情况只在界面里模拟过，没有在真实 AMD 电脑上测试。
- 排查「自启后雷蛇驱动内存高」：本程序不启动、不注入、不读写雷蛇进程，运行约 9 分钟内存没有增长。

### 1.0.2（2026-12-15）

- 设置页：「本机自检」放到最上面；开机自启标「推荐开启」并说明原因（预读必须在进游戏前就在后台运行）。
- 一键优化：按钮改为「还原初始设置」，修复按钮超出卡片；新增「作者推荐配置」说明（README 同步）。
- 硬件设备：低延迟模式与 Battery Boost 改为显示推荐值、当前读数和「打开 NVIDIA 设置」（没有 NVIDIA App 时打开旧版控制面板）。没有 NVIDIA 显卡或驱动设置的电脑显示 AMD / Intel 的替代说明并隐藏 NVIDIA 选项。
- 覆盖层：常见工具按类别显示不同图标（语音、录制、对局助手、系统、显卡），不再全是同一个方块图标。
- 对局复盘：跳过没有日志的文件夹，稳定显示最近 5 局。
- 总览侧栏去掉绿点；各页标题下的小字副标题去掉。
- 托盘右键菜单改为白底、圆角悬停、加粗首项、红色「退出」。
- `build.ps1` 在 DLL 未变化时不再复制，程序运行时也能编译。

### 1.0.1（2026-12-15）

- 一键优化页改成与总览一致的布局：进度环显示「几项已开启」，右侧列出 NVIDIA 建议值；每项显示本机当前状态和「原始值已备份」，「还原到原始设置」随时恢复第一次修改前的值。
- 出帧线程：「比较核心」移到核心选择卡片顶部，与「恢复默认推荐」并排，结果显示在核心图上方。
- 硬件设备：改为与系统优化页相同的独立卡片和加粗标题；两个低延迟合并为一行（驱动能读写就直接写驱动，否则走 NVIDIA App 程序页）；国服 / 国际服共用驱动配置时只显示一行帧率并允许应用；Battery Boost 标为推荐关闭。
- 覆盖层与工具：始终列出国内外常见覆盖层工具（游戏加加、WeGame、KOOK、YY、Discord、Steam、Xbox Game Bar、AMD Adrenalin、Overwolf、Blitz、Porofessor、OP.GG、Mobalytics、OBS、Medal 等），未检测到的显示为灰色。
- 关于页：详细说明、致谢原作者并链接原项目、许可说明、免责声明。链接只允许打开这几个固定地址。

### 1.0.0（2026-12-15）

首个公开版本。相对上游 v1.0.2：WebView2 新界面、多语言、系统/硬件/覆盖层设置、一键优化、托盘与自启、安装包和自动更新。本轮（Claude 接手 GPT 的版本）：

- 界面统一：按钮改为中性描边，只有主动作用强调色；强调行改为左侧竖条；折叠组、下拉框、数字输入统一样式；每一行都有图标；窄窗口侧栏自动收起。
- 总览页新增「预读计划」面板，直接显示地图、共用资源、本局英雄、着色器、自动开始的开关状态。
- 约 60 条详细说明（中/英/日），每个选项和按钮旁的 ⓘ 可查看；繁中自动转换。
- 设置页重新分组（常规、外观、客户端、更新、数据与支持、关于），新增界面缩放与「复制诊断信息」。
- 修复：WebView2 浏览器进程退出后访问 `CoreWebView2` 抛出 `0x8007139F`，弹出 .NET 未处理异常窗口并白屏。现在自动重建界面，并全局捕获 UI 线程异常写入 `error.log`。
- 修复：后台线程发给界面的消息此前会被静默丢弃，现在转到 UI 线程再发送。
- 修复：后备「重新加载界面」按钮继承旧深色主题的浅色文字，几乎看不见；改为蓝底白字。
- 修复：从托盘恢复时窗口仍处于最小化（隐藏状态下设置 `WindowState` 无效）。
- 修复：NVIDIA 低延迟下拉在读不到模式时显示空白，改为「未读取」。
- 更新源设为 `BlackWarderZZ/LoL-Optimizer`，新增 `release.ps1` 生成发布文件；替换文件时 robocopy 最多重试 30 秒。
- 测试：源码 + 成品回归 + 面板 54 项、WebSmoke `--settings` 19 项、`--resources` 7 项、`--preset`、`--ui-recovery`（首次崩溃自动重建、一分钟内二次崩溃显示按钮）、`--startup-stall`（用去掉首份状态确认的页面单独编译）全部通过。

## 2026-12-15 · 正式发布包联网回归

- 项目根目录 LoL Optimizer.lnk 和本机开机任务均指向 dist\LoL-Optimize.exe。安装包、更新器和快捷方式依赖这一文件名，产品名可独立显示。
- 对照 BlackWarderZZ/LoL-Optimizer Releases 的 ZIP SHA-256，四份本地发布包均匹配。在独立目录分别调用正式 EXE 内的 Updater.Check、IsNewer，旧版再执行 Download，未覆盖正在使用的程序。
- 1.0.0、1.0.1、1.0.2 均从真实 latest 接口识别 v1.0.3，下载、校验、解压全部通过。三个解压后的 EXE 与 dist 一致，SHA-256 为 7C67B25898DA0ABACD88DFCDDD1CB880F613EAA59A01BEDA3FB4090853BA0C5E。1.0.3 判定已最新。未实测退出后覆盖及重启。更新脚本启动前未检查 robocopy 退出码，后续应处理复制失败。
- 启动时自动检查需开关开启，且首次检查或距上次成功检查至少 20 小时。下载需用户确认。只推送代码不会触发更新。当前本地 v1.0.1、v1.0.2 标签与 origin 同名标签指向不同，核对本项目使用 origin 的 7b2b801、589155a。
- 资源预读只读映射。绑核和提高优先级会对游戏线程调用 Windows API。Cross/TFT 仅查看或定位。未进行对局或账号处罚测试，不能承诺零风险。

## 2026-12-15 · Windows 三项回放对照

目标为改善操作响应和低帧。显示延迟仅覆盖帧开始到显示这一段。回放没有真实玩家操作，不能推算鼠标按下到屏幕变化的时间，也不能测服务器往返延迟。

- 本机 RTX 5070 Ti Laptop GPU，3840 × 2160 无边框，DX11，游戏垂直同步关，目标上限 240 FPS，Windows 高性能计划。保留本机原有预读、绑核、优先级和驱动设置，不测这些设置的独立收益。Windows 录制原本关闭，按要求跳过。
- 两个国服回放从头开始，每轮重启游戏。A 为原设置，F 仅移除禁用全屏优化标志，W 仅将窗口化游戏优化设为 0，G 仅将 GPU 偏好由 2 改为 0。沿用应用的注册表字段，独立脚本读回并逐轮还原，不调用软件的持久还原槽。保留 HIGHDPIAWARE 和 AutoHDREnable。该测试不包含 UI 点击链路。
- 用 [PresentMon](https://github.com/GameTechDev/PresentMon/blob/main/README-ConsoleApplication.md) 2.6.1 按进程与主交换链分组，采样前指定首帧后 8–36 秒为主区间，另用 12–34 秒复核。游戏日志全程均帧包含加载，单独记录。1% Low 为 1000 除以最慢 1% 帧间隔的均值，P99 为帧间隔第 99 百分位。display95 取 MsUntilDisplayed（提交到显示）的 P95。cpuToDisplay95 逐帧用 TimeInMs + MsUntilDisplayed − CPUStartTimeInMs 估算帧开始到显示，再取 P95。仅统计有显示时间的样本。对比每段回放自身的基线，前后基线差值用来描述波动，不能代替置信区间。

### 实测结果

[逐轮数据](tests/2026-12-15-system-ab.csv) 中 0 和 1 对应两个回放，顺序分别为 A F W G A、A G W F A。表内差值为单项改动减去同一回放两次 A 的均值，斜杠前后为回放 0 和 1。低帧越高越好，时间越短越好。

| 改动 | 1% Low 差值 FPS | 帧间隔 P99 差值 ms | 帧开始至显示 P95 差值 ms |
|---|---:|---:|---:|
| F 去掉禁用全屏优化 | +0.27 / −0.36 | +0.026 / −0.008 | +0.013 / −0.037 |
| W 关闭窗口化游戏优化 | +2.58 / +0.27 | −0.021 / −0.024 | −0.014 / +0.003 |
| G 改为系统选择 GPU | −0.52 / −2.05 | −0.003 / −0.017 | +0.022 / −0.052 |

10 轮共 66,863 个主区间样本，全部 Hardware: Independent Flip，无超过 8.33 ms 的帧间隔。各轮仅一条交换链，日志均未记录失焦。基线 1% Low 两次相差 0.62 / 1.61 FPS。复核 12–34 秒时 W 的低帧变化为 +3.44 / −0.16 FPS，G 为 −1.10 / −2.31 FPS。G 仍使用相同独显。没有足够证据把这三个选项宣传成稳定降低操作延迟的通用优化。两段均为回放开局，单个改动每段只跑一轮，尚未覆盖团战、独占全屏、其他设备及真实输入。原有一键优化策略未调整。

10 轮均记录还原检查，结束后两条注册表字符串与快照逐字相同，录制保持关闭。仅原始设置预跑有失焦，未纳入统计。本机归档 notes/2026-12-15-system-ab/（不上传）包含逐帧 frames.csv、游戏日志摘录、运行顺序、基线及脚本。进入归档目录依次运行 python analyze.py 和 python compare.py 可离线复算。bench.ps1 记录当次机器与采样进程参数，不是通用启动器。

## 2026-12-15 · 国服 Cross 单项低帧测试

每轮播放 130 秒，主区间为第一帧后 10–120 秒。低帧沿用前述算法，0.1% Low 取最慢 0.1% 的平均帧间隔换算。前后半段和 15–115 秒区间另存于本机 notes/2026-12-15-cross/segments.csv。TFT 不参与。

[当前逐轮结果](tests/2026-12-15-cross.csv) 中 A 为 Cross 完整，首两轮每 26 秒复查 CrossProxy、海斗、iCreate 和 recorder 进程。两段分别有 26,168 和 26,238 帧，1% Low 为 180.63 和 180.34，0.1% Low 为 134.91 和 130.05 FPS。此为基线，不能用于声称清空 Cross 有收益。WeGame 已加载该目录的 DLL，切换时要核实进程退出、目录未被补回，并记录大厅是否同样打开。

### 保留海斗的 iCreate 对照与新按钮

按用户新要求取消清空整个 Cross。C 组仅临时移出 icreate，海斗与 CrossProxy 保留。独立采样进程每轮检查 6 次，均有 LolAICoach、AICoachApp 和 CrossProxy，无 icreateLol 或 recorder。仅验证进程状态，未验证实际对局中的海斗交互或录制功能。结束后放回全部 316 个文件，逐一 SHA-256 一致。重新启动大厅后可再检查录制进程。

| 轮次 | 回放 | 状态 | 均帧 | 1% Low | 0.1% Low | P99 ms |
|---|---|---|---:|---:|---:|---:|
| 1 | 0 | 完整 | 237.89 | 180.63 | 134.91 | 5.122 |
| 2 | 1 | 完整 | 238.53 | 180.34 | 130.05 | 5.092 |
| 3 | 1 | 停用录制，6.7 秒重新获焦，仅参考 | 228.22 | 155.16 | 111.75 | 5.794 |
| 4 | 0 | 停用录制，失焦，排除 | 219.81 | 138.74 | 98.80 | 6.295 |
| 5 | 0 | 停用录制 | 224.08 | 151.74 | 115.79 | 5.967 |
| 6 | 1 | 停用录制 | 227.13 | 156.72 | 114.12 | 5.762 |

大厅窗口在 A 组结束后已最小化，C 组结束后未最小化，无法确认各轮大厅渲染负载一致。未完成同窗口状态下的交叉复测，不能把下降归因于 iCreate。保留默认，不推荐以提升低帧为由关闭。游戏日志与两批采样文件见本机 notes/2026-12-15-cross，运行 python analyze.py 复算。切换前后先核对大厅状态、进程、失焦和设置，再复测同一回放。

系统优化 → 客户端存储 → 国服录制与精彩时刻。应用将 Cross 下的 icreate 原地改名为 icreate.LoLOptimizer.disabled，单独还原。检测到运行中则拒绝修改。更新后新旧目录并存则禁止覆盖。排除一键优化与 Windows 还原。不释放磁盘空间。未操作 coach、TFT 或共享文件。tests/Run.ps1 -PanelOnly 通过七项临时目录测试和成品面板读取。用真实文件副本调用成品内部逻辑，运行中拒绝修改，独立改名往返 316 个哈希一致。尚未在真实客户端安装目录通过新按钮完成往返。

后续单测 NVIDIA Freestyle 与 RTSS。先验证 NVIDIA App 中游戏滤镜和照片模式、游戏识别和 Alt+F3，再对比原状态、只隐藏 OSD、完全退出 RTSS 后重开同一回放，并恢复。分别记录面板能否呼出、滤镜是否实际生效及是否保持。此次检测到 MSI Afterburner 与 RTSS 运行，未改设置，尚不能判断冲突。

## 2026-12-15 · NVIDIA 游戏滤镜间歇失效

用户需求：国服 LOL 以前能用滤镜，现在有时 Alt+F3 能打开但只有少量选项，或者滤镜无效果。保留用户滤镜和海斗，优先排查 RTSS、覆盖层启动顺序和截图中三个 NVIDIA 服务。先查官方资料，再用同一回放重复验证。后续在硬件设备和覆盖层页提供可选诊断与可撤销的修复入口，说明修改范围和是否需重开游戏，不纳入一键优化。不能把单次成功当作修好。

- RTX 5070 Ti Laptop，驱动 621.14，NVIDIA Overlay 11.0.9.585，Alt+F3 已绑定。日志识别 league of legends.exe，FREESTYLE=1，nvcamera toggle state 为 true。记录面板打开、滤镜列表初始化、画面生效和跨局保持四个层次。
- 当地时间 15:29、17:01、17:02、17:04 都出现 SetFilter 超时和 FilterSection 初始化失败。17:01 有滤镜预览，约 15 秒后仍超时。17:02 仅隐藏 RTSS 显示也超时。17:04 临时按游戏排除后仍加载 RTSSHooks64.dll，不算干净对照。临时配置已撤回，OSD 已恢复。结束 RTSS 后 MSI Afterburner 自动重启它。
- 服务基线：NVDisplay.ContainerLocalSystem、NvContainerLocalSystem 均自动运行，FvSvc 手动且已停。17:07 临时启动 FvSvc，未改启动类型。上次用户按 Esc 停止测试，未验证修复。复测后按原状态恢复。保留原预设，不清缓存，不自动改驱动或禁用服务。

### 结论（同日 17:31 后更正）

以上 RTSS 和 FvSvc 的推测均不成立。

- 原因：滤镜只有一个本机通道 `Ansel:NvCamera`，先加入的程序独占。QQ 会加载 `NvCamera64.dll` 并先占住，之后游戏的加入请求被拒绝（`Received duplicate JOIN`），所有 SetFilter 因此超时。Alt+F3 面板属于覆盖层进程，所以仍能打开。
- 日志：`C:\ProgramData\NVIDIA Corporation\NVIDIA App\MessageBus\MessageBusBroadcast.log`。
- 处理：驱动配置项 `ANSEL_ENABLE`（0x1075D972）对占用程序设为 0。代码在 `src/FilterChannel.cs`、`src/FilterOptions.cs`，原值保存在 `filter-channel-restore.txt`。不写入游戏使用的驱动配置。
- 已验证：开启后 17:40 重开 QQ，3 分钟内没有加载 `NvCamera64.dll`，日志无新的加入记录。
- **未验证**：QQ 运行时，进游戏后滤镜列表完整且有效果。

## 来源

上游 [Unde2Sky/LoL-Resource-Preloader](https://github.com/Unde2Sky/LoL-Resource-Preloader) v1.0.2（commit 77fe4b8），GPL-3.0。

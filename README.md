<p align="center"><img src="docs/images/banner.jpg" alt="LoL Optimizer：英雄联盟的资源预读、出帧线程绑核和每局帧数复盘" width="100%"></p>

<p align="center">
  <a href="https://github.com/BlackWarderZZ/LoL-Optimizer/releases/latest"><img src="https://img.shields.io/github/v/release/BlackWarderZZ/LoL-Optimizer?label=%E6%9C%80%E6%96%B0%E7%89%88&color=0c6b58" alt="最新版"></a>
  <a href="https://github.com/BlackWarderZZ/LoL-Optimizer/releases"><img src="https://img.shields.io/github/downloads/BlackWarderZZ/LoL-Optimizer/total?label=%E4%B8%8B%E8%BD%BD&color=0c6b58" alt="下载次数"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011%20x64-0c6b58" alt="Windows 10 / 11 x64">
  <a href="LICENSE"><img src="https://img.shields.io/badge/%E8%AE%B8%E5%8F%AF-GPL--3.0-0c6b58" alt="GPL-3.0"></a>
</p>

<p align="center">
  <b><a href="https://github.com/BlackWarderZZ/LoL-Optimizer/releases/latest">下载最新版</a></b> ·
  <a href="https://testingcf.jsdelivr.net/gh/BlackWarderZZ/LoL-Optimizer@mirror/LoL-Optimize.zip">国内镜像下载</a> ·
  简体中文 / 繁體中文 / 日本語 / English
</p>

英雄联盟（国服 WeGame / 国际服 Riot）的 Windows 优化工具。开着它正常打游戏就行：

- **进局自动预读**：进入加载界面时，自动认出本局地图（峡谷、大乱斗、训练模式），把地图和双方英雄要用的资源提前读进内存，加载更快，第一波团战少卡顿。
- **出帧线程绑核**：找出游戏里负责出帧的线程，固定到一个性能核上，减少帧数波动。
- **每局帧数复盘**。点选卡顿或 5 秒低帧时段，查看局部 1% Low、大厅 CPU 用量和可用的 NVIDIA 整卡读数。打开“记录每局帧数”后，采样和最忙的后台进程名随报告保存在本机。可在对局复盘页关闭记录。
- **常用设置集中一处**：Windows 图形、NVIDIA 驱动、电源和覆盖层设置，每项都记下原值，随时还原。

不修改游戏文件，不读写游戏内存，不注入，不碰反作弊。

## 看一眼

<p align="center"><img src="docs/images/home.png" alt="总览：Q 版 3D 地图显示会预读的地图，下方是进局自动项和最近几局的帧率" width="100%"></p>

<table>
  <tr>
    <td width="50%"><img src="docs/images/review.png" alt="对局复盘：每局就地展开，帧数曲线、各帧数段占比、前中后期和卡顿时刻"><br><sub><b>对局复盘</b>：每局就地展开，曲线上标出卡顿和切出游戏的时间</sub></td>
    <td width="50%"><img src="docs/images/thread.png" alt="出帧线程：核心拓扑图，选一个性能核绑定出帧线程"><br><sub><b>出帧线程</b>：按核心拓扑选一个性能核，进局自动绑定</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/images/system.png" alt="系统优化：Windows 图形选项、处理器实际频率测量和电源计划"><br><sub><b>系统优化</b>：每项都能还原，还能测处理器的真实频率</sub></td>
    <td width="50%"><img src="docs/images/manual.png" alt="使用说明：每个选项的详细解释和常见问题，可以搜索"><br><sub><b>使用说明</b>：每个选项的解释和常见问题，按 F1 随时打开</sub></td>
  </tr>
</table>

<details>
<summary>深色主题</summary>
<p align="center"><img src="docs/images/home-dark.png" alt="深色主题的总览页" width="100%"></p>
</details>

## 功能

| 页面 | 做什么 |
|---|---|
| 总览 | Q 版 3D 地图沙盘：显示会预读的地图（峡谷、大乱斗各一套模型，选「都预读」且没开局时轮流出现），镜头从自己基地看向对面；进局后从游戏日志识别地图、红蓝方和双方英雄，头像取自本机客户端，迷雾随预读进度散开；一键开始/停止、进局自动项开关、最近 5 局帧率 |
| 资源预读 | 进局时把地图包、共用资源、本局英雄和着色器缓存读进 Windows 文件缓存，减少首次放技能、首次见到皮肤时的卡顿。地图按客户端记录自动识别；读进来的数据保持正常的内存优先级，不会被 Windows 最先清掉。支持国服和外服双客户端自动切换、自动搜索目录、检查资源包 |
| 出帧线程 | 进局后通过 ETW 识别负责出帧的渲染线程，绑定到选定的 CPU 核心，可选提高该线程优先级。核心拓扑图、短任务比较核心 |
| 一键优化 | 一键应用或还原当前客户端的三项 Windows 设置。NVIDIA 低延迟和限帧分开调整，显示当前驱动版本及最近四局逐帧实战记录 |
| 系统优化 | 核对当前客户端画面配置、主屏刷新率、游戏模式和后台捕获。Windows 图形设置逐项开关和还原。另有 CPU 频率短测、台式机电源计划、笔记本厂商工具和客户端存储 |
| 硬件设备 | NVIDIA 驱动最高帧率（两端共用一份配置时只需设一次）；低延迟模式直接切换和还原；Battery Boost 的推荐值和设置入口；鼠标回报率测量与厂商工具入口；滤镜优先给英雄联盟（解决 QQ 等软件占用 NVIDIA 滤镜，导致 Alt+F3 滤镜不全或无效） |
| 覆盖层与工具 | 国服海斗助手检查开关、最近一局和覆盖层启动记录。MSI Afterburner / RTSS 显示开关、NVIDIA 覆盖层入口；列出游戏加加、WeGame、KOOK、Discord、Steam、Game Bar、Overwolf、Blitz、OBS 等常见覆盖层，正在运行的会标出 |
| 对局复盘 | 每局的帧数波动：整局曲线、平均、1% Low、0.1% Low、卡顿时刻，和同地图平时的对比。每局就地展开，能看到各帧数段占比、前中后期、网络延迟、处理器频率、后台占用和当时的滤镜画质。打完自动加入记录，不弹窗；以前的对局用游戏日志里每 10 秒的平均值 |
| 设置 | 本机自检、语言、主题、界面缩放与窗口大小、开机自启、关闭到托盘、自动更新、使用说明和功能介绍、复制诊断信息；托盘右键菜单也能切换地图、自启、关闭方式和主题 |

每个选项旁的 ⓘ 有详细说明：改的是什么、什么时候有用、怎么还原。第一次打开时有一分钟的功能介绍；所有说明都汇总在「设置 → 使用说明」里，可以搜索，随时按 F1 打开。

## 如何选择设置

先保留当前驱动配置。比较时固定游戏版本、画质、供电和回放片段，每轮只改一项，重复查看平均 FPS、1% Low、0.1% Low 和卡顿次数。不同实战只能作参考，帧率数据也不能直接衡量输入延迟。

| 项目 | 推荐 | 说明 |
|---|---|---|
| 开机自启 + 关闭到托盘 | 开启 | **资源预读必须在进入游戏之前就在后台运行**，所以玩 LOL 建议开机自启，程序会在托盘里等待对局 |
| 资源预读 | 全部开启 | 共用资源、本局英雄、着色器缓存、进局自动开始、低内存保护；地图进局自动识别，地图选项只影响手动预读 |
| 出帧线程 | 开启 | 自动绑定到推荐的性能核，并提高该线程优先级 |
| 禁用全屏优化 | 按需对照 | 遇到全屏卡顿或切换异常时单独测试，其他兼容标记保持不变 |
| 窗口化游戏优化 | 核对系统偏好 | Windows 11 的 DX10/11 窗口或无边框游戏可能受益，已使用翻转呈现时收益可能很小 |
| 高性能 GPU | 核对使用的显卡 | 多显卡设备优先检查。与窗口化优化分别还原 |
| NVIDIA 低延迟模式 | 保持现状 | 可单独测试关闭、开启、超高。跟随全局表示游戏没有单独指定模式 |
| 帧率上限 | 保持现状 | 240 FPS 只是初始备选值。在「硬件设备」保存目标后，需另点应用。可单独取消或还原驱动限帧，游戏和其他工具仍可能限帧 |
| Battery Boost（笔记本） | 关闭 | NVIDIA App：图形 → 全局设置。插电玩游戏 |
| 覆盖层 | 精简 | 只保留需要的一个监控浮窗，其他游戏内覆盖层尽量关闭 |

低延迟模式和最高帧率直接写入显卡驱动，第一次修改前备份原值；驱动版本不支持时改为显示「打开 NVIDIA 设置」按钮。Battery Boost 只能在 NVIDIA 自己的设置里修改，因此只显示推荐值和入口（没有 NVIDIA App 时打开旧版控制面板）。没有 NVIDIA 显卡时，这些选项会变灰不可点，AMD / Intel 显卡请在各自的驱动软件里设置帧率上限。

## 安装与更新

- 首次安装：从 [Releases](https://github.com/BlackWarderZZ/LoL-Optimizer/releases/latest) 下载 `LoL-Optimize-Setup-<版本>.exe`，或下载 zip 解压后直接运行 `LoL-Optimize.exe`。
- 需要 Windows 10/11 x64、.NET Framework 4.8 和 Microsoft Edge WebView2 Runtime（Windows 11 自带）。
- 程序以管理员身份运行，因为设置线程亲和性和优先级需要管理员权限。
- 自动更新：每 3 小时检查一次，挂在托盘时也会，对局中不检查。有新版本时，软件右上角出现「新版本」按钮，托盘图标和任务栏出现红点。点开能看到这次改了什么；你点「下载并更新」后才会下载，SHA-256 校验通过后重启替换文件，配置保留。
- 连不上 GitHub 时：1.1.1 起，更新会自动改走 jsDelivr 的镜像，不需要代理。首次安装可以用镜像下载[最新 zip](https://testingcf.jsdelivr.net/gh/BlackWarderZZ/LoL-Optimizer@mirror/LoL-Optimize.zip)，解压后直接运行 `LoL-Optimize.exe`。

## 常见问题

**会不会封号？**
软件不碰游戏本身：不修改游戏文件，不读写游戏内存，不注入任何东西，也不接触反作弊。它做的都是 Windows 本来就允许的事：把文件读进系统缓存、决定游戏线程跑在哪个核心、修改系统和显卡驱动的设置。游戏环境政策以官方为准，请自行决定是否使用。

**为什么需要管理员权限？**
固定游戏线程的核心、记录每一帧的出帧事件、修改电源计划和显卡驱动设置，Windows 只允许管理员做这些。

**需要一直开着吗？**
需要。预读、线程绑定和对局记录都在进局时自动进行，所以建议开机自启。关掉窗口后软件留在托盘继续工作，平时几乎不占处理器。

**帧数没有变化怎么办？**
先到「对局复盘」打开那一局，看平均帧数、1% Low 和卡顿时刻。帧数被显示器刷新率或帧率上限封顶时，曲线是平的；NVIDIA 滤镜、录屏和后台下载都会拖慢游戏。笔记本可以在「系统优化」测一下处理器的真实频率，看是否被省电模式或 BIOS 设置压住。

**会上传我的数据吗？**
不会。设置和对局记录只保存在这台电脑上。软件只在检查更新时联网，访问 GitHub 或它的 jsDelivr 镜像。

**改过的设置怎么还原？**
每项改动都记下了原来的值。在那一行点「还原」，或在「系统优化」页点「全部还原」。卸载前建议先还原一遍。

## 安全边界

- 不注入 DLL，不读写游戏进程内存，不修改、不删除游戏文件，不碰反作弊组件。
- 预读只是普通的只读文件读取；绑核和优先级使用与任务管理器相同的 Windows API（`SetThreadAffinityMask` / `SetThreadPriority`）。
- 帧数记录只接收 Windows 公开的画面提交事件（ETW，PresentMon 用的同一类数据），不打开游戏进程。记录只存在本机，不含玩家名。
- Windows 与 NVIDIA 设置在第一次修改前保存原值，可逐项或全部还原。值被其他程序改过时拒绝还原并提示，不会覆盖。
- 本工具不保证帧率提升，效果取决于硬盘、内存和场景。游戏环境政策以官方为准，请自行决定是否使用。

## 从源码构建

需要 Windows 上的 .NET Framework 4.x x64 编译器（系统自带），不需要 Visual Studio 或 NuGet。

```powershell
.\build.ps1          # 生成 dist\LoL-Optimize.exe 及 WebView2 DLL
.\release.ps1        # 生成 release\<版本>\ 下的 zip、.sha256 和安装包（需要 Inno Setup 6）
```

开发说明、测试方法和发布流程见 [DEVELOPMENT.md](DEVELOPMENT.md)。

## 致谢

本项目基于 [Unde2Sky](https://github.com/Unde2Sky) 的开源项目 [LoL-Resource-Preloader](https://github.com/Unde2Sky/LoL-Resource-Preloader)（v1.0.2）修改而来。资源预读、对局监测、通过 DXGI ETW 识别出帧线程并绑核，这些核心能力都来自原作者基于 WPR / FrameView 抓包分析所做的工作。LoL Optimizer 在此基础上增加了新界面、多语言、系统与硬件设置、一键优化、托盘常驻和自动更新。感谢原作者的开源贡献。

## 许可

GPL-3.0，见 [LICENSE](LICENSE)。再分发时请同样保留许可证和上面的来源说明。

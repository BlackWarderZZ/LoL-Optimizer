# LoL Optimizer

英雄联盟（国服 WeGame / 国际服 Riot）的 Windows 优化工具。核心是**地图与英雄资源预读**和**出帧线程绑核**，另外把常用的 Windows、NVIDIA、电源和覆盖层设置集中到一个界面里，每一项都能还原。

[下载最新版](https://github.com/BlackWarderZZ/LoL-Optimizer/releases/latest) · 简体中文 / 繁體中文 / 日本語 / English

## 功能

| 页面 | 做什么 |
|---|---|
| 总览 | Q 版 3D 地图沙盘：显示会预读的地图（峡谷、大乱斗各一套模型，选「都预读」且没开局时轮流出现），镜头从自己基地看向对面；进局后从游戏日志识别地图、红蓝方和双方英雄，头像取自本机客户端，迷雾随预读进度散开；一键开始/停止、进局自动项开关、最近 5 局帧率 |
| 资源预读 | 进局时把地图包、共用资源、本局英雄和着色器缓存读进 Windows 文件缓存，减少首次放技能、首次见到皮肤时的卡顿。支持双客户端自动切换、自动搜索目录、检查资源包 |
| 出帧线程 | 进局后通过 ETW 识别负责出帧的渲染线程，绑定到选定的 CPU 核心，可选提高该线程优先级。核心拓扑图、短任务比较核心 |
| 一键优化 | 读取本机当前设置，对选定客户端一次开启禁用全屏优化、窗口化游戏优化、高性能 GPU；第一次修改前备份原始值，随时一键还原 |
| 系统优化 | 上述 Windows 选项逐项开关、电源计划（台式机）/厂商性能模式入口（笔记本）、客户端存储占用 |
| 硬件设备 | NVIDIA 驱动最高帧率（两端共用一份配置时只需设一次）；低延迟模式直接切换和还原；Battery Boost 的推荐值和设置入口；鼠标回报率测量与厂商工具入口；滤镜优先给英雄联盟（解决 QQ 等软件占用 NVIDIA 滤镜，导致 Alt+F3 滤镜不全或无效） |
| 覆盖层与工具 | MSI Afterburner / RTSS 显示开关、NVIDIA 覆盖层入口；列出游戏加加、WeGame、KOOK、Discord、Steam、Game Bar、Overwolf、Blitz、OBS 等常见覆盖层，正在运行的会标出 |
| 对局复盘 | 最近 5 局的平均 / 最大帧时间与失焦次数（来自游戏日志） |
| 设置 | 本机自检、语言、主题、界面缩放、开机自启、关闭到托盘、自动更新、复制诊断信息；托盘右键菜单也能切换地图、自启、关闭方式和主题 |

每个选项旁的 ⓘ 有详细说明：改的是什么、什么时候有用、怎么还原。

## 作者推荐配置

作者自己在用的组合（i9-13900HX + RTX 5070 Ti 笔记本，WeGame 国服，240 FPS 上限）。不同电脑效果不同，可以先照着设，再按自己的帧时间微调。

| 项目 | 推荐 | 说明 |
|---|---|---|
| 开机自启 + 关闭到托盘 | 开启 | **资源预读必须在进入游戏之前就在后台运行**，所以玩 LOL 建议开机自启，程序会在托盘里等待对局 |
| 资源预读 | 全部开启 | 峡谷 + 大乱斗、共用资源、本局英雄、着色器缓存、进局自动开始、低内存保护 |
| 出帧线程 | 开启 | 自动绑定到推荐的性能核，并提高该线程优先级 |
| Windows 三项 | 开启 | 禁用全屏优化、窗口化游戏优化、高性能 GPU，在「一键优化」页一键应用，可随时还原 |
| NVIDIA 低延迟模式 | 超高 | 在「硬件设备」页直接选择，或在「一键优化」页应用 |
| 帧率上限 | 240 FPS | 用驱动限帧，略低于你能稳定跑到的帧率；游戏内帧率设为不限制 |
| Battery Boost（笔记本） | 关闭 | NVIDIA App：图形 → 全局设置。插电玩游戏 |
| 覆盖层 | 精简 | 只保留需要的一个监控浮窗，其他游戏内覆盖层尽量关闭 |

低延迟模式和最高帧率直接写入显卡驱动，第一次修改前备份原值；驱动版本不支持时改为显示「打开 NVIDIA 设置」按钮。Battery Boost 只能在 NVIDIA 自己的设置里修改，因此只显示推荐值和入口（没有 NVIDIA App 时打开旧版控制面板）。没有 NVIDIA 显卡时，这些选项会变灰不可点，AMD / Intel 显卡请在各自的驱动软件里设置帧率上限。

## 安装与更新

- 首次安装：从 [Releases](https://github.com/BlackWarderZZ/LoL-Optimizer/releases/latest) 下载 `LoL-Optimize-Setup-<版本>.exe`，或下载 zip 解压后直接运行 `LoL-Optimize.exe`。
- 需要 Windows 10/11 x64、.NET Framework 4.8 和 Microsoft Edge WebView2 Runtime（Windows 11 自带）。
- 程序以管理员身份运行，因为设置线程亲和性和优先级需要管理员权限。
- 自动更新：每 12 小时最多检查一次，挂在托盘时也会。有新版本时，托盘图标、任务栏和软件左上角出现红点。你点「下载」后才会下载；SHA-256 校验通过后，点「重启并更新」替换文件并重启，配置保留。
- 连不上 GitHub 时：1.1.1 起，更新会自动改走 jsDelivr 的镜像，不需要代理。首次安装可以用镜像下载[最新 zip](https://testingcf.jsdelivr.net/gh/BlackWarderZZ/LoL-Optimizer@mirror/LoL-Optimize.zip)，解压后直接运行 `LoL-Optimize.exe`。

## 安全边界

- 不注入 DLL，不读写游戏进程内存，不修改、不删除游戏文件，不碰反作弊组件。
- 预读只是普通的只读文件读取；绑核和优先级使用与任务管理器相同的 Windows API（`SetThreadAffinityMask` / `SetThreadPriority`）。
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

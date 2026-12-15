# LoL Optimizer

英雄联盟（国服 WeGame / 国际服 Riot）的 Windows 优化工具。核心是**地图与英雄资源预读**和**出帧线程绑核**，另外把常用的 Windows、NVIDIA、电源和覆盖层设置集中到一个界面里，每一项都能还原。

[下载最新版](https://github.com/BlackWarderZZ/LoL-Optimizer/releases/latest) · 简体中文 / 繁體中文 / 日本語 / English

## 功能

| 页面 | 做什么 |
|---|---|
| 总览 | 预读进度、当前预读计划、目录与线程状态，一键开始/停止 |
| 资源预读 | 进局时把地图包、共用资源、本局英雄和着色器缓存读进 Windows 文件缓存，减少首次放技能、首次见到皮肤时的卡顿。支持双客户端自动切换、自动搜索目录、检查资源包 |
| 出帧线程 | 进局后通过 ETW 识别负责出帧的渲染线程，绑定到选定的 CPU 核心，可选提高该线程优先级。核心拓扑图、短任务比较核心 |
| 一键优化 | 读取本机当前设置，对选定客户端一次开启禁用全屏优化、窗口化游戏优化、高性能 GPU；第一次修改前备份原始值，随时一键还原 |
| 系统优化 | 上述 Windows 选项逐项开关、电源计划（台式机）/厂商性能模式入口（笔记本）、客户端存储占用 |
| 硬件设备 | NVIDIA 驱动最高帧率（两端共用一份配置时只需设一次）、低延迟模式、Battery Boost（推荐关闭）；鼠标回报率测量与厂商工具入口 |
| 覆盖层与工具 | MSI Afterburner / RTSS 显示开关、NVIDIA 覆盖层入口；列出游戏加加、WeGame、KOOK、Discord、Steam、Game Bar、Overwolf、Blitz、OBS 等常见覆盖层，正在运行的会标出 |
| 对局复盘 | 读取游戏日志里的帧时间摘要 |
| 设置 | 语言、主题、界面缩放、开机自启、关闭到托盘、自动更新、复制诊断信息 |

每个选项旁的 ⓘ 有详细说明：改的是什么、什么时候有用、怎么还原。

## 安装与更新

- 首次安装：从 [Releases](https://github.com/BlackWarderZZ/LoL-Optimizer/releases/latest) 下载 `LoL-Optimize-Setup-<版本>.exe`，或下载 zip 解压后直接运行 `LoL-Optimize.exe`。
- 需要 Windows 10/11 x64、.NET Framework 4.8 和 Microsoft Edge WebView2 Runtime（Windows 11 自带）。
- 程序以管理员身份运行，因为设置线程亲和性和优先级需要管理员权限。
- 自动更新：启动时每 20 小时最多静默检查一次 GitHub Releases，结果只显示在「设置 → 更新」。你点「下载」后才会下载；SHA-256 校验通过后，点「重启并安装」替换文件并重启。不会再次运行安装向导，配置保留在 `%LOCALAPPDATA%\LoLOptimize`。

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

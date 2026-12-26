# SkyCamera

**面向《光·遇》拍摄创作的 Windows 桌面工具 · A Windows desktop toolkit for cinematic capture in Sky**

[中文介绍](#中文介绍) · [English](#english) · [私有发行版 / Private release](https://github.com/lllusion-cat/SkyCamera/releases/tag/v1.0.0.0) · [公开下载 / Public downloads](https://github.com/lllusion-cat/SkyCamera-Update/releases/latest)

当前正式版本 / Current stable version: **1.0.0.0** · Windows x64 · .NET 10 · WPF / WPF UI 4.3.0

## 中文介绍

SkyCamera 将相机控制、画面调整、运镜编辑和素材后处理集中在一个 WPF 桌面程序中，帮助创作者组织机位、设计镜头并处理拍摄素材。界面以中文为主，支持浅色和深色主题。此仓库存放私有源码，并在私有 Release 提供完整程序包（需仓库访问权限）；在线更新附件与面向用户的下载入口托管在独立的公开更新仓库。

### 主要功能

| 功能 | 说明 |
| --- | --- |
| 相机与拍摄 | 相机增强、无人机飞行速度、拍摄比例、构图辅助、镜头滤镜与直方图等拍摄工具。 |
| 画面调整 | 专业调色、HSL、RGB 曲线，以及 ReShade 预设和参数控制；具体效果受游戏与渲染环境影响。 |
| 运镜编辑 | 关键帧与手动运镜、轨迹管理、固定点注视、人物追踪、撤销与重做。 |
| 演员与跟拍 | 演员名单、昵称与 UID 识别，选择跟随演员；相对／绝对方向锁定及移动、转向平滑。 |
| 分镜工作区 | 镜头时间线、属性编辑、复制与换序、空间预览及连续试飞。 |
| 多账号监视 | 并列、四宫格、六宫格与九宫格监视布局，支持独立窗口和双击返回游戏。 |
| AI 照片修复 | 使用 Real-ESRGAN 4× 处理已保存的图片，支持修复强度、重叠分块和新截图监听，另存结果。 |
| 视频后处理 | 按原分辨率进行 RIFE 插帧，默认 2×、512 核心分块；复制封装原音轨，输出另存为 MP4。 |
| 在线更新 | 自动检查与手动检查、后台下载路线测速、文件级增量下载、长度与 SHA-256 校验、独立更新器和安装健康检查。 |

1.0 已移除摄影棚、场景构建和衣橱快换；已有本机个人预设仍保留。视频处理管线仅使用 RIFE，发布包不含 BasicVSR++ 或 DLSS5。动作优化等标注为实验的功能，仍以各功能说明中的验证范围为准。

### 安装与使用

1. 在[私有仓库 1.0 Release](https://github.com/lllusion-cat/SkyCamera/releases/tag/v1.0.0.0)下载 `SkyCamera-1.0.0.0-win-x64.zip`，或使用[公开更新仓库的 Latest Release](https://github.com/lllusion-cat/SkyCamera-Update/releases/latest)。后续版本使用对应版本的完整包。
2. 将**整个压缩包**解压到可写目录，运行根目录的 `SkyCamera.exe`。运行时、产品模块、图片／视频模型和 FFmpeg 随完整包提供；请保留解压后的目录结构。
3. 选择目标游戏进程，再按页面说明启用相机相关功能。多账号机位监视可独立使用；照片和视频后处理处理的是已保存的媒体文件。
4. 在“设置”中检查更新或安装新版本。更新时按提示正常关闭程序，等待独立更新器完成替换与健康检查。

视频后处理保持原宽高，插帧倍数可设为 2～8。优先 DirectML；推理失败时对当前帧对执行 CPU 重算并显示提示。编码器按实际尺寸与帧率试运行后选择硬件编码，不可用时回退软件编码。处理速度取决于设备、分辨率、帧率、分块和倍数，不保证实时处理。

当前视频流程为 SDR RGB24、按平均帧率输出 CFR；不保留 HDR、字幕或原始 VFR 时间戳。原音轨直接复制，是否能封装到 MP4 仍受原音频编码兼容性限制。详细说明见[视频后处理](Skycamera/VIDEO_POST.md)与[AI 照片修复](Skycamera/IMAGE_REPAIR.md)。

### 更新机制与发布附件

- 私有源码：[`lllusion-cat/SkyCamera`](https://github.com/lllusion-cat/SkyCamera)。公开下载：[`lllusion-cat/SkyCamera-Update`](https://github.com/lllusion-cat/SkyCamera-Update)。
- 客户端通过公开 Release 的 `releases/latest/download/version.json` 读取清单。清单与目标版本附件一起发布。
- 客户端直接比较本地文件与**目标版本**清单，仅下载缺失或内容变化的文件。跨越多个版本时，无需逐版下载安装中间版本。
- Release 中按哈希命名的 `.bin` 是增量更新所需的文件资产，完整 ZIP 供首次安装或手动交付使用。请勿删除这些资产，也不要逐个下载 `.bin` 安装。
- 产品版本相同时不会因构建 ReleaseId 不同而反复提示更新。稳定启动器独立版本保持 `0.8.7.0`，产品模块使用 `Version.props` 中的版本。

### 开发与构建

需要 Windows x64、PowerShell 7、.NET 10 SDK，以及包含 MSVC x64 和 Windows SDK 的 Visual Studio C++ 构建工具。保留仓库相对目录；相机业务源码由模块工程链接编译。

```powershell
# 在仓库根目录执行：构建原生监视模块，并运行完整回归
pwsh -File Skycamera/build-monitor-native.ps1
pwsh -File Skycamera/test.ps1

# 日常发布构建：自动将 Patch 加一，输出到 Skycamera/publish
pwsh -File Skycamera/build.ps1

# 已分配版本的构建／CI：复用版本；使用全新的输出和普通暂存目录
pwsh -File Skycamera/build.ps1 -ReuseVersion -GitHubTag v1.0.0.0 `
  -OutputRoot G:/SkyCameraBuild/1.0.0.0/install `
  -ArchiveDirectory G:/SkyCameraBuild/1.0.0.0/packages `
  -StagingRoot G:/SkyCameraBuild/1.0.0.0/staging
```

`Skycamera/Version.props` 是唯一产品版本来源。本次标签固定为 `v1.0.0.0`，下一次正常构建为 `1.0.1.0`。不要覆盖既有版本包或历史标签；同版本重试使用新的独立输出目录。ReShade Add-on 由构建工程调用其脚本生成。

| 路径 | 职责 |
| --- | --- |
| `Skycamera/WpfApp1/` | SkyCamera 启动宿主、界面源码与应用资源。 |
| `Skycamera/UI/` | 编译 WPF 页面与界面的模块工程。 |
| `SkyTool/WpfApp1/Core/Camera/` | 相机业务、控制器、接口校验与媒体处理的唯一源码入口。 |
| `SkyTool/CameraModules/` | 链接相机业务源码、生成相机模块程序集。 |
| `Skycamera/Update.Client/`、`Update.Contracts/` | 在线更新客户端与清单契约。 |
| `Skycamera/Launcher/`、`Updater/`、`HealthCheck/` | 稳定启动器、独立更新器和安装健康检查。 |
| `tests/`、`tools/`、`.github/workflows/` | 回归、发布验收工具和跨仓库发布工作流。 |

`SkyTool` 目录也包含独立的 SkyTool 应用。SkyCamera 发布入口是 `Skycamera/build.ps1`；相机共享源码的位置不改变两个应用各自的模块边界。

### 兼容性与文档

游戏相关功能在使用前执行对应接口、身份与状态校验；不兼容或校验失败时按功能提示停止。自动回归和安装健康检查不代表所有游戏版本、显卡、动作或拍摄效果均完成实机验证。实验功能请先参考当前说明。第三方组件与模型的说明和许可随对应目录及发布包提供。

- [功能与使用记录](Skycamera/README.md) · [更新日志](Skycamera/CHANGELOG.md)
- [版本管理](Skycamera/VERSIONING.md) · [接口兼容性](Skycamera/COMPATIBILITY.md)
- [跨仓库发布配置](Skycamera/docs/GITHUB-RELEASE.md) · [增量更新契约](Skycamera/docs/GENERALUPDATE-OSS.md)
- [模块与更新架构](Skycamera/docs/MODULARIZATION-AND-UPDATES.md) · [公开发布验收](Skycamera/docs/RELEASE-SMOKE.md)
- [1.0 发布记录](Skycamera/docs/RELEASE-1.0.0.0.md)

## English

SkyCamera is a Windows WPF application for camera control, shot planning and media post-processing in Sky: Children of the Light. It brings camera settings, color adjustments, motion editing and captured-media processing into one desktop workspace. The interface is primarily Chinese and supports light and dark themes. This repository contains private source code and provides a complete application ZIP in its private Release (repository access required). A separate public repository hosts user-facing downloads and online update assets.

### Features

| Area | Capabilities |
| --- | --- |
| Camera and shooting | Camera enhancements, drone flight speed, aspect ratios, composition guides, lens effects and histogram tools. |
| Image appearance | Color grading, HSL and RGB curves, plus ReShade presets and controls, subject to the game and rendering environment. |
| Camera motion | Keyframe and manual motion, reusable paths, fixed targets, actor tracking, undo and redo. |
| Actors and follow shots | Actor names and UID identification, actor selection, relative/world direction locks, and movement/turn smoothing. |
| Storyboard workspace | Shot timeline, property editing, duplication, reordering, spatial previews and continuous trial playback. |
| Multiple accounts | Side-by-side, four-, six- and nine-view monitoring, a separate monitor window, and double-click access to the game. |
| Photo restoration | Real-ESRGAN 4× for saved images, adjustable strength, overlapping tiles and optional monitoring of newly saved screenshots. Results are saved separately. |
| Video post-processing | RIFE frame interpolation at the original resolution, default 2× with 512-pixel core tiles; original audio is remuxed into a separate MP4 output. |
| Updates | Automatic/manual checks, background route measurement, file-level incremental downloads, length/SHA-256 validation, an independent updater and installation health checks. |

Version 1.0 removes the studio, scene-building and wardrobe-switching features while preserving existing local presets. Video processing uses RIFE only; BasicVSR++ and DLSS5 are excluded from release packages. Features labeled experimental, including action adjustments, retain their documented verification limits.

### Install and run

1. Download `SkyCamera-1.0.0.0-win-x64.zip` from the [private 1.0 Release](https://github.com/lllusion-cat/SkyCamera/releases/tag/v1.0.0.0) or the [latest public Release](https://github.com/lllusion-cat/SkyCamera-Update/releases/latest). Use the matching full ZIP for a newer version.
2. Extract the **entire archive** into a writable directory and launch the root `SkyCamera.exe`. The complete package includes the runtime, application modules, image/video models and FFmpeg. Keep the extracted directory structure intact.
3. Select the intended game process and follow the relevant page instructions. Multiaccount monitoring works independently; photo and video processing operate on saved files.
4. Use Settings to check for updates. When installing, close the app normally as prompted and allow the separate updater to finish replacement and health checks.

Video interpolation supports 2×–8× and preserves the source dimensions. DirectML is preferred; an inference failure triggers a reported CPU retry for the current frame pair. Hardware encoding is selected only after a trial using the actual dimensions and frame rate, with software fallback when unavailable. Processing speed depends on hardware and input settings; real-time processing is not guaranteed.

The current video pipeline uses SDR RGB24 and constant frame rate based on the average source rate. It does not preserve HDR, subtitles or original variable-frame-rate timestamps. Original audio is copied without re-encoding, subject to MP4 codec compatibility. See [video processing](Skycamera/VIDEO_POST.md) and [photo restoration](Skycamera/IMAGE_REPAIR.md) for details.

### Updates and release assets

Source is maintained in [`lllusion-cat/SkyCamera`](https://github.com/lllusion-cat/SkyCamera), while public downloads are in [`lllusion-cat/SkyCamera-Update`](https://github.com/lllusion-cat/SkyCamera-Update).

The client reads `releases/latest/download/version.json` from the public Release, compares local files against the target manifest, and downloads only missing or changed files. It can upgrade directly across skipped versions without downloading every intermediate release. Hash-named `.bin` assets provide these individual files; the complete ZIP is intended for installation or manual distribution. Keep the `.bin` assets available for the updater.

The client compares product versions, so a different ReleaseId at the same product version does not repeatedly trigger an update. The stable bootstrap has its own `0.8.7.0` version; product modules use `Skycamera/Version.props`.

### Development

Build on Windows x64 with PowerShell 7, the .NET 10 SDK, and Visual Studio C++ Build Tools including MSVC x64 and the Windows SDK. Keep the repository layout intact. The commands in the Chinese section above build the native monitor, run the full regression suite, and create a release.

A normal `pwsh -File Skycamera/build.ps1` increments Patch automatically and publishes to `Skycamera/publish`. For an allocated/tagged version, use `-ReuseVersion`, the exact `-GitHubTag`, a fresh output directory and a regular staging directory. The current tag is `v1.0.0.0`; the next normal build allocates `1.0.1.0`. Existing packages and historical tags must remain immutable. The project builds the ReShade Add-on through its build script.

| Path | Responsibility |
| --- | --- |
| `Skycamera/WpfApp1/` and `Skycamera/UI/` | SkyCamera application host, WPF interface sources/resources and UI compilation project. |
| `SkyTool/WpfApp1/Core/Camera/` | Single source location for camera logic, controllers, compatibility checks and media processing. |
| `SkyTool/CameraModules/` | Projects linking the camera sources into modular assemblies. |
| `Skycamera/Update.Client/` and `Update.Contracts/` | Update client and manifest contracts. |
| `Skycamera/Launcher/`, `Updater/` and `HealthCheck/` | Stable bootstrap, separate updater and installation health verification. |
| `tests/`, `tools/` and `.github/workflows/` | Regression checks, release acceptance tools and publishing workflows. |

The repository also contains the separate SkyTool application. SkyCamera is built through `Skycamera/build.ps1`; sharing camera source locations does not merge the two application boundaries.

Game-facing features validate their interfaces, object identities and state before use. Automated tests and installation health checks do not establish live compatibility with every game version, GPU, action or visual effect. Consult the feature documentation for experimental status. Third-party component/model notices and licenses are provided with the corresponding directories and release packages.

### Documentation

Most detailed documents are currently in Chinese:

- [Usage and feature notes](Skycamera/README.md) · [Changelog](Skycamera/CHANGELOG.md)
- [Versioning](Skycamera/VERSIONING.md) · [Compatibility](Skycamera/COMPATIBILITY.md)
- [Release workflow setup](Skycamera/docs/GITHUB-RELEASE.md) · [Incremental update contract](Skycamera/docs/GENERALUPDATE-OSS.md)
- [Module/update architecture](Skycamera/docs/MODULARIZATION-AND-UPDATES.md) · [Public release acceptance](Skycamera/docs/RELEASE-SMOKE.md)
- [Version 1.0 publication record](Skycamera/docs/RELEASE-1.0.0.0.md)

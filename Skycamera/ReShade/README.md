# ReShade画质调优

已接入“画面表现”，替换原“摄影画质增强”。UI 通过官方 Add-on API 调整 ReShade，Vulkan 渲染回调应用参数；拍摄联动通过相机业务模块提供已校验的只读角色/渲染器身份，无需开启相机注入。
已在当前游戏上确认官方 Vulkan 运行库、API 20 Add-on 及原有五个效果加载成功，用户已确认可见效果。其他场景的画面表现及性能仍需按设备验收。

### 从程序内完成部署

画面表现的“运行状态”会持续显示 ReShade 缺少的依赖，无需展开参数菜单。
启用“ReShade画质调优”时会先检查系统 Vulkan 层注册、当前 Sky.exe 登记、Add-on、预设、十二个效果及公共头文件。缺少依赖时弹出是否安装的确认；拒绝后保持关闭，确认后在后台自动下载并安装。
也可点击“安装 / 修复依赖”。下载固定的官方 **6.8.0 完整 Add-on 支持版**、SweetFX、qUINT 与 ReShade 公共头文件，全部通过内置 SHA-256 校验后，才调用官方安装器的 `--headless --api vulkan`，随后部署效果、Add-on 与七个预设。已有配置和被替换效果保存在游戏目录 `SkyCamera-ReShade-Backup/`。效果只安装本功能需要的十二项，保留作者许可证和说明。
下载阶段可以取消；官方系统层安装开始后，程序等待安装完成，关闭窗口也会等待，不强杀安装器。Windows 若弹出管理员确认，请用户手动处理。下载错误、哈希不一致、安装失败均显示原因，可重试；校验通过的缓存保存在 `%LOCALAPPDATA%/SkySaki/ReShade/6.8.0/`，官方安装日志为其中的 `official-setup.log`。
**必须重启游戏**才能加载新安装的 Vulkan 层和 Add-on；程序不会强制结束游戏。
“更新预设 / Add-on”保留为高级维护入口。绿色状态仍要求收到游戏渲染帧的实际应用确认，文件齐全不等于已生效。下载仅针对 ReShade 依赖；AI 模型仍是离线打包内容，不联网下载。
完整 Add-on 支持版的官方多人游戏风险提示会出现在安装确认中。

## 1. 架构与目录

```text
SkyTool/WpfApp1/Core/Camera/ReShade/  唯一业务源码
  ReShadeProtocol.cs / .h           一致的192字节 v2 协议
  ReShadeSharedMemory.cs            C# MMF与Mutex封装
  ReShadeController.cs              账号身份、后台检测、心跳、设置快照
  ReShadeDependencyInstaller.cs     官方下载校验、Vulkan安装、效果部署
  ReShadeDeployment.cs              依赖复检、配置合并、Add-on部署
  ReShadeRuntimeState.h             接管前参数与技术状态保存/恢复
  SkyCameraReShadeAddon.cpp         官方API、Vulkan回调、uniform枚举
  ReShadeProtocolFixture.cpp        不进入游戏的原生通信回归
SkyTool/CameraModules/Sky.Camera.ReShade/  独立C#模块
Skycamera/WpfApp1/
  CameraPage.ImageTools.cs          每账号控制器接入
  DisplayPage.xaml / .xaml.cs       预设、滑块、总开关、确认状态
Skycamera/ReShade/
  build-addon.ps1
  Presets/                         七种完整风格
  Effects/                         十二个效果、公共头文件与作者许可
  ReShade.config.example.ini
Skycamera/ThirdParty/ReShade/       固定版本官方SDK与许可证
```

界面默认总开关关闭，仅探测。每账号保存独立 PID/创建时间/完整路径，切换账号和页面不改变旧账号目标。
状态绿色只有收到相同序号的 Add-on 应用确认且效果实际开启时才显示；用户开启请求不等于加载成功。

## 2. 共享内存结构

C# `[StructLayout(LayoutKind.Sequential, Pack=8, Size=192)]` 和 C++ `#pragma pack(push,8)`。
完整可编译定义在上述 `.cs/.h`，C++ 有 sizeof/offsetof static_assert，另有 C#→原生 EXE→C# 实际通信测试。

| 偏移 | 字段 | 类型/长度 |
|---|---|---|
| 0 | Magic/Version/Size/ProcessId | 4×uint32 |
| 16 | CreatedFileTime | int64 |
| 24 | Command/Sequence | 2×uint32 |
| 32 | PresetIndex/ParameterId | 2×int32 |
| 40 | ParameterValue/Enabled | float32/uint32 |
| 48 | Sharpen/Saturation/Bloom/Contrast/FilmGrain | 5×float32 |
| 68 | CapturePolicy（拍摄生效） | uint32 |
| 72 | ControllerHeartbeat/AddonHeartbeat | 2×uint64 |
| 88 | AppliedSequence/Status | 2×uint32 |
| 96 | ControllerToken | uint64 |
| 104 | MissingMask/ApiVersion/ActualEnabled/Capabilities | 4×uint32 |
| 120 | PhotoFrames/VideoFrames | 2×uint64 |
| 136 | CaptureModule/Context/Player/Renderer/Heartbeat | 5×uint64 |
| 176 | CaptureState/CaptureError | 2×uint32 |
| 184 | Reserved3 | uint64 |

Magic=0x53435253，Version=2。命令 None=0/Preset=1/Parameter=2/Enable=3/Release=4。
映射名 `Local\SkyCamera.ReShade.v2.{PID}.{CreatedFileTime:X16}`，互斥锁名加 `.Lock`；由 Add-on 创建，WPF 只打开。
WPF 后台100ms写入完整设置快照，30ms互斥锁超时；渲染端以0ms尝试读取，不阻塞等候外部进程。
回写只改反馈字段，不覆盖同帧稍后到达的新命令。心跳使用系统单调毫秒计数，3秒失联释放接管；ControllerToken 防止两个工具同时争抢。

## 3. Add-on 源码与行为

完整 C++ 见 `SkyCameraReShadeAddon.cpp`。使用 register_addon 和 init/destroy、reshade_reloaded_effects、reshade_begin_effects、reshade_present、reshade_open_overlay。
begin_effects 前应用参数，present 在全效果关闭后仍接收重开请求；效果重载后重新枚举 handle。
通过效果文件名+uniform名称匹配，防止写到别的效果的同名变量。

| WPF参数 | 效果/变量 | 范围 |
|---|---|---|
| 锐化 | LumaSharpen.fx / sharp_strength | 0–2 |
| 饱和度 | Tonemap.fx / Saturation | -1–1 |
| 辉光 | qUINT_bloom.fx / BLOOM_INTENSITY | 0–1 |
| 对比度 | Curves.fx / Contrast | -0.5–0.5 |
| 颗粒 | FilmGrain.fx / Intensity | 0–0.1 |

接管时保存原预设路径、技术启停及参数；控制结束或心跳超时交回第三方原状态。本程序 Add-on 同目录的七个预设默认关闭：游戏重启、未启用、关闭工具或失联后均不能因上次保存的预设再次自动生效。按完整路径识别，其他目录的同名预设及 Feeder 预设保持原行为。SDK 的 set_current_preset_path 会保存当前预设，再切换目标。
运行期间通过官方配置 API 禁用 KeyOverlay/KeyEffects/KeyScreenshot 并拒绝 overlay 打开事件。部署时设置 `[OVERLAY] TutorialProgress=4`，关闭预设切换消息，避免热键置空后首次安装教程横幅一直停留；Add-on 同时维护全局和 runtime 教程进度。通过官方 `reshade_overlay` 回调及与 6.8.0 匹配的 ImGui 函数表，在提交绘制之前将内置 `Splash Window`、`Message Window` 的绘制命令数量归零：包括启动的几秒提示在内，安装、加载和通知均不显示在游戏画面中。只影响这两个固定版本通知窗口，不修改游戏像素、私有内存或 ReShade DLL；保留顶点/索引结构及其他绘制数据。安装状态、缺失依赖和错误仍显示在 WPF，并可查阅 ReShade.log。更新旧 Add-on 和教程配置后需正常重启游戏。
PerformanceMode 和 LoadOnlyEnabledEffects 必须为0，否则编译常量/未加载效果会令实时 uniform 不存在。

## 4. WPF完整调用

`ReShadeSharedMemory.cs` 包含所有共享内存打开、协议检查、租约、互斥和释放；`ReShadeController.cs` 包含后台检测与100ms推送。
`DisplayPage.xaml` 是现有主窗口导航中的完整页面，不再另起程序；`DisplayPage.xaml.cs` 处理预设切换、参数绑定与启停。
`CameraPage.ImageTools.cs` 将页面操作转发到账号控制器。滑块和预设进入 Config，只保存偏好，启动不自动启用。

## 5. 七个完整预设

`Presets/Clear.ini` 清晰锐利型、`Dream.ini` 梦幻氛围型、`Cinema.ini` 电影感型均已提供完整内容。
使用标准 SweetFX 的 LumaSharpen/Tonemap/Curves/FilmGrain，以及 qUINT 的 Bloom。加强三种预设差异：清晰型强化边缘与色彩，梦幻型增加柔光并降低对比，电影型降低饱和度并增强对比。qUINT 内部对辉光强度取三次方，旧值 0.08/0.18 的实际贡献过低；新预设使用 0.65/1.0/0.50，并降低曝光、关闭自适应曝光。仍可用滑块细调，明亮场景以实际画面为准。保留用户已有参数；更新后重新选择预设才应用新默认值。
新增 `HighContrast.ini` 高反差电影、`Cyberpunk.ini` 赛博青橙、`Competitive.ini` 竞技清晰和 `Monochrome.ini` 黑白版画。分别使用 Levels/LiftGammaGain、Technicolor2/Vibrance、FakeHDR、Monochrome/Vignette 等效果建立风格，保留原五项滑块。黑白风格通过 Monochrome 完全去色。屏幕与拍摄使用同一所选技术链及执行顺序；切回基础风格会禁用额外技术。

随包包含固定作者档案中的十二个效果及所需公共头文件，保留各作者许可证与说明，来源摘要见 `Effects/sources.json`。已有 Vulkan 运行库的用户更新本地内容无需重新下载效果；运行库缺失时仍需明确同意安装。

## 6. 编译与部署

1. 开发机安装 .NET 10 SDK 和 Visual Studio 的“使用 C++ 的桌面开发”，包含 MSVC x64 与 Windows SDK。
2. `pwsh -NoProfile -File Skycamera/ReShade/build-addon.ps1` 产出 `bin/SkyCamera.ReShade.addon64` 和等价 `.addon`。只部署一个后缀，避免重复加载。WPF 项目直接 build 也会在源文件变化时构建 Add-on。
3. 使用官方 ReShade **6.8.0 完整 Add-on 支持版本**为 `Sky.exe` 安装 Vulkan。SDK固定正式标签 v6.8.0 的提交 `18deaa52de0c425a78b329e9cb3c497281cd00ec`，使用 API 20；已纠正上一版误用开发分支 API 21、导致正式运行库拒绝注册的问题。不把“能找到任意ReShade DLL”当成API兼容确认。
4. 安装 SweetFX 与 qUINT；将 config.example 的字段合入该游戏实际使用的 ReShade.ini，保留其他现有配置。
5. 在 ReShade.ini 设置的 AddonPath 下放置：

```text
Sky.exe
ReShade.ini
addons/
  SkyCamera.ReShade.addon64
  SkyCamera/Presets/
    Clear.ini
    Dream.ini
    Cinema.ini
    HighContrast.ini
    Cyberpunk.ini
    Competitive.ini
    Monochrome.ini
reshade-shaders/SkyCamera/  随包部署所需效果及公共头文件
```

WPF发布目录里的 `ReShade/Presets` 应复制为 AddonPath 的 `SkyCamera/Presets`，不是直接把整个发布目录扔进游戏。
安装/复制后重新启动游戏，在 WPF 选择账号，打开“画面表现 → ReShade画质调优”并开启总开关；整个流程无需 Home/F12。
当前按 `Version.props` 的产品版本本地发布，常规构建自动递增 Patch，不上传仓库。仅需应用输出可用：

```powershell
dotnet publish Skycamera/WpfApp1/WpfApp1.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o diagnostics/image-reshade-20261206/dev-app
```

## 7. 排错

- 未发现 ReShade：确认安装目标为当前 `Sky.exe` 和 Vulkan，重启游戏，检查实际加载模块和 ReShade.log；Vulkan不要求模块一定叫dxgi.dll。
- 已发现 ReShade但没有Add-on：确认完整 Add-on 支持版、API兼容、addons路径和64位；程序不会自动把DLL装入游戏。
- 共享内存打不开：检查PID/创建时间匹配、同一Windows会话与权限、Add-on是否创建runtime；重启游戏后必须重新选择进程。不要手动创建假映射绕过身份校验。
- 缺少参数掩码：位0锐化/1饱和度/2辉光/3对比度/4颗粒。检查效果文件和变量名称、搜索路径、shader编译错误、PerformanceMode=0；更名效果须同步改Add-on映射。
- 无法实时调节：看应用序号是否确认、Add-on心跳是否更新。最小化或暂停渲染可能导致心跳超时，恢复渲染后才应用。
- 另一控制器占用：关闭另一份工具或等3秒租约失效，不删除共享映射来抢占。
- 游戏更新后失效：显示滤镜使用官方 ReShade API；取景与原生拍摄联动还要求通过当前游戏版本、角色和渲染器校验。先查 Vulkan/ReShade 加载变化、SDK API 版本和 shader 兼容性，不能仅凭离线测试声称游戏仍可用。
- 效果关闭后再开无响应：present回调负责这个路径；检查Add-on加载日志及反馈，而不是发送Home/F12。

验证命令：`dotnet run --project tests/SkyCamera.ImageTools.Tests -c Release`；全套：`pwsh -File Skycamera/test.ps1`。

## 原生拍照和录像

画面表现 → ReShade画质调优的配置菜单新增“拍照 / 录像中生效”，默认勾选；新账号的 ReShade 总开关仍关闭。取消勾选时，原生手持、自拍、三脚架和无人机取景期间暂停滤镜，退出取景自动恢复。切换预设保留此偏好，切页和账号不改变其他账号配置。

Add-on 通过官方 init_pipeline / bind_pipeline / render pass 和 copy 回调识别经过 SHA-256 校验的四类照片、六类录像合成程序。录像在原生图像复制至编码器前，通过自有暂存纹理按预设顺序执行当前风格所选的 ReShade 技术，再将结果交给原生读回。照片还包含直接映射纹理保存的路径：仅为支持的单层 RGB8 颜色目标增加双向复制能力，在已识别的独立照片 pass 结束后核对原生纹理身份、尺寸、可映射标志与最终布局，完整执行所选效果后回写该照片目标并恢复布局；按绘制代次去重。不会覆盖普通屏幕合成源，不改变原生文件目录或编码器。效果未就绪、身份或租约失效时保留原图。原有调色生成的 SPIR-V 只新增标准 OpModuleProcessed 来源标记，保持资源接口。

自有 GPU 纹理最多 24 张、256 MiB；游戏仍使用的纹理不会被销毁，退出 runtime 时等待队列再释放自有资源。效果分辨率变体在后台渲染帧中预热；首次遇到未准备好的尺寸会保留原图并报告“尚未就绪”，所选技术全部实际执行后才使用处理结果。HDR/非常规编码输出需要实机验收，不能把过滤命中次数当成最终文件画质验证。

管线身份按 Vulkan device 保存，窗口缩放或交换链重建只清理旧 runtime 的暂存图像，直到游戏实际销毁管线 / device 才忘记管线身份。管线绑定可发生在 render pass 之前并跨 pass 保留；仅在实际绘制时记录原生拍摄来源，避免漏掉复用管线的照片，或把仅绑定未绘制的普通图像误当成拍摄输出。

协议升级至 v2：旧 Add-on 需正常退出游戏后更新并重开，旧控制器不能误写新协议。无效版本、角色/渲染器身份、过期心跳或未知取景状态均暂停本程序的滤镜，避免取景关闭时误渲染。关闭工具或通信超时恢复第三方接管前设置，本程序预设保持关闭。

2026-12-06 当前游戏、Vulkan 与 ReShade 6.8.0 组合已完成实机对照：固定低饱和参数确实进入原生照片及录像最终文件；关闭拍摄开关后照片与录像保留原色，取景暂停、退出恢复正常。验证包含 1920×1009 照片与 1920×1008 录像，其他分辨率、设备、HDR 与游戏更新后的路径仍须重新验收。版本保持 0.8.12.0，仅本地发布。

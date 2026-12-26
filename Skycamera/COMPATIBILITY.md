# 相机关键接口检测

注入入口不再计算或比较游戏 EXE 的 SHA-256，也不以文件版本号阻断使用。选择游戏进程后，开启“注入相机”会先用只读进程句柄检测全部关键接口；全部通过才创建写入控制器的内存连接、分配执行区和安装挂钩。任一失败返回“当前游戏版本暂不适配”，列出失败接口与原因；窗口继续可用，加载完成、解除其他工具占用后可以重新开启注入重试。

版本号读取失败显示“未知”，不影响判定。PID、启动时间、路径、对象归属和运行期间的指令读回保护继续保留。检测不调用游戏函数，不以“地址可执行”代替 ABI 验证。

代码入口与模块静态数据检查主模块边界及页权限；运行时堆对象（包括 UI 隐藏标记）通过精确读取、值域与前后引用稳定性验证，不要求属于主模块。

ReShade 拍摄联动独立于相机注入，每次发送拍摄租约时使用只读连接复用 `actor` 与 `capture` 的同一组检查，不再比较 EXE 摘要，也不会重查其他已由本工具接管的挂钩。场景或接口变化时暂停联动并报告具体原因，后续检查恢复正常再发送租约。校准读取同样先验证本地角色接口，保留现有布局存档键和采样前后身份校验。

## 文件与职责

| 文件 | 职责 |
| --- | --- |
| `SkyTool/WpfApp1/Core/Camera/InterfaceValidator.cs` | 独立接口结果、聚合报告、注册校验、异常隔离、取消、通用 AOB 扫描 |
| `SkyTool/WpfApp1/Core/Camera/CompatibilityMemory.cs` | 只读进程连接、身份确认、精确读取、模块边界和内存权限检查 |
| `SkyTool/WpfApp1/Core/Camera/CameraCompatibilityChecker.cs` | 关键接口检查方法；通过特性自动发现，无功能专属主流程分支 |
| `SkyTool/WpfApp1/Core/Camera/CameraCompatibilityChecker.Modules.cs` | 演员 UID、滑冰动作／物理／模型、原生拍摄联动的独立检测 |
| `SkyTool/WpfApp1/Core/Camera/CameraSceneController.Compatibility.cs` | 原生着色器内容与接口布局验证，供准入和实际使用复用 |
| `Skycamera/WpfApp1/StartupAnimationWindow.xaml.cs` | 开屏只读校验、实时辐条、失败明细、重试与取消 |
| `Skycamera/WpfApp1/CompatibilityViewModel.cs` | 注入期间每账号独立保存检测状态与明细 |

当前共 19 组关键接口。原有 11 组覆盖场景与本地人物、原生相机与变焦、无人机运镜与朝向、无人机入口与拥有状态、锁定与姿势、照片与高清输出、场景合成与滤镜、场景合成资源、游戏帧率与内录、镜头旋转、人物列表与幕布。0.9.0.0 补齐以下五组，后续增加录制时长、穿越机姿态接口及图标隐藏修复；它们进入同一开屏及注入前注册表，进度数量自动同步：

| ID | 检测范围 |
| --- | --- |
| `players-uid` | UID 解码指令、本地有效标志、非空 UID、前后身份及所属场景稳定性；供演员列表及人物锁定共同使用 |
| `skating-animation` | 完整动作启动、运动命令、释放／取消／节点结束、原生任务退出及静止切换；同时核对原生速度函数和栈恢复依赖 |
| `skating-physics` | 滑冰输入、速度、惯性和转向的四处原生模式读取 |
| `skating-model` | 模型高度补偿及最终模型朝向／竖直挂钩 |
| `capture` | 原生照片／录像入口、平台虚函数、录像状态、渲染后端及有界拍摄纹理池；空池正常，无需先拍照 |
| `icon-hide` | 录像按钮独立绘制入口、原生 UI 隐藏状态设置及过滤代码、调用归属与隐藏标记范围；不要求先隐藏 UI 或开始录像 |

接口存在与账号拥有无人机是两种状态：接口通过不自动开启隐藏无人机入口。

本次还核对了 Contracts、Core、Application、Services、Imaging、Video、ReShade、WPF UI 及更新链。轨迹、机位、演员资料、撤销重做、快捷键和退出协调没有独立新增游戏入口，继续复用上述相机／人物接口。AI 修复的离线模型和 ONNX 执行提供程序、ReShade 的 Add-on／共享内存协议和依赖属于本机可选依赖，分别由模块健康检查及使用前检测负责；未安装可选依赖不会伪装成游戏接口不兼容，也不会在启动扫描时下载或部署。

## 定位策略与边界

当前生产路径采用“模块基址＋相对偏移＋多处指令／常量／对象关系校验”，属于允许的偏移校验方案。ASLR 改变基址不影响定位；游戏更新仅改版本号、非关键代码或非关键资源时，只要这些校验仍通过即可启用。关键函数、对象布局或所依赖的合成着色器接口变更则拒绝启用，并指出失败位置。

当前原生运镜与渲染帮助代码内仍包含相对偏移，因此不会把单个 AOB 匹配到的新地址直接用于写入，也不承诺任意游戏更新后自动适配。完整迁移到动态定位需要将所有相关调用、全局引用、结构布局和原生帮助代码统一从已验证的解析结果生成。检测通过表示已注册的接口约束通过，不能穷尽证明所有未知原生语义；控制器使用时仍做归属、指令、状态和读回检查。

`AobScanner.FindUnique` 已提供后续动态定位所需的通用只读实现：

```csharp
using var memory = new CompatibilityMemory(target);
var pattern = new AobPattern("48 8B ?? ?? 48 85 C0 74 ??");
long candidate = AobScanner.FindUnique(
    memory.Read, memory.ExecutableRanges(), pattern, cancellation);
// 此示例签名仅演示格式；实际使用前必须补充接口专属的锚点与语义校验。
```

扫描只遍历主模块内已提交、可读、可执行且非 Guard 的内存区域，按块读取，保留块间签名重叠，不跨不可读间隙拼接。支持 `?`、`??`、`A?`、`?F` 通配；精确读失败或匹配不唯一均失败，不取第一个结果。签名应覆盖接口特有的多条指令，将易变的 RIP 位移、调用偏移等字节设为通配，并校验解析后的调用目标、数据引用、只读常量及第二处独立锚点。最后确认对象类型、所属场景、数值范围和前后引用稳定，再允许使用。

着色器资源校验保留内容摘要与反射布局检查：这是合成资源接口契约，不是游戏 EXE 版本门禁；防止换版后错误替换不兼容的 SPIR-V。界面会具体报告资源名。当前关闭的副机位实验和单独诊断工具保留各自已验证镜像限制，不参与正常相机准入，也不因此重新开放实验页面。历史轨迹、机位的文件格式标识不改写。

## 新增关键接口

在 `CameraCompatibilityChecker` 的新 partial 文件中增加一个无参数的独立检测方法，并标注唯一 ID 与界面名称：

```csharp
[CameraInterface("my-interface", "新增接口名称")]
private void ValidateMyInterface()
{
    // 使用 Anchor 校验接口专属的指令／常量，
    // 使用 Read、P、Context 核对对象关系与布局。
    // 未满足条件时抛出包含接口位置和原因的异常。
}
```

主流程自动发现该方法、执行、汇总并绑定到界面，不需要增加主流程或 XAML 分支。方法不能写入、分配远程内存或调用游戏函数。检查结果以唯一 ID 区分；空列表、重复 ID 拒绝注册。一个方法失败不阻止其余方法返回诊断，取消请求则立即停止且不会显示为已适配。

## 开屏进度与 WPF 状态

启动动画先枚举并捕获各游戏进程身份，在后台逐个调用 `CameraCompatibilityChecker.Check`。`InterfaceValidator.Validate` 在每项开始及完成时上报 `InterfaceCheckProgress`，UI 线程通过 `Progress<T>` 保存实际观测状态；辐条数量由自动发现的接口数和游戏进程数确定。独立的异步展示依次亮起当前辐条、呼吸高亮、展示真实结果，并同步更新接口名称与完成数，整体约 2.6 秒。快速扫描结果只延后展示，不阻塞扫描；慢接口会停在当前项等待结果，动画计时不会赋予通过状态。未执行的接口保持未检测。进度回调包含当前代次保护，关闭、重试或该账号检查完成后的迟到通知不会覆盖最终状态。

开屏至少播放约 2.6 秒，并等待只读检测和逐项展示结束。失败时留在开屏显示具体 PID、参考版本和失败接口原因，可重新检测，也可进入程序选择其他进程；后者不会授予注入权限。未运行游戏时标记未检测并正常继续。关闭会取消后台检查和未展示的动画；Esc 跳过动画等待及结果展示节奏，仍等待真实检测结束。开屏检查不创建控制器、不启用注入，免责声明继续在进入主窗口前显示。

主界面已移除检测卡片。`CameraPage` 每个 Workspace 继续持有独立的 `CompatibilityViewModel`，`Begin()` 更新检测中状态，工作线程通过 Dispatcher 发布 `CompatibilityReport`，保留 `INotifyPropertyChanged`，供注入状态与日志使用。开启注入必须重新验证当时的选定进程，不复用开屏时可能已过期的成功结论。

失败报告在恢复控制器、释放占用后仍保留；切换账号不覆写其他账号结果。检测通过才进入原有更新循环；失败时主功能保持不可用，注入按钮可重试，运行状态显示失败原因。“已适配”不表示当前仍在注入。启用 Debug 后，`app.startup-compatibility` 和 `camera.compatibility` 日志分别包含开屏及注入前的检测结果。

## 验证

```powershell
# 接口聚合、AOB、对象与权限检查
dotnet run --project tests/SkyCamera.Tests/SkyCamera.Tests.csproj -c Release -- --compatibility-check
# 额外执行 WPF 失败、重试、取消与账号隔离验证
dotnet run --project tests/SkyCamera.Tests/SkyCamera.Tests.csproj -c Release -- --compatibility-ui-check
# 只读核对磁盘代码锚点与原生资源；代码由加载器展开时返回 2，需运行中检测
dotnet run --project tests/SkyCamera.Tests/SkyCamera.Tests.csproj -c Release -- --compatibility-image-check G:/FeverApps/sky/Sky.exe
# 完整相机回归
pwsh -NoProfile -File Skycamera/test.ps1
```

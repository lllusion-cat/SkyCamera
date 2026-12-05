# SkyCamera 模块化与独立更新设计

日期：2026-12-05。状态：第一阶段已实施，以下目标结构中的完整 UI／会话分离仍在迁移。

后续增量：已接入 GeneralUpdate OSS 在线更新，详见 [GENERALUPDATE-OSS.md](GENERALUPDATE-OSS.md)。本页以下“本轮”指前一轮模块化基础。当前设置默认检查公开仓库 `lllusion-cat/SkyCamera-Update` 的 version.json，设置页隐藏来源地址，后台对直连及三条代理并行测速择优，只下载变化文件并交由独立更新器应用，历史版本保留近三次；本轮生成本地发布附件，远端 Release 上传另行执行。

## 本轮实际落地范围

- `SkyTool/CameraModules/` 下已建立并被两套宿主引用的 Contracts、Core、Application、Services 四个项目。共享源码仍在 `SkyTool/WpfApp1/Core/` 唯一入口维护；两套宿主取消这些源码的重复编译。
- Core 首先抽出比例计算、RGB 曲线与变焦参数三个纯计算单元。Services 承接其余现有控制器、兼容检测、原生桥和共享进程访问源码。Application 实现基于 `IShutdownParticipant` 的可重试退出协调，保留调用线程的同步上下文。
- `Skycamera/UI/SkyCamera.UI.csproj` 已拥有页面、控件、资源与界面代码的编译权，现阶段显式链接 `WpfApp1` 中原有源码以避免大批移动干扰回归；宿主只编译 App 与 AssemblyInfo。原有命名空间和资源名称保留。
- 新增 Update.Contracts、Updater、Launcher 三个独立项目。设置增加“安装本地更新包”；更新器先校验完整包，再请求同一安装目录的所有注册宿主恢复并退出，检查 PID／创建时间／路径及释放凭据，独立候选启动检查完成后原子切换 `active.json`。候选失败保留旧入口，提交中断由启动器恢复。
- 发布改为自带运行环境的目录形式，实际模块 DLL 可见；启动器及更新器各自单文件、自带运行环境。构建和更新均不再重命名或覆盖正在运行的旧 EXE／DLL。
- HealthCheck 为独立的普通权限入口，只允许候选健康检查参数，加载真实宿主 App 与 UI 资源后立即退出，永不进入游戏操作分支；正常应用保留原来的管理员权限要求。
- 本轮只开放**可信来源的离线完整应用包**，通过 SHA-256 检查完整性。尚无在线更新服务器、公钥签名信任链、DLL 差分补丁、Updater 自身升级或用户配置格式迁移。原配置和轨迹路径、格式保持原样。新协议版本会被旧更新器拒绝。
- 为保护不可变发布目录，Debug 日志写在安装根目录的 `SkyCameraLog`；原非模块化运行方式继续使用程序目录。

### 仍需继续迁移的边界

`CameraPage.Workspace` 与控制循环暂时仍由既有 UI 代码管理；UI 因此仍引用 Services。少量友元程序集仅供现有 internal 类型跨迁移边界与回归使用，不将所有类型公开。**这轮完成实际程序集拆分与独立更新基础设施，不等于已完成目标中的 UI → 应用接口 → 服务实现的全部解耦。** 后续按工作区、运镜、渲染逐块迁移，继续使用当前恢复校验与占用锁规则；不得根据本轮拆分单独发布控制器 DLL 补丁。

### 实际安装结构

```text
安装目录/
├─ SkyCamera.exe                    # 稳定启动器
├─ active.json                      # 原子切换的激活版本
├─ releases/<唯一发布ID>/           # 完整宿主、UI/Core/Services DLL、原生库及运行环境
├─ updater/active.json
├─ updater/<唯一发布ID>/SkyCamera.Updater.exe
├─ .updates/<事务ID>/               # 暂存、阶段日志、候选健康凭据
├─ .updates/running|requests|receipts/
└─ SkyCameraLog/                    # 可选调试日志，不进入不可变发布目录
```

构建：`pwsh -File Skycamera/build.ps1`，默认交付入口为 `publish/SkyCamera.exe`。应用版本位于 `publish/releases/<发布ID>/`，独立更新器位于 `publish/updater/<发布ID>/`，压缩包位于 `publish/packages/`，在线附件位于 `publish/github-assets/<发布ID>/`。已有安装由独立更新器完成恢复、退出、健康检查和激活；稳定启动器不自行覆盖，启动器改变时要求将完整安装包解压到新目录。可用 `-OutputRoot <安装目录> -ArchiveDirectory <压缩包目录>` 指定交付位置；编译暂存与构建中间产物放在项目目录 `.build-temp/`，避免占用 C 盘。完整安装压缩包名为 `SkyCamera-<版本>-win-x64.zip`；离线包名带 `-update.zip`。历史保留最近三次，活动版本、运行版本和未完成事务仍受保护。

回归：原 `Skycamera/test.ps1` 加新增独立 `tests/SkyCamera.Updater.Tests`，覆盖完整性、路径穿越、重解析目录、旧版保留、健康失败、降级、取消、安装互斥、PID 复用、进程退出及释放凭据、依赖边界。

### 本轮验证结果

- 3660 项相机回归通过；共享 SkyTool 八组回归通过（204 项 WPF、58 项心火、521 项定位、99 项点火、741 项植物、182 项藤蔓、83 项光翼、113 项烛火范围）。
- 49 项独立更新与依赖边界检查通过，包含提交中断的旧版恢复、重复恢复、旧版损坏时拒绝回滚、宿主正常退出但缺少释放凭据时拒绝激活。
- 独立发布进程完成真实完整包安装、普通权限 HealthCheck 加载宿主与 WPF 资源，以及从首个模块化包升级到最终包的实际验证；旧版本 EXE 的 SHA-256 保持不变。本轮未向游戏注入，也未执行真实游戏内摄影测试。
- 构建时曾因 E 盘空间不足暂存 C 盘，现已按用户要求迁回 E 盘。交付入口现统一为 `Skycamera/publish/`；构建与测试迁移记录位于 `Skycamera/artifacts/migrated-from-C-20261205/`。旧发布布局可通过 `migrate-publish-layout.ps1` 一次性迁入，逐文件核对后清理旧目录；旧版单文件 EXE 不再作为交付入口。
- 日志位于 `diagnostics/sky-camera/modular-camera-tests-final.log`、`modular-shared-tests.log`、`modular-updater-tests.log`、`modular-publish-final.log`、`modular-real-upgrade.log`；真实升级前后版本与旧 EXE 保留结果见 `modular-real-upgrade-result.json`。

## 1. 当前结构与改造目标

当前 `Skycamera/WpfApp1/WpfApp1.csproj` 将页面、账号工作区、配置服务及 `SkyTool/WpfApp1/Core/Camera/*.cs` 链接编译为同一程序集；`build.ps1` 使用 self-contained 单文件发布。`SkyCamera.Monitor.dll` 是当前独立部署的原生库，更新信息窗口仅用于展示日志，不是自动更新器。

目标是让界面、业务规则、运行服务及更新机制分别承担职责。模块可独立构建，但是否能独立交付由接口和依赖关系决定；“可单独更新 DLL”统一指退出后由独立进程安装、下次启动加载。第一版不做运行中替换程序集。

既有维护约束继续保留：共享业务与原生源码仍以 `SkyTool/WpfApp1/Core/` 为唯一入口；新账号默认关闭；每账号工作区和进程身份独立；释放失败保留资源；占用锁在原取得线程释放。配置、历史轨迹与媒体路径保持兼容。

## 2. 建议项目结构

```text
EU/
├─ SkyTool/
│  ├─ WpfApp1/Core/                    # 共享源码唯一维护入口
│  │  ├─ Camera/
│  │  │  ├─ Contracts/                 # 对外接口、DTO、状态与命令
│  │  │  ├─ Domain/                    # 运镜、轨迹、曲线及参数规则
│  │  │  ├─ Application/               # 账号工作区、用例与生命周期
│  │  │  ├─ Infrastructure/            # 进程、控制器、持久化和诊断
│  │  │  └─ Native/                    # 原生源码、着色器及 ABI 定义
│  │  └─ ...                          # 既有共享支持源码
│  └─ CameraModules/                   # 项目定义；显式链接上述唯一源码
│     ├─ Sky.Camera.Contracts/
│     ├─ Sky.Camera.Core/
│     ├─ Sky.Camera.Application/
│     └─ Sky.Camera.Services/
├─ Skycamera/
│  ├─ SkyCamera.slnx
│  ├─ WpfApp1/                         # App：启动、组装、生命周期入口
│  ├─ UI/                             # SkyCamera.UI.dll
│  │  ├─ Views/                       # 页面、开屏、免责声明
│  │  ├─ ViewModels/
│  │  ├─ Controls/                    # 3D 预览、曲线、轮盘、状态按钮
│  │  └─ Themes/
│  ├─ Update.Contracts/               # 无 WPF/游戏依赖的更新协议
│  ├─ Updater/                        # 独立、自带运行环境的更新进程
│  ├─ Launcher/                       # 稳定入口，选择已激活版本
│  ├─ resources/                      # 未来外置、带版本与格式的资源包
│  ├─ native/                         # 原生构建产物；不另存一份源码
│  ├─ build/                          # 构建、依赖清单、整包与模块补丁
│  └─ docs/
└─ tests/
   ├─ SkyCamera.Tests/                # 保留现有回归
   ├─ SkyCamera.Architecture.Tests/    # 项目依赖与边界
   └─ SkyCamera.Updater.Tests/         # 更新事务、占用与崩溃恢复
```

这是目标结构，不要求一次迁移所有文件。首轮保留现有命名空间，先迁移所有权与生命周期，再调整目录与名称。拆分后，两套宿主均通过 ProjectReference 引用模块，取消同一批源码的重复 Compile Include；还需从 SkyTool 宿主默认编译项中移除已交给模块编译的源码，避免同名类型重复。

## 3. 模块职责与依赖

| 模块 | 负责 | 边界 |
| --- | --- | --- |
| Contracts | 不可变 DTO、命令、接口、账号与兼容状态 | 不暴露页面、原生指针或控制器实例 |
| Core | 轨迹插值、镜头计算、调色参数及脚本规则 | 无 WPF、文件、网络及游戏进程句柄 |
| Application | 多账号工作区、控制用例、任务取消、恢复流程 | 通过接口调用 Services，不依赖页面 |
| Services | 进程发现、接口检测、控制器适配、原生桥、配置、媒体、日志 | 实现 Contracts；进程资源绑定捕获的身份 |
| UI | WPF Views/ViewModels/Controls、展示进度与用户输入 | 只调用应用接口，不读写游戏内存 |
| App | 依赖注入组装、开屏、导航、宿主退出 | 作为组装根引用实现；不放业务规则 |
| Update.Contracts | 更新清单、事件、事务、IPC 协议 | 独立于业务 Contracts；不能携带任意执行命令 |
| Updater | 下载、验签、暂存、等待退出、激活、回滚 | 不依赖应用 UI/Services DLL，不操作游戏 |
| Launcher | 读取激活清单，启动准确版本，处理未完成更新 | 不加载业务 DLL；无用户功能 |

依赖方向：Core → Contracts；Application → Core + Contracts；Services → Core + Contracts；UI → Contracts。App 组装 Application、Services 与 UI。Updater、Launcher 仅共享 Update.Contracts 的协议，不引用 App、UI 或业务模块。

当前 `CameraPage.Workspace` 和 `StopAsync/CleanupAsync` 逐步迁入 Application；保留控制器的恢复顺序、读回检查和原 UI 线程释放锁的语义。用 `IUiDispatcher` / `IThreadBoundLease` 封装线程要求，不能把旧代码整段转入 Task.Run。

接口只公开必要能力，例如 `IGameSessionService`、`ICameraCommandService`、`ICameraCompatibilityService`、`IRouteRepository`、`IUserConfigStore`、`IDiagnosticSink`。状态通过不可变快照/事件发布，ViewModel 在 UI 线程更新绑定。不得用跨模块引用 CameraPage、dynamic、全局 ServiceLocator，或把全部内部类型改成 public 来绕过边界。

## 4. 独立替换范围

| 交付单元 | 可以独立发补丁的条件 | 激活时机 |
| --- | --- | --- |
| Core / Application / Services DLL | 公共契约、依赖、数据格式与原生 ABI 全部兼容；补丁附完整目标依赖清单 | 所有受影响宿主退出后，下次启动 |
| UI.dll | 宿主入口、WPF 资源键、绑定契约与依赖版本兼容 | 退出后；编译到 DLL 的 XAML/BAML 随 DLL 更新 |
| 帮助、更新文字、外置图片、未来 LUT | 已外置，消费端声明格式兼容；不含可执行代码或耦合 ABI | 默认下次启动；显式支持 Reload 的资源可切换到新包目录 |
| 原生库、控制器原生代码、着色器 | 作为经过验证的一组原生兼容单元交付；不得把互相耦合的文件单独替换 | 恢复全部相机控制并退出后 |
| Contracts、宿主入口、运行时、WPF-UI 等框架依赖 | 视为整套应用发布；同时更新依赖图、deps/runtimeconfig 与所需运行环境 | 退出后整体切换 |
| Updater.exe | 另建版本目录，由旧更新器写入新更新器文件；旧进程结束后才选择新版本 | 下一次更新任务；不覆盖正在运行的更新器 |
| Launcher.exe | 引导入口升级作为整包安装维护，由外部安装进程等待 Launcher 退出后处理 | 外部安装流程；不自我替换 |

“独立补丁”可以只下载变化 DLL，安装时仍先组成完整、可校验的新版本目录。兼容性无法证明时升级为整包，不依靠复制成功来推断兼容。

当前滤镜算法、着色器替换与原生内存布局并不是可随意替换的普通资源。独立的 Monitor.dll 也不等于它天然与任意宿主兼容。应为这些单元记录明确的 ABI/资源接口版本及精确依赖。

## 5. 发布与安装目录

主程序使用 self-contained 目录发布（PublishSingleFile=false、PublishTrimmed=false），保留无需另装 .NET 的要求，同时真正生成可独立交付的模块 DLL。Updater 与 Launcher 可分别 self-contained 单文件发布，避免依赖正在更新的应用目录。

```text
安装目录/
├─ SkyCamera.Launcher.exe            # 稳定启动入口
├─ active.json                      # 完整版本图的指针；由更新器提交
├─ releases/
│  ├─ release-0001/                 # 旧版本保留，用于回滚
│  └─ release-0002/                 # 不可变版本目录
│     ├─ SkyCamera.exe
│     ├─ SkyCamera.UI.dll
│     ├─ Sky.Camera.*.dll
│     ├─ SkyCamera.Update.Contracts.dll
│     ├─ SkyCamera.Monitor.dll
│     ├─ SkyCamera.deps.json
│     ├─ SkyCamera.runtimeconfig.json
│     ├─ .NET/WPF 运行环境及框架依赖
│     └─ release.manifest.json
├─ resources/<资源包ID>/             # 不可变资源包；版本图固定引用
├─ updater/<更新器版本>/Updater.exe   # 更新器不在应用待替换目录中
└─ .updates/<事务ID>/                # 暂存、日志、恢复日志和待提交内容
```

release ID 与对外软件版本分开：同一 0.8.x 版本重新构建或更换模块组合，也使用新的、不可复用的 release ID。

沿用 `%LOCALAPPDATA%/SkySaki/SkyCamera/` 的用户配置等既有路径；媒体不搬入 releases。已有其他数据目录也不改变。更新配置迁移先做副本和快照，不让旧版读取新版不可兼容的格式。

现有 build.ps1 的“直接复制到 publish/SkyCamera.exe，失败后改名旧 EXE”只能退出运行更新链路。改造后构建脚本只生产新版本包和清单，不部署覆盖活跃版本；部署交给 Updater。首次从单文件版迁到该目录结构，使用完整迁移安装包。

## 6. 更新接口（C# 伪代码）

以下接口属于目标设计，不是现有可编译 API。DTO 省略序列化属性及部分字段。

```csharp
public enum UpdateKind { CompatibleModules, PassiveResources, FullRelease }
public enum UpdateStage {
    Downloading, Verifying, Staging, WaitingForShutdown,
    TrialStarting, Committing, Completed, RollingBack, Failed
}

public record ProcessIdentity(int Pid, long StartTimeUtcTicks, string ImagePath);
public record ModuleSpec(
    string Id, string Version, string ContractVersion,
    IReadOnlyDictionary<string, string> Requires);
public record FileSpec(string RelativePath, long Size, string Sha256);
public record SignedUpdateManifest(
    int SchemaVersion, int ProtocolVersion, string ReleaseId,
    string MinimumUpdaterVersion, string Rid, UpdateKind Kind,
    ModuleSpec[] Modules, FileSpec[] CompleteTargetFiles,
    string[] PatchBaseGraphHashes, string Signature);
public record UpdateOffer(SignedUpdateManifest Manifest, Uri Package);
public record InstalledGraph(string ReleaseId, string GraphHash);
public record StagedUpdate(Guid TransactionId, string ReleaseId, string GraphHash);
public record UpdateEvent(Guid TransactionId, UpdateStage Stage,
    long Completed, long? Total, string Message);
public record ExitPermit(Guid TransactionId, ProcessIdentity Instance,
    bool AllSessionsRestored, bool WorkDrained, bool StoresFlushed,
    string[] BlockingReasons);
public record UpdateResult(bool Applied, string ActiveRelease, string? Failure);

// 主程序只检查更新及组织交互，不承担部署写入。
public interface IUpdateCatalog {
    Task<UpdateOffer?> CheckAsync(InstalledGraph current, CancellationToken ct);
}
public interface IUpdateAgentClient {
    // 启动已验证的独立 Updater，使用受当前用户约束的 IPC。
    Task<IUpdateTransaction> StartAsync(UpdateOffer offer, CancellationToken ct);
}
public interface IUpdateTransaction : IAsyncDisposable {
    IAsyncEnumerable<UpdateEvent> ObserveAsync(CancellationToken ct);
    Task<StagedUpdate> WaitForStagedAsync(CancellationToken ct);
    Task SubmitExitPermitAsync(ExitPermit permit, CancellationToken ct);
    Task<UpdateResult> WaitForResultAsync(CancellationToken ct);
}

// 应用层负责真正停止相机；该结果与“进程已退出”是两道独立检查。
public interface IShutdownCoordinator {
    Task<ExitPermit> PrepareForUpdateAsync(Guid transactionId, CancellationToken ct);
}

// 以下实现仅在独立 Updater 进程中运行。
public interface IPackageVerifier {
    Task<VerifiedPackage> VerifyAsync(UpdateOffer offer, CancellationToken ct);
    // 验证发布者签名、清单、逐文件哈希与兼容性；拒绝路径越界。
}
public interface ICandidateBuilder {
    Task<StagedUpdate> BuildAsync(VerifiedPackage package,
        InstalledGraph current, CancellationToken ct);
    // 在全新目录组装完整目标图；不写 current 指向的文件。
}
public interface IInstallationGate {
    Task<IAsyncDisposable> BlockNewLaunchesAsync(CancellationToken ct);
    Task<ProcessIdentity[]> CaptureAffectedInstancesAsync(CancellationToken ct);
}
public interface IExternalUpdateInstaller {
    Task<UpdateResult> ActivateAsync(StagedUpdate candidate,
        ProcessIdentity[] affectedInstances, ExitPermit[] permits,
        CancellationToken ct);
    // 验证每个原始实例的释放凭证，再等待其准确进程句柄退出。
}
```

`VerifiedPackage` 应是验签器返回的受控类型；不能把从网络反序列化的 DTO 直接当作可信安装计划。进度通过 IPC 传输 UpdateEvent，Updater 不加载 UI DLL；两端协商 ProtocolVersion，版本不兼容就终止本次更新。

更新请求只允许受信任的包与受限安装事务，不接受任意目标绝对路径、PowerShell 命令、任意启动程序或 DLL 路径。安装根来自已验证的本机安装记录，文件项只能是其受限相对路径；签名认证发布者，哈希核对内容，两者职责不同。

## 7. 激活流程与约束

1. 主程序检查更新，独立 Updater 取得每安装实例的更新事务锁。下载与验签可以在旧程序继续运行时完成。
2. Updater 在新目录组装完整版本；模块补丁必须核对原版本图哈希，随后校验完整目标文件集合、依赖及 ABI。补丁基线不符则取整包，不猜测混装。
3. 暂存完成后 Updater 取得启动门禁，阻止新实例进入；重新捕获全部受影响宿主身份，逐一请求其退出准备。UI 展示真实阶段和错误。
4. 每个宿主暂停接收新的控制命令，保存参数，取消并等待所有账号在途工作；按既有顺序恢复副机位、控制器、监视等资源，回到原线程释放占用锁。记录关闭成功并提交绑定事务和进程身份的 ExitPermit。
5. 任一恢复失败：宿主保持运行并保留资源供再次恢复，Updater 停止激活并释放门禁。不得强杀旧工具或游戏来继续更新。更新事务内曾有活动控制但缺少恢复确认的异常退出，也不能仅凭 PID 消失就视为安全。
6. 全部准备成功后宿主正常退出。Updater 使用已捕获的进程句柄等待准确实例结束，不只比较 PID，不把切换游戏进程当作退出。仍有相关映像占用时保持旧版本，提示占用；不覆盖、不改名躲避占用、不强行删除。
7. 生成配置迁移副本，直接从 candidate 的绝对路径启动试运行。候选版先以未连接游戏的方式核对运行环境、完整模块图、配置和 WPF 基础初始化；恢复功能开关仍默认关闭。
8. 候选版通过受限 IPC 回传绑定事务、版本图和进程身份的健康确认；该确认不等待用户点击免责声明或游戏进入取景，也不要求游戏接口适配。候选版在更新提交确认前不能启用游戏控制。
9. Updater 通过带事务日志的提交切换 active.json，并提交配套配置迁移；候选版收到提交确认后继续正常启动流程。active.json 使用同卷临时文件与原子替换，多个文件的提交依靠事务日志恢复，不声称一次文件替换能同时原子提交所有配置。
10. 候选版启动失败或超时，则终止试运行流程、保留旧指针及配置，恢复启动旧版本。若已提交后需要回滚，恢复对应配置快照，同时另存失败版本已写入的配置，不覆盖媒体或分享脚本。旧版本和日志保留至验收稳定后再清理。

更新器崩溃、断电及清理失败必须可恢复：按事务日志判定已暂存、试运行、已提交或待回滚，操作要幂等；清理延后执行，不能导致半套版本被加载。Launcher 只启动一个完整、已验证的版本图，不自行拼接“最新 DLL”。

Updater 自身的更新同样写到新的版本目录；一个仍在运行的 Updater 从不覆盖自己的 EXE、DLL 或运行环境。对于 Launcher 升级，使用安装目录以外运行的维护进程，先等所有相关引导实例退出。主程序和更新器都不能删除仍在使用的旧版本。

## 8. 版本和数据兼容规则

- 区分软件显示版本、模块契约版本、原生 ABI、资源格式、更新 IPC 与脚本/Config Schema；游戏版本只读软提示的规则不变，更新模块依赖校验不替代游戏接口校验。
- 公共契约发生破坏性变化、运行环境升级、宿主入口或框架依赖变化时整包发布；补丁需通过实际二进制兼容检查，不能仅凭主版本号相同接受。
- 保留现有脚本和 Config 的旧格式读取与新版文件拒绝旧程序读取规则；兼容迁移基于副本执行。导出路径、文件名及用户临时命名不因模块化改变。
- 运行时状态、注入开关、进程身份和空间人物指针不写入用于跨版本恢复的配置；更新后不自动重建注入。

## 9. 实施顺序与验收

1. 提取 Contracts 与无副作用 Core，既有回归保持通过；对明确的公共契约做 API 兼容检查。
2. 将工作区和生命周期迁入 Application，Services 包装当前控制器及存储；UI 改为绑定和命令调用。验证多账号隔离、取消、恢复失败重试与原线程锁释放。
3. 改为 self-contained 目录发布，生成完整清单及版本目录；先验证整包离线更新，再开放兼容模块补丁。
4. 接入独立 Updater、Launcher、事务日志与回滚；启动健康检查保持不连接游戏。
5. 验证：活动 EXE/DLL 全程无覆盖写入；多宿主退出屏障；PID 复用；恢复失败；包验签/哈希失败；磁盘不足；候选版启动失败；在每个提交阶段中断后恢复；配置回滚；更新器自升级；错误基线补丁；旧脚本兼容。

本次只产出设计文档，不修改构建发布行为、不拆分实际程序集、不触发程序或游戏更新。后续实施必须先完成结构边界及整包恢复验证，再提供用户可见的更新入口。

依据：当前项目、发布脚本与恢复代码；Microsoft Learn《Single-file deployment》《How to use and debug assembly unloadability in .NET》。前者说明单文件与自带运行环境是不同发布维度；后者说明可回收加载上下文的卸载具有协作条件。本设计不依赖程序集热卸载完成更新。

# 可控版本管理

产品版本的唯一可编辑来源是 `Skycamera/Version.props` 中的 `SkyCameraProductVersion`，格式固定为 `Major.Minor.Patch.Build`。迁移基线为 `0.8.7.0`。

2026-12-07 阶段版本提升至 `0.9.0.0`，结束此前暂缓发号的开发阶段。后续正常调用 `build.ps1` 恢复每次顶层构建自动递增 Patch，下一次默认分配 `0.9.1.0`；本次 0.9.0.0 发布和 CI 使用 `-ReuseVersion`，避免阶段版本被重复递增。

2026-12-11 正式版本提升至 `1.0.0.0`。本次本地发布与跨仓库 CI 固定使用 `-ReuseVersion`，避免再次递增；后续正常顶层构建继续自动递增 Patch，下一次默认分配 `1.0.1.0`。

## 日常开发与发布

从仓库根目录执行：

```powershell
# 开发构建：Patch +1，Major/Minor 不变，Build 清零。
pwsh -File Skycamera/build.ps1 -BuildOnly

# 发布：同样只分配一次版本，然后所有项目、清单和包名复用该版本。
pwsh -File Skycamera/build.ps1

# 重试失败构建，或用开发构建已分配的版本发布。
pwsh -File Skycamera/build.ps1 -ReuseVersion

# 查看版本，不修改。
pwsh -File Skycamera/bump-version.ps1 -ReadOnly
```

IDE 的开发构建任务也应调用 `build.ps1 -BuildOnly`。直接 `dotnet build`、IDE 设计时构建、恢复依赖和测试只编译当前版本，不发号。不要在每个项目的 BeforeBuild 中递增，否则主程序、健康检查和更新器会重复发号。

一次顶层构建从分配版本直到结束均持有 `Version.props.lock`。另一个构建或手动版本修改会立即报错，等待前一次完成后重试。版本文件通过同目录临时文件原子替换。失败构建保留已分配版本，不自动回滚；`-ReuseVersion` 可以重试尚未发布的版本。已有同版本完整包或同版本活动安装时拒绝覆盖，可换全新输出目录诊断，但不能覆盖已公开版本。

## 阶段完成

只有用户明确要求阶段完成才执行 Minor/Major 升级：

```powershell
pwsh -File Skycamera/bump-version.ps1 -Part Minor
pwsh -File Skycamera/build.ps1 -ReuseVersion

# 或重大阶段升级：
pwsh -File Skycamera/bump-version.ps1 -Part Major
pwsh -File Skycamera/build.ps1 -ReuseVersion
```

Minor 升级清零 Patch/Build；Major 升级清零 Minor/Patch/Build。`-Part Build` 仅供明确指定的小修订，日常默认只递增 Patch。任何分量超过 65534 都失败，禁止自动跨阶段。

## 元数据与发布校验

主程序、UI、相机 Contracts/Core/Application/Services、更新客户端、协议库、健康检查及独立更新器均使用同一次冻结的产品版本。SDK 生成 AssemblyVersion、FileVersion、InformationalVersion；禁止通配符和自动 Git 后缀。界面显示完整四段。发布在生成包前核对托管程序集的三项元数据，检查更新器资源版本，并核对生成的 OSS 清单版本。

`release.json`、OSS `version.json`、ZIP 名称和 GitHub 标签都由该版本生成。ReleaseId 后面的 GUID 仍是安装事务隔离标识，不属于产品版本，也不参与版本递增。

在线检查更新只接受严格高于本地的数字产品版本。同版本的本地与 CI 构建即使 ReleaseId、运行库或文件哈希不同，也显示“当前已是最新版本”；历史三段版本按第四段补零比较。只有确认新版本后才按哈希计算增量。同版本重构建不能作为在线修订发布。

根目录 `SkyCamera.exe` 是稳定引导器，不是产品版本的真源。它及其捆绑协议依赖使用 Version.props 中固定的 `SkyCameraBootstrapVersion`。更新现有安装时复用其引导器；全新安装才构建固定身份的引导器，使用独立中间目录。真正升级引导器协议时通过完整新安装处理，不能依赖常规产品升级覆盖运行中的引导器。

当前是 ZIP 分发，无另一个安装包版本字段。未来使用 MSI 时需要另外定义前三段映射，不能假设 MSI 用第四段区分产品版本。

## GitHub Actions

1. 在本地分配版本并验证，将 Version.props 与对应代码一起提交。
2. 创建完全一致的四段标签，例如 `v0.8.8.0`，推送到私有源码仓库。
3. 工作流校验标签与 Version.props 一致，执行 `build.ps1 -ReuseVersion`；CI 重跑不递增。
4. 发布到公开更新仓库，已公开标签保持不可变；新代码必须使用新版本。

以后自动发号时，单独建立中央准备任务：在主分支最新提交上递增、提交版本文件、原子推送提交和标签；分支有并发变化则重新读取再分配。编译任务只消费登记过的标签。不要让每台机器或每个 CI 重试独立分配同一条正式序列，不使用 run_number、时间戳或 Git 提交数量充当版本。

## 检查

`pwsh -File tests/SkyCamera.Versioning.Tests.ps1` 使用项目内隔离夹具验证递增、阶段升级、失败保留、争锁、CI 标签、完整构建链及程序集元数据，不消耗产品版本。`Skycamera/test.ps1` 已包含该检查。

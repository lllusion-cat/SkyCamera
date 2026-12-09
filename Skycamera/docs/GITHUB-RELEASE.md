# SkyCamera GitHub Actions 发布

本说明对应仓库根目录 `.github/workflows/release.yml`，已固定目标仓库：

- 私有源码：`lllusion-cat/SkyCamera`。
- 公开更新：`lllusion-cat/SkyCamera-Update`。
- 更新清单：`https://github.com/lllusion-cat/SkyCamera-Update/releases/latest/download/version.json`。

程序侧协议以 `GENERALUPDATE-OSS.md`、`updates/version.schema.json` 和 `export-oss-release.ps1` 为准。version.json 托管为公开 Release 附件，不写入仓库分支、不使用 GitHub Pages。客户端无需 PAT。

客户端并行检查 GitHub 与三条默认代理的清单，比较有效清单中的最高产品版本；下载前对同一变化文件采样测速择优，失败自动切换。设置隐藏来源和路线编辑，已有内部自定义配置保持兼容。version.json 中的 URL 仍写原始 GitHub Release 附件地址。完整安装包自带默认 `update-source.json`。

## 0.9.13.0 视频发布依赖

视频仅使用原分辨率 RIFE 插帧，默认 2× / 512；不包含 BasicVSR++ 或 DLSS5。发布源码携带固定 RIFE 模型（约 20.5 MiB，低于 Git 的 100 MiB 限制），Actions 在打包前核对 SHA-256。模型与 FFmpeg 都随完整安装和增量目标文件清单发布，用户无需安装 Python 或重新下载依赖。

`tools/Get-ReleaseVideoTools.ps1` 下载固定 Gyan FFmpeg 9.1 essentials ZIP，核对固定 SHA-256，再仅提取 ffmpeg.exe、ffprobe.exe、LICENSE、README.txt。FFmpeg ZIP 和 EXE 不提交 Git。CI 将工具目录传入 `build.ps1 -FfmpegDirectory`，并检查模型、工具、许可证完整及已移除功能未混入包体。CI 使用 `-ReuseVersion`，不会再次递增已提交的产品版本。

GitHub 托管 runner 的基础回归覆盖 CPU 回退与分块调度；真实 DirectML 算子、NVIDIA NVENC、1080p 与双音轨逐字节检查在本地 GPU 设备验证。不能把无 GPU 的 CI 回归当成其他厂商硬件验收，完整视频实时处理亦不作保证。

## 一次性配置

### 1. 初始化公开仓库

公开仓库已提交 README 并推送到默认分支。新建其他更新仓库时，也应先提交至少一个 README，保持仓库公开，允许创建 Release。README 可仅说明“SkyCamera 公开更新附件仓库”。

公开仓库的版本 Tag 指向这个仓库自己的默认分支提交；工作流不会把私有源码提交作为公开 Tag 的 target。GitHub 自动生成的 Source code ZIP/TAR 只包含公开仓库内容，也不是程序安装包。

### 2. 创建 PAT

推荐 fine-grained personal access token：

1. 进入 GitHub → Settings → Developer settings → Personal access tokens → Fine-grained tokens → Generate new token。
2. Resource owner 选择 `lllusion-cat`，设置合适的有效期。
3. Repository access 选择 **Only select repositories**，只勾选 **SkyCamera-Update**。
4. Repository permissions 中，将 **Contents** 设为 **Read and write**；Metadata 保留自动提供的读取权限。这是目标仓库的 repo 写权限，可创建公开 Tag、Release 和上传附件，无需 Actions/Workflows 写权限。
5. 创建并复制令牌。该账户本身必须有目标仓库写权限；组织仓库按组织要求完成审批或 SSO 授权。

如果使用 classic PAT，满足“repo 写权限”的配置是勾选 **repo**。它的范围比这里实际需要的大；仅公开仓库发布也可使用 classic **public_repo**。选择 fine-grained Contents 写权限可以将授权限制在一个仓库。

### 3. 在私有源码仓库存为 Secret

进入 **lllusion-cat/SkyCamera → Settings → Secrets and variables → Actions → New repository secret**：

```text
Name: UPDATE_REPO_PAT
Secret: 上一步生成的 PAT
```

Secret 放在私有源码仓库。工作流内置 `GITHUB_TOKEN` 仅通过 `contents: read` 检出私有源码；它通常不能跨仓库发布，目标仓库写入通过该 Secret 完成。PAT 只传入目标仓库检查与发布步骤，不写入清单、安装包或客户端配置。

### 4. 提交源码与工作流

当前源码依赖下列相对布局，私有仓库必须包含实际引用的源码与资源：

```text
SkyCamera/                         私有 Git 仓库根
├─ .github/workflows/release.yml
├─ Skycamera/
│  ├─ build.ps1                    参数 -ReuseVersion -GitHubTag
│  ├─ export-oss-release.ps1
│  ├─ build-monitor-native.ps1
│  ├─ test.ps1
│  ├─ WpfApp1/、UI/、HealthCheck/
│  ├─ Launcher/、Updater/、Update.Contracts/、Update.Client/
│  └─ ThirdParty/、README.md、CHANGELOG.md、COMPATIBILITY.md 等资源
├─ SkyTool/
│  ├─ CameraModules/               包括 Directory.Build.props
│  └─ WpfApp1/                     包括 ThemeSettings.cs 和被引用的 Core 源码
└─ tests/
   ├─ SkyCamera.Tests/
   ├─ SkyCamera.Updater.Tests/
   ├─ SkyCamera.Update.Client.Tests/
   ├─ SkyCamera.Publish.Tests.ps1
   ├─ SkyCamera.Versioning.Tests.ps1
   └─ SkyCamera.Release.Workflow.Tests.ps1
```

不能只上传当前 `Skycamera/` 目录：UI、业务模块、原生监测和回归项目引用其兄弟目录。工作流会先检查关键路径，再在 windows-2022 上安装 .NET 10 SDK，使用已安装的 MSVC x64 和 Windows SDK 编译原生监测库。

根目录工作流要随本次 `Skycamera/build.ps1` 参数改动一起提交，再给该提交打 Tag。普通源码提交不会发布；`push` 的 `v*` Tag 才触发。

## 发布版本与命名

唯一产品版本来源为 `Skycamera/Version.props`，固定使用 `Major.Minor.Patch.Build` 四段数字，各段不超过 65534，不带前导零。程序集、界面、更新清单和完整安装包使用同一产品版本。稳定启动器另用 BootstrapVersion，普通更新保持其身份。

| 项目 | 规则 | 示例 |
|---|---|---|
| 私有源码触发 Tag | `v` + 四段产品版本，必须与 Version.props 完全一致 | `v0.8.8.0` |
| 公开仓库 Tag | 与私有源码触发 Tag 完全一致 | `v0.8.8.0` |
| Release 标题 | `SkyCamera <Tag>` | `SkyCamera v0.8.8.0` |
| 程序 Version | Version.props 中的四段产品版本 | `0.8.8.0` |
| ReleaseId | 产品版本加每次构建唯一 GUID | `0.8.8.0-<32位GUID>` |

日常顶层 `build.ps1`（包括 -BuildOnly）自动将 Patch 加一并将 Build 归零；Major/Minor 阶段升级只通过 `bump-version.ps1` 显式执行。分配失败后保留已分配版本，重试和 CI 使用 `-ReuseVersion`。并发锁贯穿顶层构建，禁止覆盖已发布安装包或当前同版本及更新版本的安装。

本次已在本地分配并验证 `0.8.8.0`，发布时复用，不重复递增：

```powershell
# 如需本地重新构建，务必使用新的输出目录，保留已生成的安装包
pwsh -File Skycamera/build.ps1 -ReuseVersion -GitHubTag v0.8.8.0 -OutputRoot C:/Temp/SkyCamera-0.8.8.0-verification
# 提交所有版本文件与工作流后触发 CI
git tag v0.8.8.0
git push origin v0.8.8.0
```

CI 在 runner 新临时目录构建，始终传入 `-ReuseVersion -GitHubTag <源码Tag>`，清单下载链接使用相同 Tag。新 Tag 不再接受三段、`-rN` 或 `-beta/-rc`；旧三段/-rN Release 仅作为历史比较输入兼容。已公开 Tag 不覆盖，代码修正需分配更高的四段产品版本后推送新 Tag。详细命令见 `../VERSIONING.md`。

## Release 附件规范

每个公开 Release 上传以下附件，名称区分用途：

| 附件 | 内容与校验 |
|---|---|
| `version.json` | UTF-8 JSON 数组，当前只含一个 OSS 记录；保留 PubTime、PacketName、Hash、Version、Url 和 SkyCamera 完整扩展 |
| `file-<64位小写SHA256>.bin` | 每个唯一文件内容的原始字节；同一内容只上传一次；Path/Length/Sha256/Url 由清单对应 |
| `SkyCamera-<ReleaseId>-update.zip` | 完整离线应用更新包；OSS Url/Hash 指向并校验此包，不能替换为完整安装 ZIP |
| `SkyCamera-<ReleaseId>-update.zip.sha256` | 离线更新 ZIP 校验文件 |
| `SkyCamera-<Version>-win-x64.zip` | 新用户完整安装包，包含稳定启动器、独立更新器与完整应用目录；全部解压后从根目录 SkyCamera.exe 启动 |
| `SkyCamera-<Version>-win-x64.zip.sha256` | 完整安装 ZIP 校验文件 |
| `update-source.example.json` | 导出脚本生成的更新来源配置示例，ManifestUrl 为上述固定 latest 地址 |

普通客户端更新只下载缺失、损坏或发生变化的文件。每次发布仍上传完整的目标文件集合和全部唯一 `file-*.bin`，不启用 PreviousOssManifest 跨 Release 复用，因此新版清单不依赖旧 Release 附件。清单必须列出完整目标集，不能为减少附件数而删去未改动的文件。

单个文件链接形如：

```text
https://github.com/lllusion-cat/SkyCamera-Update/releases/download/v0.8.8.0/file-<sha256>.bin
```

version.json 使用不可变的特定 Tag 下载地址描述附件，客户端入口使用 latest 下载地址。用户可在设置页将更新源设为：

```text
https://github.com/lllusion-cat/SkyCamera-Update/releases/latest/download/version.json
```

完整安装包自带默认 update-source.json；已有用户保存的自定义来源不会被覆盖。Release 附带的 example 可用于手工配置参考。

## 校验、限制与失败处理

工作流会执行相机、独立更新器、在线增量与发布历史回归；现有 build.ps1 也会运行真实无注入 HealthCheck。CI 输出放在 runner 临时目录，不修改本机 publish 安装。

发布采用草稿暂存，上传完成后逐项核对附件数量、大小、uploaded 状态和 GitHub API 的 SHA-256 digest；API 未提供 digest 时下载附件重新计算。核对完成才公开，先显式 `latest=false`，匿名下载精确 Tag 下的 version.json 校验哈希，并对全部附件执行匿名 HEAD 检查，最后显式设为 Latest。

所有版本共用发布 concurrency 组，不取消已开始的上传。GitHub 的队列不保证按版本排序，且同组最多保留一个 pending run；密集推送可能替换尚未执行的 pending run，实际发布以 Actions 页面为准，需要时重跑被取消的 Tag 工作流。Latest 切换前比较数字版本（兼容历史修订号），旧 Tag 不会自动将 Latest 切回旧版本。外部人工发布不受此队列约束，避免在同一时间手工修改 Latest。

- GitHub Release 单文件必须 **小于 2 GiB**。工作流按字节拒绝 `>= 2 GiB` 的任何附件。
- 一个 Release 最多 **1000** 个附件。超限立即停止，不生成不完整清单。
- 当前客户端协议更严格：目标应用单文件最多 **1 GiB**，version.json 最多 **8 MiB**，目标索引最多 **6000** 项；这些检查也在上传前执行。
- 普通 Git 仓库会阻止大于 **100 MiB** 的文件。安装 ZIP、更新 ZIP 和 `file-*.bin` 通过 Release 附件上传，不用 git add，不提交到公开仓库或私有仓库历史。私有仓库应忽略 publish/、.build-temp/、artifacts/、bin/、obj/ 等生成目录。
- 清单中的 Hash/Sha256 是 SHA-256。附带 `.sha256` 便于手工校验；SHA-256 一致性校验不等于发布者数字签名。
- 上传前或草稿核验失败：草稿保留，原 Latest 保持。可在 Actions 中 Re-run jobs；相同源码提交的草稿允许覆盖上传。重新构建会生成新 ReleaseId，工作流仅删除该草稿里不再属于本次产物的旧附件。
- 同 Tag 草稿若来自另一个源码提交，拒绝覆盖；不要强制移动源码 Tag。已公开同 Tag 也会拒绝重发。
- 已公开、尚未提升 Latest 的阶段若匿名下载失败：工作流失败并保留该 Release，最后的 Latest 提升步骤不会运行。旧 Latest 是否保持还受 GitHub 对首次发布、人工操作的处理影响；首次发布没有旧 Latest 可保留。修复问题后用更高四段版本的新 Tag，或人工核实所有附件可匿名下载后再选择 Latest。
- 公开仓库的 README、Tag、Release 元数据可公开；私有源码与 PAT 不上传。GitHub 自动生成的 Source code 附件不是安装包。

已初始化两个仓库、推送私有源码和工作流，并在私有仓库设置 UPDATE_REPO_PAT。首次真实发布与客户端冒烟结果见 RELEASE-SMOKE.md。当前 Secret 复用了已有具备 repo 权限的账户凭据；后续可替换为仅限公开更新仓库 Contents 写权限的 fine-grained PAT。

## 官方依据

- Release 附件限制：https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases
- 大文件限制：https://docs.github.com/en/repositories/working-with-files/managing-large-files/about-large-files-on-github
- PAT 配置：https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens
- Release API 与权限：https://docs.github.com/en/rest/releases/releases
- 附件 API 与 digest：https://docs.github.com/en/rest/releases/assets
- CLI 编辑 Release：https://cli.github.com/manual/gh_release_edit

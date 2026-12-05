# SkyCamera GitHub Actions 发布

本说明对应仓库根目录 `.github/workflows/release.yml`，已固定目标仓库：

- 私有源码：`lllusion-cat/SkyCamera`。
- 公开更新：`lllusion-cat/SkyCamera-Update`。
- 更新清单：`https://github.com/lllusion-cat/SkyCamera-Update/releases/latest/download/version.json`。

程序侧协议以 `GENERALUPDATE-OSS.md`、`updates/version.schema.json` 和 `export-oss-release.ps1` 为准。version.json 托管为公开 Release 附件，不写入仓库分支、不使用 GitHub Pages。客户端无需 PAT。

客户端默认先直连，失败后依次拼接 `https://gh-proxy.com/`、`https://ghproxy.net/`、`https://ghproxy.homeboyc.cn/`，检查清单成功的线路会复用于变化文件下载；校验失败或超时继续降级。设置可以改为代理优先、调整或清空前缀。version.json 中的 URL 仍写原始 GitHub Release 附件地址，避免把全部用户绑定在某一代理上。完整安装包自带默认 `update-source.json`，已保存的自定义配置保留。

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
│  ├─ build.ps1                    本次增加可选参数 -GitHubTag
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
   └─ SkyCamera.Publish.Tests.ps1
```

不能只上传当前 `Skycamera/` 目录：UI、业务模块、原生监测和回归项目引用其兄弟目录。工作流会先检查关键路径，再在 windows-2022 上安装 .NET 10 SDK，使用已安装的 MSVC x64 和 Windows SDK 编译原生监测库。

根目录工作流要随本次 `Skycamera/build.ps1` 参数改动一起提交，再给该提交打 Tag。普通源码提交不会发布；`push` 的 `v*` Tag 才触发。

## 发布版本与命名

| 项目 | 规则 | 示例 |
|---|---|---|
| 首次发布某程序版本 | `v` + 数字程序版本 | `v0.8.8` |
| 同程序版本修订 | 原 Tag + `-r` + 正整数，递增 | `v0.8.8-r1`、`v0.8.8-r2` |
| 公开仓库 Tag | 与私有源码触发 Tag 完全一致 | `v0.8.8-r1` |
| Release 标题 | `SkyCamera <Tag>` | `SkyCamera v0.8.8-r1` |
| 程序 Version | 三段或四段 .NET 数字版本，必须与 WPF csproj 一致 | `0.8.8` |
| ReleaseId | 由现有构建脚本生成，每次构建唯一 | `0.8.8-<32位GUID>` |

`-r1` 是发布修订编号，version.json 中 Version 仍为 `0.8.8`，不是 SemVer prerelease。本协议暂不支持 `-beta`、`-rc`，工作流会拒绝这些 Tag。已公开 Tag 不覆盖，修复后使用新版本或新修订 Tag。

例如将所有相关项目版本按需要更新、WPF 主项目 Version 设为 `0.8.8`，提交后：

```powershell
git tag v0.8.8
git push origin v0.8.8
```

保持程序版本 `0.8.8` 发布修订时，提交修正后改用 `v0.8.8-r1`。不要把示例版本直接用于尚未更新版本号的源码。

构建脚本新增的 `-GitHubTag` 原样传递给导出脚本。CI 始终传入源码 Tag，避免导出脚本默认生成另一个带随机后缀的 Tag，导致清单内所有下载链接与真实 Release 不一致。本地未传入时保留原有默认行为。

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
https://github.com/lllusion-cat/SkyCamera-Update/releases/download/v0.8.8/file-<sha256>.bin
```

version.json 使用不可变的特定 Tag 下载地址描述附件，客户端入口使用 latest 下载地址。用户可在设置页将更新源设为：

```text
https://github.com/lllusion-cat/SkyCamera-Update/releases/latest/download/version.json
```

完整安装包自带默认 update-source.json；已有用户保存的自定义来源不会被覆盖。Release 附带的 example 可用于手工配置参考。

## 校验、限制与失败处理

工作流会执行相机、独立更新器、在线增量与发布历史回归；现有 build.ps1 也会运行真实无注入 HealthCheck。CI 输出放在 runner 临时目录，不修改本机 publish 安装。

发布采用草稿暂存，上传完成后逐项核对附件数量、大小、uploaded 状态和 GitHub API 的 SHA-256 digest；API 未提供 digest 时下载附件重新计算。核对完成才公开，先显式 `latest=false`，匿名下载精确 Tag 下的 version.json 校验哈希，并对全部附件执行匿名 HEAD 检查，最后显式设为 Latest。

所有版本共用发布 concurrency 组，不取消已开始的上传。GitHub 的队列不保证按版本排序，且同组最多保留一个 pending run；密集推送可能替换尚未执行的 pending run，实际发布以 Actions 页面为准，需要时重跑被取消的 Tag 工作流。Latest 切换前比较数字版本与修订号，旧 Tag 不会自动将 Latest 切回旧版本。外部人工发布不受此队列约束，避免在同一时间手工修改 Latest。

- GitHub Release 单文件必须 **小于 2 GiB**。工作流按字节拒绝 `>= 2 GiB` 的任何附件。
- 一个 Release 最多 **1000** 个附件。超限立即停止，不生成不完整清单。
- 当前客户端协议更严格：目标应用单文件最多 **1 GiB**，version.json 最多 **8 MiB**，目标索引最多 **6000** 项；这些检查也在上传前执行。
- 普通 Git 仓库会阻止大于 **100 MiB** 的文件。安装 ZIP、更新 ZIP 和 `file-*.bin` 通过 Release 附件上传，不用 git add，不提交到公开仓库或私有仓库历史。私有仓库应忽略 publish/、.build-temp/、artifacts/、bin/、obj/ 等生成目录。
- 清单中的 Hash/Sha256 是 SHA-256。附带 `.sha256` 便于手工校验；SHA-256 一致性校验不等于发布者数字签名。
- 上传前或草稿核验失败：草稿保留，原 Latest 保持。可在 Actions 中 Re-run jobs；相同源码提交的草稿允许覆盖上传。重新构建会生成新 ReleaseId，工作流仅删除该草稿里不再属于本次产物的旧附件。
- 同 Tag 草稿若来自另一个源码提交，拒绝覆盖；不要强制移动源码 Tag。已公开同 Tag 也会拒绝重发。
- 已公开、尚未提升 Latest 的阶段若匿名下载失败：工作流失败并保留该 Release，最后的 Latest 提升步骤不会运行。旧 Latest 是否保持还受 GitHub 对首次发布、人工操作的处理影响；首次发布没有旧 Latest 可保留。修复问题后用新修订 Tag，或人工核实所有附件可匿名下载后再选择 Latest。
- 公开仓库的 README、Tag、Release 元数据可公开；私有源码与 PAT 不上传。GitHub 自动生成的 Source code 附件不是安装包。

已初始化两个仓库、推送私有源码和工作流，并在私有仓库设置 UPDATE_REPO_PAT。首次真实发布与客户端冒烟结果见 RELEASE-SMOKE.md。当前 Secret 复用了已有具备 repo 权限的账户凭据；后续可替换为仅限公开更新仓库 Contents 写权限的 fine-grained PAT。

## 官方依据

- Release 附件限制：https://docs.github.com/en/repositories/releasing-projects-on-github/about-releases
- 大文件限制：https://docs.github.com/en/repositories/working-with-files/managing-large-files/about-large-files-on-github
- PAT 配置：https://docs.github.com/en/authentication/keeping-your-account-and-data-secure/managing-your-personal-access-tokens
- Release API 与权限：https://docs.github.com/en/rest/releases/releases
- 附件 API 与 digest：https://docs.github.com/en/rest/releases/assets
- CLI 编辑 Release：https://cli.github.com/manual/gh_release_edit

# GeneralUpdate OSS 在线增量更新

实施日期：2026-12-05，程序版本保持 0.8.7。NuGet 固定依赖 GeneralUpdate.Core **10.5.0**，使用真实 `OssDownloadSource.ListAsync` 解析 OSS 清单、`OssDownloadExecutor.ExecuteAsync` 下载变化文件，不需要 GeneralUpdate 服务端、数据库或自建 API。

源码核对的是官方 `v10.5.0` 对应 API；参考仓库为 https://github.com/GeneralLibrary/GeneralUpdate 。清单顶层保留官方 `OssVersionRecord` 的 PubTime / PacketName / Hash / Version / Url。官方 OSS 本身以版本包为单元，因此增加 `SkyCamera` 扩展，提供完整目标文件索引，由本程序计算文件级增量。**这里的增量是只下载变化文件，不是对单个 DLL 生成二进制差分补丁。**

## 项目与接口

```text
Update.Contracts/IncrementalProtocol.cs   完整文件索引、已下载任务、协议校验
Update.Client/                          主程序更新检查与下载模块
  IUpdateCheckService                   CheckAsync / DownloadAsync
  GeneralUpdateOssService               GeneralUpdate OSS 适配、实际本地哈希比较
  UpdateSourceOptions                  HTTPS 代理拼接、超时与候选来源
  UpdateRouteSelector                  并行测量、限量 Range 采样、路线排名
  BoundedDownloadHandler               限制实际传输体积
Updater/ExternalUpdateInstaller.cs       独立进程组装、复核、安全退出、健康检查、激活
Update.Contracts/ReleaseRetention.cs     安装后保留当前版本及最近两个旧版本
WpfApp1/CameraSettingsPage.OnlineUpdates.cs  设置页事件和进度
export-oss-release.ps1                   Release 附件、version.json 和来源示例生成
prune-publications.ps1                   发布目录历史清理，默认保留近三次
updates/version.schema.json             清单格式定义
updates/update-source.example.json      代理降级配置示例
```

接口独立于 WPF，网络操作异步执行。设置页仅提供检查、下载并安装、取消及进度，隐藏清单 URL、代理列表、优先顺序和来源保存按钮；错误详情仅进入 Debug 日志。检查不会自动关闭程序或连接游戏。默认更新仓库为 `lllusion-cat/SkyCamera-Update`，源码私有仓库不参与客户端更新。新安装包包含安装根 `update-source.json`，缺少配置时使用内置默认值；旧 OWNER/REPO 占位来源自动迁至真实地址，已有自定义内部来源和空代理列表保留。页面切走不会取消下载。

## 更新时序

1. 主程序异步读取远端 `version.json`，最多 8 MiB；标准 OSS 解析器与扩展验证处理同一份字节，防止两次网络请求产生不同结果。按数字产品版本、PubTime 选择最新记录，只有远端产品版本严格高于本地才提供更新；同版本或更低版本返回“当前已是最新版本”，不同 ReleaseId、运行库和文件哈希不改变这一判断。历史三段版本按末尾补零与四段版本比较。ReleaseId 仅用于安装隔离，修订必须发布更高的产品版本。
2. 确认有更高版本后，对目标每个文件计算本地实际长度和 SHA-256；相同文件不下载，缺失／损坏也计入增量。比较完整目标集合得到移除项，不依赖服务端给出删除命令。同版本检查不作为自动修复入口。
3. 只下载变化文件到安装根 `.updates/downloads/<唯一ID>/payload/`。下载前并行采样最大的变化文件，每路线最多读取 256 KiB，统一 4 秒超时，按相同字节数的耗时排序。服务器忽略 Range 时也只读取采样上限并释放响应；拒绝 Range 的路线保留为普通 GET 后备。完整小文件额外核对 SHA-256，大文件采样不代替正式下载后的完整哈希校验。长度或哈希错误、HTTP 错误、超时均切换来源，后续文件复用新的成功路线，不逐文件重复测速。取消会停止全部测速和降级并清理本次未完成下载。下载及校验全部完成后才原子生成 `prepared.json`。
4. 主程序启动独立 `SkyCamera.Updater.exe --apply <prepared.json> --root <安装根>`，自己不替换 EXE/DLL，也不先强制退出。更新器从增量下载和基础版本的未变文件复制组成新的完整候选目录，再次逐文件校验。
5. 安装锁内复核基础版本仍匹配，再向该安装根的全部宿主发出退出请求。宿主沿现有流程恢复各账号、释放资源和锁并写入凭据；更新器检查 PID、创建时间、镜像路径和凭据并等待进程真正退出。失败时停止更新，不强杀主程序或游戏。
6. 独立 HealthCheck 加载真实宿主与 WPF 资源，永不向游戏注入。通过后原子提交 `active.json`，随后启动新版主程序；健康失败保留旧激活入口，提交中断由原恢复逻辑处理。
7. 目标清单不包含的旧文件不会复制进新版，因而在当前程序中删除。回滚目录仍可保留这些文件；不能为了立即物理删除而损坏旧版回滚能力。保留当前及最近两个旧版；运行中的旧版本、未完成事务引用的版本临时保留，下一次清理重试。

稳定启动器与当前独立更新器位于应用 `releases/` 外，不作为普通 DLL 增量替换，避免覆盖更新器自己。将来更新引导协议时提高 MinimumUpdaterProtocol，旧程序明确要求新的完整安装包。第一次使用本轮之前的离线更新器必须先解压本轮完整安装包，旧更新器不支持 `--apply`。

## version.json 定义与示例

清单是数组，可只保留一个最新记录；`SkyCamera.Files` 必须是**完整目标文件集**，不能只列变化项。`Version` 必须与扩展内 Version 一致，文件名大小写不敏感、不能重复，必须列出 SkyCamera.exe。Hash/Sha256 是 SHA-256，不是 MD5。示例哈希仅示意，实际发布由脚本计算：

```json
[
  {
    "PubTime": "2026-12-05T12:00:00Z",
    "PacketName": "SkyCamera-0.8.7-release-update",
    "Hash": "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA",
    "Version": "0.8.7",
    "Url": "https://github.com/OWNER/REPO/releases/download/v0.8.7-release/SkyCamera-update.zip",
    "SkyCamera": {
      "Schema": 1, "ApplicationId": "SkyCamera", "ReleaseId": "0.8.7-release",
      "Version": "0.8.7", "EntryPoint": "SkyCamera.exe", "MinimumUpdaterProtocol": 1,
      "Files": [
        {
          "Path": "SkyCamera.exe", "Length": 1024,
          "Sha256": "BBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBBB",
          "Url": "https://github.com/OWNER/REPO/releases/download/v0.8.7-release/file-bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.bin"
        }
      ]
    }
  }
]
```

标准 OSS 的 Url / Hash 描述完整离线 ZIP，增量模式仅使用其元数据，不下载该 ZIP。每个文件使用内容哈希命名的独立 Release 附件，运行库不变时不会重复下载。暂不支持 prerelease SemVer，使用 .NET 数字版本；发布协议有 Schema 与 MinimumUpdaterProtocol 双重校验，新协议由旧程序拒绝。

## 代理前缀与失败降级

安装根 `update-source.json` 是内部配置，设置页不显示或编辑地址。默认模板见 `updates/update-source.example.json`，预设 GitHub 直连及三条公共线路：`https://gh-proxy.com/`、`https://ghproxy.net/`、`https://ghproxy.homeboyc.cn/`。开发诊断时仍可手动编辑；公共线路是否可用以实际请求及哈希校验结果为准。

拼接规则是 `代理前缀 + 完整原始 HTTPS URL`，不是 URL 编码，也不是替换 GitHub 域名。例如前缀 `https://proxy-a.example/`，实际请求是 `https://proxy-a.example/https://github.com/OWNER/REPO/releases/download/tag/file.bin`。查询串模板型代理不属于本协议。

- 每次检查并行读取全部候选清单并校验，在最新产品版本及发布时间相同时选择耗时最短者。较快的旧缓存不能遮蔽新版。
- 下载前重新测量文件传输速度；短样本反映当前连接建立和传输的综合耗时，不保证后续网络速度不变。失败按测量排名降级，成功路线仅在本次任务内复用。
- DirectFirst 仅保留为同速及全部测速失败时的后备顺序，不能覆盖真实测速排名；既有自定义、仅直连配置仍可读取。
- 清单每来源默认 15 秒、文件每来源默认 300 秒，客户端连接超时为 10 秒；每个来源最多尝试一次，不无限重试。调用方取消后立即停止其他来源。
- 不完整流、超长响应、错误 HTML、JSON 错误、HTTP 错误及校验不符均不能激活更新。

哈希校验保证文件与清单一致，未加入发布者数字签名，不能用它声称可验证发布者身份。仅配置作者控制的公开仓库；不记录令牌，也不需要私人仓库凭据。

## 本地发布产物与 GitHub Release

```powershell
# 一次构建生成完整安装、离线包以及在线增量附件
pwsh -File Skycamera/build.ps1

# CI 固定为源码 Tag，避免清单链接与真实 Release Tag 不一致
pwsh -File Skycamera/build.ps1 -GitHubRepository lllusion-cat/SkyCamera-Update -GitHubTag v0.8.7

# 后续复用上版已上传的相同哈希附件，减少发布上传量
pwsh -File Skycamera/build.ps1 -PreviousOssManifest E:/releases/previous/version.json

# 重新生成已构建版本的附件，无需重新编译；输出目录须是新目录
pwsh -File Skycamera/export-oss-release.ps1 -Repository lllusion-cat/SkyCamera-Update -Tag v0.8.7-release `
  -ReleaseDirectory E:/install/releases/RELEASE_ID `
  -FullUpdatePackage E:/packages/SkyCamera-RELEASE_ID-update.zip `
  -OutputDirectory E:/packages/github-assets
```

默认安装根为 `publish/`，从 `publish/SkyCamera.exe` 启动；完整安装 ZIP 和离线更新包位于 `publish/packages/`。把 `publish/github-assets/<发布ID>/` 中的 version.json、file-*.bin、完整更新 ZIP 上传到 `lllusion-cat/SkyCamera-Update` 的同一个 GitHub **公开** Release，Tag 必须与生成时一致。完整安装 ZIP 也可附在同一 Release。确认全部文件可下载后再将该 Release 设为 Latest，使 `/releases/latest/download/version.json` 切换。构建及导出默认使用真实公开仓库，仍可通过 Repository 参数更改；清单中的附件 URL 保留原始 GitHub 地址，代理只在客户端拼接，以同时支持直连和备用线路。当前操作仅生成本地产物，未执行远端发布。

提供 PreviousOssManifest 时，相同哈希的文件会继续引用旧 Release 附件。不能删除仍被新版索引引用的 GitHub 旧附件。若计划删除远端历史 Release，应不传旧清单重新生成并上传全部目标文件；**本地发布历史仅保留近三次，不会删除 GitHub Release。**

自动发布工作流位于仓库根目录 `.github/workflows/release.yml`。目标公开仓库为 `lllusion-cat/SkyCamera-Update`，每次上传完整文件集合，客户端仍只下载变化文件；PAT 配置、初次初始化、Tag 与附件规范见 [GITHUB-RELEASE.md](GITHUB-RELEASE.md)。

## 验证

`pwsh -File Skycamera/test.ps1` 执行相机回归、独立更新器回归及新增 OSS 增量检查。网络通过可控 HttpMessageHandler 验证 OSS 真正解析／下载、直连和多代理失败、哈希错误、删除、取消、协议、路径、陈旧基础版本、健康失败与三版本保留；本地发布还会运行独立更新器与真实无注入 HealthCheck。公开更新仓库已指定，但本地验证尚未执行真实远端 Release 上传；工作流会在发布时验证公开附件下载。

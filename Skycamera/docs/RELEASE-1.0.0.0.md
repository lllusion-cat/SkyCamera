# SkyCamera 1.0.0.0 本地发布 · 2026-12-11

> 历史本地构建记录。正式发布与依赖修复、私有完整程序包、公开下载及跨版本安装验收已于 2026-12-26 完成，见 [正式发布记录](RELEASE-1.0.0.0-PUBLICATION.md)。以下原始摘要仅供追溯，正式交付使用新记录中的包。

产品正式版本为 `1.0.0.0`，正式标签应为 `v1.0.0.0`。本次使用 `-ReuseVersion` 构建；后续日常顶层构建继续自动递增 Patch，下一次默认分配 `1.0.1.0`。

## 本地交付

- 安装目录：`E:/GengXY_File/Code/光遇/EU/Skycamera/publish/`。
- ReleaseId：`1.0.0.0-428d4311ae2d4eccbe15aae25b8be1e3`。
- 完整安装包：`publish/packages/SkyCamera-1.0.0.0-win-x64.zip`，283161878 字节，SHA-256 `487333ae45544f99e6f0e58dc4950dedc76eb621eb981bcec6fa25ced2380513`。
- 完整更新包：`publish/packages/SkyCamera-1.0.0.0-428d4311ae2d4eccbe15aae25b8be1e3-update.zip`，191349587 字节，SHA-256 `ad32d0e13628019ca4a04ac8601bda6f0c8f35740e4ab7c3b56e8a13d1d1d768`。
- 稳定启动器沿用独立版本 `0.8.7.0`；12 个托管产品模块版本均为 `1.0.0.0`。原生 `SkyCamera.Monitor.dll` 沿用其独立构建方式，无托管产品版本资源。

## 已验证

51 项版本管理检查、5355 项相机与 WPF 检查通过。全新目录独立安装健康检查、本地旧版升级健康检查、两个 ZIP 摘要和清单内 503 个文件的长度及 SHA-256 全部通过。

摄影棚页面、业务源码、导航和专项测试已移除；源码及活动模块中未检出摄影棚类型。用户此前保存的本机预设保留。发布脚本的 DLSS5、BasicVSR++ 残留文件检查通过。

详细日志与机器可读交接记录：`diagnostics/sky-camera/release-1.0/`（相对工作区根目录）。

## 远端发布交接

按用户要求，由“添加 SkyCamera 跨仓库发布流程”对话（`01a246b8-5c5e-7d50-8a61-be9b9adcc72a`）完成私有源码提交、标签推送、公开更新 Release 和匿名下载升级验收。本记录只证明当时的本地交付；远端发布现已完成，结果见上述正式发布记录。

同步独立源码检出时，必须同步删除摄影棚文件，避免单纯覆盖复制使已删除功能复活。CI 固定使用 `-ReuseVersion`；不得覆盖历史标签或已公开的同版本附件。

构建存在依赖告警 NU1903：`Microsoft.AspNetCore.SignalR.Common 10.0.1`，`GHSA-334f-vvp4-7g6p`。已交接给发布对话，要求在公开发布前核查并处理。不能将本地安装通过视为该依赖告警已解决。
## 发布前依赖修复 · 2026-12-26

发布检出已确认依赖链为 GeneralUpdate.Core 10.5.0 → Microsoft.AspNetCore.SignalR.Client 10.0.1 → SignalR.Common 10.0.1。根据 Microsoft / dotnet 的 GHSA-334f-vvp4-7g6p 公告，10.x 首个修复版本为 10.0.13。虽然程序只使用 GeneralUpdate OSS 下载接口，没有创建 SignalR 连接或服务广播端点，仍通过直接引用 SignalR.Client 10.0.13 将 Client、Client.Core、Common、Protocols.Json 四个包整体升级，保留既有更新协议。

独立检出恢复已解析上述四包为 10.0.13，NuGet 包含传递依赖的漏洞检查无已知漏洞。CI 对完整 WPF 依赖图强制审核，并拒绝 NU1903 或错误的 SignalR 解析版本。原本地 ZIP 保留作为历史构建，不作为此修复后的正式发布产物；正式包使用独立输出和新的 ReleaseId，产品版本仍为 1.0.0.0。

公告来源：https://github.com/dotnet/aspnetcore/security/advisories/GHSA-334f-vvp4-7g6p 。该记录不替代后续完整回归、发布包摘要及公开升级验收。

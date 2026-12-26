# SkyCamera 1.0.0.0 正式发布记录 · 2026-12-26

## 源码与不可变版本

- 产品版本 `1.0.0.0`，标签 `v1.0.0.0`；稳定启动器独立版本 `0.8.7.0`。本次构建使用 `-ReuseVersion`，下次普通构建默认分配 `1.0.1.0`。
- 原始标签提交 `136730503aafab5902ed4640c1147cbd5d921ac4`，标签保留不移动。
- 云端发布检出 `94485cec649ba12b7d81ce72f5c2f75e5e1809ca`，与标签只相差 `tests/SkyCamera.Tests/CameraShootingUiChecks.cs`；生产源码完全一致。
- 首次云端运行因直方图测试假定桌面支持窗口捕获排除而失败。测试现按真实原生能力验证支持与不支持两条路径，未修改生产行为。修正后的完整发布通过。
- 私有仓库中英双语首页提交 `4d60398c503f8091927fb79855459c3ff990718b`，含功能介绍、安装步骤、开发入口及更新协议。

## 私有仓库完整程序包

[私有 1.0 发行版](https://github.com/lllusion-cat/SkyCamera/releases/tag/v1.0.0.0) 含 `SkyCamera-1.0.0.0-win-x64.zip` 和同名 `.sha256` 附件；需要有私有仓库访问权限的 GitHub 账号。

- 独立本地构建 ReleaseId：`1.0.0.0-81a705c8a3704e4a814121aac94aea86`。
- 完整 ZIP：283180151 字节，SHA-256 `5e97758193bee303b2c976ce9b952463ed2c14309d3f8c2db149208710627875`。
- 本地官方回归 5946 项、504 个目标文件/ZIP 条目长度与摘要、独立 WPF 安装健康检查均通过。
- 上传后校验 GitHub 资产摘要、长度和下载的校验文件；鉴权 Range 下载 65536 字节与本地 ZIP 对应内容一致。未重复完整下载私有 ZIP。

## 公开更新发布

[公开 1.0 发行版](https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v1.0.0.0) 已由 [Actions 51959821952](https://github.com/lllusion-cat/SkyCamera/actions/runs/51959821952) 构建、上传、验证后设为 Latest。

- 云端 ReleaseId：`1.0.0.0-691a44f0f46a44f49d0ce4d5cfba68d6`。
- 完整 ZIP：283192935 字节，SHA-256 `8fc48500f7b5a04de9f8830fc639ef35703bd750e27150a72c583369774e00a1`。
- 更新 ZIP：191377953 字节，SHA-256 `018601c100fe5751e8347a048ee6277b8be4355692a6d60f3ba3f4ead04947b6`。
- 清单含 504 个目标文件；502 个唯一内容 `.bin`，总计 508 个附件。保留所有文件级更新资产。
- `version.json` 固定托管于 Release 附件，入口为 `https://github.com/lllusion-cat/SkyCamera-Update/releases/latest/download/version.json`。
- 精确标签和 Latest 清单摘要相同：`0461666c7d84712d4a457a23c127e6eec3c13c3a0441b23f69815f55a346b625`。
- 附件地址、长度、摘要逐项匹配；两种 ZIP 的校验文件和匿名 HEAD 通过。独立本机验证时匿名 API 限流，元数据改为鉴权读取，实际清单/校验文件/附件访问保持匿名；云端独立升级验收则使用匿名访问。
- 云端完整回归 5947 项：36 视频、74 图像、5624 相机/WPF、54 更新器/架构、74 OSS 增量、14 发布、51 版本、20 工作流检查。

## 依赖与交付边界

SignalR.Client、Client.Core、Common、Protocols.Json 全部更新到 `10.0.13`，解决发布前发现的 `GHSA-334f-vvp4-7g6p` 依赖告警。依赖图审核和 NuGet 传递依赖漏洞检查通过，未压制 NU1903。公开 ZIP 的依赖清单也按修复版本验证。

私有 ZIP 和公开 ZIP 来自独立构建，因此 ReleaseId、长度和摘要不同，产品版本相同。本机已用修复后独立包完成安装事务与 504 项摘要校验；读取公开 Latest 时显示当前已是最新版，不因 ReleaseId 不同提示升级。

原 `publish/packages` 中 2026-12-11 的同名本地 ZIP 仍作为历史记录保留，摘要 `487333ae45544f99e6f0e58dc4950dedc76eb621eb981bcec6fa25ced2380513`，不作为此次正式包交付。

摄影棚、BasicVSR++、DLSS5 发布残留检查通过；用户预设保留。本次未操作真实游戏，也未宣称完成正常 GUI 重启后的人工交互验证。

## 公开下载与跨版本安装验收

[独立验收 Actions 51962756011](https://github.com/lllusion-cat/SkyCamera/actions/runs/51962756011) 成功。使用匿名下载的公开完整包及旧版原有客户端/更新器，从 `0.9.13.0` 直接升级到 `1.0.0.0`：

- 完整 ZIP 下载摘要匹配，逐项验证 504 个目标条目。
- 下载 430 个变化文件，共 142929666 字节；未请求任何中间版本附件。
- 安装后 504 个目标文件长度及 SHA-256 全部匹配；旧版 504 个文件与稳定启动器保持不变。
- 安装事务完成并产生候选 WPF 健康检查回执；再次检查更新显示已是最新版。
- 公开包内 SignalR 四个依赖均为 `10.0.13`。
- 验收用 `--no-launch` 完成事务；正常 GUI 重启后的人工操作未测试。

机器记录保存于发布工作区的 `evidence/cloud-acceptance.json`、`latest-verification.json`、`private-release-verification.json` 和完整 Actions 日志。


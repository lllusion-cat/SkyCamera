# 0.9.0.0 云端发布与增量升级验证

日期：2026-12-07（Asia/Shanghai）。私有源码已推送，公开 Release 发布完成，最终 Latest 为 `v0.9.0.0`。

## 源码与运行

- 原始 annotated Tag：`v0.9.0.0` → `ee0c8565c09024eb14b9eb914acb6e702b07ac36`；历史标签和本次标签均未移动。
- 实际 CI 源码：`4fa79c367acdb8d14d410007c651d7f2402d3009`。相对 Tag 仅修正 `tests/SkyCamera.Tests/CameraShotsUiChecks.cs` 与 `Program.cs`，生产源码完全一致。
- [成功的 Actions 47794490502](https://github.com/lllusion-cat/SkyCamera/actions/runs/47794490502) 固定完整源码 SHA，复用 `0.9.0.0` 构建。
- 首次 Tag 运行 `47793563179` 在 UI 回归失败：测试先观察到后台无人机锁定，却未等待机位按钮刷新。补齐 UI 等待并通过机位专项后，用既有固定 SHA 的 CI 重试入口发布，未重打 Tag。
- 干净检出还修正了更新日志的版本占位符与最近三版归档，以及空间预览测试的浮点坐标精确相等判断；这些已包含在原始 Tag 中。ONNX 模型标记为 Git binary，暂存字节与工作区原件核对一致。
- 云端完整回归共 **5201 项**：DLSS5 139、图像/ReShade 51、相机/WPF 4803、更新器 49、增量更新 74、发布 14、版本 51、工作流 20。原交接文档记录 5202；本报告按实际发布前重跑及云端日志记录 5201，不沿用旧总数。

## 公开 Release 与清单

- [SkyCamera v0.9.0.0](https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v0.9.0.0)，公开 Release ID `472093214`，稳定版且非草稿。
- ReleaseId：`0.9.0.0-f12d3dbb63624b12ade61131c4a48e61`。
- 共 470 个目标文件，对应 468 个去重 BIN，加两种 ZIP、两份 ZIP 摘要及两份 JSON，共 474 个上传附件；每个附件均小于 2 GiB。
- 匿名下载清单并核验全部文件的目标 Tag、URL、大小、上传状态和 API SHA-256 digest；两种 ZIP 的 `.sha256` 与 API digest 一致，匿名 HEAD 可访问。工作流切换 Latest 前也验证了所有附件的匿名可访问性。
- 固定 `/releases/latest/download/version.json` 与本次 Tag 的清单字节一致，SHA-256：`e9ee040caf517e2af62d2b6a952a9143d8cc6753122dc598a5efe3a00966716a`。
- 清单仍托管于公开 Release 附件，公开仓库根目录不另设客户端清单。源码和公开文档均不含构建缓存、诊断包或游戏目录。

## 实际旧版客户端升级

从此前真实公开 `0.8.12.0` 安装创建独立副本，先核验全部 435 个旧文件；使用在线更新服务读取 Latest，下载 **53 / 470 个变化文件，共 51,542,832 字节（约 49.16 MiB）**。请求记录未访问中间版本附件，也未下载完整安装 ZIP。

下载逐文件通过长度和 SHA-256 后，由副本内的旧版独立更新器成功安装。470 个新目标文件与 435 个旧基线文件全部核验通过，稳定启动器哈希未变，真实 WPF 候选版本启动健康回执通过，事务为 `Completed`。安装后再次检查 Latest 不再提示更新。本机原有本地构建与云端 ReleaseId 不同，但同为 0.9.0.0，检查结果也为已是当前版本。

安装使用 `--no-launch`，本轮没有测试更新后自动重启主窗口；WPF 启动健康检查已真实执行。未在本机重复下载/解压完整安装 ZIP，不将 digest/HEAD 校验表述为完整 ZIP 安装测试。发布验证未操作游戏进程或挂钩。此前只读 16/16 接口通过不代表重新验收所有游戏效果；DLSS5 等实验功能继续保留提示。既有 SignalR NU1903 告警本轮未改。

产品版本保持 0.9.0.0，稳定启动器独立为 0.8.7.0；日常顶层构建默认下次分配 0.9.1.0，CI 未再次递增。

## 证据

详细文件位于 `G:/SkyCamera-Release/0.9.0.0-20261207/evidence/`：`summary.json`、`source-verification.json`、`actions-success.json`、`actions-success.log`、`public-verification-0.9.0.0.json`、`latest-verification.json`、`upgrade-*.json`、`local-same-version-current.json` 及 `acceptance.log`。此前模块接口及本地标准发布证据保留在原工作区 `diagnostics/interfaces-090-20261207/`。

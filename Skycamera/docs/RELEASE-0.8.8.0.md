# 0.8.8.0 发布与增量更新验证

验证日期：2026-12-06（Asia/Shanghai）。

- 私有源码提交：`b129d9a`，Tag：`v0.8.8.0`；产品版本复用已分配的 `0.8.8.0`，CI 没有再次递增。
- Actions：https://github.com/lllusion-cat/SkyCamera/actions/runs/47544314848 ，第 2 次运行成功。
- 公开 Latest：https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v0.8.8.0 。
- ReleaseId：`0.8.8.0-cf2253a2ca51462383e23c186005f101`。
- 固定清单入口：https://github.com/lllusion-cat/SkyCamera-Update/releases/latest/download/version.json 。清单仍为公开 Release 附件。

## 云端回归与发布

3660 项相机检查、49 项更新器与架构检查、48 项 OSS 增量检查、14 项发布维护检查、51 项版本检查及 16 项工作流检查通过，共 3838 项。原生构建、真实候选 WPF HealthCheck、附件协议和大小检查均通过。

435 个目标文件按内容去重为 433 个 file-*.bin；加上清单、两个 ZIP 及其 SHA256、更新源示例，共 439 个附件。工作流核对全部上传大小和哈希，匿名下载清单并对全部附件执行 HEAD 后才切换 Latest。清单各文件 URL 均指向 v0.8.8.0。

第一次运行在 SpatialPreviewUi 的人物脚尖坐标严格相等断言失败；该代码与上一成功 Tag 相同，原提交在未修改代码、未放宽检查的第二次运行中完整通过。第一次未进入上传。失败日志保留于本地 diagnostics/release-088/actions-failed.log，后续仍应关注该 UI 检查的偶发性。

## 独立匿名安装包校验

完整安装包：`SkyCamera-0.8.8.0-win-x64.zip`，161306362 字节。

SHA256：`965d1f49103331ed3abaf17cd4176f6f7df4a0337f3a7f4c92b7a82c0f7bf64a`。

已匿名下载并核对 .sha256、Release digest、清单 digest，解压后核对全部 435 个目标文件哈希、active.json 和默认更新源。9 个产品程序集的 AssemblyVersion、FileVersion、ProductVersion 均为 0.8.8.0。

## 真实旧版增量安装

从未经修改的 v0.8.7-r3 公开安装包副本出发，真实客户端发现 0.8.8.0：只下载 17/435 个文件，2262791 字节（完整目标文件合计 156714937 字节）。直连 GitHub 的清单和 17 个文件均下载成功并通过哈希检查。

调用旧公开安装内的独立更新器执行 --apply，验证全部新版 435 个文件、旧版 434 个文件未被修改、稳定启动器未被替换、真实候选 WPF 健康回执和 Completed 事务记录。再次检查更新返回无更新。

另从旧公开版本副本模拟直连 HTTP503，实际通过 gh-proxy.com 读取新版清单并下载全部 17 个变化文件，均校验成功；代理网络请求为真实请求。

本次安装使用 --no-launch，未复测普通 GUI 重启和真实游戏已连接时的退出恢复行为。未启动注入或影响正常游戏进程。

本地完整证据：diagnostics/release-088/summary.json、public-verification.json、download-report.json、fallback-report.json、installation-verification.json、current-report.json、assembly-verification.json 及各日志。完整下载 ZIP 与诊断安装目录仅保留本地，不进入 Git。
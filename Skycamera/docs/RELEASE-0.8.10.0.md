# 0.8.10.0 更新设置与自动路线选择

日期：2026-12-06（Asia/Shanghai）。日常发布按 Version.props 的 Patch +1，由 0.8.9.0 升为 0.8.10.0。

设置的版本更新区域移除清单地址、代理列表、优先顺序和保存来源按钮，仅保留检查、下载并安装、取消、进度与状态。来源仍由内部 update-source.json 管理，已有自定义内部配置继续兼容；可见状态和错误不展示路线地址，详细异常写入已启用的 Debug 日志。

检查更新时并行读取直连和三条代理的有效清单，同版本记录按发布时间及耗时选择，避免快但过期的代理缓存遮蔽更高版本。下载前重新比较同一变化文件的最多 256 KiB 样本，4 秒统一超时，按真实请求和读取耗时择优。服务器忽略 Range 时限制读取后释放响应，拒绝 Range 时保留普通 GET 降级；小样本完整文件也检查 SHA-256。完整下载始终检查长度与 SHA-256，失败按测速排序切换，后续文件复用成功路线。取消等待所有并行请求结束并清理未完成事务。测速仅反映当时网络，不保证后续速率恒定。

完整回归 `pwsh -File Skycamera/test.ps1` 成功：3660 相机/UI、49 更新器、74 在线增量、14 发布、51 版本、16 工作流，共 3864 项。路线专项覆盖四路比较、最快代理/直连选择、旧缓存、HTTP 206、Range 不支持/忽略、读取上限与资源释放、测速超时、用户取消、失败降级及最终哈希。

`pwsh -File Skycamera/build.ps1` 成功，独立更新器安装和真实 WPF 健康检查通过。主入口为 `publish/SkyCamera.exe`，ReleaseId 为 `0.8.10.0-f4db5de5a2a048a090bbe879e97310b5`。435 个目标文件逐项 SHA-256 及 9 个程序集版本复核通过，OSS 清单和安装版本一致；历史清理沿用当前及最近两个旧版。

本地证据位于 `diagnostics/update-route-selection-20261206/` 的 `tests.log`、`build.log`、`summary.json`。

## GitHub 发布与联网冒烟测试

2026-12-06 已从源码提交 `aa1fa26f32c3e9fc272d00fb3e1d1cad3eae3647` 推送精确 Tag `v0.8.10.0`。CI 使用 `-ReuseVersion`，稳定启动器版本保持 `0.8.7.0`。Actions [47552482897](https://github.com/lllusion-cat/SkyCamera/actions/runs/47552482897) 第二次运行成功：首次因既有兼容性 UI 的取消状态断言失败，未进入公开发布；未修改代码重跑后，全部 3864 项回归、构建及发布校验通过。

公开 [v0.8.10.0 Release](https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v0.8.10.0) 已设为 Latest，云端 ReleaseId 为 `0.8.10.0-c1436100d09c415e9f3a01c830473178`。共 439 个上传附件，其中 433 个按内容哈希命名的文件对应 435 个目标路径。公开仓库的 README 与中文介绍已同步隐藏来源与自动选择路线的行为，文档提交为 `0764f53`。

匿名读取 Latest `version.json` 成功，其 SHA-256 与 Release API 的附件 digest 一致；全部 435 个目标路径的 Tag、URL、长度及 digest 通过核验，两种 ZIP 的 `.sha256` 与远端 digest 一致，匿名 HEAD 成功。流水线也在切换 Latest 前对全部附件执行匿名 HEAD。本轮未在本机重复下载完整安装 ZIP，不将远端 digest/HEAD 校验表述为本地完整解压验证。

使用隔离的上一版公开安装 `0.8.9.0` 完成真实增量升级：四条清单路线和四条下载采样路线均有请求记录，实际择优走 GitHub 直连，只下载 16 / 435 个文件，共 2,272,156 字节，全部长度和 SHA-256 校验通过。旧版独立更新器成功安装，435 个新文件及 435 个旧版基线文件逐项核验通过，稳定启动器保持原哈希，真实 WPF 健康回执及事务 `Completed` 均通过。本轮使用 `--no-launch`，未将自动重启主窗口报告为已验证。

本地构建与云端构建的产品版本相同、ReleaseId 不同，联网检查未提示升级；已升级安装也未再次提示更新。云端与客户端证据保存在 `diagnostics/release-0810/`，包括 `actions-first-failure.log`、`actions-success.log`、`public-verification.json`、`download-report.json`、`installation-verification.json`、`local-same-version-report.json`、`updated-current-report.json` 和 `summary.json`。

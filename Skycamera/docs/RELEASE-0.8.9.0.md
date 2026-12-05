# 0.8.9.0 发布与同版本更新修复验证

日期：2026-12-06（Asia/Shanghai）。源码提交 cc836a0819a603b61e3bf4889d16f63221488505，Tag v0.8.9.0。

Actions：https://github.com/lllusion-cat/SkyCamera/actions/runs/47548112639 ，首次运行成功。3660 项相机、49 项更新器、57 项增量、14 项发布、51 项版本与 16 项工作流检查全部通过，共 3847 项。

公开 Latest：https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v0.8.9.0 。ReleaseId 为 0.8.9.0-9431f471e12a438e9bdff08cd01e0c89，435 个目标文件、439 个附件。工作流校验上传大小及 SHA256，匿名访问清单和全部附件后才提升 Latest。独立检查再次核对匿名 Latest 清单及所有目标附件元数据。

核心问题已在真实清单上验证：本地版本 0.8.9.0、ReleaseId 0.8.9.0-3b56060a4f4d4307b097ccad8d09336e，与云端同版本不同 ReleaseId，客户端直接访问真实 Latest 清单后返回“当前已是最新版本”。没有仅凭构建标识或运行库差异触发更新。

从未经修改的公开 0.8.8.0 完整安装副本检查新版，下载 16/435 个文件，2146416 字节。真实旧独立更新器成功安装，435 个新版目标文件及 435 个旧版文件逐项哈希通过，稳定启动器保持不变，候选 WPF 健康检查及 Completed 事务通过；更新后再次访问真实 Latest 返回无更新。9 个产品程序集版本均为 0.8.9.0。

本次使用 --no-launch，未复测普通 GUI 重启及真实连接游戏的退出恢复。可选的重复完整 ZIP 下载因本机直连缓慢已中止，保留部分文件；不声称本机完整 ZIP 下载校验通过。云端 ZIP 上传 digest 与匿名 HEAD 已通过，独立真实增量下载和安装已验证全部 435 个目标文件。

本地证据位于 diagnostics/release-089/summary.json、same-version-verification.json、local-current-report.json、download-report.json、installation-verification.json、current-report.json、public-version.json、public-release.json 和各日志。诊断文件、二进制和下载包不进入 Git。
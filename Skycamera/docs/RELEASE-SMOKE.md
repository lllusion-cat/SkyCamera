# SkyCamera 真实发布与更新冒烟

发布状态：真实 Tag 工作流、公开完整安装包、单文件在线增量、独立更新器安装与重启验证通过。跨运行时的大增量网络场景未完成，不计为通过。

本报告固定对应已经推送的 `5a8cd0b` / `v0.8.7-r3` 快照。同工作区“光遇相机”对话正在开发新的四段版本方案，相关在途修改未包含在此 Tag；本次不会用旧快照覆盖这些工作区修改。

- 私有源码：`lllusion-cat/SkyCamera`，发布源码提交 `5a8cd0b`。
- 触发 Tag：`v0.8.7-r3`，程序 Version：`0.8.7`。
- Actions：https://github.com/lllusion-cat/SkyCamera/actions/runs/47539053267
- 公开 Release：https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v0.8.7-r3
- 固定更新入口：https://github.com/lllusion-cat/SkyCamera-Update/releases/latest/download/version.json
- ReleaseId：`0.8.7-3ef3a2efa0f84ba59795766f4a1ec085`。
- 完整目标索引 434 个文件，公开附件 438 个；Release 已公开并切换为 Latest。

## 云端结果

真实运行依次通过：原生监测编译、3660 项相机检查、49 项更新器及架构检查、48 项在线增量检查、14 项发布保留检查、4 项工作流 HTTP 数组处理检查，共 3775 项检查；随后通过构建、无注入 WPF HealthCheck、完整安装及更新包生成、文件哈希与 GitHub 大小限制检查。

上传采用草稿暂存，434 个目标文件与 438 个附件的远端大小和 SHA-256 核验通过后公开；无认证读取精确 Tag 的清单、探测所有附件成功，最后切换 Latest。`version.json` 为 Release 附件，公开分支不维护另一份清单。

首轮真实运行暴露并修复了托管 Windows 桌面分辨率不足、PowerShell REST 数组未展开、新草稿创建后立即列表查询不可见三处问题。对应修复保留真实 WPF 回归要求，并增加实际 HTTP 响应回归检查。已删除本任务创建且附件数为零的 r1、r2 失败草稿。

## 客户端与公开下载

测试使用 diagnostics 下独立的安装副本，不修改常用的 `Skycamera/publish`。测试工具直接调用真实 `GeneralUpdateOssService`、GeneralUpdate OSS 下载实现和独立 `SkyCamera.Updater.exe`，不使用发布 PAT。

- 已匿名读取 Latest 清单，所有 434 个目标的 URL、大小及远端 SHA-256 与 438 个 Release 附件逐项匹配。
- 完整安装 ZIP 匿名下载通过，161302973 字节；SHA-256 为 `910edd2511087a216dc8b2780431c0e28c4d94b36988fc6dacaa0b6dbdd1ffd1`，与公开校验附件一致。解压后的 434 个应用文件全部通过大小与哈希验证，默认更新源正确。
- 最新清单 SHA-256：`717b8a99fc56e40a2d552a6e076c1bbfe61c42c34d86015ac43055d596864a7a`。
- 为验证正常的小型修订，基于已公开完整安装构造独立旧修订测试副本：保留真实旧版 CHANGELOG.md，增加一个待移除文件，赋予独立 ReleaseId，并重建完整的 435 项基线清单及哈希。这是明确构造的集成测试基线，并非声称已有另一份公开旧版本。
- 真实客户端对该副本识别出完整目标 434 项、变化文件 1 项、移除文件 1 项，只下载 10141 字节。直连清单和变化文件均实际返回 HTTP 200；模拟直连 HTTP 503 后，实际通过 gh-proxy.com 读取清单及下载同一变化文件，完整 SHA-256 校验通过。
- 真实独立更新器通过 prepared.json 组装、验证、无注入 WPF HealthCheck、提交激活指针和重启。目标 434 项哈希全部通过；原基线 435 项仍全部匹配，旧文件保留；被移除的测试文件没有进入新版本。
- 更新器重启的新进程进入 `SkyCamera · 免责声明` 窗口；按安装注册记录、PID 和启动时间确认归属。再次匿名检查更新，真实客户端返回当前已是最新版本。

原始本机基线附带 .NET 10.0.13，而云端发布为 .NET 10.0.15，因此实际识别出 413/434 个变化文件、1 个移除文件，计划下载 143600090 字节。仅直连的多文件测试中途发生网络传输失败；持续模拟直连不可用的场景中，客户端先使用 gh-proxy.com，再实际切换 ghproxy.net，累计验证 207 个文件后结束该较慢的压力场景。此场景没有完成，不宣称大增量在本机网络下全链通过。完整 ZIP 首次直连也发生连接中断，续传完成后才进行完整哈希校验；测试工具的 ZIP 续传能力不代表客户端已经实现跨失败任务续传。

本次测试重启的免责声明窗口以较高 Windows 完整性运行。普通进程关闭未能及时确认，Computer Use 刷新目标后重试仍返回 `failed to activate captured window`；最终独立复查已确认本次 PID 32924 退出。不将 UI 自动关闭判为通过。测试未接受免责声明，未进入游戏控制或注入阶段；更新器提交和启动验证分别记录。

代理故障仅由测试 HttpMessageHandler 为直连 GitHub 请求返回模拟 HTTP 503；代理线路向真实公网发送请求，文件下载和 SHA-256 校验仍使用真实客户端实现。未使用本地缓存替代 Release 文件响应。

## 配置与范围

两个仓库已初始化并推送；`UPDATE_REPO_PAT` 已配置在私有源码仓库。本次复用已有具备 repo 权限的账户凭据，未将明文令牌写入仓库或发布附件。最小权限替换步骤见 `GITHUB-RELEASE.md`，推荐只授权公开更新仓库 Contents 读写的 fine-grained PAT。

本次不连接游戏或注入。真实点击“检查更新”“下载并安装”的整套界面操作与带游戏账号的安全退出尚未覆盖；客户端服务、更新器与 WPF 无注入健康检查另行记录。现有源码未实现启动时自动检查更新，本次不将手动检查链路描述为自动检查。

构建存在既有 GeneralUpdate 传递依赖 `Microsoft.AspNetCore.SignalR.Common 10.0.1` 的 NU1903 高严重性告警；本次未变更依赖版本，需另行评估修复。

可复核证据保存在 `diagnostics/release-smoke-20261205/`：`actions-v0.8.7-r3-full.log`、`public-verification.json`、`patch-baseline.json`、`patch-plan-report.json`、`patch-download-report.json`、`patch-fallback-report.json`、`patch-installation-verification.json` 和 `patch-current-report.json`。诊断目录不提交到源码仓库。

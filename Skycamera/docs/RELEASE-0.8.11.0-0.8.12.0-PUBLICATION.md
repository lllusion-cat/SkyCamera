# 0.8.11.0 与 0.8.12.0 云端发布验证

日期：2026-12-06（Asia/Shanghai）。两个版本已按先后顺序发布至公开仓库，最终 Latest 为 `v0.8.12.0`。

## 源码与构建

| 版本 | 保留的原始 Tag 提交 | 实际 CI 源码提交 | 成功的 Actions |
| --- | --- | --- | --- |
| 0.8.11.0 | `0d3491d17cc9c5ac6b975512980ed67d406e61de` | `fb72cdc4d188b288753eff4c40ea473030ebdc64` | [47581806859](https://github.com/lllusion-cat/SkyCamera/actions/runs/47581806859) |
| 0.8.12.0 | `0861d3b4b38438c199c5c31d2423d464498987ac` | `cb275e3f16e9102824b1422358101768c2f85c56` | [47583787095](https://github.com/lllusion-cat/SkyCamera/actions/runs/47583787095) |

原始 annotated Tag 未移动。两份 CI 源码均为对应 Tag 的后继提交，差异只在 `tests/` 与 `.github/workflows/`，生产源码保持一致。修正内容包括等待 WPF 页面实际可见、等待异步状态完成及清除测试中预期 Git 失败留下的退出码。工作流人工触发必须固定完整 SHA，核对 Tag 祖先关系并拒绝生产文件差异；构建继续使用 `-ReuseVersion`。

v11 云端通过 4193 项相机/UI、49 项更新器、74 项在线增量、14 项发布、51 项版本及 20 项工作流检查，共 4401 项。v12 对应为 4531、49、74、14、51、20，共 4739 项。此前未成功的运行和主动取消的旧 v12 运行均未计为发布成功。

## 公开 Release 与清单

- [v0.8.11.0](https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v0.8.11.0)：ReleaseId `0.8.11.0-7b5640a5c2c0427b888422d6fd0b59ed`。
- [v0.8.12.0](https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v0.8.12.0)：ReleaseId `0.8.12.0-a4cbaf8b68c24ff290ca58d077ff84fa`，最终 Latest。

每版均有 435 个目标文件、433 个按内容哈希命名的 BIN 和 439 个上传附件。公开版本说明保留实际 checkout SHA 标记。匿名下载版本清单后，其 SHA-256 与 Release API 的 digest 一致；所有目标文件的 Tag、URL、大小、上传状态及 digest 逐项通过核验。两种 ZIP 的 `.sha256` 与远端 digest 一致，匿名 HEAD 成功。流水线在切换 Latest 前也验证所有附件的匿名可访问性。

实际访问固定入口 `/releases/latest/download/version.json`，确认版本为 `0.8.12.0`，SHA-256 为 `005567dc325d1644f35d79f774d099ab9611a423019f96d47ecc220a2338be93`。

## 实际增量安装

使用互相隔离的公开 `0.8.10.0` 安装副本完成两次测试：

| 升级路径 | 下载文件 | 下载字节 | 安装结果 |
| --- | --- | --- | --- |
| 0.8.10.0 → 0.8.11.0 | 16 / 435 | 2,347,886 | 成功 |
| 0.8.10.0 → 0.8.12.0，跳过 v11 | 16 / 435 | 2,353,367 | 成功 |

下载使用真实公开附件，经长度与 SHA-256 校验后，旧版独立更新器成功安装。每次均核验 435 个新文件和 435 个旧版基线文件；稳定启动器哈希保持不变，真实 WPF 候选版本健康回执及事务 `Completed` 通过。跨版本测试请求记录中没有任何 v11 附件，未累加或下载中间版本的 ZIP。

两个安装升级后均不再提示相同版本更新。本地构建 `0.8.12.0-586d76de11374ca8b28772ce5f1d2ed4` 面对云端同版本、不同 ReleaseId，也没有提示重复更新。

本轮安装测试使用 `--no-launch`，未验证更新完成后自动重启主窗口；本机未重复下载并解压完整安装 ZIP，不将 digest/HEAD 验证表述为本地完整安装包验证。本轮未操作游戏进程或挂钩。基础滑冰的既有实机验收范围保持原说明，“定向”与“禁止倾斜”的真实游戏表现仍待验收。

证据目录：`diagnostics/release-0811-0812/`。摘要为 `summary.json`；源码证据为 `ci-source-verification.json`、`remote-source-and-actions-verification.json`；云端日志为 `actions-0811-success.log`、`actions-0812-success.log`；公开验证为 `public-verification-0.8.11.0.json`、`public-verification-0.8.12.0.json`、`latest-verification.json`；客户端记录为 `upgrade-0811-*`、`skip-to-0812-*` 和 `local-0812-current.json`。

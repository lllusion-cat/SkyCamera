# 0.9.13.0 发布与更新冒烟 · 2026-12-09

已完成私有源码推送、精确标签 `v0.9.13.0`、公开 Release 发布及匿名升级验收，Latest 为 0.9.13.0。

## 源码与远端

- 标签源码：`4be144ec5db4a93f2b7ff525262dcb93ae6b975f`；annotated tag 对象：`7e57b7465e726c8f083c2884cdea666e40452c59`。保留历史标签。
- 发布 Actions：`48261696646`，由 Tag push 触发，成功。额外 pending dispatch `48261954729` 已取消，未重复发布。
- 独立公开下载/升级验证 Actions：`48268086932`，成功；辅助验证代码提交 `104940ae7a54209824822575415ec31aed0e3154`，不改变发布程序或标签。
- 公开中文文档提交：`cfb1c0b43edc6b7da19ae9392370b7c5eee60bc7`。
- Release：`https://github.com/lllusion-cat/SkyCamera-Update/releases/tag/v0.9.13.0`，ID `474886102`。
- 公开 ReleaseId：`0.9.13.0-1311c5fe46d14fb5a14360d1aa2bf188`；504 目标文件、502 个不同 BIN，共 508 附件。
- 清单固定为 Release 附件 `releases/latest/download/version.json`，SHA-256 `bc2aad82a2f4ec880a8a48bccea4c7bb215b3dbc9bcca40e091c5a6a27f31588`。默认分支不另托管客户端清单。

## 真实验证

独立检出与云端完整回归均 5616 项：36 视频、74 图像/ReShade、5298 相机/WPF、49 更新器/架构、74 在线增量、14 发布、51 版本、20 工作流。云端独立构建固定版本，无再次递增。

公开全部 504 目标文件的地址、长度、API digest，以及两个 ZIP 校验文件和匿名 HEAD 检查通过。独立 Windows runner 匿名实际下载完整安装 ZIP，逐项核对 504 个目标文件；无 DLSS5、BasicVSR++ 或调试链接文件。

使用原始客户端 HttpClient 下载路径，从公开 0.9.0.0 直接升级到 0.9.13.0：仅下载 60 / 504 个变化文件，共 245,766,004 字节（约 234.38 MiB），没有请求中间版本。旧公开更新器安装通过，新版 504 项与旧版 470 项文件摘要通过；稳定启动器不变、事务 Completed、真实 WPF 健康回执通过；升级后检查无更新。测试使用 `--no-launch`，没有验收最终主窗口自动重启。

本机网络在大文件整流下载中出现停滞、DNS 失败及限流，初始本机在线下载未通过；后续独立 Windows runner 的原始客户端真实链路完整通过。本机失败和诊断分段尝试原样留证，不把诊断传输替代原始客户端验收。

## 两份完整安装包

1. 本地已验证包：`G:/SkyCamera-LocalBuild/rife-gpu-20261209/packages/SkyCamera-0.9.13.0-win-x64.zip`，283,107,538 字节。SHA-256 `4b60dfeb3f7e32dfb397fedcff5fe1cff271b6da6890e0d2c4cb4e837450b366`，ReleaseId `0.9.13.0-d6e52fcd340d4406962452d37090e97b`，503 目标文件。
2. 云端正式包：`SkyCamera-0.9.13.0-win-x64.zip`，283,135,359 字节。SHA-256 `684172da75c1f4033d105e8215ee93287e22898dea146a229444348438d2d333`，上述正式 ReleaseId，504 目标文件。

云端正式包额外携带 FFmpeg LICENSE/README，SOURCE 文档不同，并由 CI 独立构建，因此包摘要和 ReleaseId 不同。两者产品版本同为 0.9.13.0，客户端只对更高产品版本提示更新。稳定启动器版本独立保持 0.8.7.0。完整解压后运行根目录 SkyCamera.exe。

详细证据：`G:/SkyCamera-Release/0.9.13.0-20261209/evidence/`，包括 actions-success.log、public-verification-0.9.13.0.json、latest-verification.json、cloud-acceptance.json、smoke-complete.log、local-archive.json 及本机网络失败记录。

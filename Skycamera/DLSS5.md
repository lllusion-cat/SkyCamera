# 实验性：DLSS 5 神经渲染

默认关闭。本功能管理游戏目录的持久部署，影响同目录全部账号。**不稳定，可能闪退、画面异常；占用大量 GPU 和显存，帧数可能大幅下降。RTX 20 / 30 / 40 允许下载部署及使用 Vulkan 层启动；默认神经运行库仅支持 RTX 50。旧系列可下载社区运行库或选择本地文件，实际兼容性尚未验收。**

## 1. Vulkan 部署逻辑

采用方案 A，校验官方 Release v2.0.0 的 Install-DLSS5Feeder.ps1 原件后，对缓存副本应用唯一的路径分隔符比较修正。原件保持不变，两份摘要写入日志。此补丁避免 ReShade 官方登记的正斜杠路径被误判为另一个目录；不改全局 ReShadeApps.ini。实际脚本参数是 -Api Vulkan，并没有 --vulkan-layer 参数；-MvProvider 5 使用内置运动估计，不安装 LumeniteFX。只安装 Feeder 不会单独完成神经渲染，还需要消费者及 NVIDIA 运行库。本集成明确选择 RenoDX，其依赖沿用审阅过的官方脚本引用的维护者发布源。

文件布局：

    Sky.exe                                不写入、不回滚游戏本体
    ReShade.ini                            备份后合并，保留静默热键与教程配置
    ReShadePreset.ini / 现有目录内预设       启用 DLSS5_Feed@DLSS5_Feed.fx
    dlss5-feed.addon64
    renodx-dlss5.addon64
    nvngx_dlss.dll
    nvngx_dlssnr.dll
    Verify-DLSS5Feeder.ps1
    reshade-shaders/Shaders/DLSS5_Feed.fx
    layer/VkLayer_feed_vk.dll
    layer/VkLayer_feed_vk.json
    layer/run-with-feed-layer.bat
    SkyCamera-DLSS5-deployment.json
    SkyCamera-DLSS5-Backup/<事务号>/

官方 ZIP 的 x64 层位于 layer-x64/，官方脚本部署到游戏 layer/。主要 Vulkan 路径使用已安装的 ReShade Vulkan 层及 Feeder 的设备创建处理。官方层文档说明：捆绑层是互操作入口缺失时的后备方案。

“使用 Vulkan 层启动”显式为子进程设置 VK_LAYER_PATH=<游戏目录>/layer 和 VK_INSTANCE_LAYERS=VK_LAYER_feed_vk，相当于官方启动脚本；保留继承的已有层，不修改全局环境或 Vulkan 注册表。要求使用专有启动器的发行版，需按官方说明配置对应启动入口，不能承诺直接启动 exe 总是可用。

## 2. DeploymentService 与事务

模块：SkyTool/CameraModules/Sky.Camera.Dlss5/。

完整业务源码：

- SkyTool/WpfApp1/Core/Camera/Dlss5/DeploymentService.cs
- SkyTool/WpfApp1/Core/Camera/Dlss5/FileTransaction.cs

InspectAsync 检测 GPU、关键文件、清单和摘要；DeployAsync 下载、校验、备份、运行脚本和复检；UninstallAsync 恢复部署前文件并删除本次新增文件；CreateVulkanLaunch 构造官方捆绑层的启动环境。只用 .NET 自带库及已有 ReShade 模块，不添加新的 NuGet 依赖。

官方脚本调用：

    powershell.exe -NoProfile -NonInteractive -ExecutionPolicy Bypass
      -File <已校验脚本> -GameExe <完整sky.exe路径>
      -Api Vulkan -Consumer RenoDX -HelperMode No -MvProvider 5
      -FeederZip <已校验ZIP> -Downloads <本次独立缓存目录>
      -NoElevate -NoPause -NoVerify

-NoVerify 仅关闭上游脚本末尾按路径字符串比较的外部验证器；本程序仍要求安装脚本返回 0，并重新检查 ReShade Vulkan 登记、关键文件、x64 神经 DLL、运动估计及预设，不绕过部署校验。不传 -Yes 或 -Force。预先要求已安装完整 Add-on 支持版 ReShade Vulkan 运行库；缺少时先使用现有“ReShade画质调优 → 安装 / 修复依赖”，再正常退出游戏部署 Feeder。-NoElevate 使官方脚本遇到系统层安装或安全排除需求时失败，由本程序回滚，避免这个磁盘事务额外修改系统全局状态。

## 3. WPF 开关

DisplayPage.xaml 包含默认关闭的开关、红色常驻警告、游戏路径选择、检测、卸载/回滚、日志路径、官方发布页及 Vulkan 层启动按钮。启用或卸载前显示确认对话框。

点击“检测部署”后，若尚未选择游戏，会先引导选择 sky.exe；未发现 Feeder 或备份清单时，询问“是否获取并部署”。确认风险后选择目标游戏的 sky.exe，其所在目录即部署位置；重新检测所选目录后自动开始官方文件下载、校验、备份和 Vulkan 部署。拒绝或取消选择均不会开始下载。已有部署、未完成回滚或手动安装不会被覆盖；游戏退出、来源校验及备份检查照常执行。

GPU 检测仅用于默认神经运行库的兼容提示，不再阻断文件下载、部署或已校验安装的 Vulkan 启动。检测到 RTX 50 也不代表游戏一定使用该 GPU。部署完成、DLAA 实际工作及神经渲染实际工作是三个不同状态，不能相互代替。

RTX 20 / 30 / 40 如需尝试神经通道，可在部署前导入自己取得且适配该 GPU 的 x64 `nvngx_dlssnr.dll`。也可点击“下载备用库”，经单独确认后从社区项目 ShyVortex/dlss-unlocked 的固定 NR-v0.10.6 Release 获取运行库数据：优先只下载 192378673 字节（约 183 MiB），服务器不支持时回退 standalone ZIP（745343965 字节，约 711 MiB）。来源不是 NVIDIA 或 Feeder 官方。只校验并提取唯一的 nvngx_dlssnr.dll，不运行集成包安装器，不复制 dxgi.dll 等代理模块；完成后删除下载压缩数据。确认窗口显示所选文件和未验证的兼容性；不选择时继续使用官方脚本的默认版本，并明确提示旧系列的神经通道不可用。

选择的文件在后台检查 PE32+ / AMD64 DLL 文件头和大小，复制到本次缓存并核对 SHA-256，通过官方脚本的 `-DlssNrDll <缓存副本>` 传入。完成后核对游戏目录里的实际 DLL 与所选文件一致，失败会回滚。格式与摘要检查不证明文件安全性、GPU 兼容性或实际效果。原始自选文件不修改，卸载恢复本次部署前状态；已部署目录更换运行库需先卸载再重新部署。选择仅保留在当前工具会话中，不会在打开程序时自动加载或执行。

## 4. 后台调用与生命周期

DisplayPage.Dlss5.cs 负责交互；CameraPage.Dlss5.cs 持有在途任务。网络、磁盘、检测和脚本进程均在后台运行，通过 Progress 回到 WPF 上下文。切页不取消部署；切换账号不显示旧路径结果。关闭宿主时取消下载，再等待脚本结束或回滚，不强杀脚本与游戏。目录锁阻止多份工具并发修改。

与本程序 ReShade画质调优暂不同时接管，防止普通预设取消 Feeder 技术。卸载后恢复原配置。原 AddonPath 为 addons 时保留 SkyCamera Add-on 和预设的可加载副本；其他插件、自定义多目录或目录外预设要求手动集成。

## 5. 来源、安全和容错

Feeder 文件只从官方仓库固定 v2.0.0 Release 下载，仅接受 HTTPS 和 GitHub 资产重定向域名，不接受同名仓库、镜像或广告下载。固定摘要来自官方 Release 元数据，并独立下载复核：

| 文件 | SHA-256 |
|---|---|
| Install-DLSS5Feeder.ps1 | 69E05C4E48ECDA67D68987BB7325C7609AC35246A58E32EE5998BF54C81B4F47 |
| DLSS5-Feeder-2.0.0.zip | FA41FE2C5D3DA803688775B802DC373A922DAAB0E721C8154A17066FCDD62584 |

同标签资产改变也拒绝执行，需重新审阅后更新摘要。这两个摘要不覆盖官方脚本另外下载的第三方消费者和 NVIDIA 运行库。

备份范围限定为根目录插件/配置及插件目录，不复制整个游戏资源或照片。记录写前/写后摘要，并保存安装后的 INI 字节快照。卸载先完整检查全部文件和备份，再对 INI 进行安装前、安装后、当前版本的三方回退：仅撤销当前仍为安装值的修改，保留之后新增或修改的其他设置。同键被用户改写时保留当前值，并在回滚记录中列出。缺少快照的旧部署、损坏快照、重复 INI 键和未知插件修改仍停止自动回滚。恢复前保存当前文件与完整结果计划；中途游戏重启或文件变化会停止，保留清单供重试，重试不会重新合并或覆盖后来的修改。

若强制结束宿主或断电，清单处于 Installing 且没有写后校验，要求按备份手动恢复，不推测哪些后续改动属于安装器。不要在部署过程中强关程序。

操作日志位于 %LOCALAPPDATA%/SkySaki/SkyCamera/DLSS5/logs/；脚本输出位于本次 downloads/<事务号>/deployment.log。WPF 报错给出具体日志路径。

- 没有 RTX 50：仍可部署和使用 Vulkan 层启动；默认运行库的神经通道不支持旧系列，可自行选择适配文件。普通 DLSS / DLAA 不代表神经渲染成功。
- 缺少 Vulkan ReShade：先安装完整 Add-on 支持版，不能只复制 DLL。
- 下载失败或依赖被隔离：失败回滚，保留日志；本集成不添加安全排除项。
- 游戏 EXE 或关键二进制摘要改变：标记需要重新检查，不显示已生效。
- 没有效果：检查游戏使用的 GPU、驱动、dlss5-feed.log、feed-vk-layer.log 和实际画面。feature ready / frame delivered 仅为进一步诊断依据，不等于神经模型已验收。
- 本机 RTX 3050 Ti：可验证真实下载校验、部署引导和事务机制；没有适配运行库与游戏效果证据时，不能声称已验收《光遇》DLSS 5 神经渲染，测试夹具不冒充实机。

官方参考：

- https://github.com/jlrouzies-fr/DLSS5-Feeder/releases/tag/v2.0.0
- https://github.com/jlrouzies-fr/DLSS5-Feeder/blob/v2.0.0/tools/Install-DLSS5Feeder.ps1
- https://github.com/jlrouzies-fr/DLSS5-Feeder/blob/v2.0.0/layer/README.md

## 下载进度与社区来源

界面按部署位置、神经运行库、部署与启动分组。下载使用真实字节数、大小、当前文件百分比和平均速度；未取得总大小及安装脚本内部下载时显示不确定进度。安装阶段实时读取 stdout/stderr 并刷新日志，安装开始后不强杀进程。可以取消文件下载；取消、校验失败和网络错误清理半成品。日志与长错误收进“详细信息与日志”，可直接打开日志。

社区库固定来源：https://github.com/ShyVortex/dlss-unlocked/releases/tag/NR-v0.10.6

ZIP SHA-256：A27B18939C27AEB4FAA592A268CB904151DDDE18CD31F35FB707AE60509AB45A。下载只允许 HTTPS GitHub Release 与资产域名重定向，校验固定大小和摘要；来源确认不代表代码安全性或硬件适配。该集成包主要面向 DX12，作者的旧系列兼容声明尚未在光遇 Vulkan + Feeder 验证。下载文件不会自动修改游戏，安装前另行确认，已有部署先卸载再重新部署。

兼容运行库优先入口为“优先检查 Swapper”：在后台检查用户指定的 Coolaid003/DLSS5-Swapper 和 rakanki911/DLSS5-Swapper Releases，并记录日志。本次查询 Coolaid003 暂无发布资产，rakanki911 返回 404；源码归档不包含运行库，不能冒充安装包。将来出现新发布资产时也先提示需要审阅并固定摘要，不执行未审阅安装器。

无可自动获取的 Swapper 资产时，说明具体原因，再询问是否使用固定的 ShyVortex 备用包；拒绝不会下载或替换已选运行库。备用来源也有独立入口和来源、711 MiB 大小确认，不悄悄切换。已有 Swapper 包可用“导入 Swapper ZIP / DLL”：只提取唯一的 nvngx_dlssnr.dll 到缓存，允许嵌套目录，不按条目路径解压，不运行安装器、不复制代理 DLL。包内有多个版本则要求用户自行解压并选择 DLL。导入和下载都不修改游戏，之后仍需通过 Feeder Vulkan 部署流程。

固定大小的大型资产先不带 Range 取得 GitHub 的 CDN 重定向，探测范围支持后使用 4 个连接写入同一个预分配文件，各分段最多重试两次并从已写位置续传；全部完成后验证固定整包 SHA-256。检查每段 Content-Range、长度和总大小，不支持范围时回退单连接；取消或失败等待所有分段退出再清理文件，不保留假完成状态。并行改善受单连接限制时的吞吐，实际速度仍取决于网络。已完成的备用库缓存再次校验格式与已记录摘要后复用，避免重复下载。当前社区包 DLL 实际为 276162560 字节，PE 校验和提取上限统一为 384 MiB，避免下载成功后因旧 256 MiB 上限拒绝提取。

进一步减少备用库下载量：从上述完整 ZIP 实际下载并验证固定整包摘要后，审阅根目录唯一 DLL 的本地 ZIP 头，固定其原始 deflate 数据偏移为 6577478、长度为 192378673。优先以四个范围请求只获取这一段，比整包减少约 74.2%；压缩数据 SHA-256 固定为 `3279A2A1F859D025078A65FC51EB663706EFC65F5EF1514DA6C1CAEF0FC9414A`，解压 DLL 固定大小 276162560，SHA-256 为 `CDFA6C1EC784867182164C7836F324F087B5C9F374D0C9FE46F54999FEABF3ED`。远端总大小仍要求等于完整资产长度。不能以远端动态 ZIP 目录、CRC 或未验证数据替代这些固定摘要；范围不支持才回退完整 ZIP。缓存同样要求该固定 DLL 摘要。

# 自动安装依赖来源

运行库与效果库由用户在启用提示中确认后下载，固定版本而非自动追踪最新版。完整目录和 SHA-256 常量位于唯一业务入口 `SkyTool/WpfApp1/Core/Camera/ReShade/ReShadeDependencyInstaller.cs`。

| 依赖 | 官方来源 | 固定版本 |
|---|---|---|
| ReShade 完整 Add-on 支持版 | https://reshade.me/downloads/ReShade_Setup_6.8.0_Addon.exe | 6.8.0 / API 20 |
| SweetFX | https://github.com/CeeJayDK/SweetFX | 93ddf39b357f5da534ed6d34ba4ec8cc7dcfa361 |
| qUINT | https://github.com/martymcmodding/qUINT | 98fed77b26669202027f575a6d8f590426c21ebd |
| ReShade 公共头文件 | https://github.com/crosire/reshade-shaders | fd0022170615ce0d8162d219bff07232fa6dd84f |

效果库通过作者 GitHub API 的对应提交 zipball 下载。只部署控制器使用的五个 `.fx`、公共 `.fxh`、纹理及作者许可证/说明；它们保存在游戏目录 `reshade-shaders/SkyCamera/`，不覆盖用户原效果库。下载校验失败时不会运行安装器或解压部署。

安装使用官方安装器的 `--headless --api vulkan` 参数；已有配置使用 `--state update`。由官方安装器处理系统 Vulkan 层注册及 ReShadeApps 游戏登记，控制器负责文件备份、效果、Add-on 与预设。安装后检查系统注册、固定完整支持版 DLL 的哈希、当前游戏登记和所有必要文件。游戏内应用仍以真实 Add-on 心跳、序号确认和效果启用反馈为准。

完整 Add-on 支持版的官方多人游戏风险提示包含在程序确认中。ReShade 是系统共享的 Vulkan 层，运行库安装期间不能强制结束安装器；安装完成后请正常重启游戏。

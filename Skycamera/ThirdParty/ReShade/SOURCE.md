# ReShade Add-on SDK

官方仓库：crosire/reshade。
固定正式标签：v6.8.0。
提交：18deaa52de0c425a78b329e9cb3c497281cd00ec。
API：20。

ReShade SDK 头文件与 LICENSE.md 均来自上述固定提交，不使用开发分支 API 21。
imgui.h、imconfig.h 与 imgui-LICENSE.txt 来自该 ReShade 提交固定的 Dear ImGui 子模块提交 `3912b3d9a9c1b3f17431aebafd86d2f40ee6e59c`（1.92.5 docking）。只包含头文件，实际函数由官方 ReShade ImGui 函数表提供；不编译或引入第二套 ImGui 运行库。用于官方 reshade_overlay 回调内屏蔽启动/安装通知，SDK 对 IMGUI_VERSION_NUM=19250 有编译和加载校验。
原生回归会真实加载生产 Add-on，验证 API 20 接受注册、API 19 拒绝注册，防止仅通过共享内存回归而遗漏宿主加载失败。
这里仅含 SDK 和许可；官方运行库与效果库由官方安装器安装。

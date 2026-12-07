# AI 照片修复模块

“相机滤镜 → AI照片修复”替换旧“高清照片”入口。模型推理和截图文件操作独立于游戏内相机注入。
打开配置可手动选择截图；开启主开关后自动监听当前账号已设置的照片目录，只处理新产生且连续两次扫描稳定的文件。
已有截图不会被批量重写，结果另存为原目录下 `AI修复/*-AI-*.png`。输出文件夹不参与监听。
页面“运行状态”下持续显示修复进度和结果路径，并提供“打开修复结果”“打开结果文件夹”。AI处理已保存的照片，不改变实时游戏画面或覆盖原图。

## 1. ImageUpscaler 完整实现

- `SkyTool/WpfApp1/Core/Camera/Imaging/ImageUpscaler.cs`：模型加载、RGB/NCHW、DirectML/CPU、分块、融合、混合、UI 回贴、取消和资源释放。
- `SkyTool/WpfApp1/Core/Camera/Imaging/UpscaleOptions.cs`：参数和结果契约。
- `SkyTool/CameraModules/Sky.Camera.Imaging/Sky.Camera.Imaging.csproj`：独立 WPF 类库，唯一编译入口链接上述 Core 源码。

默认 TileSize=256、Overlap=16、Strength=0.65。Overlap 可设 12–16，分块大小在 UI 可选 128/256/512。
每块包含四周上下文，重叠区域以渐变权重累积；只保留当前横向条带的浮点缓冲。
4× 输出仍需完整 BGRA 缓冲，分块不能消除最终图片内存开销；默认最多 1.5 亿输出像素，工作缓冲预算约 1.6 GB。

输入兼容 WPF BGRA32（其他格式先转换），转换为 RGB/255 的 NCHW float32；兼容具有 FP16 输入的替代导出。
当前打包模型内部权重 FP16、输入输出 float32。像素输出夹至 0–1，再转回 BGRA；保留源 alpha。
强度 0 为原图双线性 4× 放大，1 为 AI，二者按比例混合。UI 回贴在混合之后执行。

UI 区域以**原图像素坐标**传入 `IReadOnlyList<Int32Rect>`，自动裁切到图像范围，采用 4× 最近邻复制源像素，不经过 AI。
这保证每个 UI 原像素原样重复；输出尺寸已经变为 4×，不能把未缩放 UI 直接贴到 4× 位置。
默认空列表不回贴，尚未实现自动 UI 检测。

## 2. WPF 调用与账号生命周期

完整调用示例已落实到 `Skycamera/WpfApp1/ImageRepairViewModel.cs`，使用 `Task.Run` 包含解码、ONNX 和 PNG 编码，Dispatcher 更新冻结图像。
`CameraFilterPage.xaml` 是滑块、分块、取消、进度与预览；后台任务由账号 Workspace 持有，切页或切账号不会释放它。
整个程序同时最多运行一个推理任务，避免多个账号竞争显存。关闭等待取消及所有在途文件操作；恢复失败重新关闭可安全重试。

业务代码也可直接使用：

```csharp
var frozen = source.Clone();
frozen.Freeze(); // 在所属 UI 线程冻结后才传给后台
var options = new UpscaleOptions {
    TileSize = 256, Overlap = 16, Strength = 0.65,
    UiRegions = new[] { new Int32Rect(20, 20, 300, 60) }
};
var result = await Task.Run(() => {
    using var worker = new ImageUpscaler();
    return worker.Upscale(frozen, options, progress, cancellationToken);
}, cancellationToken);
await Application.Current.Dispatcher.InvokeAsync(() => Preview = result.Image);
```

实际 ViewModel 已实现 `INotifyPropertyChanged`，可复制复用；示例中的 `Preview` 是相应绑定属性。
`InferenceSession`、`SessionOptions`、`RunOptions`、`OrtValue` 和输出集合均在确定范围内释放；本实现没有把非 IDisposable 的托管 DenseTensor 当成原生资源。
取消令牌通过 RunOptions.Terminate 中断推理，PNG 写入使用临时文件，取消后清理临时文件。

## 3. NuGet、模型及构建

唯一额外推理包是 `Microsoft.ML.OnnxRuntime.DirectML` **1.24.4**，已包含 CPU 提供程序；不要再并列引用 CPU 版包导致 native DLL 冲突。
界面沿用现有 WPF-UI，图像处理使用 WPF 自带库，没有 TensorStack、Python/PyTorch 或额外图像框架。

模型：`Skycamera/WpfApp1/Assets/Models/realesr-general-x4v3.onnx`，Content 随输出复制；其来源、哈希和许可证见该目录 README。
应用只读取本地模型，不访问模型下载服务。DirectML 不可用时回退 CPU；执行失败先缩小分块到64，再尝试 CPU，所有回退说明保留在结果 Notices 和界面状态中。
CPU 仍失败、模型缺失、模型尺寸不兼容或分配超限时会显示明确错误并保留原图。

```powershell
dotnet build Skycamera/WpfApp1/WpfApp1.csproj -c Release
dotnet run --project tests/SkyCamera.ImageTools.Tests -c Release
```

直接 dotnet build 不改变版本号。构建 ReShade 部分还需要 Visual Studio C++ x64 桌面开发工具，见 ReShade/README。
常规发布脚本会分配版本；本轮本地发布使用 `-ReuseVersion` 保持 0.8.12.0，在全新目录构建后切换本地发布入口，不上传仓库。

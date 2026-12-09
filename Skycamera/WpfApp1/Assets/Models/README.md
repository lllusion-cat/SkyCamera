# 离线 Real-ESRGAN 模型

发布文件：`realesr-general-x4v3.onnx`，2,439,962 字节（约 2.44 MB）。
FP16 权重比约 4.87 MB 的 FP32 来源更小；没有为了满足“约 5 MB”而填充文件。

- 图像模型：Real-ESRGAN `realesr-general-x4v3` / SRVGGNetCompact，4×。
- ONNX 导出来源：Hugging Face `CoderViking/realesr-general-x4v3-onnx`，固定提交 `c6a971706797c7502945a2b4c4274fce4900d4ab`。
- 来源 ONNX SHA-256：`1940a93ee08283a0a7286183186357b1688fe9fa8ede74604b424586aaddf112`。
- 来源模型卡说明其权重来自官方 Real-ESRGAN v0.2.5.0；该来源声明不等于本项目重新核验过 PyTorch 权重。
- 本地纯 C# 开发工具 `tools/SkyCamera.ModelTools` 将固定算子集合中的权重、常量和内部类型转为 FP16；Resize 的尺寸参数保持 FP32，输入输出用 Cast 保持 float32。程序不引用开发工具。
- 发布 ONNX SHA-256：`29cb00b4d43f229c3075c1c510e2081dfe7f79fce5ff6b1693f4d7355ac9831d`。
- 输入：`[1,3,H,W]`，RGB、float32、0–1、动态宽高；输出 `[1,3,4H,4W]`，float32。
- 许可证：随附 `Real-ESRGAN-LICENSE.txt`，BSD-3-Clause。

开发复现（已有 FP32 ONNX 文件时）：

```powershell
dotnet run --project tools/SkyCamera.ModelTools -c Release -- input-fp32.onnx Skycamera/WpfApp1/Assets/Models/realesr-general-x4v3.onnx
dotnet run --project tests/SkyCamera.ImageTools.Tests -c Release
```

模型通过 Content 同时复制到 build/publish 的 `Assets/Models/`。
运行时只使用 `AppContext.BaseDirectory` 定位文件，没有下载模型、Python 或 PyTorch 子进程。

实测：本机 CPU 和默认 DirectML 均完成此模型推理；77×51 测试图上，FP16 与来源 FP32 结果平均字节误差约 0.013。
这只是回归样本结果，不代表所有截图或显卡都具有相同误差和速度。

## 视频插帧模型

视频仅使用 `RIFE/rife49.onnx`（21,458,882 字节），不放大原视频分辨率；开始处理时才加载。固定来源为 edgetools/rife 提交 321b593c5f36c26f5b08fa2838dcf5eece382fa0，SHA-256：76E4CEF9AB42FA7DD4E8F6E4ABA47462051E3FAA969E4BCA6479784FBAB0AC6F。详见 VIDEO_POST.md。

#pragma once

namespace skycamera::dlss5 {
// NGX 的参数容器也用于 Evaluate，里面的资源指针不持有 COM 引用。
// 在尺寸变化释放纹理后，Create 的观察者可能读取上一帧 Output / ExposureTexture。
// 重新创建前重置全部旧参数；随后由 Feeder 重新写入创建参数、预设和互操作标记。
template <typename Parameters>
bool PrepareCreateParameters(Parameters* parameters) {
    if (parameters == nullptr) return false;
    parameters->Reset();
    return true;
}
}

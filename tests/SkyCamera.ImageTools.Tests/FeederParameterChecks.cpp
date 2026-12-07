#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d12.h>
#include <nvsdk_ngx.h>
#include <nvsdk_ngx_helpers.h>
#include <cstdio>
#include "../../SkyTool/WpfApp1/Core/Camera/Dlss5/FeederCreateParameters.h"

// 使用真正的 NVIDIA 参数容器和官方 Create 参数填充函数验证 Reset 的语义。
// 不创建游戏纹理、不注册 hook、不向 GPU 提交工作。
int main() {
    ID3D12Device* device = nullptr;
    if (FAILED(D3D12CreateDevice(nullptr, D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device)))) return 2;
    wchar_t dataPath[MAX_PATH] = {};
    GetTempPathW(MAX_PATH, dataPath);
    auto initialized = NVSDK_NGX_D3D12_Init_with_ProjectID(
        "a78fd102-943e-470f-a5c0-23d4afbf2051", NVSDK_NGX_ENGINE_TYPE_CUSTOM,
        "0.8.12.0", dataPath, device);
    if (NVSDK_NGX_FAILED(initialized)) {
        std::printf("NGX init unavailable: 0x%08X\n", initialized);
        device->Release();
        return 2;
    }
    NVSDK_NGX_Parameter* parameters = nullptr;
    auto result = NVSDK_NGX_D3D12_AllocateParameters(&parameters);
    if (NVSDK_NGX_FAILED(result) || parameters == nullptr) {
        std::printf("NGX AllocateParameters unavailable: 0x%08X\n", result);
        NVSDK_NGX_D3D12_Shutdown1(device);
        device->Release();
        return 2;
    }
    int checks = 0, failed = 0;
    auto check = [&](bool ok, const char* message) {
        ++checks;
        if (!ok) { ++failed; std::printf("FAIL: %s\n", message); }
    };
    check(!skycamera::dlss5::PrepareCreateParameters<NVSDK_NGX_Parameter>(nullptr), "null container");
    constexpr const char* resources[] = {
        NVSDK_NGX_Parameter_Output, NVSDK_NGX_Parameter_Color,
        NVSDK_NGX_Parameter_Depth, NVSDK_NGX_Parameter_MotionVectors,
        NVSDK_NGX_Parameter_ExposureTexture
    };
    for (unsigned iteration = 0; iteration < 20; ++iteration) {
        auto* retired = reinterpret_cast<ID3D12Resource*>(static_cast<uintptr_t>(0x1000 + iteration * 0x100));
        for (const char* key : resources) parameters->Set(key, retired);
        ID3D12Resource* output = nullptr;
        parameters->Get(NVSDK_NGX_Parameter_Output, &output);
        check(output == retired, "baseline preserves non-owning Evaluate output");
        check(skycamera::dlss5::PrepareCreateParameters(parameters), "prepare recreate");
        for (const char* key : resources) {
            ID3D12Resource* stale = nullptr;
            auto read = parameters->Get(key, &stale);
            check(NVSDK_NGX_FAILED(read) || stale == nullptr, "retired resource absent at create");
        }
        // 与官方 Create 包装器相同的创建字段应能在 Reset 后重新写入。
        parameters->Set(NVSDK_NGX_Parameter_Width, 1920u + iteration);
        parameters->Set(NVSDK_NGX_Parameter_Height, 1009u);
        parameters->Set(NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_DLAA, 12u);
        parameters->Set("DLSS5Feed.ContractVersion", 1u);
        unsigned width = 0, preset = 0, contract = 0;
        parameters->Get(NVSDK_NGX_Parameter_Width, &width);
        parameters->Get(NVSDK_NGX_Parameter_DLSS_Hint_Render_Preset_DLAA, &preset);
        parameters->Get("DLSS5Feed.ContractVersion", &contract);
        check(width == 1920u + iteration && preset == 12u && contract == 1u, "fresh create settings preserved");
    }
    NVSDK_NGX_D3D12_DestroyParameters(parameters);
    NVSDK_NGX_D3D12_Shutdown1(device);
    device->Release();
    std::printf("Feeder NGX parameter checks: %d checks, %d failures\n", checks, failed);
    return failed == 0 ? 0 : 1;
}

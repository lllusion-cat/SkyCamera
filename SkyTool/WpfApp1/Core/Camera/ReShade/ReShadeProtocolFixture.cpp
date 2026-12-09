// 跨语言协议回归专用，不装入游戏，不依赖 ReShade 运行时。
#define WIN32_LEAN_AND_MEAN
#include <Windows.h>
#include <iostream>
#include <string>
#include <memory>
#include <cstdlib>
#include <fstream>
#include <imgui.h>
#include <reshade.hpp>
#include "ReShadeProtocol.h"
#include "ReShadePresetCatalog.h"
#include "../../../../../tests/SkyCamera.ImageTools.Tests/ReShadeCaptureChecks.h"
#include "../../../../../tests/SkyCamera.ImageTools.Tests/ReShadeSessionChecks.h"
// 替身仅用主绘制通道；此方法未在 SDK 函数表导出，不链接第二份 ImGui。
void ImDrawListSplitter::ClearFreeMemory() { _Channels.clear(); }
// 真实加载生产 Add-on，模拟官方运行库的版本准入，防止只验证 MMF 却漏掉注册失败。
static uint32_t supported_api = 20, requested_api = 0, registered_events = 0, unregisters = 0;
static imgui_function_table fixture_gui{};
static void (*notification_callback)(reshade::api::effect_runtime *) = nullptr;
static session_test::runtime_callback init_callback=nullptr,destroy_callback=nullptr,present_callback=nullptr;
static ImDrawList *notification_lists[2]{}, *active_list = nullptr;
static int begin_calls = 0, end_calls = 0;
extern "C" __declspec(dllexport) const imgui_function_table *ReShadeGetImGuiFunctionTable(uint32_t version) { return version == 19250 ? &fixture_gui : nullptr; }
extern "C" __declspec(dllexport) bool ReShadeRegisterAddon(void *, uint32_t api) { requested_api = api; return api > 0 && api <= supported_api; }
extern "C" __declspec(dllexport) void ReShadeUnregisterAddon(void *) { ++unregisters; }
extern "C" __declspec(dllexport) void ReShadeSetConfigValue(void *, reshade::api::effect_runtime *, const char *, const char *, const char *) {}
extern "C" __declspec(dllexport) void ReShadeSetConfigArray(void *, reshade::api::effect_runtime *, const char *, const char *, const char *, size_t) {}
extern "C" __declspec(dllexport) void ReShadeLogMessage(void *, int, const char *message) { std::cerr<<message<<std::endl; }
extern "C" __declspec(dllexport) void ReShadeRegisterEvent(uint32_t event, void *callback) {
    ++registered_events;
    if (event == static_cast<uint32_t>(reshade::addon_event::reshade_overlay)) notification_callback = reinterpret_cast<decltype(notification_callback)>(callback);
    if (event == static_cast<uint32_t>(reshade::addon_event::init_effect_runtime)) init_callback=reinterpret_cast<session_test::runtime_callback>(callback);
    if (event == static_cast<uint32_t>(reshade::addon_event::destroy_effect_runtime)) destroy_callback=reinterpret_cast<session_test::runtime_callback>(callback);
    if (event == static_cast<uint32_t>(reshade::addon_event::reshade_present)) present_callback=reinterpret_cast<session_test::runtime_callback>(callback);
}
extern "C" __declspec(dllexport) void ReShadeUnregisterEvent(uint32_t, void *) {}
int wmain(int argc, wchar_t **argv) {
    using namespace sky_reshade;
    if((argc==3 || argc==4) && std::wstring(argv[1])==L"--session-lifetime") {
        HMODULE addon=LoadLibraryW(argv[2]);
        if(!addon || !init_callback || !destroy_callback || !present_callback)return 10;
        struct trial {const wchar_t *path;int result=12;} trial{argv[2]};
        auto execute=[](void *arg)->DWORD {
            auto &value=*static_cast<struct trial *>(arg);
            value.result=session_test::run(value.path,init_callback,destroy_callback,present_callback);return value.result;
        };
        HANDLE thread=CreateThread(nullptr,argc==4?std::stoul(argv[3]):256*1024,execute,&trial,STACK_SIZE_PARAM_IS_A_RESERVATION,nullptr);
        if(!thread){FreeLibrary(addon);return 12;}
        WaitForSingleObject(thread,INFINITE);CloseHandle(thread);int result=trial.result;
        FreeLibrary(addon);return result;
    }
    if (argc==2 && std::wstring(argv[1])==L"--capture-checks") return capture_test::run();
    if(argc==2 && std::wstring(argv[1])==L"--preset-catalog") {
        for(size_t i=0;i<std::size(preset_names);++i) {
            std::cout<<std::filesystem::path(preset_names[i]).string()<<'|';bool comma=false;
            for(size_t j=0;j<std::size(style_effects);++j)if(style_masks[i]&(1u<<j)) {
                if(comma)std::cout<<',';comma=true;
                std::cout<<style_effects[j].technique<<'@'<<style_effects[j].file;
            }
            std::cout<<std::endl;
        }
        return 0;
    }
    if(argc==4 && std::wstring(argv[1])==L"--shader-kind") {
        std::ifstream input(argv[2],std::ios::binary);std::vector<char> bytes((std::istreambuf_iterator<char>(input)),std::istreambuf_iterator<char>());
        auto kind=capture_shader_kind(bytes.data(),bytes.size());std::cout<<kind<<std::endl;
        return kind==static_cast<uint32_t>(std::stoul(argv[3]))?0:9;
    }
    if (argc == 3 && std::wstring(argv[1]) == L"--silent-overlay") {
        fixture_gui.MemAlloc = [](size_t n) -> void * { return std::malloc(n); };
        fixture_gui.MemFree = [](void *p) { std::free(p); };
        fixture_gui.ConstructImDrawList = [](ImDrawList *, ImDrawListSharedData *) {};
        fixture_gui.DestructImDrawList = [](ImDrawList *) {};
        fixture_gui.Begin = [](const char *name, bool *, ImGuiWindowFlags flags) {
            if (!(flags & ImGuiWindowFlags_NoInputs) || !(flags & ImGuiWindowFlags_NoSavedSettings)) return false;
            active_list = std::string(name) == "Splash Window" ? notification_lists[0] : std::string(name) == "Message Window" ? notification_lists[1] : nullptr;
            ++begin_calls; return true;
        };
        fixture_gui.End = []() { ++end_calls; };
        fixture_gui.GetWindowDrawList = []() { return active_list; };
        imgui_function_table_instance() = &fixture_gui;
        ImDrawList splash(nullptr), message(nullptr), unrelated(nullptr);
        notification_lists[0] = &splash; notification_lists[1] = &message;
        for (auto list : { &splash, &message, &unrelated }) {
            list->CmdBuffer.resize(1); list->CmdBuffer[0] = ImDrawCmd();
            list->CmdBuffer[0].ElemCount = 6; list->CmdBuffer[0].IdxOffset = 7;
            list->VtxBuffer.resize(4); list->IdxBuffer.resize(6);
        }
        HMODULE addon = LoadLibraryW(argv[2]);
        if (!addon || !notification_callback) return 7;
        notification_callback(nullptr);
        bool ok = begin_calls == 2 && end_calls == 2 && splash.CmdBuffer[0].ElemCount == 0 && message.CmdBuffer[0].ElemCount == 0
            && unrelated.CmdBuffer[0].ElemCount == 6 && splash.CmdBuffer[0].IdxOffset == 7 && splash.VtxBuffer.Size == 4 && splash.IdxBuffer.Size == 6;
        // 重复帧仍可执行，数据结构和 Begin/End 配对保持有效。
        notification_callback(nullptr);
        ok = ok && begin_calls == 4 && end_calls == 4;
        FreeLibrary(addon);
        std::cout << (ok ? "silent-overlay-pass" : "silent-overlay-failed") << std::endl;
        return ok ? 0 : 8;
    }
    if (argc == 4 && std::wstring(argv[1]) == L"--load-addon") {
        supported_api = static_cast<uint32_t>(std::stoul(argv[3]));
        HMODULE addon = LoadLibraryW(argv[2]);
        if (!addon) { std::cout << "rejected|" << requested_api << '|' << registered_events << std::endl; return requested_api > supported_api ? 0 : 5; }
        FreeLibrary(addon);
        std::cout << "loaded|" << requested_api << '|' << registered_events << '|' << unregisters << std::endl;
        return requested_api == 20 && registered_events == 24 && unregisters == 1 ? 0 : 6;
    }
    if (argc != 3) return 2;
    uint32_t pid = static_cast<uint32_t>(std::stoul(argv[1]));
    int64_t created = std::stoll(argv[2]);
    wchar_t name[160]{}; swprintf_s(name, L"Local\\SkyCamera.ReShade.v2.%lu.%016llX", static_cast<unsigned long>(pid), static_cast<unsigned long long>(created));
    HANDLE mutex = CreateMutexW(nullptr, FALSE, (std::wstring(name) + L".Lock").c_str());
    HANDLE map = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(packet), name);
    if (!mutex || !map) return 3;
    auto p = static_cast<packet *>(MapViewOfFile(map, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(packet)));
    if (!p) return 4;
    WaitForSingleObject(mutex, INFINITE);
    *p = {}; p->magic = magic; p->version = version; p->size = sizeof(packet); p->process_id = pid; p->created_file_time = created;
    p->addon_heartbeat = GetTickCount64(); ReleaseMutex(mutex);
    std::cout << "ready" << std::endl;
    std::string line;
    while (std::getline(std::cin, line) && line != "stop") {
        WaitForSingleObject(mutex, INFINITE);
        p->addon_heartbeat = GetTickCount64(); p->applied_sequence = p->sequence; p->state = status::applied;
        p->actual_enabled = p->enabled;
        std::cout << p->sequence << '|' << p->preset_index << '|' << p->parameter_id << '|' << p->sharpen << '|' << p->film_grain << '|' << p->controller_token << std::endl;
        ReleaseMutex(mutex);
    }
    UnmapViewOfFile(p); CloseHandle(map); CloseHandle(mutex); return 0;
}

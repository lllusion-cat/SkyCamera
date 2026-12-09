// 渲染控制只使用 ReShade 官方 API；拍摄状态由独立只读身份桥校验。
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <Windows.h>
#include <imgui.h>
#include <reshade.hpp>
#include <filesystem>
#include <string>
#include <array>
#include <cmath>
#include <algorithm>
#include <atomic>
#include "ReShadeProtocol.h"
#include "ReShadeRuntimeState.h"
#include "ReShadePresetCatalog.h"
#include "ReShadeCaptureRenderer.h"
#include "../CameraReShadeCaptureNative.h"
// 必须针对已发布的运行库构建，开发分支 API 不能作为可部署依赖。
static_assert(RESHADE_API_VERSION == 20, "Build against the ReShade v6.8.0 release SDK (API 20).");

extern "C" __declspec(dllexport) const char *NAME = "SkyCamera ReShade Controller";
extern "C" __declspec(dllexport) const char *DESCRIPTION = "External WPF controls through versioned local shared memory; no in-game overlay.";

namespace {
using namespace sky_reshade;
using runtime = reshade::api::effect_runtime;
HMODULE module_handle;
std::atomic<runtime *> primary{nullptr};
HANDLE mapping = nullptr, ipc_mutex = nullptr;
packet *shared = nullptr;
SRWLOCK callback_lock = SRWLOCK_INIT;
uint32_t applied = 0;
uint64_t owner = 0;
std::atomic<bool> dirty{true};
bool controlled = false, initial_effects = false;
int64_t expected_created = 0;
std::string initial_preset;
runtime_snapshot initial_state;
capture_renderer capture;
packet current_packet{};
int current_preset = -1;
std::array<reshade::api::effect_uniform_variable, 5> uniforms{};
std::vector<reshade::api::effect_technique> techniques;
constexpr const char *effect_names[] = { "LumaSharpen.fx", "Tonemap.fx", "qUINT_bloom.fx", "Curves.fx", "FilmGrain.fx" };
constexpr const char *uniform_names[] = { "sharp_strength", "Saturation", "BLOOM_INTENSITY", "Contrast", "Intensity" };
constexpr const char *technique_names[] = { "LumaSharpen", "Tonemap", "Bloom", "Curves", "FilmGrain" };

struct local_guard {
    bool held = TryAcquireSRWLockExclusive(&callback_lock) != FALSE;
    ~local_guard() { if (held) ReleaseSRWLockExclusive(&callback_lock); }
};
struct ipc_guard {
    bool held;
    ipc_guard() { DWORD r = ipc_mutex ? WaitForSingleObject(ipc_mutex, 0) : WAIT_FAILED; held = r == WAIT_OBJECT_0 || r == WAIT_ABANDONED; }
    ~ipc_guard() { if (held) ReleaseMutex(ipc_mutex); }
};

void close_mapping() {
    if (shared) { UnmapViewOfFile(shared); shared = nullptr; }
    if (mapping) { CloseHandle(mapping); mapping = nullptr; }
    if (ipc_mutex) { CloseHandle(ipc_mutex); ipc_mutex = nullptr; }
}
bool managed_preset(runtime *r) {
    // 只识别此 Add-on 同目录的三个完整预设路径，不能因同名误关第三方效果。
    // 路径缓冲放在堆上，不能给游戏的渲染线程额外增加 32 KiB 栈占用。
    std::string current(32768, '\0'); size_t current_size=current.size();
    r->get_current_preset_path(current.data(), &current_size);
    if (!current[0]) return false;
    std::wstring addon(32768, L'\0'), game(32768, L'\0');
    auto a = GetModuleFileNameW(module_handle, addon.data(), static_cast<DWORD>(addon.size()));
    auto g = GetModuleFileNameW(nullptr, game.data(), static_cast<DWORD>(game.size()));
    if (!a || a >= addon.size() || !g || g >= game.size()) return false;
    addon.resize(a); game.resize(g);
    auto candidate = std::filesystem::u8path(current.c_str());
    if (candidate.is_relative()) candidate = std::filesystem::path(game).parent_path() / candidate;
    candidate = candidate.lexically_normal();
    auto directory = std::filesystem::path(addon).parent_path() / L"SkyCamera" / L"Presets";
    for (auto name : preset_names) {
        auto expected = (directory / name).lexically_normal();
        if (_wcsicmp(candidate.c_str(), expected.c_str()) == 0) return true;
    }
    return false;
}
void disable_uncontrolled_preset(runtime *r) {
    if (!controlled && r->get_effects_state() && managed_preset(r)) r->set_effects_state(false);
}
void restore(runtime *r) {
    if (!controlled) return;
    controlled = false; owner = 0; current_preset = -1; applied = 0; dirty = true;
    if (!initial_preset.empty()) r->set_current_preset_path(initial_preset.c_str());
    initial_state.restore(r);
    r->set_effects_state(initial_effects);
}
void init(runtime *r) {
    local_guard lock;
    if (!lock.held || primary || r->get_device()->get_api() != reshade::api::device_api::vulkan) return;
    FILETIME created{}, exited{}, kernel{}, user{};
    if (!GetProcessTimes(GetCurrentProcess(), &created, &exited, &kernel, &user)) return;
    ULARGE_INTEGER time{}; time.LowPart = created.dwLowDateTime; time.HighPart = created.dwHighDateTime;
    expected_created = static_cast<int64_t>(time.QuadPart);
    wchar_t name[160]{};
    swprintf_s(name, L"Local\\SkyCamera.ReShade.v2.%lu.%016llX", GetCurrentProcessId(), time.QuadPart);
    std::wstring mutex_name = std::wstring(name) + L".Lock";
    ipc_mutex = CreateMutexW(nullptr, FALSE, mutex_name.c_str());
    mapping = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, sizeof(packet), name);
    if (!mapping || !ipc_mutex) { close_mapping(); return; }
    shared = static_cast<packet *>(MapViewOfFile(mapping, FILE_MAP_ALL_ACCESS, 0, 0, sizeof(packet)));
    if (!shared) { close_mapping(); return; }
    ipc_guard ipc;
    if (!ipc.held) { close_mapping(); return; }
    *shared = {};
    shared->magic = magic; shared->version = version; shared->size = sizeof(packet);
    shared->process_id = GetCurrentProcessId(); shared->created_file_time = static_cast<int64_t>(time.QuadPart);
    shared->api_version = RESHADE_API_VERSION; shared->addon_heartbeat = GetTickCount64();
    shared->capabilities = 3; // bit0 拍摄联动；bit1 七预设与可变长度效果链。
    primary = r;
    reshade::log::message(reshade::log::level::info,"SkyCamera: Vulkan runtime bound; foreign API capture callbacks are ignored.");
    // ReShade 会保存最后预设；重启后也必须等 WPF 明确启用，不能自动重放滤镜。
    disable_uncontrolled_preset(r);
    // 热键置空并拦截打开事件，无须 Home、F12 或游戏内菜单。
    constexpr char no_key[] = "0\0" "0\0" "0\0" "0";
    for (const char *key : { "KeyOverlay", "KeyEffects", "KeyScreenshot" })
        reshade::set_config_value(r, "INPUT", key, no_key, sizeof(no_key));
    // 全局教程进度优先于 runtime 配置，两处都完成以兼容多 runtime。
    reshade::set_config_value(nullptr, "OVERLAY", "TutorialProgress", 4);
    reshade::set_config_value(r, "OVERLAY", "TutorialProgress", 4);
    reshade::set_config_value(r, "OVERLAY", "ShowPresetTransitionMessage", false);
    reshade::set_config_value(r, "GENERAL", "PerformanceMode", false);
    reshade::set_config_value(r, "GENERAL", "LoadOnlyEnabledEffects", false);
    r->open_overlay(false, reshade::api::input_source::none);
}
void destroy(runtime *r) {
    // 销毁事件必须完成清理；仅逐帧回调使用 TryLock 跳帧策略。
    AcquireSRWLockExclusive(&callback_lock);
    if (r != primary) { ReleaseSRWLockExclusive(&callback_lock); return; }
    reshade::log::message(reshade::log::level::info,"SkyCamera: Vulkan runtime cleanup started.");
    capture.release(r); current_packet={};
    close_mapping(); primary = nullptr; controlled = false; owner = 0; current_preset = -1; applied = 0; dirty = true;
    uniforms = {}; techniques = {};
    initial_state.uniforms.clear(); initial_state.techniques.clear();
    reshade::log::message(reshade::log::level::info,"SkyCamera: Vulkan runtime cleanup completed.");
    ReleaseSRWLockExclusive(&callback_lock);
}
void reload(runtime *r) {
    // 此回调可能从 set_current_preset_path 同步触发，不能再次获取 callback_lock。
    if (r == primary) { dirty = true; capture.reloaded(); }
}
bool overlay(runtime *, bool open, reshade::api::input_source) { return open; }

void silent_notifications(runtime *) {
    // 6.8.0 会先生成内置窗口，再调用官方 reshade_overlay 事件，最后才提交 ImGui。
    // 仅取消这两个通知窗口的绘制命令，不裁剪游戏画面，不修改 ReShade DLL/私有内存。
    // 保留顶点、索引和偏移，避免破坏同帧其他窗口的绘制数据。
    constexpr auto flags = ImGuiWindowFlags_NoDecoration | ImGuiWindowFlags_NoNav | ImGuiWindowFlags_NoMove
        | ImGuiWindowFlags_NoInputs | ImGuiWindowFlags_NoSavedSettings | ImGuiWindowFlags_NoDocking
        | ImGuiWindowFlags_NoFocusOnAppearing | ImGuiWindowFlags_NoBringToFrontOnFocus | ImGuiWindowFlags_NoBackground;
    for (const char *name : { "Splash Window", "Message Window" }) {
        ImGui::Begin(name, nullptr, flags);
        for (ImDrawCmd &cmd : ImGui::GetWindowDrawList()->CmdBuffer)
            if (cmd.UserCallback == nullptr) cmd.ElemCount = 0;
        ImGui::End();
    }
}

bool valid(const packet &p) {
    const float values[] = { p.sharpen, p.saturation, p.bloom, p.contrast, p.film_grain };
    for (float v : values) if (!std::isfinite(v)) return false;
    return p.preset_index >= 0 && p.preset_index < std::size(preset_names) && p.enabled <= 1 && static_cast<uint32_t>(p.command_type) <= 4
        && p.sharpen >= 0 && p.sharpen <= 2 && p.saturation >= -1 && p.saturation <= 1
        && p.bloom >= 0 && p.bloom <= 1 && p.contrast >= -.5f && p.contrast <= .5f && p.film_grain >= 0 && p.film_grain <= .1f && p.capture_policy <= 1;
}
uint32_t bind(runtime *r) {
    uint32_t missing = 0;
    for (size_t i = 0; i < uniforms.size(); ++i) {
        uniforms[i] = {};
        // 限定效果文件名和变量名，避免修改其他效果的同名 uniform。
        r->enumerate_uniform_variables(effect_names[i], [i](runtime *rt, reshade::api::effect_uniform_variable v) {
            char name[256]{}; rt->get_uniform_variable_name(v, name);
            if (strcmp(name, uniform_names[i]) == 0) uniforms[i] = v;
        });
        if (!uniforms[i].handle) missing |= 1u << i;
    }
    techniques.clear();
    // 只绑定当前风格的技术，保持与 INI 一致的顺序；照片和录像使用同一条链。
    auto mask=style_masks[current_preset];
    for(size_t i=0;i<std::size(style_effects);++i) if(mask&(1u<<i)) {
        reshade::api::effect_technique found{};
        r->enumerate_techniques(style_effects[i].file,[&](runtime *rt,auto t) {
            char name[256]{};rt->get_technique_name(t,name);
            if(strcmp(name,style_effects[i].technique)==0)found=t;
        });
        if(found.handle)techniques.push_back(found);else missing|=1u<<(5+i);
    }
    return missing;
}
bool choose_preset(runtime *r, int index) {
    std::wstring path(32768, L'\0');
    DWORD n = GetModuleFileNameW(module_handle, path.data(), static_cast<DWORD>(path.size()));
    if (!n || n >= path.size()) return false;
    path.resize(n);
    auto preset = std::filesystem::path(path).parent_path() / L"SkyCamera" / L"Presets" / preset_names[index];
    std::error_code error;
    if (!std::filesystem::is_regular_file(preset, error)) return false;
    auto utf8 = preset.u8string();
    r->set_current_preset_path(reinterpret_cast<const char *>(utf8.c_str()));
    current_preset = index; dirty = true;
    return true;
}
void update(runtime *r) noexcept {
    try {
        local_guard lock;
        if (!lock.held || r != primary || !shared) return;
        packet p{};
        {
            ipc_guard ipc;
            if (!ipc.held) return; // 渲染线程绝不等待外部写入。
            shared->addon_heartbeat = GetTickCount64();
            p = *shared;
        }
        if (p.magic != magic || p.version != version || p.size != sizeof(packet) || p.process_id != GetCurrentProcessId() || p.created_file_time != expected_created) return;
        uint64_t now = GetTickCount64();
        current_packet=p;
        auto capture_state=sky_capture::inspect(p,now);
        bool alive = p.controller_token && p.controller_heartbeat && now >= p.controller_heartbeat && now - p.controller_heartbeat < 3000;
        status result = status::waiting;
        uint32_t missing = 0;
        if (!alive || p.command_type == command::release) {
            restore(r); disable_uncontrolled_preset(r); result = status::released;
        } else if (p.command_type == command::none) {
            disable_uncontrolled_preset(r);
            result = status::waiting;
        } else if (!valid(p)) {
            restore(r); disable_uncontrolled_preset(r); result = status::invalid_parameters;
        } else {
            if (!controlled) {
                char original[32768]{}; r->get_current_preset_path(original);
                initial_preset = original; initial_effects = r->get_effects_state() && !managed_preset(r);
                initial_state.capture(r);
                controlled = true; owner = p.controller_token; dirty = true;
            }
            if (owner != p.controller_token) { restore(r); return; }
            if (current_preset != p.preset_index && !choose_preset(r, p.preset_index)) result = status::missing_preset;
            else if (dirty || p.sequence != applied) {
                missing = bind(r);
                if (missing) {
                    result = status::missing_effects;
                    r->set_effects_state(false); // 缺少依赖时不声称已启用，也不留下半套强烈效果。
                    dirty = true;
                } else {
                    const float values[] = { p.sharpen, p.saturation, p.bloom, p.contrast, p.film_grain };
                    auto order=techniques;
                    r->enumerate_techniques(nullptr, [&order](runtime *rt, reshade::api::effect_technique t) {
                        bool selected = std::any_of(techniques.begin(), techniques.end(), [t](auto v) { return v.handle == t.handle; });
                        rt->set_technique_state(t, selected);
                        if(!selected)order.push_back(t);
                    });
                    r->reorder_techniques(order.size(),order.data());
                    for (size_t i = 0; i < uniforms.size(); ++i) r->set_uniform_value_float(uniforms[i], &values[i], 1);
                    applied = p.sequence; dirty = false; result = status::applied;
                }
            } else result = status::applied;
            if (result==status::applied) {
                // 不修改用户 Enabled；状态每帧重新读取，退出取景自动恢复。
                r->set_effects_state(sky_capture::should_enable(p,capture_state));
            }
        }
        {
            ipc_guard ipc;
            if (!ipc.held) return;
            shared->addon_heartbeat = now;
            // 只写反馈字段，不能覆盖 WPF 在渲染期间发来的新命令。
            shared->applied_sequence = result == status::applied || result == status::released ? p.sequence : 0;
            shared->state = result; shared->missing_mask = missing;
            shared->actual_enabled = r->get_effects_state() ? 1 : 0;
            shared->capture_state=static_cast<uint32_t>(capture_state); shared->capture_error=capture.error;
            shared->photo_frames=capture.photos; shared->video_frames=capture.videos;
            if (result == status::released && shared->controller_token == p.controller_token) shared->controller_token = 0;
        }
    } catch (...) { reshade::log::message(reshade::log::level::error, "SkyCamera: add-on update failed; check deployment and ReShade API compatibility."); }
}
void begin(runtime *r, reshade::api::command_list *, reshade::api::resource_view, reshade::api::resource_view) { update(r); }
void technique_rendered(runtime *,reshade::api::effect_technique,reshade::api::command_list *,reshade::api::resource_view,reshade::api::resource_view) { capture.technique_executed(); }
// 全部效果关闭时 begin_effects 可能不触发，present 继续接收重新启用及心跳。
void present(runtime *r) { update(r); }
void before_present(reshade::api::command_queue *queue,reshade::api::swapchain *,const reshade::api::rect *,const reshade::api::rect *,uint32_t,const reshade::api::rect *) {
    local_guard lock; auto r=primary.load(); if(!lock.held || !r || r->get_command_queue()!=queue || !controlled || dirty)return;
    const auto &p=current_packet; auto now=GetTickCount64();
    if(p.enabled&&p.capture_policy&&p.controller_heartbeat&&now>=p.controller_heartbeat&&now-p.controller_heartbeat<3000
        &&sky_capture::inspect(p,now)!=sky_capture::state::unavailable)capture.warm(r,techniques);
}

void init_pipeline(reshade::api::device *d,reshade::api::pipeline_layout,uint32_t n,const reshade::api::pipeline_subobject *s,reshade::api::pipeline p) { capture.pipeline(d,n,s,p); }
void destroy_pipeline(reshade::api::device *d,reshade::api::pipeline p) { capture.remove_pipeline(d,p); }
void destroy_device(reshade::api::device *d) { capture.remove_device(d); }
void destroy_resource(reshade::api::device *d,reshade::api::resource image) { capture.remove_resource(d,image); }
bool prepare_photo_resource(reshade::api::device *d,reshade::api::resource_desc &desc,reshade::api::subresource_data *,reshade::api::resource_usage) { return capture_renderer::prepare_photo_resource(d,desc); }
bool start_pass(reshade::api::command_list *cmd,uint32_t n,const reshade::api::render_pass_render_target_desc *rts,const reshade::api::render_pass_depth_stencil_desc *ds,reshade::api::render_pass_flags flags) { capture.start_pass(cmd,n,rts,!ds&&flags==reshade::api::render_pass_flags::none); return false; }
bool finish_pass(reshade::api::command_list *cmd) {
    auto image=capture.finish_pass(cmd);if(!image.handle)return false;
    local_guard lock;auto r=primary.load();if(!lock.held || !r || r->get_device()!=cmd->get_device() || !controlled || dirty)return false;
    const auto &p=current_packet;auto now=GetTickCount64();
    if(!p.enabled || !p.capture_policy || p.sequence!=applied || !p.controller_token || !p.controller_heartbeat
        || now<p.controller_heartbeat || now-p.controller_heartbeat>=3000)return false;
    auto desc=cmd->get_device()->get_resource_desc(image);
    const auto required=reshade::api::resource_usage::copy_source|reshade::api::resource_usage::copy_dest;
    if((desc.usage&required)!=required || !sky_capture::mapped_photo_target(p,image.handle,desc.texture.width,desc.texture.height,now))return false;
    // 回调在 Vulkan 原生命令之前。先通过官方 API 真正结束 pass（执行其隐式 GENERAL 转换），
    // 再处理照片；一旦结束就必须返回 true，禁止原生再结束一次。录像仍使用原复制路径。
    return capture.finish_mapped_photo(r,cmd,image,techniques,applied,true);
}
void bind_pipeline(reshade::api::command_list *cmd,reshade::api::pipeline_stage stages,reshade::api::pipeline p) { capture.bind(cmd,stages,p); }
bool draw(reshade::api::command_list *cmd,uint32_t,uint32_t,uint32_t,uint32_t) { capture.draw(cmd);return false; }
bool draw_indexed(reshade::api::command_list *cmd,uint32_t,uint32_t,uint32_t,int32_t,uint32_t) { capture.draw(cmd);return false; }
void reset_list(reshade::api::command_list *cmd) { capture.reset(cmd); }
void barriers(reshade::api::command_list *cmd,uint32_t count,const reshade::api::resource *resources,const reshade::api::resource_usage *before,const reshade::api::resource_usage *after) {
    if(!capture_renderer::command_device(cmd) || (count && (!resources || !before || !after)))return;
    local_guard lock;auto r=primary.load();if(!lock.held || !r || r->get_device()!=cmd->get_device() || !controlled || dirty)return;
    const auto &p=current_packet;auto now=GetTickCount64();
    if(!p.enabled || !p.capture_policy || p.sequence!=applied || !p.controller_token || !p.controller_heartbeat
        || now<p.controller_heartbeat || now-p.controller_heartbeat>=3000 || sky_capture::inspect(p,now)!=sky_capture::state::viewfinder)return;
    try {
        for(uint32_t i=0;i<count;++i)capture.filter_host_read(r,cmd,resources[i],before[i],after[i],techniques,applied);
    } catch(...) {
        capture.error=2;
        reshade::log::message(reshade::log::level::error,"SkyCamera: native photo host-read filtering failed; original image retained when effects were not ready.");
    }
}

reshade::api::resource filtered(reshade::api::command_list *cmd,reshade::api::resource source,uint32_t subresource) {
    if(!capture_renderer::command_device(cmd))return {};
    auto r=primary.load(); if(!r || r->get_device()!=cmd->get_device() || !controlled || dirty) return {};
    const auto &p=current_packet; auto now=GetTickCount64();
    if (!p.enabled || !p.capture_policy || p.sequence!=applied || !p.controller_token || !p.controller_heartbeat
        || now<p.controller_heartbeat || now-p.controller_heartbeat>=3000) return {};
    auto state=sky_capture::inspect(p,now);
    if (state!=sky_capture::state::viewfinder && state!=sky_capture::state::recording) return {};
    return capture.filter(r,cmd,source,subresource,techniques,applied,state==sky_capture::state::recording);
}
bool copy_to_buffer(reshade::api::command_list *cmd,reshade::api::resource source,uint32_t subresource,const reshade::api::subresource_box *box,reshade::api::resource dest,uint64_t offset,uint32_t row,uint32_t height) {
    local_guard lock; if(!lock.held)return false;
    auto image=filtered(cmd,source,subresource); if(!image.handle)return false;
    cmd->copy_texture_to_buffer(image,subresource,box,dest,offset,row,height); return true;
}
bool copy_to_texture(reshade::api::command_list *cmd,reshade::api::resource source,uint32_t subresource,const reshade::api::subresource_box *box,reshade::api::resource dest,uint32_t dest_subresource,const reshade::api::subresource_box *dest_box,reshade::api::filter_mode filter) {
    local_guard lock; if(!lock.held)return false;
    auto image=filtered(cmd,source,subresource); if(!image.handle)return false;
    cmd->copy_texture_region(image,subresource,box,dest,dest_subresource,dest_box,filter); return true;
}
}

BOOL APIENTRY DllMain(HMODULE module, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        module_handle = module; DisableThreadLibraryCalls(module);
        if (!reshade::register_addon(module)) return FALSE;
        reshade::register_event<reshade::addon_event::init_effect_runtime>(init);
        reshade::register_event<reshade::addon_event::destroy_effect_runtime>(destroy);
        reshade::register_event<reshade::addon_event::reshade_reloaded_effects>(reload);
        reshade::register_event<reshade::addon_event::reshade_begin_effects>(begin);
        reshade::register_event<reshade::addon_event::reshade_present>(present);
        reshade::register_event<reshade::addon_event::reshade_open_overlay>(overlay);
        reshade::register_event<reshade::addon_event::reshade_overlay>(silent_notifications);
        reshade::register_event<reshade::addon_event::init_pipeline>(init_pipeline);
        reshade::register_event<reshade::addon_event::destroy_pipeline>(destroy_pipeline);
        reshade::register_event<reshade::addon_event::destroy_device>(destroy_device);
        reshade::register_event<reshade::addon_event::begin_render_pass>(start_pass);
        reshade::register_event<reshade::addon_event::end_render_pass>(finish_pass);
        reshade::register_event<reshade::addon_event::bind_pipeline>(bind_pipeline);
        reshade::register_event<reshade::addon_event::draw>(draw);
        reshade::register_event<reshade::addon_event::draw_indexed>(draw_indexed);
        reshade::register_event<reshade::addon_event::reset_command_list>(reset_list);
        reshade::register_event<reshade::addon_event::destroy_command_list>(reset_list);
        reshade::register_event<reshade::addon_event::copy_texture_to_buffer>(copy_to_buffer);
        reshade::register_event<reshade::addon_event::copy_texture_region>(copy_to_texture);
        reshade::register_event<reshade::addon_event::present>(before_present);
        reshade::register_event<reshade::addon_event::reshade_render_technique>(technique_rendered);
        reshade::register_event<reshade::addon_event::destroy_resource>(destroy_resource);
        reshade::register_event<reshade::addon_event::barrier>(barriers);
        reshade::register_event<reshade::addon_event::create_resource>(prepare_photo_resource);
    } else if (reason == DLL_PROCESS_DETACH) { reshade::unregister_addon(module); close_mapping(); }
    return TRUE;
}

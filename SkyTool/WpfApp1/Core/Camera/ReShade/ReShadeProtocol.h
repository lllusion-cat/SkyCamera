#pragma once
#include <cstdint>
#include <cstddef>
namespace sky_reshade {
constexpr uint32_t magic = 0x53435253, version = 2;
enum class command : uint32_t { none, preset, parameter, enable, release };
enum class status : uint32_t { waiting, applied, missing_effects, released, invalid_parameters, missing_preset };
#pragma pack(push, 8)
struct packet {
    uint32_t magic, version, size, process_id;
    int64_t created_file_time;
    command command_type;
    uint32_t sequence;
    int32_t preset_index, parameter_id;
    float parameter_value;
    uint32_t enabled;
    float sharpen, saturation, bloom, contrast, film_grain;
    uint32_t capture_policy;
    uint64_t controller_heartbeat, addon_heartbeat;
    uint32_t applied_sequence;
    status state;
    uint64_t controller_token;
    uint32_t missing_mask, api_version, actual_enabled, capabilities;
    uint64_t photo_frames, video_frames;
    uint64_t capture_module, capture_context, capture_player, capture_renderer, capture_heartbeat;
    uint32_t capture_state, capture_error;
    uint64_t reserved3;
};
#pragma pack(pop)
static_assert(sizeof(packet) == 192);
static_assert(offsetof(packet, created_file_time) == 16);
static_assert(offsetof(packet, controller_heartbeat) == 72);
static_assert(offsetof(packet, controller_token) == 96);
static_assert(offsetof(packet, capture_module) == 136);
static_assert(offsetof(packet, capture_state) == 176);
}

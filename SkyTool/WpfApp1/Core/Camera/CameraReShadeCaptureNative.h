#pragma once
#include <Windows.h>
#include <cstdint>

// 与 CameraReShadeCaptureSource 配套。仅在外部接口/身份校验后的短租约内读取，
// 每个渲染回调再次核对本地角色、相机、渲染器；从不写入游戏对象。
namespace sky_capture {
enum class state : uint32_t { unavailable, world, viewfinder, recording };
template<class Packet> bool should_enable(const Packet &p,state value) {
    return p.enabled && value!=state::unavailable && (p.capture_policy || value==state::world);
}
template<class T> T read(uint64_t p, uint64_t offset = 0) { return *reinterpret_cast<const T *>(p + offset); }
template<class Packet> state inspect(const Packet &p, uint64_t now) noexcept {
    if (!p.capture_module || !p.capture_context || !p.capture_player || !p.capture_renderer
        || !p.capture_heartbeat || now < p.capture_heartbeat || now - p.capture_heartbeat > 1500) return state::unavailable;
    __try {
        auto m = p.capture_module, c = p.capture_context, a = p.capture_player, r = p.capture_renderer;
        if (read<uint64_t>(m,0x4728460) != c || read<uint64_t>(c) != m+0x2437900
            || read<uint64_t>(c,0x330)+0x30 != a || read<uint64_t>(a) != m+0x2495CC0
            || read<uint8_t>(a,0xB930) != 1 || read<uint64_t>(c,0x1C0) != r) return state::unavailable;
        auto backend=read<uint64_t>(r,0x1840);
        if (!backend || read<uint64_t>(backend) != m+0x24D6560 || read<uint64_t>(m,0x4868340)!=backend) return state::unavailable;
        auto platform=read<uint64_t>(c,0x78);
        if (!platform) return state::unavailable;
        auto type=read<uint64_t>(platform);
        if (!type || read<uint64_t>(type,0x228)!=m+0x1FE4F00 || read<uint64_t>(type,0x2D0)!=m+0x1FE5AA0) return state::unavailable;
        auto recording=read<uint8_t>(platform,0x2F18);
        if (recording>1) return state::unavailable;
        // 原生录像也能通过场景右下角快捷入口启动，录像期间活动照片相机可为零。
        // 平台录像标志属于已验证的当前进程 / 场景，不能以照片相机是否存在为前提。
        // 先核对角色、渲染器和平台身份，再判断录像；从不调用会更新游戏状态的虚函数。
        if (recording) return state::recording;
        auto manager=read<uint64_t>(c,0x878);
        if (!manager) return state::unavailable;
        auto camera=read<uint64_t>(manager,0x70);
        if (!camera || read<uint8_t>(camera,0x64)!=1 || read<uint64_t>(camera,0x48)!=a) return state::world;
        auto mode=read<uint8_t>(camera,0x38);
        if (mode<1 || mode>4) return state::world;
        return state::viewfinder;
    } __except(EXCEPTION_EXECUTE_HANDLER) { return state::unavailable; }
}
// 当前版本的原生 VkAttachmentDescription.finalLayout 来自纹理表 +0x40。
// 原生照片直接映射该图像；用同一条只读身份链确认，不按分辨率或未知 Vulkan 堆猜测。
template<class Packet> bool mapped_photo_target(const Packet &p,uint64_t image,uint32_t width,uint32_t height,uint64_t now) noexcept {
    if(!image || width<8 || height<8 || inspect(p,now)!=state::viewfinder)return false;
    __try {
        auto backend=read<uint64_t>(p.capture_renderer,0x1840);
        auto count=read<uint32_t>(backend,0x1020);
        auto table=read<uint64_t>(backend,0x1028),bits=read<uint64_t>(backend,0x1030);
        if(!table || !bits || !count || count>65536)return false;
        for(uint32_t i=0;i<count;++i) {
            if(!(read<uint32_t>(bits,(i/32)*4)&(uint32_t(1)<<(i%32))))continue;
            auto entry=table+uint64_t(i)*0xB8;
            if(read<uint64_t>(entry,8)!=image)continue;
            return read<uint32_t>(entry,0x64)==width && read<uint32_t>(entry,0x68)==height
                && read<uint32_t>(entry,0x6C)==1 && read<uint32_t>(entry,0x7C)==1
                && (read<uint8_t>(entry,0xB2)&1) && read<uint32_t>(entry,0x40)==1;
        }
        return false;
    } __except(EXCEPTION_EXECUTE_HANDLER) { return false; }
}
}

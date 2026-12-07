#pragma once
#include "ReShadeApiStubs.h"
#include <filesystem>
#include <cstring>
#include <stdexcept>

// 实际加载生产 DLL 的官方回调，替身只提供 ReShade 运行时与共享内存。
namespace session_test {
using runtime_callback=void(*)(reshade::api::effect_runtime *);
inline int run(const wchar_t *addon_path,runtime_callback init,runtime_callback destroy,runtime_callback present) {
    using namespace sky_reshade;
    struct device_stub:capture_test::stub_device {
        reshade::api::device_api get_api()const override{return reshade::api::device_api::vulkan;}
    } device;
    struct runtime_stub:capture_test::stub_effect_runtime {
        reshade::api::device *device;std::string preset;bool enabled=true;
        explicit runtime_stub(reshade::api::device *d):device(d){}
        reshade::api::device *get_device()override{return device;}
        bool get_effects_state()const override{return enabled;}
        void set_effects_state(bool value)override{enabled=value;}
        void get_current_preset_path(char *path,size_t *size)const override {
            if(path && size && *size){strncpy_s(path,*size,preset.c_str(),_TRUNCATE);}
            if(size)*size=preset.size()+1;
        }
        void set_current_preset_path(const char *path)override{preset=path;}
    } r(&device);
    int checks=0;
    auto check=[&](bool value,const char *message){if(!value)throw std::runtime_error(message);++checks;};
    auto utf8=[](const std::filesystem::path &p){auto s=p.u8string();return std::string(reinterpret_cast<const char *>(s.c_str()));};
    auto root=std::filesystem::absolute(addon_path).parent_path();
    auto owned=root/L"SkyCamera"/L"Presets"/L"Dream.ini";
    FILETIME created{},exit{},kernel{},user{};GetProcessTimes(GetCurrentProcess(),&created,&exit,&kernel,&user);
    ULARGE_INTEGER time{};time.LowPart=created.dwLowDateTime;time.HighPart=created.dwHighDateTime;
    wchar_t name[160]{};swprintf_s(name,L"Local\\SkyCamera.ReShade.v2.%lu.%016llX",GetCurrentProcessId(),time.QuadPart);
    auto trial=[&](const std::string &path,bool expected_restore) {
        r.preset=path;r.enabled=true;init(&r);
        HANDLE map=OpenFileMappingW(FILE_MAP_ALL_ACCESS,FALSE,name);
        check(map!=nullptr,"production init publishes mapping");
        auto p=static_cast<packet *>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(packet)));
        if(!p){CloseHandle(map);throw std::runtime_error("mapping view missing");}
        try {
            check(r.enabled==expected_restore,"startup only disables own exact preset");
            present(&r);check(r.enabled==expected_restore,"no controller keeps managed preset off");
            p->command_type=command::none;p->controller_token=100;p->controller_heartbeat=GetTickCount64();
            r.enabled=true;present(&r);check(r.enabled==expected_restore,"connected default none never auto-enables managed preset");
            p->command_type=command::enable;p->enabled=0;p->sequence++;
            present(&r); // 真正进入生产接管与快照路径；空效果替身走缺少依赖分支。
            r.enabled=true;p->command_type=command::release;p->controller_heartbeat=0;
            present(&r);
            check(r.enabled==expected_restore && r.preset==path && p->controller_token==0 && p->state==status::released,
                "release turns owned preset off and restores independent preset state");
            p->controller_token=101;p->controller_heartbeat=GetTickCount64();p->command_type=command::enable;p->sequence++;
            present(&r);r.enabled=true;p->controller_heartbeat=GetTickCount64()-4000;
            present(&r);check(r.enabled==expected_restore && p->controller_token==0,"heartbeat expiry cannot revive own saved filter");
        } catch(...) {UnmapViewOfFile(p);CloseHandle(map);destroy(&r);throw;}
        UnmapViewOfFile(p);CloseHandle(map);destroy(&r);
    };
    try {
        trial(utf8(owned),false);
        trial(utf8(root/L"SkyCamera"/L"Presets"/L"Clear.ini"),false);
        trial(utf8(root/L"SkyCamera"/L"Presets"/L"Cinema.ini"),false);
        trial(utf8(root/L"another-provider"/L"Dream.ini"),true);
        trial(utf8(root/L"Feeder.ini"),true);
        // 游戏进程重新初始化、相对路径与大小写均不能绕过自有预设默认关闭。
        std::wstring exe(32768,L'\0');auto length=GetModuleFileNameW(nullptr,exe.data(),static_cast<DWORD>(exe.size()));exe.resize(length);
        trial(utf8(owned.lexically_relative(std::filesystem::path(exe).parent_path())),false);
        std::cout<<"session-lifetime|"<<checks<<std::endl;return 0;
    }catch(const std::exception &e){std::cerr<<e.what()<<std::endl;return 11;}
}
}

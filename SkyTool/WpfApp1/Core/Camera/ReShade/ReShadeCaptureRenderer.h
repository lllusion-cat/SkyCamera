#pragma once
#include <bcrypt.h>
#include <unordered_map>
#include <vector>
#include <mutex>
#include <cstring>
#include <array>
#include <string>
#include <algorithm>
#pragma comment(lib, "bcrypt.lib")

namespace sky_reshade {
// 仅识别已校验的原生拍摄片元程序，不根据分辨率猜测截图，不处理任意读回纹理。
inline uint32_t capture_shader_kind(const void *code, size_t bytes) {
    if (!code || bytes < 20 || bytes > 1024*1024 || bytes%4) return 0;
    auto words=static_cast<const uint32_t *>(code);
    if (words[0]!=0x07230203) return 0;
    std::string hash;
    for (size_t i=5;i<bytes/4;) {
        uint32_t n=words[i]>>16, op=words[i]&65535;
        if (!n || n>bytes/4-i) return 0;
        if (op==330 && n>1) {
            const char *s=reinterpret_cast<const char *>(words+i+1);
            constexpr char prefix[]="SkyCamera.SourceSHA256=";
            if ((n-1)*4>=sizeof(prefix)+64 && std::memcmp(s,prefix,sizeof(prefix)-1)==0
                && s[sizeof(prefix)-1+64]==0) hash.assign(s+sizeof(prefix)-1,64);
        }
        i+=n;
    }
    if (hash.empty()) {
        BCRYPT_ALG_HANDLE algorithm=nullptr;
        unsigned char digest[32]{};
        if (BCryptOpenAlgorithmProvider(&algorithm,BCRYPT_SHA256_ALGORITHM,nullptr,0)<0) return 0;
        auto result=BCryptHash(algorithm,nullptr,0,const_cast<PUCHAR>(static_cast<const unsigned char *>(code)),static_cast<ULONG>(bytes),digest,sizeof(digest));
        BCryptCloseAlgorithmProvider(algorithm,0);
        if (result<0) return 0;
        constexpr char hex[]="0123456789ABCDEF";
        for (auto b:digest) { hash+=hex[b>>4]; hash+=hex[b&15]; }
    }
    struct identity { const char *hash; uint32_t kind; };
    // 1 照片；2 录像；3 两者字节相同，由当前原生相机状态区分。
    constexpr identity known[]={
        {"AB3C86E13B15877CA203F8697D967CB66D17D3E22E8B21D859C620DC12D3C6C8",1},
        {"0D8115A7FC6219191D2E9EDFD239871EC58333C276E6340F5E491FC50D7AC888",3},
        {"4A5571C343BB243A248755004288276C30ECDB879B084F572AEE6ACAAE94F5E4",3},
        {"4FC693F6B05163841BD57EF9C1DE7B7F4B60F59CFC98EE1EBFCDC03D39DCD17A",3},
        {"9746722F727689378CF6F0F8119AA315EA8A466438DFABA1F82ECD4735088F90",2},
        {"9C446BCFFD91476691D12E5D7CE9973B96F6EE73C804549AC8663ABA90949B1B",2},
        {"0ABE140F884CD06B55395D8F3DAA65F3DEB86F1212BE1963A3201BDAFA2144FC",2}};
    for (auto &v:known) if (hash==v.hash) return v.kind;
    return 0;
}

// 所有 GPU 工作都在游戏原有命令列表执行，保持原生编码器、帧率和输出目录。
// 先处理自有暂存图，五个效果全部实际执行后才替代读回源；准备期间保留原图，
// 不会输出半套效果，也不会修改原生图像后再给屏幕叠加第二遍。
class capture_renderer {
    using runtime=reshade::api::effect_runtime;
    using command=reshade::api::command_list;
    using device=reshade::api::device;
    using resource=reshade::api::resource;
    using view=reshade::api::resource_view;
    using usage=reshade::api::resource_usage;
    struct candidate { resource image{}; uint32_t kind=0; uint64_t generation=0; bool host_filtered=false; };
    struct commands { view target{}; uint32_t bound_kind=0, pass_kind=0, draws=0; bool photo_pass=false; };
    struct scratch {
        command *owner=nullptr; resource image{}; view rtv{},srgb{};
        uint32_t width=0,height=0; reshade::api::format format{};
        usage state=usage::copy_dest; uint64_t generation=0, source=0; uint32_t sequence=0; bool complete=false;
    };
    std::recursive_mutex mutex;
    // Vulkan 管线属于 device，而不是交换链 / effect runtime。窗口尺寸变化不能忘记仍存活的管线。
    std::unordered_map<device *,std::unordered_map<uint64_t,uint32_t>> pipelines;
    std::unordered_map<command *,commands> lists;
    struct image_key {
        device *owner; uint64_t handle;
        bool operator==(const image_key &other)const { return owner==other.owner && handle==other.handle; }
    };
    struct image_hash {
        size_t operator()(const image_key &key)const { return std::hash<device *>{}(key.owner)^std::hash<uint64_t>{}(key.handle); }
    };
    std::unordered_map<image_key,candidate,image_hash> images;
    uint64_t generation=0;
    std::vector<scratch> textures;
    std::vector<reshade::api::resource_desc> warm_targets;
    uint64_t budget=0;
    inline static thread_local bool busy=false, ran=false;
public:
    // ReShade 事件对整个进程广播。Feeder 的私有 D3D12 设备和临时命令对象
    // 不能进入 Vulkan 拍摄路径，整数相同的跨设备句柄也不是同一张图。
    static bool accepts(device *d) { return d && d->get_api()==reshade::api::device_api::vulkan; }
    static device *command_device(command *cmd) {
        auto d=cmd?cmd->get_device():nullptr; return accepts(d)?d:nullptr;
    }
    static bool compatible(runtime *r,command *cmd) {
        auto d=command_device(cmd); return d && r && r->get_device()==d;
    }
    uint32_t error=0;
    uint64_t photos=0,videos=0;
    // Vulkan 的原生照片纹理只有 attachment/sampled 能力。只补 RGB8 单层纹理的
    // transfer 能力，不改尺寸、格式、堆、像素或原生目标；真正处理仍须匹配照片 shader 和对象身份。
    static bool prepare_photo_resource(device *d,reshade::api::resource_desc &desc) {
        using namespace reshade::api;
        const auto required=usage::copy_source|usage::copy_dest;
        const auto native=usage::render_target|usage::shader_resource;
        if(!accepts(d) || desc.type!=resource_type::texture_2d
            || desc.texture.samples!=1 || desc.texture.levels!=1 || desc.texture.depth_or_layers!=1
            || desc.texture.width<8 || desc.texture.height<8 || desc.texture.width>8192 || desc.texture.height>8192
            || (desc.usage&native)!=native || (desc.usage&required)==required)return false;
        auto format=format_to_default_typed(desc.texture.format,0);
        if(format!=format::r8g8b8a8_unorm && format!=format::b8g8r8a8_unorm)return false;
        if(!d->check_format_support(desc.texture.format,desc.usage|required))return false;
        desc.usage|=required;
        return true;
    }
    void technique_executed() { if (busy) ran=true; }
    void pipeline(device *d,uint32_t count,const reshade::api::pipeline_subobject *objects,reshade::api::pipeline p) {
        if (!accepts(d) || !objects) return;
        for (uint32_t i=0;i<count;++i) if (objects[i].type==reshade::api::pipeline_subobject_type::pixel_shader && objects[i].count==1) {
            auto shader=static_cast<const reshade::api::shader_desc *>(objects[i].data);
            auto kind=shader?capture_shader_kind(shader->code,shader->code_size):0;
            if (kind) { std::lock_guard<std::recursive_mutex> lock(mutex); pipelines[d][p.handle]=kind; }
        }
    }
    void remove_pipeline(device *d,reshade::api::pipeline p) { if(!accepts(d))return; std::lock_guard<std::recursive_mutex> lock(mutex); auto i=pipelines.find(d);if(i!=pipelines.end())i->second.erase(p.handle); }
    void remove_device(device *d) { if(!accepts(d))return; std::lock_guard<std::recursive_mutex> lock(mutex); pipelines.erase(d); for(auto i=images.begin();i!=images.end();)if(i->first.owner==d)i=images.erase(i);else ++i; }
    void remove_resource(device *d,resource image) { if(!accepts(d))return; std::lock_guard<std::recursive_mutex> lock(mutex); images.erase({d,image.handle}); }
    void reset(command *cmd) { if(!command_device(cmd))return; std::lock_guard<std::recursive_mutex> lock(mutex); lists.erase(cmd); for(auto &s:textures) if(s.owner==cmd)s.complete=false; }
    void start_pass(command *cmd,uint32_t count,const reshade::api::render_pass_render_target_desc *rts,bool standalone=true) {
        if (busy || !command_device(cmd)) return;
        std::lock_guard<std::recursive_mutex> lock(mutex);
        auto &s=lists[cmd]; s.target=count==1&&rts?rts[0].view:view{}; s.pass_kind=0; s.draws=0; s.photo_pass=standalone&&count==1&&rts;
    }
    void bind(command *cmd,reshade::api::pipeline_stage stages,reshade::api::pipeline p) {
        if (busy || !command_device(cmd) || static_cast<uint32_t>(stages&reshade::api::pipeline_stage::pixel_shader)==0) return;
        std::lock_guard<std::recursive_mutex> lock(mutex);
        // Vulkan 允许先绑定管线再开始 render pass，且绑定跨 pass 保留；普通管线必须清除旧绑定。
        auto &s=lists[cmd]; s.bound_kind=0;
        auto d=pipelines.find(cmd->get_device()); if(d==pipelines.end())return;
        auto kind=d->second.find(p.handle); if(kind!=d->second.end())s.bound_kind=kind->second;
    }
    void draw(command *cmd) {
        if(busy || !command_device(cmd))return;
        std::lock_guard<std::recursive_mutex> lock(mutex);
        auto found=lists.find(cmd);
        if(found!=lists.end() && found->second.target.handle) {
            auto &s=found->second;
            s.pass_kind|=s.bound_kind; ++s.draws;
            s.photo_pass=s.photo_pass&&(s.bound_kind&1)!=0;
        }
    }
    resource finish_pass(command *cmd) {
        auto d=command_device(cmd);
        if (busy || !d) return {};
        std::lock_guard<std::recursive_mutex> lock(mutex);
        auto found=lists.find(cmd); if (found==lists.end()) return {};
        auto &s=found->second;
        resource photo{};
        if (s.target.handle) {
            auto image=cmd->get_device()->get_resource_from_view(s.target);
            images.erase({d,image.handle}); // 新的原生写入使旧结果失效。
            if (s.pass_kind) images[{d,image.handle}]={image,s.pass_kind,++generation};
            // 排除包含相同 shader 的普通场景 / UI pass；照片目标还要通过只读原生纹理身份桥。
            if(s.photo_pass&&s.draws==1&&(s.pass_kind&1))photo=image;
        }
        s.target={}; s.pass_kind=0;
        return photo;
    }
private:
    scratch *acquire(command *cmd,const reshade::api::resource_desc &desc) {
        using namespace reshade::api;
        auto format=format_to_default_typed(desc.texture.format,0);
        for (auto &s:textures) if (s.owner==cmd && s.width==desc.texture.width && s.height==desc.texture.height && s.format==format) return &s;
        uint64_t size=uint64_t(desc.texture.width)*desc.texture.height*8;
        if (desc.type!=resource_type::texture_2d || desc.texture.samples!=1 || desc.texture.depth_or_layers!=1 || desc.texture.levels!=1
            || desc.texture.width<8 || desc.texture.height<8 || desc.texture.width>8192 || desc.texture.height>8192
            || budget+size>256ull*1024*1024 || textures.size()>=24) { error=4; return nullptr; }
        // 只处理 RGB/RGBA，绝不把 YUV 平面、深度和压缩纹理当成彩色图。
        switch(format) {
        case format::r8g8b8a8_unorm: case format::b8g8r8a8_unorm: case format::r16g16b16a16_float: case format::r10g10b10a2_unorm: break;
        default: error=3; return nullptr;
        }
        scratch s; s.owner=cmd; s.width=desc.texture.width; s.height=desc.texture.height; s.format=format;
        resource_desc scratch_desc(s.width,s.height,1,1,format_to_typeless(format),1,memory_heap::gpu_only,usage::copy_source|usage::copy_dest|usage::render_target);
        auto d=cmd->get_device();
        if (!d->create_resource(scratch_desc,nullptr,usage::copy_dest,&s.image)) { error=2; return nullptr; }
        if (!d->create_resource_view(s.image,usage::render_target,resource_view_desc(format),&s.rtv)) { d->destroy_resource(s.image); error=2; return nullptr; }
        auto srgb=format_to_default_typed(format,1);
        if (srgb==format || !d->create_resource_view(s.image,usage::render_target,resource_view_desc(srgb),&s.srgb)) s.srgb=s.rtv;
        textures.push_back(s); budget+=size; return &textures.back();
    }
public:
    template<class TechniqueList> resource filter(runtime *r,command *cmd,resource source,uint32_t subresource,const TechniqueList &techniques,uint32_t sequence,bool recording) {
        if (busy || subresource || !compatible(r,cmd)) return {};
        std::lock_guard<std::recursive_mutex> lock(mutex);
        if(techniques.empty()){error=1;return {};}
        auto found=images.find({r->get_device(),source.handle}); if (found==images.end()) return {};
        if (found->second.host_filtered) return {}; // 直接映射的照片已经处理，后续复制不能再叠一遍。
        auto kind=found->second.kind;
        if ((recording && !(kind&2)) || (!recording && !(kind&1))) return {};
        auto desc=cmd->get_device()->get_resource_desc(source);
        if (std::none_of(warm_targets.begin(),warm_targets.end(),[&](const auto &v){return v.texture.width==desc.texture.width&&v.texture.height==desc.texture.height&&v.texture.format==desc.texture.format;})) {
            if(warm_targets.size()<12)warm_targets.push_back(desc);
        }
        auto s=acquire(cmd,desc); if (!s) return {};
        if (s->complete && s->source==source.handle && s->generation==found->second.generation && s->sequence==sequence) return s->image;
        struct guard { bool &v; guard(bool &v):v(v){v=true;} ~guard(){v=false;} } guard(busy);
        cmd->barrier(s->image,s->state,usage::copy_dest);
        cmd->copy_texture_region(source,0,nullptr,s->image,0,nullptr);
        cmd->barrier(s->image,usage::copy_dest,usage::render_target);
        bool all=true;
        for (auto technique:techniques) { ran=false; r->render_technique(technique,cmd,s->rtv,s->srgb); all=all&&ran; }
        cmd->barrier(s->image,usage::render_target,usage::copy_source); s->state=usage::copy_source;
        s->complete=all; s->source=source.handle; s->generation=found->second.generation; s->sequence=sequence;
        error=all?0:1;
        if (!all) return {};
        if (recording) ++videos; else ++photos;
        return s->image;
    }
    template<class TechniqueList> bool filter_host_read(runtime *r,command *cmd,resource source,usage before,usage after,const TechniqueList &techniques,uint32_t sequence,bool verified_native=false) {
        if(busy || !compatible(r,cmd) || (after!=usage::general && after!=usage::cpu_access))return false;
        std::lock_guard<std::recursive_mutex> lock(mutex);
        auto found=images.find({r->get_device(),source.handle});
        auto list=lists.find(cmd);
        if(found==images.end() || !(found->second.kind&1) || found->second.host_filtered
            || (list!=lists.end() && list->second.target.handle))return false;
        auto desc=cmd->get_device()->get_resource_desc(source);
        // 原生照片可直接绘入可映射纹理，不一定发出 CopyImageToBuffer。
        // 只在明确的 CPU 可见拍照目标离开绘制阶段时处理；不按分辨率猜测。
        auto required=usage::copy_source|usage::copy_dest;
        // Vulkan 的 resource_desc 不携带内存堆属性，unknown 不能当作 GPU-only。
        // 只有另行核对原生已分配纹理表中的 image / 尺寸 / 可映射标记后，才允许该分支。
        if((!verified_native&&(desc.heap==reshade::api::memory_heap::gpu_only || desc.heap==reshade::api::memory_heap::unknown))
            || (desc.usage&required)!=required)return false;
        if(before!=usage::render_target && before!=usage::general && before!=usage::shader_resource && before!=usage::copy_source)return false;
        struct restore_state {
            command *cmd;resource image;usage original,current;
            ~restore_state(){if(current!=original)cmd->barrier(image,current,original);}
        } restore{cmd,source,before,before};
        if(before!=usage::copy_source){cmd->barrier(source,before,usage::copy_source);restore.current=usage::copy_source;}
        auto output=filter(r,cmd,source,0,techniques,sequence,false);
        if(!output.handle)return false; // 五个效果未全部就绪时不改原始照片。
        cmd->barrier(source,usage::copy_source,usage::copy_dest);restore.current=usage::copy_dest;
        cmd->copy_texture_region(output,0,nullptr,source,0,nullptr);
        found->second.host_filtered=true;
        return true;
    }
    // 返回值表示接管了原生 end 命令，而非照片效果已经成功；即使效果尚未就绪，
    // 也必须避免游戏第二次结束同一个 pass。此时保留原始照片。
    template<class TechniqueList> bool finish_mapped_photo(runtime *r,command *cmd,resource source,const TechniqueList &techniques,uint32_t sequence,bool verified_native) {
        if(!verified_native || busy || !source.handle || !compatible(r,cmd))return false;
        std::lock_guard<std::recursive_mutex> lock(mutex);
        auto found=images.find({r->get_device(),source.handle});
        auto required=usage::copy_source|usage::copy_dest;
        if(found==images.end() || !(found->second.kind&1) || found->second.host_filtered
            || (cmd->get_device()->get_resource_desc(source).usage&required)!=required)return false;
        cmd->end_render_pass();
        try { filter_host_read(r,cmd,source,usage::general,usage::general,techniques,sequence,true); }
        catch(...) { error=2; }
        return true;
    }
    template<class TechniqueList> void warm(runtime *r,const TechniqueList &techniques) {
        if(busy)return;
        std::lock_guard<std::recursive_mutex> lock(mutex);
        using namespace reshade::api;
        uint32_t w=0,h=0; r->get_screenshot_width_and_height(&w,&h); if(w<8||h<8)return;
        std::vector<resource_desc> targets=warm_targets;
        // 在按快门前准备常用原生 RGB 拍摄尺寸。遇到其他尺寸后排队准备，
        // 不在第一次快门中写出缺少某些效果的图片。
        for(auto f:{format::r8g8b8a8_unorm,format::b8g8r8a8_unorm})targets.emplace_back(w,h,1,1,f,1,memory_heap::gpu_only,usage::render_target);
        auto cmd=r->get_command_queue()->get_immediate_command_list();
        struct guard { bool &v; guard(bool &v):v(v){v=true;} ~guard(){v=false;} } guard(busy);
        bool ready=true;
        for(auto &desc:targets) {
            auto s=acquire(cmd,desc); if(!s){ready=false;continue;}
            if(s->complete)continue;
            cmd->barrier(s->image,s->state,usage::render_target);
            const float black[4]={0,0,0,1}; cmd->clear_render_target_view(s->rtv,black,0,nullptr);
            bool all=true;
            for(auto t:techniques){ran=false;r->render_technique(t,cmd,s->rtv,s->srgb);all=all&&ran;}
            s->complete=all; s->state=usage::render_target; ready=ready&&all;
        }
        if(error<=1)error=ready?0:1;
    }
    void reloaded() { std::lock_guard<std::recursive_mutex> lock(mutex); for(auto &s:textures)s.complete=false; }
    void release(runtime *r) {
        std::lock_guard<std::recursive_mutex> lock(mutex);
        if (!textures.empty()) r->get_command_queue()->wait_idle();
        auto d=r->get_device();
        for (auto &s:textures) {
            if (s.srgb.handle && s.srgb.handle!=s.rtv.handle) d->destroy_resource_view(s.srgb);
            d->destroy_resource_view(s.rtv); d->destroy_resource(s.image);
        }
        // 只释放本 runtime 的自有资源。原生管线直到 destroy_pipeline / destroy_device 才失效。
        textures.clear(); lists.clear(); images.clear(); warm_targets.clear(); budget=0; error=0;
    }
};
}

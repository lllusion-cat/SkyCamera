#pragma once
#include "ReShadeApiStubs.h"
#include "../../SkyTool/WpfApp1/Core/Camera/ReShade/ReShadeCaptureRenderer.h"
#include "../../SkyTool/WpfApp1/Core/Camera/CameraReShadeCaptureNative.h"
#include <stdexcept>
#include <cmath>

namespace capture_test {
inline int run() {
    int checks=0;
    auto check=[&](bool ok,const char *name){if(!ok)throw std::runtime_error(name);++checks;};
    struct fake_device : stub_device {
        struct image {resource_desc desc;float pixel=0;resource_usage state=resource_usage::copy_source;};
        mutable std::unordered_map<uint64_t,image> images;
        std::unordered_map<uint64_t,uint64_t> views;
        uint64_t next=100;bool fail=false,support=true;int destroyed=0;device_api api=device_api::vulkan;
        device_api get_api() const override{return api;}
        bool check_format_support(format,resource_usage)const override{return support;}
        bool create_resource(const resource_desc &desc,const subresource_data *,resource_usage state,resource *out,void **)override {
            if(fail)return false;out->handle=++next;images[out->handle]={desc,0,state};return true;
        }
        resource_desc get_resource_desc(resource r)const override{return images.at(r.handle).desc;}
        bool create_resource_view(resource r,resource_usage,const resource_view_desc &,resource_view *out)override {out->handle=++next;views[out->handle]=r.handle;return true;}
        resource get_resource_from_view(resource_view v)const override{return {const_cast<fake_device *>(this)->views.at(v.handle)};}
        void destroy_resource_view(resource_view v)override{views.erase(v.handle);}
        void destroy_resource(resource r)override{images.erase(r.handle);++destroyed;}
    } d;
    struct fake_commands : stub_command_list {
        fake_device *d;int copies=0,ends=0;bool in_pass=false;explicit fake_commands(fake_device *d):d(d){}
        device *get_device()override{return d;}
        void end_render_pass()override {if(!in_pass)throw std::runtime_error("native pass ended twice");in_pass=false;++ends;}
        void barrier(uint32_t n,const resource *r,const resource_usage *old,const resource_usage *next)override {
            if(in_pass)throw std::runtime_error("image barrier issued inside native render pass");
            for(uint32_t i=0;i<n;++i){if(d->images.at(r[i].handle).state!=old[i])throw std::runtime_error("invalid image barrier");d->images.at(r[i].handle).state=next[i];}
        }
        void copy_texture_region(resource src,uint32_t,const subresource_box *,resource dst,uint32_t,const subresource_box *,filter_mode)override {
            if(d->images.at(src.handle).state!=resource_usage::copy_source||d->images.at(dst.handle).state!=resource_usage::copy_dest)throw std::runtime_error("invalid copy state");
            d->images.at(dst.handle).pixel=d->images.at(src.handle).pixel;++copies;
        }
    } cmd(&d),readback(&d);
    struct fake_queue : stub_command_queue { mutable int waits=0;void wait_idle()const override{++waits;} } queue;
    sky_reshade::capture_renderer renderer;
    struct fake_runtime : stub_effect_runtime {
        fake_device *d;fake_queue *q;sky_reshade::capture_renderer *renderer;int calls=0,skip=0;
        device *get_device()override{return d;}
        command_queue *get_command_queue()override{return q;}
        void render_technique(effect_technique t,command_list *,resource_view rtv,resource_view)override {
            ++calls;if(t.handle==skip)return;
            auto &image=d->images.at(d->get_resource_from_view(rtv).handle);
            if(image.state!=resource_usage::render_target)throw std::runtime_error("effect target not writable");
            image.pixel+=.1f;renderer->technique_executed();
        }
    } runtime;
    runtime.d=&d;runtime.q=&queue;runtime.renderer=&renderer;
    resource src{1};resource_view target{2};
    d.images[1]={resource_desc(64,64,1,1,format::r8g8b8a8_unorm,1,memory_heap::gpu_only,resource_usage::render_target|resource_usage::copy_source),.25f,resource_usage::copy_source};d.views[2]=1;
    std::string tag="SkyCamera.SourceSHA256=AB3C86E13B15877CA203F8697D967CB66D17D3E22E8B21D859C620DC12D3C6C8";
    std::vector<uint32_t> code(6+(tag.size()+4)/4);code[0]=0x07230203;code[1]=0x10500;code[3]=1;code[5]=uint32_t((code.size()-5)<<16)|330;
    std::memcpy(code.data()+6,tag.c_str(),tag.size()+1);
    check(sky_reshade::capture_shader_kind(code.data(),code.size()*4)==1,"tagged native photo identity");
    auto bad=code;bad[6]=0;check(!sky_reshade::capture_shader_kind(bad.data(),bad.size()*4),"unknown shader is excluded");
    bad[5]=0;check(!sky_reshade::capture_shader_kind(bad.data(),bad.size()*4),"malformed SPIR-V is excluded");
    shader_desc shader{};shader.code=code.data();shader.code_size=code.size()*4;
    pipeline_subobject object{pipeline_subobject_type::pixel_shader,1,&shader};
    renderer.pipeline(&d,1,&object,{3});
    render_pass_render_target_desc rt{};rt.view=target;
    auto frame=[&]{renderer.start_pass(&cmd,1,&rt);renderer.bind(&cmd,pipeline_stage::all_graphics,{3});renderer.draw(&cmd);renderer.finish_pass(&cmd);};
    std::array<effect_technique,5> techniques{{{1},{2},{3},{4},{5}}};
    frame();runtime.skip=3;
    check(!renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle&&renderer.error==1,"unready effect never produces a partially filtered capture");
    check(d.images.at(1).pixel==.25f,"partial rendering preserves native source pixels");
    runtime.skip=0;auto output=renderer.filter(&runtime,&readback,src,0,techniques,1,false);
    check(output.handle&&std::abs(d.images.at(output.handle).pixel-.75f)<.0001f&&renderer.photos==1,"all five real effect passes are used for photo readback across command lists");
    check(d.images.at(1).pixel==.25f,"successful capture leaves native display source untouched");
    std::vector<effect_technique> style_chain{{1},{2},{3},{4},{5},{6},{7}};
    frame();output=renderer.filter(&runtime,&readback,src,0,style_chain,10,false);
    check(output.handle && std::abs(d.images.at(output.handle).pixel-.95f)<.0001f,"extended preset applies every selected effect to captured pixels");
    frame();runtime.skip=7;
    check(!renderer.filter(&runtime,&readback,src,0,style_chain,11,false).handle && d.images.at(1).pixel==.25f,"unready optional style effect blocks partial capture output");runtime.skip=0;
    frame();std::vector<effect_technique> empty_style;
    check(!renderer.filter(&runtime,&readback,src,0,empty_style,12,false).handle && renderer.error==1,"empty effect chain never counts an unchanged frame as enhanced");
    frame();output=renderer.filter(&runtime,&readback,src,0,techniques,1,false);
    check(output.handle && std::abs(d.images.at(output.handle).pixel-.75f)<.0001f,"switching back to original preset removes optional capture effects");
    int calls=runtime.calls;
    // Feeder 会在 Vulkan 游戏内创建私有 D3D12 命令列表。模拟该列表持有
    // 与游戏相同的整数句柄，禁止跨设备查询 view 或使用游戏的 capture identity。
    fake_device foreign;foreign.api=device_api::d3d12;fake_commands foreign_cmd(&foreign);
    renderer.start_pass(&foreign_cmd,1,&rt);renderer.bind(&foreign_cmd,pipeline_stage::all_graphics,{3});renderer.draw(&foreign_cmd);
    check(!renderer.finish_pass(&foreign_cmd).handle,"private D3D12 render pass never resolves a Vulkan view");
    check(!renderer.filter(&runtime,&foreign_cmd,src,0,techniques,1,false).handle,"private D3D12 copy cannot use a Vulkan capture candidate");
    check(!renderer.filter_host_read(&runtime,&foreign_cmd,src,resource_usage::general,resource_usage::general,techniques,1,true),"private D3D12 host barrier is ignored");
    check(!renderer.finish_mapped_photo(&runtime,&foreign_cmd,src,techniques,1,true),"private D3D12 pass is never ended by photo filtering");
    auto foreign_desc=d.images.at(1).desc;auto before_usage=foreign_desc.usage;
    check(!sky_reshade::capture_renderer::prepare_photo_resource(&foreign,foreign_desc)&&foreign_desc.usage==before_usage,"private D3D12 resource flags stay unchanged");
    stub_command_list unbound;
    renderer.start_pass(&unbound,1,&rt);renderer.bind(&unbound,pipeline_stage::all_graphics,{3});renderer.draw(&unbound);renderer.reset(&unbound);
    check(!renderer.finish_pass(&unbound).handle && !renderer.filter(&runtime,&unbound,src,0,techniques,1,false).handle,"synthetic command with no device is ignored");
    renderer.start_pass(nullptr,1,&rt);renderer.bind(nullptr,pipeline_stage::all_graphics,{3});renderer.draw(nullptr);renderer.reset(nullptr);
    check(!renderer.finish_pass(nullptr).handle && !renderer.filter(&runtime,nullptr,src,0,techniques,1,false).handle,"null synthetic command is ignored");
    check(!sky_reshade::capture_renderer::prepare_photo_resource(nullptr,foreign_desc),"missing allocation device stays native");
    foreign.api=device_api::vulkan;foreign.images[1]=d.images.at(1);foreign.views[2]=1;
    renderer.pipeline(&foreign,1,&object,{3});renderer.start_pass(&foreign_cmd,1,&rt);renderer.bind(&foreign_cmd,pipeline_stage::all_graphics,{3});renderer.draw(&foreign_cmd);
    check(renderer.finish_pass(&foreign_cmd).handle==1,"second Vulkan device may track its own matching handles");
    check(!renderer.filter(&runtime,&foreign_cmd,src,0,techniques,1,false).handle,"second Vulkan device cannot render through the primary runtime");
    renderer.remove_resource(&foreign,src);renderer.remove_device(&foreign);
    check(renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle==output.handle && runtime.calls==calls,"foreign resource destruction cannot invalidate or replace primary capture");
    check(renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle==output.handle&&runtime.calls==calls,"duplicate readback never applies effects twice");
    check(!renderer.filter(&runtime,&readback,{55},0,techniques,1,false).handle,"unrelated image is not filtered");
    check(!renderer.filter(&runtime,&readback,src,1,techniques,1,false).handle,"unsupported mip is left native");
    check(!renderer.filter(&runtime,&readback,src,0,techniques,1,true).handle,"photo-only pipeline does not match movie capture");
    renderer.reset(&cmd);frame();d.images.at(1).pixel=.4f;
    output=renderer.filter(&runtime,&readback,src,0,techniques,1,false);
    check(output.handle&&std::abs(d.images.at(output.handle).pixel-.9f)<.0001f,"command reuse and new frame cannot return stale capture pixels");
    renderer.remove_resource(&d,src);
    check(!renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle,"destroyed resource identity is forgotten");
    renderer.release(&runtime);check(d.destroyed==1&&queue.waits==1&&d.images.size()==1,"only owned GPU resources released after queue wait");
    frame();output=renderer.filter(&runtime,&readback,src,0,techniques,1,false);
    check(output.handle&&std::abs(d.images.at(output.handle).pixel-.9f)<.0001f,"swapchain runtime recreation preserves live native photo pipelines");
    renderer.release(&runtime);
    renderer.bind(&cmd,pipeline_stage::all_graphics,{3});renderer.start_pass(&cmd,1,&rt);renderer.draw(&cmd);renderer.finish_pass(&cmd);
    check(renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle!=0,"pipeline bound before render pass is retained");
    renderer.start_pass(&cmd,1,&rt);renderer.draw(&cmd);renderer.finish_pass(&cmd);
    check(renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle!=0,"Vulkan pipeline binding persists across render passes");
    renderer.bind(&cmd,pipeline_stage::all_graphics,{99});renderer.start_pass(&cmd,1,&rt);renderer.draw(&cmd);renderer.finish_pass(&cmd);
    check(!renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle,"ordinary pipeline clears previous capture binding");
    renderer.bind(&cmd,pipeline_stage::all_graphics,{3});renderer.start_pass(&cmd,1,&rt);renderer.finish_pass(&cmd);
    check(!renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle,"binding without drawing never identifies a capture image");
    renderer.remove_pipeline(&d,{3});frame();
    check(!renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle,"destroyed native pipeline is not reused");
    renderer.pipeline(&d,1,&object,{3});renderer.remove_device(&d);frame();
    check(!renderer.filter(&runtime,&readback,src,0,techniques,1,false).handle,"device destruction forgets native pipeline identities");
    renderer.release(&runtime);

    renderer.pipeline(&d,1,&object,{3});
    d.images.at(1).desc.heap=memory_heap::gpu_to_cpu;
    d.images.at(1).desc.usage=resource_usage::render_target|resource_usage::copy_source|resource_usage::copy_dest;
    d.images.at(1).pixel=.25f;d.images.at(1).state=resource_usage::render_target;frame();
    check(renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::general,techniques,2),"directly mapped native photo is filtered before its host barrier");
    check(std::abs(d.images.at(1).pixel-.75f)<.0001f && d.images.at(1).state==resource_usage::render_target,"host-read photo receives all five effects and restores incoming native resource state");
    calls=runtime.calls;
    check(!renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::general,techniques,3) && calls==runtime.calls,"repeated host barriers never accumulate photo effects even after parameter changes");
    check(!renderer.filter(&runtime,&readback,src,0,techniques,3,false).handle && calls==runtime.calls,"later copied readback leaves already filtered native photo unchanged");
    frame();d.images.at(1).pixel=.2f;runtime.skip=3;
    check(!renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::general,techniques,4) && d.images.at(1).pixel==.2f && d.images.at(1).state==resource_usage::render_target,"unready effect preserves original mapped photo and native layout");
    runtime.skip=0;
    check(renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::general,techniques,4) && std::abs(d.images.at(1).pixel-.7f)<.0001f,"new native generation and retry do not reuse old photo pixels");
    frame();d.images.at(1).desc.heap=memory_heap::gpu_only;
    check(!renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::general,techniques,5),"ordinary GPU render target never enters host-read photo path");
    d.images.at(1).desc.heap=memory_heap::gpu_to_cpu;d.images.at(1).desc.usage=resource_usage::render_target|resource_usage::copy_source;
    check(!renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::general,techniques,5),"native photo without transfer destination capability stays untouched");
    d.images.at(1).desc.usage|=resource_usage::copy_dest;
    renderer.start_pass(&cmd,1,&rt);renderer.bind(&cmd,pipeline_stage::all_graphics,{3});renderer.draw(&cmd);
    check(!renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::general,techniques,5),"host filtering never issues copy or render commands inside native render pass");
    renderer.finish_pass(&cmd);
    check(!renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::shader_resource,techniques,5),"ordinary shader-resource transition does not modify native photo");
    renderer.remove_resource(&d,src);
    check(!renderer.filter_host_read(&runtime,&cmd,src,resource_usage::render_target,resource_usage::general,techniques,5),"lost native photo identity blocks mapped-image filtering");
    renderer.release(&runtime);

    auto photo_desc=resource_desc(64,64,1,1,format::r8g8b8a8_unorm,1,memory_heap::unknown,resource_usage::render_target|resource_usage::shader_resource);
    auto original_desc=photo_desc;
    check(sky_reshade::capture_renderer::prepare_photo_resource(&d,photo_desc)
        && (photo_desc.usage&(resource_usage::copy_source|resource_usage::copy_dest))==(resource_usage::copy_source|resource_usage::copy_dest)
        && photo_desc.heap==original_desc.heap&&photo_desc.texture.width==64&&photo_desc.texture.format==original_desc.texture.format,"native RGB photo keeps its allocation properties while gaining required transfer capabilities");
    check(!sky_reshade::capture_renderer::prepare_photo_resource(&d,photo_desc),"transfer capabilities are not repeatedly changed");
    photo_desc=original_desc;d.support=false;
    check(!sky_reshade::capture_renderer::prepare_photo_resource(&d,photo_desc)&&photo_desc.usage==original_desc.usage,"unsupported format capability leaves native resource declaration intact");d.support=true;
    photo_desc=original_desc;photo_desc.texture.samples=4;
    check(!sky_reshade::capture_renderer::prepare_photo_resource(&d,photo_desc),"multisampled target declaration stays native");
    photo_desc=original_desc;photo_desc.texture.format=format::r16g16b16a16_float;
    check(!sky_reshade::capture_renderer::prepare_photo_resource(&d,photo_desc),"HDR scene targets are not widened by RGB photo capability preparation");
    photo_desc=original_desc;photo_desc.texture.depth_or_layers=2;
    check(!sky_reshade::capture_renderer::prepare_photo_resource(&d,photo_desc),"array target declaration stays native");
    photo_desc=original_desc;photo_desc.usage=resource_usage::shader_resource;
    check(!sky_reshade::capture_renderer::prepare_photo_resource(&d,photo_desc),"ordinary sampled textures are not changed");
    renderer.pipeline(&d,1,&object,{3});
    renderer.start_pass(&cmd,1,&rt);renderer.bind(&cmd,pipeline_stage::all_graphics,{3});renderer.draw(&cmd);
    check(renderer.finish_pass(&cmd).handle==src.handle,"single photo-only fullscreen pass is eligible for final mapped-photo processing");
    renderer.start_pass(&cmd,1,&rt);renderer.draw(&cmd);renderer.bind(&cmd,pipeline_stage::all_graphics,{99});renderer.draw(&cmd);
    check(!renderer.finish_pass(&cmd).handle,"mixed scene pass is not mistaken for a final photo pass");
    renderer.start_pass(&cmd,1,&rt,false);renderer.bind(&cmd,pipeline_stage::all_graphics,{3});renderer.draw(&cmd);
    check(!renderer.finish_pass(&cmd).handle,"secondary or depth pass never takes over the native end command");
    photo_desc=original_desc;sky_reshade::capture_renderer::prepare_photo_resource(&d,photo_desc);d.images.at(1).desc=photo_desc;
    d.images.at(1).pixel=.2f;d.images.at(1).state=resource_usage::general;frame();cmd.in_pass=true;calls=cmd.ends;
    check(!renderer.finish_mapped_photo(&runtime,&cmd,src,techniques,6,false)&&cmd.in_pass&&cmd.ends==calls,"unverified native image never ends the original pass");
    check(renderer.finish_mapped_photo(&runtime,&cmd,src,techniques,6,true)&&!cmd.in_pass&&cmd.ends==calls+1
        &&std::abs(d.images.at(1).pixel-.7f)<.0001f&&d.images.at(1).state==resource_usage::general,"verified native photo ends its pass once before all effects and restores implicit GENERAL layout");
    check(!renderer.finish_mapped_photo(&runtime,&cmd,src,techniques,6,true)&&cmd.ends==calls+1,"already filtered mapped photo cannot end the pass twice");
    d.images.at(1).pixel=.2f;frame();cmd.in_pass=true;runtime.skip=3;
    check(renderer.finish_mapped_photo(&runtime,&cmd,src,techniques,7,true)&&!cmd.in_pass&&cmd.ends==calls+2
        &&d.images.at(1).pixel==.2f&&d.images.at(1).state==resource_usage::general,"missing effect preserves the original photo while preventing a second native end command");runtime.skip=0;
    frame();d.images.at(1).desc.usage=resource_usage::render_target;cmd.in_pass=true;
    check(!renderer.finish_mapped_photo(&runtime,&cmd,src,techniques,8,true)&&cmd.in_pass&&cmd.ends==calls+2,"missing native transfer capabilities blocks takeover before native end");cmd.in_pass=false;
    renderer.release(&runtime);

    using namespace sky_capture;
    sky_reshade::packet p{};p.enabled=1;p.capture_policy=0;
    check(should_enable(p,state::world)&&!should_enable(p,state::viewfinder)&&!should_enable(p,state::recording),"capture switch pauses only viewfinder and recording");
    check(should_enable(p,state::world),"leaving viewfinder restores enabled effects without changing user setting");
    p.capture_policy=1;
    check(should_enable(p,state::viewfinder)&&should_enable(p,state::recording)&&!should_enable(p,state::unavailable),"capture enabled retains effects but unknown identity stays suspended");
    p.enabled=0;check(!should_enable(p,state::world)&&!should_enable(p,state::recording),"master off overrides capture preference");
    p.capture_heartbeat=1000;p.capture_module=1;p.capture_context=1;p.capture_player=1;p.capture_renderer=1;
    check(inspect(p,2600)==state::unavailable,"expired capture lease is rejected before dereference");
    p.capture_heartbeat=3000;check(inspect(p,2600)==state::unavailable,"future capture lease is rejected");
    p.capture_heartbeat=2000;check(inspect(p,2600)==state::unavailable,"invalid game pointers fail closed without crashing");
    auto module=static_cast<unsigned char *>(VirtualAlloc(nullptr,0x4869000,MEM_RESERVE|MEM_COMMIT,PAGE_READWRITE));
    if(!module)throw std::runtime_error("fixture allocation failed");
    std::vector<uint64_t> context(0x1000/8),player(0xC000/8),render(0x1900/8),backend(0x2400/8),manager(0x100/8),camera(0x100/8),platform(0x3000/8),type(0x300/8);
    p.capture_module=reinterpret_cast<uint64_t>(module);p.capture_context=reinterpret_cast<uint64_t>(context.data());p.capture_player=reinterpret_cast<uint64_t>(player.data());p.capture_renderer=reinterpret_cast<uint64_t>(render.data());
    auto put=[](uint64_t base,size_t offset,uint64_t value){*reinterpret_cast<uint64_t *>(base+offset)=value;};
    auto byte=[](uint64_t base,size_t offset,uint8_t value){*reinterpret_cast<uint8_t *>(base+offset)=value;};
    put(p.capture_module,0x4728460,p.capture_context);put(p.capture_context,0,p.capture_module+0x2437900);put(p.capture_context,0x330,p.capture_player-0x30);
    put(p.capture_player,0,p.capture_module+0x2495CC0);byte(p.capture_player,0xB930,1);put(p.capture_context,0x1C0,p.capture_renderer);
    put(p.capture_renderer,0x1840,reinterpret_cast<uint64_t>(backend.data()));backend[0]=p.capture_module+0x24D6560;put(p.capture_module,0x4868340,reinterpret_cast<uint64_t>(backend.data()));
    put(p.capture_context,0x878,reinterpret_cast<uint64_t>(manager.data()));put(reinterpret_cast<uint64_t>(manager.data()),0x70,reinterpret_cast<uint64_t>(camera.data()));
    auto cam=reinterpret_cast<uint64_t>(camera.data()),plat=reinterpret_cast<uint64_t>(platform.data()),vt=reinterpret_cast<uint64_t>(type.data());
    put(cam,0x48,p.capture_player);put(p.capture_context,0x78,plat);put(plat,0,vt);put(vt,0x228,p.capture_module+0x1FE4F00);put(vt,0x2D0,p.capture_module+0x1FE5AA0);
    check(inspect(p,2600)==state::world,"inactive camera uses normal world effects");
    byte(cam,0x64,1);byte(cam,0x38,4);check(inspect(p,2600)==state::viewfinder,"local drone viewfinder detected without polling UI");
    std::vector<uint64_t> native_entries(0xB8/8);uint32_t allocated=1;
    auto native_backend=reinterpret_cast<uint64_t>(backend.data()),entry=reinterpret_cast<uint64_t>(native_entries.data());
    put(native_backend,0x1020,1);put(native_backend,0x1028,entry);put(native_backend,0x1030,reinterpret_cast<uint64_t>(&allocated));
    auto put32=[](uint64_t base,size_t offset,uint32_t value){*reinterpret_cast<uint32_t *>(base+offset)=value;};
    put(entry,8,123);put32(entry,0x64,1920);put32(entry,0x68,1009);put32(entry,0x6C,1);put32(entry,0x7C,1);put32(entry,0x40,1);byte(entry,0xB2,15);
    check(mapped_photo_target(p,123,1920,1009,2600),"allocated native mapped photo with matching identity and GENERAL final layout is accepted");
    check(!mapped_photo_target(p,124,1920,1009,2600),"native image handle mismatch is rejected");
    check(!mapped_photo_target(p,123,1920,1008,2600),"native photo dimensions must match the API target");
    allocated=0;check(!mapped_photo_target(p,123,1920,1009,2600),"freed native texture slot is rejected");allocated=1;
    byte(entry,0xB2,4);check(!mapped_photo_target(p,123,1920,1009,2600),"ordinary nonmappable scene image is rejected even with matching shader");byte(entry,0xB2,15);
    put32(entry,0x40,5);check(!mapped_photo_target(p,123,1920,1009,2600),"unverified implicit final layout cannot be guessed");put32(entry,0x40,1);
    check(!mapped_photo_target(p,123,1920,1009,4000),"expired identity lease blocks direct mapped-photo path");
    byte(plat,0x2F18,1);check(inspect(p,2600)==state::recording,"native recording detected per frame");
    put(reinterpret_cast<uint64_t>(manager.data()),0x70,0);
    check(inspect(p,2600)==state::recording,"native shortcut recording remains detected when photo camera is absent");
    p.enabled=1;p.capture_policy=1;
    check(should_enable(p,inspect(p,2600)),"shortcut recording keeps capture effects when capture policy is enabled");
    p.capture_policy=0;
    check(!should_enable(p,inspect(p,2600)),"shortcut recording pauses screen effects when capture policy is disabled");
    byte(plat,0x2F18,0);
    check(inspect(p,2600)==state::world && should_enable(p,inspect(p,2600)),"stopping shortcut recording immediately restores world effects without a photo camera");
    byte(plat,0x2F18,1);
    check(!mapped_photo_target(p,123,1920,1009,2600),"shortcut recording never enters direct mapped-photo path");
    byte(p.capture_player,0xB930,0);
    check(inspect(p,2600)==state::unavailable,"shortcut recording still requires current local actor identity");byte(p.capture_player,0xB930,1);
    put(p.capture_context,0x1C0,0);
    check(inspect(p,2600)==state::unavailable,"shortcut recording cannot reuse a stale renderer");put(p.capture_context,0x1C0,p.capture_renderer);
    put(vt,0x2D0,0);
    check(inspect(p,2600)==state::unavailable,"missing photo camera cannot bypass recording platform identity");put(vt,0x2D0,p.capture_module+0x1FE5AA0);
    byte(plat,0x2F18,2);
    check(inspect(p,2600)==state::unavailable,"invalid recording flag is rejected even without photo camera");byte(plat,0x2F18,1);
    check(inspect(p,4000)==state::unavailable,"shortcut recording cannot extend an expired identity lease");
    put(reinterpret_cast<uint64_t>(manager.data()),0x70,cam);byte(cam,0x64,0);
    check(inspect(p,2600)==state::recording,"inactive photo camera does not hide native recording");
    byte(cam,0x64,1);byte(cam,0x38,0);
    check(inspect(p,2600)==state::recording,"ordinary camera mode does not hide native recording");
    byte(cam,0x38,4);
    byte(plat,0x2F18,0);byte(cam,0x38,1);check(inspect(p,2600)==state::viewfinder,"handheld viewfinder detected");
    byte(cam,0x64,0);check(inspect(p,2600)==state::world,"leaving viewfinder restores normal world immediately");
    byte(p.capture_player,0xB930,0);check(inspect(p,2600)==state::unavailable,"loss of local actor identity suspends effects");
    VirtualFree(module,0,MEM_RELEASE);
    std::cout<<"capture-checks|"<<checks<<std::endl;return 0;
}
}

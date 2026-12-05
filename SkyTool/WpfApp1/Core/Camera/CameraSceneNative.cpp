// No CRT, imports, TLS, process creation or remote thread. Entered only by the
// verified native renderer call sites. Build with build-scene-native.ps1.
using u32 = unsigned int;
using i32 = int;
using u64 = unsigned long long;
using byte = unsigned char;
extern "C" long _InterlockedCompareExchange(long volatile*, long, long);
extern "C" long _InterlockedExchange(long volatile*, long);
extern "C" long _InterlockedIncrement(long volatile*);
extern "C" long long _InterlockedIncrement64(long long volatile*);
extern "C" u64 __readgsqword(unsigned long);
#pragma intrinsic(_InterlockedCompareExchange, _InterlockedExchange, _InterlockedIncrement, _InterlockedIncrement64, __readgsqword)
template<class T> T& at(void* p, u64 n) { return *(T*)((byte*)p+n); }
#include "CameraSubjectSelectionNative.h"
struct Stage { u32 type, pad; void* next; u32 flags, stage; u64 module; const char* name; void* specialization; };
struct PipelineInfo { u32 type, pad; void* next; u32 flags, count; Stage* stages; byte rest[112]; };
static_assert(sizeof(Stage)==48 && sizeof(PipelineInfo)==144);
struct ModuleInfo { u32 type, pad; void* next; u32 flags, pad2; u64 size; const u32* code; };
struct Config { u64 originalModule; u32 program, bytes; u32 width, height; u64 key; u32 code[1]; };
// One immutable publication contains all verified display programs. A frame
// never has to wait for an external poll to select its program's configuration.
struct ConfigSet { u32 count, pad; Config* entries[16]; float x,y,z; u32 revision; void* scene; };
static_assert(sizeof(ConfigSet)==160);
struct Cache { u64 key, original, renderpass, device, custom; u32 descriptor, pad; };
struct State {
    u64 magic, module; void* context; void* player; void* renderer; void* backend;
    volatile u64 heartbeat; volatile u32 enabled; volatile i32 error;
    volatile u64 binds, applied; ConfigSet* volatile config;
    u64 clock; volatile long busy; volatile u32 cacheCount;
    u64 ownerThread, replacementModule, created;
    volatile u32 requestedProgram; u32 allowedCount;
    u32 allowedPrograms[8];
    volatile u64 lastKey, lastApplyTick;
    Cache cache[128];
    volatile u64 eligible, invalid, configMiss, lockMiss, cacheHits, cacheMiss;
    volatile u32 lastFrame, lastProgram;
    volatile u64 eligibleLockMiss;
    Cache overflow[384];
    ConfigSet* volatile photoConfig;
    volatile u32 photoFrame; u32 pad;
    void* photoMailbox;
    u32 photoPrograms[4];
    volatile u64 photoBinds, photoEligible, photoApplied;
    volatile u64 photoPending, photoAge, photoConfigAtBind, photoFrameAtBind, photoClock;
    volatile u32 pendingPrograms[1024];
    Cache extended[3584];
    volatile u32 cacheLimit; u32 capacityPad;
    ConfigSet* volatile markerConfig;
    ConfigSet* volatile markerBase;
    void* volatile focusShared;
    volatile u32 buildPhase; u32 buildPad;
    volatile u64 buildStarted, buildFinished, buildThread;
    byte markerGpu[1024];
    void* volatile visualShared;
    byte visualSnapshots[16384];
    // Status: 1 current union, 2 invalid identity, 3 legacy stale fallback,
    // 4 background-only while no selected owner has recent coverage.
    // maskFrame is the newest selected owner's preparation, not the oldest.
    struct SubjectSample { volatile u32 status,frame,maskFrame,pad; } subjectSamples[3];
    volatile u64 recordingBinds,recordingApplied;
    ConfigSet* volatile recordingConfig;
    u32 moviePrograms[6];
};
static_assert(sizeof(State)==218632);
extern "C" int _fltused=0;
using Bind = void(*)(void*,u32,u64);
using Create = i32(*)(void*,u64,u32,const PipelineInfo*,void*,u64*);
using CreateModule = i32(*)(void*,const ModuleInfo*,void*,u64*);
using DestroyModule = void(*)(void*,u64,void*);
using Clock = u64(*)();
using Rebuild = void(*)(void*,void*,u32);
bool dynamicMarker(ConfigSet* marker){return marker&&(marker->pad&0x80000000u)!=0;}
bool owner(State* s) {
    auto m=s->module;
    if (*(void**)(m+0x4728460)!=s->context || at<u64>(s->context,0)!=m+0x2437900
        || (byte*)at<void*>(s->context,0x330)+0x30 != s->player
        || at<u64>(s->player,0)!=m+0x2495CC0 || at<byte>(s->player,0xB930)!=1
        || at<void*>(s->context,0x1C0)!=s->renderer || at<void*>(s->renderer,0x1840)!=s->backend) return false;
    return true;
}
bool valid(State* s) {
    if (!s->enabled || ((Clock)s->clock)()-s->heartbeat>1500 || !owner(s)) return false;
    auto manager=at<void*>(s->context,0x878);
    auto camera=at<void*>(manager,0x70);
    if (!camera || at<byte>(camera,0x64)!=1 || at<void*>(camera,0x48)!=s->player) return false;
    auto mode=at<byte>(camera,0x38); return mode>=1 && mode<=4;
}
bool photoValid(State* s) {
    if(!s->photoMailbox || !at<u64>(s->photoMailbox,32) || !s->photoConfig || !owner(s)
        || (u32)(at<u32>(s->renderer,0x17C0)-s->photoFrame)>120) return false;
    auto manager=at<void*>(s->context,0x878);
    auto camera=at<void*>(manager,0x70);
    return camera && at<void*>(camera,0x48)==s->player;
}
bool recordingValid(State* s,bool preparing=false) {
    if(!valid(s)||!s->config||!(s->config->pad&0x40000000u))return false;
    auto platform=at<void*>(s->context,0x78);
    if(!platform)return false;
    auto type=at<void*>(platform,0);
    return type&&at<u64>(type,0x228)==s->module+0x1FE4F00
        &&at<u64>(type,0x2D0)==s->module+0x1FE5AA0
        &&(preparing?at<byte>(platform,0x2F18)<=1:at<byte>(platform,0x2F18)==1);
}
bool captureValid(State* s,bool photo,bool recording){return recording?recordingValid(s,true):photo?photoValid(s):valid(s);}
// Select only the immutable world geometry for the current native capture.
// Native per-frame projection uniforms render it at XYZ with perspective;
// external polling is used once for capture, never to move a screen overlay.
bool routeMarkerVisible(State* s,void* r,ConfigSet* marker) {
    u32 seq=at<volatile u32>(r,8);
    if((seq&1) || at<volatile u32>(r,12)!=1 || at<void*>(r,16)!=s->context || at<void*>(r,24)!=s->player
        ||(!dynamicMarker(marker)&&(marker->revision!=at<u32>(r,68)||marker->scene!=at<void*>(r,32)
        ||!(marker->x==at<float>(r,72)&&marker->y==at<float>(r,76)&&marker->z==at<float>(r,80)))))return false;
    auto scene=(byte*)s->player+0x38+at<u64>(s->player,0x38);
    auto manager=at<void*>(s->context,0x878);
    auto camera=manager?at<void*>(manager,0x70):nullptr;
    if(!camera||camera!=at<void*>(r,40)||at<byte>(camera,0x38)!=4||at<byte>(camera,0x64)!=1
        ||at<void*>(camera,0x48)!=s->player||scene!=at<void*>(r,32))return false;
    auto wrapper=at<void*>(camera,0x88);
    if(!wrapper||at<void*>(wrapper,0x10)!=at<void*>(r,48))return false;
    auto map=at<byte*>(r,56);u32 hash=2166136261u;bool ended=false;
    if(!map)return false;
    for(u32 i=0;i<128;i++){byte c=map[i];if(!c||c==10){ended=i>13;break;}hash=(hash^c)*16777619u;}
    if(!ended||!at<u32>(r,64)||hash!=at<u32>(r,64))return false;
    u64 now=0,tick=at<u64>(r,88),frequency=at<u64>(r,96);auto counter=at<int(*)(u64*)>(r,104);
    if(!counter||!frequency||!counter(&now)||now<tick||now-tick>frequency+frequency/2)return false;
    return at<volatile u32>(r,8)==seq&&at<volatile u32>(r,12)==1&&s->focusShared==r;
}
bool focusVisible(State* s) {
    auto shared=s->focusShared;
    auto marker=s->markerConfig;
    if(shared&&marker&&at<u64>(shared,0)==0x31544B4D5452ull)return routeMarkerVisible(s,shared,marker);
    if(!shared || !marker || at<volatile i32>(shared,0)<=0 || at<volatile u32>(shared,120)!=0
        || at<void*>(shared,16)!=s->context || at<void*>(shared,24)!=s->player) return false;
    auto f=(byte*)shared+392;
    u32 sequence=at<volatile u32>(f,76);
    i32 enabled=at<volatile i32>(f,0);
    if((sequence&1) || (enabled!=1&&enabled!=2) || at<volatile u32>(f,12)!=1
        || at<u32>(f,8)!=at<u32>(f,72) || !at<void*>(f,16)
        || at<void*>(f,16)!=at<void*>(f,56)
        || at<void*>(f,40)!=s->context || at<void*>(f,48)!=s->player
        || (!dynamicMarker(marker)&&(marker->revision!=at<u32>(f,72) || marker->scene!=at<void*>(f,56)
        || !(marker->x==at<float>(f,84) && marker->y==at<float>(f,88) && marker->z==at<float>(f,92))))) return false;
    auto camera=at<void*>(at<void*>(s->context,0x878),0x70);
    if(!camera || at<byte>(camera,0x38)!=4 || at<void*>(f,32)!=camera) return false;
    auto wrapper=at<void*>(camera,0x88);
    if(!wrapper) return false;
    auto node=at<void*>(wrapper,0x10);
    if(!node || at<void*>(f,24)!=node) return false;
    u64 now=0,frequency=at<u64>(shared,128),tick=at<u64>(f,64);
    auto counter=at<int(*)(u64*)>(shared,64);
    if(!counter || !frequency || !counter(&now) || now<tick || now-tick>frequency/4) return false;
    float dx=at<float>(f,84)-at<float>(node,0x130),dy=at<float>(f,88)-at<float>(node,0x134),dz=at<float>(f,92)-at<float>(node,0x138);
    float nx=at<float>(node,0x140),ny=at<float>(node,0x144),nz=at<float>(node,0x148);
    float distance=dx*dx+dy*dy+dz*dz,length=nx*nx+ny*ny+nz*nz;
    float ex=nx-at<float>(f,108),ey=ny-at<float>(f,112),ez=nz-at<float>(f,116);
    if(!(distance>=0.0025f && distance<12000000000000.0f && length>0.99f && length<1.01f
        && ex*ex+ey*ey+ez*ez<0.00000001f)) return false;
    return at<volatile u32>(f,76)==sequence && at<volatile i32>(f,0)==enabled
        && at<volatile u32>(f,12)==1 && at<volatile i32>(shared,0)>0;
}
ConfigSet* selectedSet(State* s,bool photo,bool recording=false) {
    auto base=s->config;
    auto chosen=recording?s->recordingConfig:photo?s->photoConfig:s->markerConfig && s->markerBase==base && focusVisible(s) ? s->markerConfig : base;
    if(chosen&&(chosen->pad&0x40000000u)){
        auto subject=*(StencilSelection**)&chosen->z;
        u32 frame=at<u32>(s->renderer,0x17C0),maskFrame=0,count=subjectCount(subject);
        bool identity=count>0,recent=false;
        for(u32 n=0;n<count;n++){
            auto member=subjectAt(subject,n);
            bool live=member&&member->context==s->context&&member->localPlayer==s->player
                &&subjectSelectionValid(member,member->avatar);
            identity=identity&&live;
            u32 prepared=live?member->selectedFrame:0;
            // All selected avatars write ONE native stencil attachment. A
            // culled owner has no material preparation this frame; it must
            // not veto the current union drawn by the owners still in view.
            if(n==0||(u32)(frame-prepared)<(u32)(frame-maskFrame))maskFrame=prepared;
            recent=recent||(live&&(u32)(frame-prepared)<=2);
        }
        auto& sample=s->subjectSamples[recording?2:photo?1:0];
        sample.frame=frame;sample.maskFrame=maskFrame;
        sample.status=!identity?2:!recent?3:1;
        if(!identity)return *(ConfigSet**)&chosen->x;
        if(!recent){
            // Nobody was drawn (including the initial frame). Do not sample
            // old stencil data or expose the original environment. Production
            // publications provide a background-only, UI-preserving set.
            if(chosen->pad&0x20000000u){sample.status=4;return at<ConfigSet*>(chosen,160);}
            return *(ConfigSet**)&chosen->x;
        }
    }
    return chosen;
}
#include "CameraMarkerGpuNative.h"
// The create call normally writes to a native map node. During our own rebuild,
// redirect its output to a private slot, so the native cache is never replaced.
extern "C" __declspec(dllexport) i32 SceneCreate(void* device,u64 cache,u32 count,const PipelineInfo* info,void* allocator,u64* output,State* s) {
    auto real=*(Create*)(s->module+0x507AFB0);
    if (s->ownerThread!=__readgsqword(0x48) || !s->replacementModule)
        return real(device,cache,count,info,allocator,output);
    if (count!=1 || info->type!=28 || info->count>2 || info->count==0 || !*output) { s->error=10; return 0; }
    PipelineInfo copy=*info; Stage stages[2];
    u32 changed=0;
    for(u32 i=0;i<info->count;i++) { stages[i]=info->stages[i]; if(stages[i].stage==16) { stages[i].module=s->replacementModule; changed++; } }
    if(changed!=1) { s->error=11; return 0; }
    copy.stages=stages; s->created=0;
    auto gpu=markerGpu(s);
    if(gpu->buildingLayout)at<u64>(&copy,104)=gpu->buildingLayout;
    s->buildPhase=3;
    i32 result=real(device,cache,1,&copy,allocator,&s->created);
    s->buildPhase=4;
    if(result || !s->created) { s->created=0; s->error=result ? result : 12; }
    // Native assertions still see their original valid output. A failed custom
    // pipeline falls back to that original handle without suppressing game work.
    return 0;
}
void increment(volatile u64& value) { _InterlockedIncrement64((volatile long long*)&value); }
Config* configuration(State* s, ConfigSet* set, u32 program, bool photo=false) {
    if(!set || set->count>16) return nullptr;
    auto entry=(byte*)at<void*>(s->backend,0xF48)+program*0x1A8ull;
    auto window=at<void*>(s->context,0x90);
    for(u32 i=0;i<set->count;i++) {
        auto cfg=set->entries[i];
        if(cfg && cfg->program==program && cfg->originalModule==at<u64>(entry,0x88)
            && (photo || (cfg->width==(u32)at<float>(window,0xBC0) && cfg->height==(u32)at<float>(window,0xBC4)))) return cfg;
    }
    return nullptr;
}
Cache& cacheAt(State* s,u32 index) {
    return index<128 ? s->cache[index] : index<512 ? s->overflow[index-128] : s->extended[index-512];
}
u32 cacheLimit(State* s) {
    u32 limit=s->cacheLimit;
    return limit>=512 && limit<=4096 ? limit : 512;
}
u64 cached(State* s, Config* cfg, u64 original, u64 pass, u64 device, u32 descriptor) {
    // Entries are immutable. The creator publishes the count with a full memory
    // barrier only after writing the complete entry; readers never take busy.
    u32 count=s->cacheCount;
    for(u32 i=0;i<count && i<cacheLimit(s);i++) {
        auto& c=cacheAt(s,i);
        if(c.key==cfg->key && c.original==original && c.renderpass==pass && c.device==device && c.descriptor==descriptor) return c.custom;
    }
    return 0;
}
extern "C" __declspec(dllexport) void SceneBind(State* s,void* command,void* renderpass,void* node,u32 descriptor) {
    auto real=*(Bind*)(s->module+0x507AE20);
    u64 original=at<u64>(node,0x18), selected=original; increment(s->binds);
    ConfigSet* set=nullptr;
    u32 selectedProgram=0;
    bool photo=false,recording=false;
    if(owner(s)) {
        auto backend=s->backend;
        if(descriptor<at<u32>(backend,0xDE0)
            && (at<u32*>(backend,0xDF0)[descriptor/32] & (1u<<(descriptor%32)))) {
            u32 program=at<u32>((byte*)at<void*>(backend,0xDE8)+descriptor*0x108ull,0);
            if(program<1024 && ((s->photoMailbox && at<u64>(s->photoMailbox,32)) || recordingValid(s)))
                _InterlockedIncrement((volatile long*)&s->pendingPrograms[program]);
            photo=program==s->photoPrograms[0] || program==s->photoPrograms[1] || program==s->photoPrograms[2] || program==s->photoPrograms[3];
            bool movie=false;
            for(u32 i=0;i<6;i++)if(s->moviePrograms[i]==program)movie=true;
            recording=movie||(photo&&!photoValid(s)&&recordingValid(s));
            bool allowed=captureValid(s,photo,recording);
            if(recording)increment(s->recordingBinds);
            if(photo) {
                increment(s->photoBinds); if(allowed) increment(s->photoEligible);
                s->photoPending=s->photoMailbox ? at<u64>(s->photoMailbox,32) : 0;
                s->photoAge=(u32)(at<u32>(s->renderer,0x17C0)-s->photoFrame);
                s->photoConfigAtBind=(u64)s->photoConfig;
                s->photoFrameAtBind=at<u32>(s->renderer,0x17C0);
                s->photoClock=((Clock)s->clock)();
            }
            if(!photo && !movie && allowed) {
                allowed=false;
                for(u32 i=0;i<s->allowedCount && i<8;i++) if(s->allowedPrograms[i]==program) allowed=true;
            }
            if(allowed && program<at<u32>(backend,0xF40)
                && (at<u32*>(backend,0xF50)[program/32] & (1u<<(program%32)))) {
                s->requestedProgram=program; increment(s->eligible);
                selectedProgram=program;
                s->lastProgram=program; s->lastFrame=at<u32>(s->renderer,0x17C0);
                set=selectedSet(s,photo,recording);
                u64 markerLayout=0;
                if(!photo&&!recording&&dynamicMarker(set)){
                    markerLayout=prepareMarker(s,command,descriptor);
                    if(!markerLayout)set=s->config;
                }
                auto cfg=configuration(s,set,program,photo||recording);
                if(cfg) {
                    u64 device=at<u64>(backend,0x2040), pass=at<u64>(renderpass,0x68);
                    u64 hit=cached(s,cfg,original,pass,device,descriptor);
                    if(hit) { selected=hit; increment(s->cacheHits); }
                    else if(_InterlockedCompareExchange(&s->busy,1,0)==0) {
                        // Detachment or a new publication may have happened while
                        // acquiring the creation lock. Never start a late rebuild.
                        if(captureValid(s,photo,recording) && (selectedSet(s,photo,recording)==set||(!photo&&s->config==set))
                            && configuration(s,set,program,photo||recording)==cfg) {
                            hit=cached(s,cfg,original,pass,device,descriptor);
                            if(hit) { selected=hit; increment(s->cacheHits); }
                            else if(s->cacheCount<cacheLimit(s) && (s->error==0 || s->error==14)) {
                                // Only the render thread holding busy can clear a
                                // capacity error after an external limit increase.
                                if(s->error==14) s->error=0;
                                increment(s->cacheMiss);
                                s->buildThread=__readgsqword(0x48);
                                s->buildStarted=((Clock)s->clock)();
                                s->buildPhase=1;
                                ModuleInfo mi={15,0,nullptr,0,0,cfg->bytes,cfg->code};
                                u64 shader=0;
                                i32 result=(*(CreateModule*)(s->module+0x507AFF8))((void*)device,&mi,nullptr,&shader);
                                if(result==0 && shader) {
                                    s->replacementModule=shader; s->ownerThread=__readgsqword(0x48); s->created=0;
                                    markerGpu(s)->buildingLayout=markerLayout;
                                    s->buildPhase=2;
                                    ((Rebuild)(s->module+0x1FD4EC0))(backend,renderpass,descriptor);
                                    s->replacementModule=0; s->ownerThread=0;
                                    markerGpu(s)->buildingLayout=0;
                                    s->buildPhase=5;
                                    (*(DestroyModule*)(s->module+0x507B098))((void*)device,shader,nullptr);
                                    if(s->created) {
                                        selected=s->created; u32 count=s->cacheCount;
                                        cacheAt(s,count)={cfg->key,original,pass,device,selected,descriptor,0};
                                        _InterlockedExchange((volatile long*)&s->cacheCount,count+1);
                                    }
                                } else s->error=result ? result : 13;
                                s->buildFinished=((Clock)s->clock)();
                                s->buildPhase=0;
                            } else if(s->cacheCount>=cacheLimit(s) && s->error==0) s->error=14;
                        }
                        _InterlockedExchange(&s->busy,0);
                    } else {
                        increment(s->lockMiss);
                        hit=cached(s,cfg,original,pass,device,descriptor);
                        if(hit) { selected=hit; increment(s->cacheHits); }
                        else increment(s->eligibleLockMiss);
                    }
                } else increment(s->configMiss);
            }
        }
    } else increment(s->invalid);
    bool ready=selected!=original && captureValid(s,photo,recording)
        && (selectedSet(s,photo,recording)==set||(!photo&&s->config==set));
    if(!ready && !photo && !recording && selected!=original && set && valid(s) && set!=s->config) {
        // Focus can expire between selection and bind. Keep cached ratio and
        // grading rather than flashing the unprocessed native scene for a frame.
        auto base=s->config;
        auto cfg=configuration(s,base,selectedProgram);
        if(cfg) {
            u64 hit=cached(s,cfg,original,at<u64>(renderpass,0x68),at<u64>(s->backend,0x2040),descriptor);
            if(hit && valid(s) && s->config==base) { selected=hit;set=base;ready=true; }
        }
    }
    if(ready) {
        if(!photo&&dynamicMarker(set)&&!bindMarker(s,command,descriptor)){
            auto base=s->config;auto cfg=configuration(s,base,selectedProgram);
            u64 fallback=cfg?cached(s,cfg,original,at<u64>(renderpass,0x68),at<u64>(s->backend,0x2040),descriptor):0;
            selected=fallback?fallback:original;set=base;ready=fallback!=0;
        }
    }
    if(ready) {
        increment(s->applied); s->lastKey=(u64)set; s->lastApplyTick=((Clock)s->clock)();
        if(photo) increment(s->photoApplied);
        if(recording)increment(s->recordingApplied);
    } else selected=original;
    real(at<void*>(command,8),0,selected);
}

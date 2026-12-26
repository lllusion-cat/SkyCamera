// Diagnostic only: count native program bindings, then bind the unmodified
// native pipeline. No GPU allocation, waiting, shader replacement or draw call.
using u32=unsigned int; using u64=unsigned long long; using byte=unsigned char;
extern "C" long _InterlockedCompareExchange(long volatile*,long,long);
extern "C" long _InterlockedExchange(long volatile*,long);
extern "C" long _InterlockedIncrement(long volatile*);
#pragma intrinsic(_InterlockedCompareExchange,_InterlockedExchange,_InterlockedIncrement)
template<class T>T& at(void* p,u64 n){return *(T*)((byte*)p+n);}
struct SubjectState {
    u64 module; void* context; void* player; void* renderer; void* backend;
    volatile u32 enabled,frame; volatile long busy; volatile u32 requestedBatch;
    u64 total; u64 counts[4096]; u32 descriptors[4096];
    volatile u32 sampleCount,publishedBatch; u64 reserved;
    struct Sample { u32 frame, program; u64 group, signature; u64 data[66]; u64 constants[16]; } samples[256];
};
static_assert(sizeof(SubjectState::Sample)==680 && sizeof(SubjectState)==223312);
using Bind=void(*)(void*,u32,u64);
extern "C" __declspec(dllexport) void SubjectObserve(SubjectState* s,void* command,void*,void* node,u32 descriptor) {
    auto real=*(Bind*)(s->module+0x507AE20);
    if(s->enabled &&*(void**)(s->module+0x4728460)==s->context
        &&at<void*>(s->context,0x1C0)==s->renderer
        &&at<void*>(s->renderer,0x1840)==s->backend
        &&(u32)(at<u32>(s->renderer,0x17C0)-s->frame)<600
        &&(byte*)at<void*>(s->context,0x330)+0x30==s->player
        &&at<byte>(s->player,0xB930)==1) {
        auto backend=s->backend;
        if(descriptor<at<u32>(backend,0xDE0)
            &&(at<u32*>(backend,0xDF0)[descriptor/32]&(1u<<(descriptor%32)))) {
            u32 program=at<u32>((byte*)at<void*>(backend,0xDE8)+descriptor*0x108ull,0);
            if(program<4096&&_InterlockedCompareExchange(&s->busy,1,0)==0){
                s->total++;s->counts[program]++;s->descriptors[program]=descriptor;
                _InterlockedExchange(&s->busy,0);
            }
        }
    }
    real(at<void*>(command,8),0,at<u64>(node,0x18));
}

// Observe the native resource group immediately before the game's own update.
// All ten original arguments are forwarded unchanged. The 0x210-byte group
// belongs to the native validated material pool; no guessed pointers are read.
using Uniform=u64(*)(u64,void*,void*,u64,u64,u64,u64,u64,u64,u64);
extern "C" __declspec(dllexport) u64 SubjectUniform(u64 a,void* group,void* layout,u64 d,u64 e,u64 f,u64 g,u64 h,u64 i,u64 j,SubjectState* s) {
    if(s->enabled && *(void**)(s->module+0x4728460)==s->context
        &&at<void*>(s->context,0x1C0)==s->renderer &&at<void*>(s->renderer,0x1840)==s->backend
        &&(u32)(at<u32>(s->renderer,0x17C0)-s->frame)<600
        &&(byte*)at<void*>(s->context,0x330)+0x30==s->player &&at<byte>(s->player,0xB930)==1) {
        auto backend=s->backend;
        u64 relative=(u64)layout-(u64)at<void*>(backend,0xF48);
        u32 program=(u32)(relative/0x1A8),member=(u32)(relative%0x1A8);
        u64 offset=(u64)group-(u64)at<void*>(backend,0x1098);
        u32 material=(u32)(offset/0x848),part=(u32)(offset%0x848);
        if(program<4096 &&program<at<u32>(backend,0xF40) &&(member==8||member==0x88)
            &&(at<u32*>(backend,0xF50)[program/32]&(1u<<(program%32)))
            &&material<at<u32>(backend,0x1090) &&part<=0x630&&part%0x210==0
            &&(at<u32*>(backend,0x10A0)[material/32]&(1u<<(material%32)))
            &&_InterlockedCompareExchange(&s->busy,1,0)==0) {
            if(s->requestedBatch!=s->publishedBatch) {
                _InterlockedExchange((volatile long*)&s->sampleCount,0);
                _InterlockedExchange((volatile long*)&s->publishedBatch,s->requestedBatch);
            }
            // Only capture explicitly selected avatar programs, never UI/text.
            if(s->descriptors[program]==0x5355424A &&s->sampleCount<256) {
                u64 signature=14695981039346656037ull;
                for(u32 n=0;n<66;n++)signature=(signature^at<u64>(group,n*8))*1099511628211ull;
                bool duplicate=false;
                for(u32 n=0;n<s->sampleCount;n++)if(s->samples[n].program==program&&s->samples[n].signature==signature){duplicate=true;break;}
                if(!duplicate){auto& sample=s->samples[s->sampleCount];sample.frame=at<u32>(s->renderer,0x17C0);
                    sample.program=program;sample.group=(u64)group;sample.signature=signature;
                    for(u32 n=0;n<66;n++)sample.data[n]=at<u64>(group,n*8);
                    for(u32 n=0;n<16;n++)sample.constants[n]=0;
                    u32 uniform=at<u32>(group,0x80);
                    u64 offset=at<u64>(group,0xC0),range=at<u64>(group,0x140);
                    if(member==8&&uniform<at<u32>(backend,0xFB0)&&offset<16384&&range>=128&&range<=512
                        &&(at<u32*>(backend,0xFC0)[uniform/32]&(1u<<(uniform%32)))) {
                        void* mapped=at<void*>((byte*)at<void*>(backend,0xFB8)+uniform*0x38ull,0);
                        if((u64)mapped>=65536&&(u64)mapped<0x7FFFFFFF0000ull)
                            for(u32 n=0;n<16;n++)sample.constants[n]=at<u64>(mapped,offset+n*8);
                    }
                    _InterlockedExchange((volatile long*)&s->sampleCount,s->sampleCount+1);
                }
            }
            _InterlockedExchange(&s->busy,0);
        }
    }
    return ((Uniform)s->reserved)(a,group,layout,d,e,f,g,h,i,j);
}

// Explicit stencil experiment. Only overrides the native per-avatar render
// argument, never a player's flags, materials, transform or gameplay state.
// The avatar manager owns exactly 16 render slots. A render slot's +16148
// owner is compared to the selected live player, not to a nearby coordinate.
#include "CameraSubjectSelectionNative.h"
#include "CameraSubjectPropNative.h"
extern "C" __declspec(dllexport) u32 SubjectStencil(StencilSelection* s,void* avatar,u32 original) {
    auto publication=s;
    s=nullptr;
    for(u32 n=0;n<subjectCount(publication);n++){
        auto candidate=subjectAt(publication,n);
        if(candidate&&candidate->avatar==avatar){s=candidate;break;}
    }
    if(!s)return original;
    _InterlockedIncrement(&s->calls);
    if(!s->enabled||avatar!=s->avatar)return original;
    if(!subjectSelectionValid(s,avatar)){_InterlockedIncrement(&s->rejected);return original;}
    s->selectedFrame=at<u32>(s->renderer,0x17C0);
    _InterlockedIncrement(&s->selected);return 128;
}

// Explicit diagnostic: associate the native stencil material preparation with
// its selected render owner. Forward the original ten arguments and result.
// The immutable identity record stays alive after this observer is detached.
struct SubjectCoverageState {
    StencilSelection* selection;
    volatile long enabled,calls,matched;
    volatile u32 frame,program,part;
    Uniform original;
};
static_assert(sizeof(SubjectCoverageState)==40);
extern "C" __declspec(dllexport) u64 SubjectCoverage(u64 a,void* group,void* layout,u64 d,u64 e,u64 f,u64 g,u64 h,u64 i,u64 j,SubjectCoverageState* state) {
    u64 result=state->original(a,group,layout,d,e,f,g,h,i,j);
    if(!state->enabled)return result;
    _InterlockedIncrement(&state->calls);
    auto publication=state->selection;
    for(u32 index=0;index<subjectCount(publication);index++){
    auto s=subjectAt(publication,index);
    if(!s||!subjectSelectionValid(s,s->avatar))continue;
    auto backend=at<void*>(s->renderer,0x1840);
    if(backend!=*(void**)(s->module+0x4868340))return result;
    u64 groupOffset=(u64)group-(u64)at<void*>(backend,0x1098);
    u32 material=(u32)(groupOffset/0x848),member=(u32)(groupOffset%0x848);
    u64 layoutOffset=(u64)layout-(u64)at<void*>(backend,0xF48);
    u32 program=(u32)(layoutOffset/0x1A8),stage=(u32)(layoutOffset%0x1A8);
    if(groupOffset/0x848>=at<u32>(backend,0x1090)||member>0x630||member%0x210
        ||layoutOffset/0x1A8>=at<u32>(backend,0xF40)||(stage!=8&&stage!=0x88)
        ||!(at<u32*>(backend,0x10A0)[material/32]&(1u<<(material%32)))
        ||!(at<u32*>(backend,0xF50)[program/32]&(1u<<(program%32))))return result;
    u32 count=at<u32>(s->avatar,0x11CD0);
    if(count>14)return result;
    for(u32 part=0;part<count;part++){
        auto stencil=(byte*)s->avatar+part*0x1450+6*0x1F0;
        if(at<byte>(stencil,0x1E5)!=1||at<u32>(stencil,0xB8)!=program||at<u32>(stencil,0xC0)!=material)continue;
        if(!subjectSelectionValid(s,s->avatar)||!state->enabled)return result;
        state->frame=at<u32>(s->renderer,0x17C0);state->program=program;state->part=part;
        s->selectedFrame=state->frame;
        _InterlockedIncrement(&state->matched);break;
    }
    }
    return result;
}

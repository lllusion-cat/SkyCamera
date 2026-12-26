// Only the selected avatar's native reading-action attachment is eligible.
// Never infer ownership from position, a shared mesh, or a shader name alone.
using PropUpdate=u64(*)(void*,void*);
using PropPrepare=u64(*)(void*,void*,void*,const char*,void*,u64,u64);
using PropPipeline=void*(*)(void*,u32);
using PropUniform=void(*)(void*,u32,const char*,const void*,u32);
using PropRelease=void(*)(void*);
struct SubjectPropRecord {
    void* prop; void* link; void* materials; void* parts[8];
    u32 count; volatile u32 active;
};
static_assert(sizeof(SubjectPropRecord)==96);
struct SubjectPropState {
    StencilSelection* selection; PropUpdate original;
    PropPrepare prepare; PropPipeline pipeline; PropUniform uniform;
    volatile u32 enabled; volatile long busy,calls,matched,pending;
    u32 count,prepared,rejected; PropRelease release; SubjectPropRecord records[64];
};
static_assert(sizeof(SubjectPropState)==6224);
static bool subjectReadingProp(StencilSelection* s,void* prop){
    if(!subjectSelectionValid(s,s->avatar))return false;
    auto target=s->target;
    u32 bucket=((u32)(u64)((byte*)target+0x40)>>9)&0x18;
    auto animation=at<void*>(target,0x40+bucket);
    if((u64)animation<65536||at<void*>(animation,0x53F8)!=target)return false;
    for(u32 n=0;n<2;n++){
        auto event=(byte*)animation+0x3398+n*0x38;
        if(at<byte>(event,0)!=1||at<void*>(event,0x10)!=(void*)(s->module+0x380B376)
            ||at<void*>(animation,0x5390+n*0x30)!=prop)continue;
        if(at<u64>(prop,0)!=s->module+0x241B510)return false;
        const char* expected="Prop_AP24EmoteBook";
        for(u32 k=0;k<=18;k++)if(at<byte>(prop,0x70+k)!=(byte)expected[k])return false;
        return true;
    }
    return false;
}
extern "C" __declspec(dllexport) u32 SubjectPropSelected(StencilSelection* publication,void* prop){
    if(!prop)return 0;
    for(u32 n=0;n<subjectCount(publication);n++){
        auto s=subjectAt(publication,n);
        if(s&&subjectReadingProp(s,prop))return n+1;
    }
    return 0;
}
// Executes on the game's own model-update thread. Native APIs create and own
// the extra pass; no GPU handles, transforms or shared asset data are copied.
extern "C" __declspec(dllexport) u64 SubjectPropUpdate(void* prop,void* frame,SubjectPropState* state){
    _InterlockedIncrement(&state->calls);
    if(_InterlockedCompareExchange(&state->busy,1,0)!=0)return state->original(prop,frame);
    u32 selected=state->enabled?SubjectPropSelected(state->selection,prop):0;
    auto s=selected?subjectAt(state->selection,selected-1):nullptr;
    SubjectPropRecord* record=nullptr;
    for(u32 n=0;n<state->count&&n<64;n++){
        auto& r=state->records[n];
        if(r.prop!=prop)continue;
        if(r.link==at<void*>(prop,0x18)&&r.materials==at<void*>(prop,0x2B0)){record=&r;break;}
        // A replaced native resource set no longer contains our old pass.
        if(r.active){r.active=0;state->pending--;}
    }
    if(record&&record->active&&!selected){
        bool same=record->count==at<byte>(prop,0x33D)&&record->count<=8;
        for(u32 n=0;same&&n<record->count;n++)same=at<void*>(record->materials,n*8)==record->parts[n];
        if(same){
            for(u32 n=0;n<record->count;n++)state->release(record->parts[n]);
            at<byte>(prop,0x140)=0;
            record->active=0;state->pending--;
        }else state->rejected++;
    }
    if(selected){
        _InterlockedIncrement(&state->matched);
        u32 count=at<byte>(prop,0x33D);
        auto materials=at<void*>(prop,0x2B0);
        bool ready=at<byte>(prop,0x34D)==1&&at<byte>(prop,0x34E)==0&&count>0&&count<=8
            &&materials&&at<void*>(prop,0x260)&&at<byte>(prop,0x140)<=1;
        if(!record&&ready&&at<byte>(prop,0x140)==0&&state->count<64){
            for(u32 n=0;n<count;n++){
                auto part=at<void*>(materials,n*8);
                if(!part||at<byte>(part,0x1E5)!=0)ready=false;
            }
            if(ready){
                record=&state->records[state->count++];record->prop=prop;record->link=at<void*>(prop,0x18);
                record->materials=materials;record->count=count;
                for(u32 n=0;n<count;n++)record->parts[n]=at<void*>(materials,n*8);
            }
        }
        if(record&&ready){
            ready=record->count==count;
            for(u32 n=0;ready&&n<count;n++)ready=record->parts[n]==at<void*>(materials,n*8);
        }
        if(record&&ready){
            for(u32 n=0;n<count;n++)if(at<byte>(record->parts[n],0x1E5)==0){
                auto model=at<void*>(at<void*>(prop,0x260),n*8);
                if(!model||at<u32>(model,0x30)>4095){ready=false;break;}
                auto mesh=at<void*>(at<void*>(model,0),0x50);
                if(!mesh){ready=false;break;}
                mesh=(byte*)mesh+at<u32>(model,0x30)*0x130ull;
                auto pipeline=state->pipeline(at<void*>(s->context,0x1B0),10);
                state->prepare(record->parts[n],mesh,at<void*>(s->context,0x198),"CustomStencil",pipeline,9,0);
                state->prepared++;
                if(at<byte>(record->parts[n],0x1E5)!=1){ready=false;break;}
            }
            if(ready&&!record->active){at<byte>(prop,0x140)=1;record->active=1;state->pending++;}
            if(!ready&&!record->active){
                for(u32 n=0;n<count;n++)state->release(record->parts[n]);
                state->rejected++;
            }
        }
    }
    u64 result=state->original(prop,frame);
    if(record&&record->active&&selected){
        u32 value=128;state->uniform(prop,6,"u_stencil",&value,1);
    }
    _InterlockedExchange(&state->busy,0);
    return result;
}

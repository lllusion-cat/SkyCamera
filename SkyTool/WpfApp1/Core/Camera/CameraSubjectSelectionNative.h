// Included by both the native stencil request and the scene compositor.
// Validity comes from the selected live object's identity and its native owner.
struct StencilSelection {
    u64 module; void* context; void* localPlayer; void* renderer; void* manager;
    void* target; void* avatar; void* scene; byte* map;
    u32 slot,local,identity[4];
    volatile u32 enabled,frame; u32 mapHash,renderSlot;
    volatile long calls,selected,rejected; volatile u32 selectedFrame;
};
static_assert(sizeof(StencilSelection)==128);
// Tagged immutable group; legacy single-owner records remain accepted by
// diagnostics. Disabling the publication takes effect for every member.
struct SubjectGroup { u64 magic; u32 count; volatile u32 enabled; StencilSelection* entries[16]; };
static_assert(sizeof(SubjectGroup)==144);
static u32 subjectCount(StencilSelection* publication){
    if(!publication)return 0;
    if(publication->module!=0x5355424A47525031ull)return 1;
    auto group=(SubjectGroup*)publication;
    return group->enabled&&group->count>0&&group->count<=16?group->count:0;
}
static StencilSelection* subjectAt(StencilSelection* publication,u32 index){
    if(!publication)return nullptr;
    if(publication->module!=0x5355424A47525031ull)return index==0?publication:nullptr;
    auto group=(SubjectGroup*)publication;
    return group->enabled&&index<group->count&&group->count<=16?group->entries[index]:nullptr;
}
static bool subjectSelectionValid(StencilSelection* s,void* avatar){
    if(!s||!s->enabled||avatar!=s->avatar)return false;
    auto context=s->context; auto manager=s->manager; auto target=s->target;
    bool valid=*(void**)(s->module+0x4728460)==context
        &&at<void*>(context,0x330)==manager &&(byte*)manager+0x30==s->localPlayer
        &&at<void*>(context,0x1C0)==s->renderer
        &&(u32)(at<u32>(s->renderer,0x17C0)-s->frame)<300
        &&s->slot<63 &&s->renderSlot<16 &&s->local==(s->slot==0?1u:0u)
        &&target==(byte*)manager+0x30+s->slot*0x10D60ull
        &&at<void*>(manager,0x424AD0+s->renderSlot*8ull)==avatar
        &&at<void*>(avatar,0x16148)==target
        &&at<u64>(target,0)==s->module+0x2495CC0
        &&at<byte>(target,0xB930)==s->local
        &&(at<unsigned short>(target,0x10AE0)&0x18)==8
        &&at<unsigned short>(target,0x10AE2)==s->slot
        &&at<u32>(target,0xB934)==s->identity[0] &&at<u32>(target,0xB938)==s->identity[1]
        &&at<u32>(target,0xB93C)==s->identity[2] &&at<u32>(target,0xB940)==s->identity[3]
        &&(byte*)s->localPlayer+0x38+at<u64>(s->localPlayer,0x38)==s->scene;
    u32 hash=2166136261u;bool ended=false;
    if(valid&&s->map)for(u32 n=0;n<128;n++){
        byte c=s->map[n];if(!c||c==10){ended=n>13;break;}hash=(hash^c)*16777619u;
    }
    return valid&&ended&&s->mapHash&&hash==s->mapHash&&s->enabled;
}

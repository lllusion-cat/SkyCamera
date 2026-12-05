// A dedicated uniform set carries marker coordinates. Moving a world target
// never recompiles SPIR-V or creates another graphics pipeline. The two native
// descriptor sets and their empty push-constant ranges are preserved verbatim.
struct MarkerGpu {
    volatile long busy; u32 failed;
    u64 buffer,memory;void* mapped;u64 setLayout,pool,sets[3];
    u32 frames[3],written[3];u64 originals[16],layouts[16];u32 count,initialized;
    float x,y,z;u32 pad;u64 tick,scene,buildingLayout;
};
static_assert(sizeof(MarkerGpu)<=1024);
static MarkerGpu* markerGpu(State* s){return (MarkerGpu*)s->markerGpu;}
template<class T>static T markerApi(State* s,u64 rva){return *(T*)(s->module+rva);}
struct MarkerBufferInfo{u32 type,pad;void* next;u32 flags,pad2;u64 size;u32 usage,sharing,count,pad3;void* families;};
struct MarkerRequirements{u64 size,alignment;u32 types,pad;};
struct MarkerAllocation{u32 type,pad;void* next;u64 size;u32 index,pad2;};
struct MarkerBinding{u32 binding,type,count,stages;void* samplers;};
struct MarkerSetInfo{u32 type,pad;void* next;u32 flags,count;MarkerBinding* bindings;};
struct MarkerPoolSize{u32 type,count;};
struct MarkerPoolInfo{u32 type,pad;void* next;u32 flags,maxSets,count,pad2;MarkerPoolSize* sizes;};
struct MarkerSets{u32 type,pad;void* next;u64 pool;u32 count,pad2;u64* layouts;};
struct MarkerBufferRange{u64 buffer,offset,range;};
struct MarkerWrite{u32 type,pad;void* next;u64 set;u32 binding,array,count,descriptor;void* image;MarkerBufferRange* buffer;void* texel;};
struct MarkerLayoutInfo{u32 type,pad;void* next;u32 flags,count;u64* sets;u32 ranges,pad2;void* push;};
using MarkerCreateBuffer=i32(*)(u64,const MarkerBufferInfo*,void*,u64*);
using MarkerGetRequirements=void(*)(u64,u64,MarkerRequirements*);
using MarkerGetMemory=void(*)(void*,void*);
using MarkerAllocate=i32(*)(u64,const MarkerAllocation*,void*,u64*);
using MarkerBindMemory=i32(*)(u64,u64,u64,u64);
using MarkerMap=i32(*)(u64,u64,u64,u64,u32,void**);
using MarkerCreateSet=i32(*)(u64,const MarkerSetInfo*,void*,u64*);
using MarkerCreatePool=i32(*)(u64,const MarkerPoolInfo*,void*,u64*);
using MarkerAllocateSets=i32(*)(u64,const MarkerSets*,u64*);
using MarkerWriteSets=void(*)(u64,u32,const MarkerWrite*,u32,void*);
using MarkerCreateLayout=i32(*)(u64,const MarkerLayoutInfo*,void*,u64*);
using MarkerBindSets=void(*)(void*,u32,u64,u32,u32,const u64*,u32,void*);
static bool createMarkerUniform(State* s,MarkerGpu* g){
    u64 device=at<u64>(s->backend,0x2040);void* physical=at<void*>(s->backend,0x1E30);
    if(!device||!physical)return false;
    MarkerBufferInfo info={12,0,nullptr,0,0,24576,16,0,0,0,nullptr};
    if(markerApi<MarkerCreateBuffer>(s,0x507AF60)(device,&info,nullptr,&g->buffer))return false;
    MarkerRequirements req={};markerApi<MarkerGetRequirements>(s,0x507B0F8)(device,g->buffer,&req);
    byte props[520];markerApi<MarkerGetMemory>(s,0x507B158)(physical,props);
    u32 types=at<u32>(props,0),index=32;
    if(types>32||req.size<24576)return false;
    for(u32 i=0;i<types;i++)if((req.types&(1u<<i))&&(at<u32>(props,4+8*i)&6)==6){index=i;break;}
    if(index==32)return false;
    MarkerAllocation alloc={5,0,nullptr,req.size,index,0};
    if(markerApi<MarkerAllocate>(s,0x507ADE0)(device,&alloc,nullptr,&g->memory)
        ||markerApi<MarkerBindMemory>(s,0x507ADF0)(device,g->buffer,g->memory,0)
        ||markerApi<MarkerMap>(s,0x507B198)(device,g->memory,0,req.size,0,&g->mapped))return false;
    MarkerBinding binding={0,6,1,16,nullptr};MarkerSetInfo setInfo={32,0,nullptr,0,1,&binding};
    if(markerApi<MarkerCreateSet>(s,0x507AF88)(device,&setInfo,nullptr,&g->setLayout))return false;
    MarkerPoolSize size={6,3};MarkerPoolInfo pool={33,0,nullptr,0,3,1,0,&size};
    if(markerApi<MarkerCreatePool>(s,0x507AF80)(device,&pool,nullptr,&g->pool))return false;
    u64 layouts[3]={g->setLayout,g->setLayout,g->setLayout};MarkerSets sets={34,0,nullptr,g->pool,3,0,layouts};
    if(markerApi<MarkerAllocateSets>(s,0x507ADD8)(device,&sets,g->sets))return false;
    for(u32 i=0;i<3;i++){
        MarkerBufferRange range={g->buffer,i*8192ull,6176};MarkerWrite write={35,0,nullptr,g->sets[i],0,0,1,6,nullptr,&range,nullptr};
        markerApi<MarkerWriteSets>(s,0x507B1F8)(device,1,&write,0,nullptr);
    }
    return true;
}
static u64 markerLayout(State* s,MarkerGpu* g,u32 descriptor,bool create){
    auto backend=s->backend;
    if(descriptor>=at<u32>(backend,0xDE0))return 0;
    auto entry=(byte*)at<void*>(backend,0xDE8)+descriptor*0x108ull;
    u32 id=at<u32>(entry,0xFC);
    auto groups=(byte*)backend+0xD58;
    if(id>=at<u32>(groups,0x18)||!(at<u32*>(groups,0x28)[id/32]&(1u<<(id%32))))return 0;
    auto group=(byte*)at<void*>(groups,0x20)+id*0x1B8ull;
    // +190 contains native resource-lifetime kinds (the live display group
    // uses 0,3), not Vulkan set numbers. The native layout builder appends
    // the +194 layout handles in order and takes its count from +1B1.
    if(at<byte>(group,0x1B1)!=2)return 0;
    u64 original=at<u64>(group,0x1A8);
    for(u32 i=0;i<g->count;i++)if(g->originals[i]==original)return g->layouts[i];
    if(!create||g->count>=16)return 0;
    u64 layouts[3]={0,0,g->setLayout};
    for(u32 i=0;i<2;i++){
        u32 set=at<u32>(group,0x194+i*4);
        if(set>=at<u32>(backend,0x21B8)||!(at<u32*>(backend,0x21C8)[set/32]&(1u<<(set%32))))return 0;
        layouts[i]=at<u64>((byte*)at<void*>(backend,0x21C0)+set*96ull,0x18);if(!layouts[i])return 0;
    }
    MarkerLayoutInfo info={30,0,nullptr,0,3,layouts,0,0,nullptr};u64 result=0;
    if(markerApi<MarkerCreateLayout>(s,0x507AFD0)(at<u64>(backend,0x2040),&info,nullptr,&result)||!result)return 0;
    g->originals[g->count]=original;g->layouts[g->count++]=result;return result;
}
static bool markerPosition(State* s,float& x,float& y,float& z,u64& scene){
    auto shared=s->focusShared;if(!shared||!focusVisible(s))return false;
    bool route=at<u64>(shared,0)==0x31544B4D5452ull;
    auto data=route?(byte*)shared:(byte*)shared+392;
    u32 sequence=at<volatile u32>(data,route?8:76);
    x=at<float>(data,route?72:84);y=at<float>(data,route?76:88);z=at<float>(data,route?80:92);
    scene=at<u64>(data,route?32:56);
    return !(sequence&1)&&sequence==at<volatile u32>(data,route?8:76)&&focusVisible(s)
        &&x>=-2000000&&x<=2000000&&y>=-2000000&&y<=2000000&&z>=-2000000&&z<=2000000;
}
static u64 prepareMarker(State* s,void*,u32 descriptor){
    auto g=markerGpu(s);if(g->failed||_InterlockedCompareExchange(&g->busy,1,0)!=0)return 0;
    u64 layout=0;
    if(!g->mapped&&!createMarkerUniform(s,g))g->failed=1;
    if(!g->failed){
        layout=markerLayout(s,g,descriptor,true);
        u32 slot=at<u32>(s->backend,0x2190),frame=at<u32>(s->renderer,0x17C0);
        // The native renderer waits this exact slot's fence at 1FC9400 before
        // recording; +50 is cleared there. Three independently bound uniform
        // regions retain in-flight GPU data until the native slot is retired.
        if(slot>=3||at<byte>(s->backend,0x2220+slot*0x58+0x50)!=0)layout=0;
        else if(layout&&(!g->written[slot]||g->frames[slot]!=frame)){
            float x=0,y=0,z=0;u64 scene=0;
            if(!markerPosition(s,x,y,z,scene))layout=0;
            else{
                u64 now=((Clock)s->clock)();
                // Fixed focus geometry must match its captured XYZ immediately,
                // including when changing from a route preview or retargeting.
                // Only interactive route targets have a dragging trajectory.
                bool routeMarker=at<u64>(s->focusShared,0)==0x31544B4D5452ull;
                if(!routeMarker||!g->initialized||g->scene!=scene||now<g->tick||now-g->tick>250){g->x=x;g->y=y;g->z=z;}
                else{float dt=(float)(now-g->tick),a=dt/(70+dt);g->x+=(x-g->x)*a;g->y+=(y-g->y)*a;g->z+=(z-g->z)*a;
                    float dx=g->x-x,dy=g->y-y,dz=g->z-z;if(dx*dx+dy*dy+dz*dz<0.00000001f){g->x=x;g->y=y;g->z=z;}}
                g->tick=now;g->scene=scene;g->initialized=1;
                auto output=(float*)((byte*)g->mapped+slot*8192);output[0]=g->x;output[1]=g->y;output[2]=g->z;output[3]=0;
                output[4]=0;output[5]=output[6]=output[7]=0;
                auto visual=s->visualShared;
                if(visual==s->visualSnapshots||visual==s->visualSnapshots+8192){
                    u32 seq=at<volatile u32>(visual,0),count=at<u32>(visual,4);
                    if(!(seq&1)&&count<=192){
                        for(u32 i=0;i<count*8;i++)output[8+i]=at<float>(visual,16+i*4ull);
                        if(at<volatile u32>(visual,0)==seq&&s->visualShared==visual)output[4]=(float)count;
                    }
                }
                g->frames[slot]=frame;g->written[slot]=1;
            }
        }
    }
    _InterlockedExchange(&g->busy,0);return layout;
}
static bool bindMarker(State* s,void* command,u32 descriptor){
    auto g=markerGpu(s);u32 slot=at<u32>(s->backend,0x2190);
    u64 layout=markerLayout(s,g,descriptor,false);
    if(!layout||slot>=3||!g->written[slot]||g->frames[slot]!=at<u32>(s->renderer,0x17C0))return false;
    markerApi<MarkerBindSets>(s,0x507AE10)(at<void*>(command,8),0,layout,2,1,&g->sets[slot],0,nullptr);return true;
}

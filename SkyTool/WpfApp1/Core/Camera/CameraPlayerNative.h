// Shared+520 points to a separate, bounded writable state page. No allocation,
// locks, pool scans or external camera writes are performed on the game thread.
struct PlayerTrack {
    volatile int owner; volatile unsigned generation; unsigned status; volatile unsigned sequence;
    U64 context,localPlayer,scene,manager,target,position,targetNode,vtable,mapAddress;
    unsigned mapHash,slot,local,identity[4];
    float height; unsigned soft,reserved;
    unsigned consumed,applied; U64 camera,node,tick;
    float dx,dy,dz,tx,ty,tz;
};
static_assert(__builtin_offsetof(PlayerTrack,consumed)==128,"player config layout");
static_assert(__builtin_offsetof(PlayerTrack,dx)==160,"player output layout");
static_assert(sizeof(PlayerTrack)<=192,"per-segment player stride");
static PlayerTrack* Players(ZoomState* s){return *(PlayerTrack**)((char*)s+520);}
static bool PlayerPointer(U64 p){return p>=0x10000 && p<=0x00007FFFFFFFEFFF;}
static PlayerTrack* RoutePlayer(ZoomState* shared,unsigned index){
    PlayerTrack* root=Players(shared);if(!root||index>=24)return 0;
    unsigned count=*(unsigned*)((char*)root+192);if(count>24||index>=count)return 0;
    return (PlayerTrack*)((char*)root+256+index*192);
}
static bool PlayerAimWith(PlayerTrack* s,ZoomState* shared,U64 camera,U64 node,int owner,float x,float y,float z,float& dx,float& dy,float& dz){
    if(!s || s->owner!=owner)return false;
    unsigned generation=s->generation;
    // Snapshot config before inspecting any of its pointer fields; reject a
    // concurrent busy publication or selection change before dereferencing.
    U64 context=s->context,localPlayer=s->localPlayer,scene=s->scene,manager=s->manager,target=s->target,
        position=s->position,targetNode=s->targetNode,vtable=s->vtable,mapAddress=s->mapAddress;
    unsigned mapHash=s->mapHash,slot=s->slot,local=s->local,i0=s->identity[0],i1=s->identity[1],i2=s->identity[2],i3=s->identity[3],soft=s->soft;
    float height=s->height;
    if(s->owner!=owner || s->generation!=generation)return false;
    bool same=s->consumed==generation&&s->camera==camera&&s->node==node;
    bool valid=*(unsigned char*)(camera+0x38)==4 && context==shared->context && localPlayer==shared->player
        && PlayerPointer(context)&&PlayerPointer(localPlayer)&&PlayerPointer(scene)&&PlayerPointer(manager)
        && PlayerPointer(target)&&PlayerPointer(position)&&PlayerPointer(targetNode)&&PlayerPointer(mapAddress)
        && slot<63&&local==(slot==0?1u:0u)&&target==manager+0x30+(U64)slot*0x10D60
        && *(U64*)(context+0x330)==manager && localPlayer==manager+0x30
        && localPlayer+0x38+*(U64*)(localPlayer+0x38)==scene
        && ShotMapHash(mapAddress)==mapHash && mapHash
        && *(U64*)target==vtable && *(unsigned char*)(target+0xB930)==local
        && (*(unsigned short*)(target+0x10AE0)&0x18)==8 && *(unsigned short*)(target+0x10AE2)==slot
        && *(unsigned*)(target+0xB934)==i0 && *(unsigned*)(target+0xB938)==i1
        && *(unsigned*)(target+0xB93C)==i2 && *(unsigned*)(target+0xB940)==i3
        && *(U64*)(target+0x78)==targetNode && *(U64*)targetNode==target && *(U64*)(targetNode+0x658)==target
        && target+0x38+*(U64*)(target+0x38)==position && height>=-1.05f&&height<=3&&soft<=1;
    if(!valid || (same&&s->status==2)){s->status=2;return false;}
    float tx=*(float*)position,ty=*(float*)(position+4)+height,tz=*(float*)(position+8);
    if(!Coordinate(tx)||!Coordinate(ty)||!Coordinate(tz)||!Coordinate(x)||!Coordinate(y)||!Coordinate(z)) {s->status=2;return false;}
    // Position-only follow shares the identity checks, never the camera aim.
    if(owner==3){dx=tx;dy=ty;dz=tz;return s->owner==owner && s->generation==generation;}
    U64 now=0;if(!shared->counter||!shared->frequency||!shared->counter(&now)){s->status=2;return false;}
    float ax=tx-x,ay=ty-y,az=tz-z,len=Root(ax*ax+ay*ay+az*az);
    if(!(len>=0 && len<4000000)){s->status=2;return false;}
    if(s->owner!=owner||s->generation!=generation)return false;
    s->sequence++;
    if(len>=.05f){
        ax/=len;ay/=len;az/=len;
        if(soft&&same&&now>=s->tick&&now-s->tick<=shared->frequency/4){
            FocusState follow={};follow.outputX=s->dx;follow.outputY=s->dy;follow.outputZ=s->dz;
            FocusFollow(&follow,ax,ay,az,(float)((double)(now-s->tick)/(double)shared->frequency));
        }
        dx=ax;dy=ay;dz=az;s->status=1;
    }else{if(same){dx=s->dx;dy=s->dy;dz=s->dz;}s->status=3;}
    s->consumed=generation;s->camera=camera;s->node=node;s->tick=now;
    s->dx=dx;s->dy=dy;s->dz=dz;s->tx=tx;s->ty=ty;s->tz=tz;s->applied++;s->sequence++;
    return true;
}
static bool PlayerAim(ZoomState* shared,U64 camera,U64 node,int owner,float x,float y,float z,float& dx,float& dy,float& dz){
    return PlayerAimWith(Players(shared),shared,camera,node,owner,x,y,z,dx,dy,dz);
}
static void PlayerAngles(U64 camera,float x,float y,float z){
    float h=Root(x*x+z*z),len=x*x+y*y+z*z;
    if(!(len>.99f&&len<1.01f))return;
    float yaw=h>.00001f?Atan2(x,z):*(float*)(camera+0x120),pitch=Atan2(-y,h);
    float* wanted=(float*)(camera+0x120);float* value=(float*)(camera+0x100);float* velocity=(float*)(camera+0x110);
    wanted[0]=value[0]=yaw;wanted[1]=value[1]=pitch;velocity[0]=velocity[1]=0;
}
static bool PlayerManual(ZoomState* shared,U64 camera,U64 node){
    PlayerTrack* s=Players(shared);if(!s)return false;
    float* p=(float*)(node+0x130);float* d=(float*)(node+0x140);
    float x=d[0],y=d[1],z=d[2];
    if(PlayerAim(shared,camera,node,1,p[0],p[1],p[2],x,y,z)){
        FocusInvalidate((FocusState*)((char*)shared+392),12);
        d[0]=x;d[1]=y;d[2]=z;PlayerAngles(camera,x,y,z);return true;
    }
    // Release from the displayed orientation, once and on the owning native
    // camera thread. Invalid ownership must never write an old pose elsewhere.
    if(s->applied && s->camera==camera && s->node==node && s->context==shared->context && s->localPlayer==shared->player
        && *(unsigned char*)(camera+0x38)==4 && shared->player+0x38+*(U64*)(shared->player+0x38)==s->scene){
        PlayerAngles(camera,s->dx,s->dy,s->dz);d[0]=s->dx;d[1]=s->dy;d[2]=s->dz;s->applied=0;return true;
    }return false;
}

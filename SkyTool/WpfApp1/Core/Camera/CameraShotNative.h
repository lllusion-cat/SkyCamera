// One-shot requests at shared+576; virtual position translation at shared+816.
// Only the existing, validated local drone update consumes a request. There is
// no remote thread, native function call, character-position write or allocation.
struct ShotRequest {
    volatile int command; unsigned generation, status; volatile unsigned sequence;
    U64 context, player, scene, camera, node, mapAddress;
    float x,y,z,dx,dy,dz,roll,zoom,blur,brightness,fov;
    char map[128]; unsigned padding;
};
static_assert(sizeof(ShotRequest)==240,"shot request layout");
struct ShotRig {
    unsigned enabled, padding;
    U64 node,camera,context,player,scene;
    float x,y,z,inputX,inputY,inputZ;
    U64 mapAddress; unsigned mapHash, reserved;
};
static_assert(sizeof(ShotRig)==88,"shot rig layout");
static ShotRequest* Shot(ZoomState* s) { return (ShotRequest*)((char*)s+576); }
static ShotRig* Rig(ZoomState* s) { return (ShotRig*)((char*)s+816); }
static unsigned ShotMapHash(U64 address) {
    if (!address) return 0;
    unsigned hash=2166136261u;
    for (unsigned i=0;i<128;i++) {
        unsigned char c=((volatile unsigned char*)address)[i];
        if (!c || c==10) return i>13 ? hash : 0;
        hash=(hash^c)*16777619u;
    }
    return 0;
}
static bool ShotOwner(ZoomState* s,ShotRequest* r,U64 camera,U64 node) {
    if (*(unsigned char*)(camera+0x38)!=4 || r->context!=s->context || r->player!=s->player
        || r->camera!=camera || r->node!=node || !r->scene || !r->mapAddress
        || s->player+0x38+*(U64*)(s->player+0x38)!=r->scene) return false;
    for (unsigned i=0;i<128;i++) {
        char a=((volatile char*)r->mapAddress)[i], b=r->map[i];
        if (a!=b) return false;
        if (!b || b==10) return i>13;
    }
    return false;
}
static void ShotComplete(ShotRequest* r,unsigned status) {
    r->status=status; r->sequence++; r->command=0;
}
static void ShotResetMotion(ZoomState* s) {
    s->initialized=0;
    ((MotionState*)((char*)s+136))->initialized=0;
    ((MovementState*)((char*)s+264))->initialized=0;
}
// The photo node's LookAt composer consumes +154, not drone camera+108.
// Its axis is the viewing direction; the final camera basis uses the opposite
// forward axis, so its roll has the opposite sign to the saved visible roll.
static void ShotRoll(U64 camera,U64 node,float roll) {
    *(float*)(camera+0x108)=*(float*)(camera+0x128)=roll;
    *(float*)(camera+0x118)=0;
    *(float*)(node+0x154)=-roll;
}
static bool ShotApply(ZoomState* s,U64 camera,U64 node,float& fov) {
    ShotRequest* r=Shot(s); int command=r->command;
    if (command!=2 && command!=3) return false;
    r->sequence++;
    if (!ShotOwner(s,r,camera,node)) { ShotComplete(r,3); return false; }
    ShotRig* rig=Rig(s); float* position=(float*)(node+0x130);
    if (command==3) {
        rig->enabled=0; ShotResetMotion(s);
        FocusInvalidate((FocusState*)((char*)s+392),12);
        ShotComplete(r,2); return true;
    }
    float len=r->dx*r->dx+r->dy*r->dy+r->dz*r->dz;
    if (!Coordinate(position[0])||!Coordinate(position[1])||!Coordinate(position[2])
        || !Coordinate(r->x)||!Coordinate(r->y)||!Coordinate(r->z) || !(len>0.99f && len<1.01f)
        || !(r->roll>=-Pi && r->roll<=Pi) || !(r->zoom>=0 && r->zoom<=1)
        || !(r->blur>=0 && r->blur<=1) || !(r->brightness>=0 && r->brightness<=1)) {
        ShotComplete(r,4); return false;
    }
    float horizontal=Root(r->dx*r->dx+r->dz*r->dz);
    float yaw=horizontal>0.00001f ? Atan2(r->dx,r->dz) : *(float*)(camera+0x120);
    float pitch=Atan2(-r->dy,horizontal);
    if (!(yaw>=-Pi && yaw<=Pi)) { ShotComplete(r,4); return false; }
    // Preserve native flight. Offset its displayed position so a virtual shot
    // can be revisited without teleporting or modifying the character object.
    rig->enabled=0; rig->node=node; rig->camera=camera; rig->context=s->context; rig->player=s->player; rig->scene=r->scene;
    rig->mapAddress=r->mapAddress; rig->mapHash=ShotMapHash(r->mapAddress);
    rig->inputX=position[0]; rig->inputY=position[1]; rig->inputZ=position[2];
    rig->x=r->x-position[0]; rig->y=r->y-position[1]; rig->z=r->z-position[2];
    position[0]=r->x; position[1]=r->y; position[2]=r->z;
    float* direction=(float*)(node+0x140);
    direction[0]=r->dx; direction[1]=r->dy; direction[2]=r->dz;
    float* value=(float*)(camera+0x100); float* wanted=(float*)(camera+0x120); float* velocity=(float*)(camera+0x110);
    value[0]=wanted[0]=yaw; value[1]=wanted[1]=pitch; value[2]=wanted[2]=r->roll;
    velocity[0]=velocity[1]=velocity[2]=0;
    ShotRoll(camera,node,r->roll);
    float* zoom=(float*)(camera+0x130); zoom[0]=zoom[1]=r->zoom; zoom[2]=0;
    float* blur=(float*)(camera+0x150); blur[0]=blur[1]=r->blur; blur[2]=0;
    float* brightness=(float*)(camera+0x160); brightness[0]=brightness[1]=r->brightness; brightness[2]=0;
    union { unsigned bits; float value; } coefficient={0xBFBCFF8B};
    fov=Pi/2+coefficient.value*r->zoom+s->extension*(1-r->zoom);
    ShotResetMotion(s); FocusInvalidate((FocusState*)((char*)s+392),12);
    rig->enabled=1; ShotComplete(r,2); return true;
}
static void ShotTranslate(ZoomState* s,U64 camera,U64 node) {
    ShotRig* r=Rig(s); if (!r->enabled) return;
    float* p=(float*)(node+0x130);
    float dx=p[0]-r->inputX,dy=p[1]-r->inputY,dz=p[2]-r->inputZ;
    if (*(unsigned char*)(camera+0x38)!=4 || r->node!=node || r->camera!=camera || r->context!=s->context || r->player!=s->player
        || s->player+0x38+*(U64*)(s->player+0x38)!=r->scene
        || !r->mapHash || ShotMapHash(r->mapAddress)!=r->mapHash
        || !(dx*dx+dy*dy+dz*dz<=625) || !Coordinate(p[0]+r->x)||!Coordinate(p[1]+r->y)||!Coordinate(p[2]+r->z)) {
        r->enabled=0; ShotResetMotion(s); return;
    }
    r->inputX=p[0];r->inputY=p[1];r->inputZ=p[2];
    p[0]+=r->x;p[1]+=r->y;p[2]+=r->z;
    float roll=*(float*)(camera+0x108);
    if(roll>=-Pi && roll<=Pi)ShotRoll(camera,node,roll);
}
static void ShotCapture(ZoomState* s,U64 camera,U64 node,float fov) {
    ShotRequest* r=Shot(s); if (r->command!=1) return;
    r->sequence++;
    if (!ShotOwner(s,r,camera,node)) { ShotComplete(r,3); return; }
    float* p=(float*)(node+0x130); float* d=(float*)(node+0x140);
    float len=d[0]*d[0]+d[1]*d[1]+d[2]*d[2];
    float blur=*(float*)(camera+0x154),brightness=*(float*)(camera+0x164),roll=-*(float*)(node+0x154);
    union { unsigned bits; float value; } coefficient={0xBFBCFF8B};
    float zoom=(fov-Pi/2-s->extension)/(coefficient.value-s->extension);
    if (!Coordinate(p[0])||!Coordinate(p[1])||!Coordinate(p[2]) || !(len>0.99f && len<1.01f)
        || !(roll>=-Pi && roll<=Pi) || !(zoom>=-0.0001f && zoom<=1.0001f)
        || !(blur>=0 && blur<=1)||!(brightness>=0 && brightness<=1) || !(fov>=0.0625f && fov<=Pi)) {
        ShotComplete(r,4); return;
    }
    if (zoom<0)zoom=0;if(zoom>1)zoom=1;
    r->x=p[0];r->y=p[1];r->z=p[2];r->dx=d[0];r->dy=d[1];r->dz=d[2];
    r->roll=roll;r->zoom=zoom;r->blur=blur;r->brightness=brightness;r->fov=fov;
    ShotComplete(r,2);
}

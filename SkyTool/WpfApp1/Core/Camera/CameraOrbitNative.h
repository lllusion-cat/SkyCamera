// Bounded state in the existing 8192-byte player pool after all route bindings.
struct OrbitState {
    volatile int command; unsigned status; volatile unsigned sequence; unsigned applied;
    U64 context,player,scene,camera,node,mapAddress;
    unsigned mapHash,playerTarget,soft;
    float radius,speed,tilt,tx,ty,tz;
    unsigned targetGeneration; U64 tick; double seconds;
    float startX,startY,startZ,phase,dx,dy,dz;
};
static_assert(__builtin_offsetof(OrbitState,phase)==132,"orbit phase layout");
static_assert(sizeof(OrbitState)<=192,"orbit state budget");
static OrbitState* Orbit(ZoomState* s){PlayerTrack* p=Players(s);return p?(OrbitState*)((char*)p+5120):0;}
static bool OrbitFrame(ZoomState* shared,U64 camera,U64 node){
    OrbitState* s=Orbit(shared);if(!s)return false;int cmd=s->command;
    if(cmd==-1)return false;
    if(cmd==2){s->status=2;s->command=0;ShotResetMotion(shared);return false;}
    if(cmd!=1&&s->status!=1)return false;
    if(*(unsigned char*)(camera+0x38)!=4||*(unsigned char*)(camera+0x64)!=1
        ||s->context!=shared->context||s->player!=shared->player||s->camera!=camera||s->node!=node
        ||!s->scene||shared->player+0x38+*(U64*)(shared->player+0x38)!=s->scene
        ||ShotMapHash(s->mapAddress)!=s->mapHash||!s->mapHash||Route(shared)->status==1||Route(shared)->status==2
        ||!(s->radius>=.1f&&s->radius<=200)||!(Abs(s->speed)>=.0017f&&Abs(s->speed)<=Pi)
        ||!(s->tilt>=-Pi/3&&s->tilt<=Pi/3)||s->playerTarget>1||s->soft>1){s->status=3;s->command=0;return false;}
    U64 now=0;if(!shared->counter||!shared->frequency||!shared->counter(&now)){s->status=3;s->command=0;return false;}
    float* p=(float*)(node+0x130);float* d=(float*)(node+0x140);
    ShotRig* rig=Rig(shared);
    if(cmd!=1&&!rig->enabled){s->status=3;s->command=0;return false;}
    float tx=s->tx,ty=s->ty,tz=s->tz,x=d[0],y=d[1],z=d[2];
    if(s->playerTarget){
        if(Players(shared)->generation!=s->targetGeneration||!PlayerAim(shared,camera,node,1,p[0],p[1],p[2],x,y,z)){s->status=3;s->command=0;return false;}
        PlayerTrack* t=Players(shared);tx=t->tx;ty=t->ty;tz=t->tz;
    }else{
        FocusState* f=(FocusState*)((char*)shared+392);
        if(f->enabled<0)return false;
        if(f->generation!=s->targetGeneration||f->enabled<=0||f->status==2||f->capturedScene!=s->scene||f->context!=s->context||f->player!=s->player
            ||f->camera!=camera||f->node!=node||f->consumed!=f->generation){s->status=3;s->command=0;return false;}
        tx=f->targetX;ty=f->targetY;tz=f->targetZ;
    }
    if(!Coordinate(tx)||!Coordinate(ty)||!Coordinate(tz)){s->status=3;s->command=0;return false;}
    s->sequence++;
    float dt=0;
    if(cmd==1){
        s->startX=p[0];s->startY=p[1];s->startZ=p[2];s->seconds=0;
        s->phase=Atan2((p[1]-ty)*Sin(s->tilt)+(p[2]-tz)*Cos(s->tilt),p[0]-tx);
        s->dx=d[0];s->dy=d[1];s->dz=d[2];s->status=1;
    }else if(now>=s->tick&&now-s->tick<=shared->frequency/2)dt=(float)((double)(now-s->tick)/shared->frequency);
    // A stall pauses the clock rather than teleporting along the orbit.
    s->tick=now;s->seconds+=dt;
    float blend=(float)(s->seconds/.75);if(blend>1)blend=1;blend=blend*blend*(3-2*blend);
    s->phase=Wrap(s->phase+s->speed*dt*blend);
    float px=tx+s->radius*Cos(s->phase),py=ty+s->radius*Sin(s->phase)*Sin(s->tilt),pz=tz+s->radius*Sin(s->phase)*Cos(s->tilt);
    px=s->startX+(px-s->startX)*blend;py=s->startY+(py-s->startY)*blend;pz=s->startZ+(pz-s->startZ)*blend;
    x=tx-px;y=ty-py;z=tz-pz;float len=Root(x*x+y*y+z*z);
    if(!(len>.001f)||!Coordinate(px)||!Coordinate(py)||!Coordinate(pz)){s->status=3;s->command=0;s->sequence++;return false;}
    x/=len;y/=len;z/=len;
    if(s->soft&&cmd!=1){FocusState follow={};follow.outputX=s->dx;follow.outputY=s->dy;follow.outputZ=s->dz;FocusFollow(&follow,x,y,z,dt);}
    // Disabled rigs may retain offsets from an earlier virtual shot. Only a
    // translation actually applied this frame can be extended by our delta.
    if(!rig->enabled)rig->x=rig->y=rig->z=0;
    rig->enabled=0;rig->node=node;rig->camera=camera;rig->context=s->context;rig->player=s->player;rig->scene=s->scene;
    rig->mapAddress=s->mapAddress;rig->mapHash=s->mapHash;
    // ShotTranslate already applied the previous offset this frame. Accumulate
    // only our delta, retaining a continuous native input handoff on stop.
    rig->x+=px-p[0];rig->y+=py-p[1];rig->z+=pz-p[2];
    rig->inputX=px-rig->x;rig->inputY=py-rig->y;rig->inputZ=pz-rig->z;
    p[0]=px;p[1]=py;p[2]=pz;rig->enabled=1;
    d[0]=x;d[1]=y;d[2]=z;PlayerAngles(camera,x,y,z);
    if(!s->playerTarget){FocusState* f=(FocusState*)((char*)shared+392);f->sequence++;f->outputX=x;f->outputY=y;f->outputZ=z;f->inputX=px;f->inputY=py;f->inputZ=pz;f->tick=now;f->applied++;f->sequence++;}
    else{PlayerTrack* t=Players(shared);t->sequence++;t->dx=x;t->dy=y;t->dz=z;t->sequence++;}
    s->dx=x;s->dy=y;s->dz=z;s->tx=tx;s->ty=ty;s->tz=tz;s->applied++;s->sequence++;
    ((MotionState*)((char*)shared+136))->initialized=0;
    ((MovementState*)((char*)shared+264))->initialized=0;
    if(s->command==cmd)s->command=0;return true;
}

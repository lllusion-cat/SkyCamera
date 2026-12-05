// Shared+392: config is published busy (-1), with enabled written last. A
// generation is consumed only by a valid local drone frame. Targets are world
// points, not actor references, and are never fed back into native flight input.
struct FocusState {
    int enabled; float distance; unsigned generation, status;
    U64 scene, node, camera, context, player, capturedScene, tick;
    unsigned consumed;
    volatile unsigned sequence;
    unsigned applied;
    float targetX,targetY,targetZ;
    float inputX,inputY,inputZ;
    float outputX,outputY,outputZ;
};
static_assert(sizeof(FocusState)==120,"focus state layout");
static void FocusInvalidate(FocusState* s,unsigned reason) {
    if (s->status==1 || s->status==3) {
        // A diagnostic word follows the unchanged 512-byte control state.
        // Record the first loss only; later rejected frames must not hide it.
        *(unsigned*)((char*)s+120)=reason;
        s->status=2;
    }
}
// Exponential angular response with a fixed 180 ms time constant. Follow the
// shortest spherical arc, so wraparound and poles cannot turn a unit direction
// into a zero vector. Opposite vectors use a deterministic perpendicular arc.
static void FocusFollow(FocusState* s,float& x,float& y,float& z,float dt) {
    float px=s->outputX,py=s->outputY,pz=s->outputZ;
    float previous=px*px+py*py+pz*pz;
    if (!(previous>0.99f && previous<1.01f)) return;
    float errorX=x-px,errorY=y-py,errorZ=z-pz;
    if (errorX*errorX+errorY*errorY+errorZ*errorZ<0.0000000001f) return;
    if (dt<=0) { x=px; y=py; z=pz; return; }
    float dot=px*x+py*y+pz*z;
    if (dot>1) dot=1; if (dot<-1) dot=-1;
    float tx=x-dot*px,ty=y-dot*py,tz=z-dot*pz;
    float tangent=Root(tx*tx+ty*ty+tz*tz);
    float angle=Atan2(tangent,dot);
    if (tangent<0.000001f) {
        if (dot>=0) return;
        tx=pz; ty=0; tz=-px;
        tangent=Root(tx*tx+tz*tz);
        if (tangent<0.000001f) { tx=1; ty=0; tz=0; tangent=1; }
        angle=Pi;
    }
    float step=angle*(1-Decay(dt/0.18f)),a=Cos(step),b=Sin(step)/tangent;
    x=a*px+b*tx; y=a*py+b*ty; z=a*pz+b*tz;
    float norm=Root(x*x+y*y+z*z); x/=norm; y/=norm; z/=norm;
}
static bool FocusApply(ZoomState* shared,U64 camera,U64 node,float rawX,float rawY,float rawZ) {
    FocusState* s=(FocusState*)((char*)shared+392);
    if (*(unsigned char*)(camera+0x38)!=4) { FocusInvalidate(s,4); return false; }
    if (s->enabled<0) {
        // A config edit must not invalidate the displayed direction used for
        // retargeting. Do not inspect partially published config fields here.
        if ((s->status==1 || s->status==3) && s->node==node && s->camera==camera
            && s->context==shared->context && s->player==shared->player) {
            float* direction=(float*)(node+0x140);
            direction[0]=s->outputX; direction[1]=s->outputY; direction[2]=s->outputZ;
        }
        return true;
    }
    float* position=(float*)(node+0x130);
    float* direction=(float*)(node+0x140);
    float x=position[0],y=position[1],z=position[2];
    U64 now=0;
    bool same=s->node==node && s->camera==camera && s->context==shared->context
        && s->player==shared->player && s->capturedScene==s->scene;
    if (!s->enabled) {
        // The native yaw/pitch targets continued receiving input underneath the
        // locked view. Hand control back from the displayed pose, on the same
        // game thread that owns these targets and their damping state. A poll
        // must never try to overwrite an in-flight native camera update.
        float dx=rawX-s->inputX,dy=rawY-s->inputY,dz=rawZ-s->inputZ;
        float len=s->outputX*s->outputX+s->outputY*s->outputY+s->outputZ*s->outputZ;
        bool release=same && (s->status==1 || s->status==3)
            && Coordinate(x)&&Coordinate(y)&&Coordinate(z)
            && Coordinate(rawX)&&Coordinate(rawY)&&Coordinate(rawZ)
            && dx*dx+dy*dy+dz*dz<=625 && len>0.99f && len<1.01f
            && shared->counter && shared->frequency && shared->counter(&now) && now>=s->tick;
        if (release) {
            float horizontal=Root(s->outputX*s->outputX+s->outputZ*s->outputZ);
            float* wanted=(float*)(camera+0x120);
            float yaw=horizontal>0.00001f ? Atan2(s->outputX,s->outputZ) : wanted[0];
            float pitch=Atan2(-s->outputY,horizontal);
            if (!(yaw>=-Pi && yaw<=Pi)) { FocusInvalidate(s,11); return false; }
            s->sequence++;
            wanted[0]=yaw; wanted[1]=pitch;
            float* nativeValue=(float*)(camera+0x100);
            nativeValue[0]=yaw; nativeValue[1]=pitch;
            float* nativeVelocity=(float*)(camera+0x110);
            nativeVelocity[0]=nativeVelocity[1]=0;
            direction[0]=s->outputX; direction[1]=s->outputY; direction[2]=s->outputZ;
            s->status=2; s->sequence++;
            return true;
        }
        FocusInvalidate(s,11); return false;
    }
    if (!Coordinate(x)||!Coordinate(y)||!Coordinate(z)
        || !Coordinate(rawX)||!Coordinate(rawY)||!Coordinate(rawZ)
        || !(s->distance>=0.1f && s->distance<=200) || !s->scene || shared->focusMode>1
        || !shared->counter || !shared->frequency || !shared->counter(&now)) { FocusInvalidate(s,5); return true; }
    s->sequence++;
    bool capture=s->consumed!=s->generation;
    if (capture) {
        // Re-select along the currently displayed locked direction when already
        // locked, rather than an invisible native mouse direction underneath.
        bool displayed=same && (s->status==1 || s->status==3);
        float nx=displayed?s->outputX:direction[0],ny=displayed?s->outputY:direction[1],nz=displayed?s->outputZ:direction[2];
        float len=nx*nx+ny*ny+nz*nz;
        if (!(len>0.81f && len<1.21f)) { FocusInvalidate(s,6); s->sequence++; return true; }
        float distance=s->distance/Root(len);
        if(s->enabled==2){
            // Separate requested coordinates at shared+528, outside the native
            // output seqlock. Published while enabled=-1, then armed last.
            float* requested=(float*)((char*)shared+528);
            if(!Coordinate(requested[0])||!Coordinate(requested[1])||!Coordinate(requested[2])){FocusInvalidate(s,10);s->sequence++;return true;}
            s->targetX=requested[0];s->targetY=requested[1];s->targetZ=requested[2];
            float norm=Root(len);s->outputX=nx/norm;s->outputY=ny/norm;s->outputZ=nz/norm;
        }else{
            s->targetX=x+nx*distance; s->targetY=y+ny*distance; s->targetZ=z+nz*distance;
        }
        s->node=node; s->camera=camera; s->context=shared->context; s->player=shared->player; s->capturedScene=s->scene;
        s->consumed=s->generation; s->status=1;
        *(unsigned*)((char*)s+120)=0;
    } else {
        float dx=rawX-s->inputX,dy=rawY-s->inputY,dz=rawZ-s->inputZ;
        // A world point has no damping trajectory to expire. Native recorder
        // startup/stop can block updates for longer than 250 ms without leaving
        // this drone. Keep the target through such pauses; ownership, scene,
        // node, clock, spatial continuity and the outer heartbeat still gate it.
        if (!same) FocusInvalidate(s,7);
        else if (now<s->tick) FocusInvalidate(s,8);
        else if (!(dx*dx+dy*dy+dz*dz<=625)) FocusInvalidate(s,9);
        if (s->status!=1 && s->status!=3) { s->sequence++; return true; }
    }
    // Long recorder/hover pauses retain the point and displayed view, without
    // feeding the pause duration into the first visible soft-follow frame.
    float dt=!capture && now>=s->tick && now-s->tick<=shared->frequency/4
        ? (float)((double)(now-s->tick)/(double)shared->frequency) : 0;
    s->tick=now; s->inputX=rawX; s->inputY=rawY; s->inputZ=rawZ;
    float dx=s->targetX-x,dy=s->targetY-y,dz=s->targetZ-z;
    float len=dx*dx+dy*dy+dz*dz;
    if (!Coordinate(s->targetX)||!Coordinate(s->targetY)||!Coordinate(s->targetZ)
        || !(len>=0 && len<12000000000000.0f)) { FocusInvalidate(s,10); s->sequence++; return true; }
    if (len<0.0025f) {
        // Within 0.05 game units there is no useful unique look direction. Keep the last
        // valid view until flying away; preserve the same world target.
        s->status=3;
    } else {
        float norm=Root(len);
        float nx=dx/norm,ny=dy/norm,nz=dz/norm;
        if (shared->focusMode==1 && !capture) FocusFollow(s,nx,ny,nz,dt);
        s->outputX=nx; s->outputY=ny; s->outputZ=nz; s->status=1;
    }
    direction[0]=s->outputX; direction[1]=s->outputY; direction[2]=s->outputZ;
    s->applied++; s->sequence++;
    return true;
}

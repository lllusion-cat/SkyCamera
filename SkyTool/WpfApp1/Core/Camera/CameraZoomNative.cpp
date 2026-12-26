// No imports, allocation or runtime dependencies. Invoked only at the validated
// native FOV store, with all caller registers preserved by CameraHookCode.
typedef unsigned long long U64;
extern "C" { int _fltused = 0; }
struct ZoomState {
    int heartbeat; float extension; unsigned calls, applied;
    U64 context, player, snapshotNode;
    float nativeFov, output; unsigned sequence; float zoom;
    int enabled; float seconds;
    int (*counter)(U64*);
    U64 tick, node, camera;
    float value, velocity;
    unsigned mode, initialized, generation, consumed;
    volatile unsigned suspended; unsigned focusMode; // shared+124: 0=strict, 1=soft; focus busy publication.
    U64 frequency;
};
static_assert(sizeof(ZoomState) == 136, "zoom state layout");
#include "CameraMotionNative.h"
#include "CameraMovementNative.h"
#include "CameraFocusNative.h"
#include "CameraShotNative.h"
#include "CameraPlayerNative.h"
#include "CameraRouteNative.h"
#include "CameraOrbitNative.h"
// 最后 128 字节独立保存跟随偏移；不使用上帧相机输出累加位移。
struct FollowState {
    volatile unsigned command; unsigned consumed;
    PlayerTrack* binding; U64 model, camera, node, tick;
    unsigned modelChanged, ready;
    float dx,dy,dz; volatile unsigned smoothness;
    double x,y,z,vx,vy,vz;
    float yawLag,yawVelocity;
};
static_assert(__builtin_offsetof(FollowState,smoothness)==68 && sizeof(FollowState)==128,"follow state layout");
static FollowState* Follow(ZoomState* s){return (FollowState*)((char*)s+3968);}
// Map local XZ to world XZ using the model's horizontal forward column.
// The transpose captures the initial offset without integrating yaw deltas.
static void TurnXZ(float& x,float& z,float c,float s){
    float old=x;x=c*old+s*z;z=c*z-s*old;
}
static bool FollowPose(ZoomState* s,U64 camera,U64 node,FollowState* f,unsigned cmd){
    U64 now=0,model=f->model;
    float* q=(float*)(node+0x130);float* d=(float*)(node+0x140);
    float x,y,z,co=1,si=0;
    PlayerTrack* actor=f->binding;
    if(!(cmd&3) || !s->frequency || !s->counter || !s->counter(&now)
        || !PlayerAimWith(actor,s,camera,node,3,q[0],q[1],q[2],x,y,z) || f->command!=cmd)return false;
    if(cmd&12){
        U64 target=actor->target,slot=target+0x40;
        if(!PlayerPointer(model) || !PlayerPointer(target) || *(U64*)(slot+((slot>>9)&0x18))!=model
            || *(U64*)(model+0x53F8)!=target){f->modelChanged=1;return false;}
        si=*(float*)(model+0xA0);co=*(float*)(model+0xA8);
        float n=si*si+co*co;
        if(!(n>1.e-8f && n<1.e8f))return false;
        float length=Root(n);si/=length;co/=length;
    }
    unsigned change=cmd^f->consumed;
    bool reset=!f->ready || (change>>5) || f->camera!=camera || f->node!=node || now<f->tick || now-f->tick>s->frequency/2;
    bool soft=(cmd&3)==2;
    float dt=reset?0:(float)((double)(now-f->tick)/(double)s->frequency);
    unsigned strength=f->smoothness;
    float amount=(strength>=1 && strength<=100 ? strength : 50)*.01f;
    if(cmd&12){
        // Store only the angular lag, never blend world X/Z positions across a turn.
        // Unwrap successive samples so that crossing +/-pi cannot reverse a pan.
        float measured=Atan2(si,co);
        if(reset || !(f->consumed&12)){
            f->yawLag=f->yawVelocity=0;
        }else{
            // Owner 3 reserves tx for the previous heading, not an aim point.
            float delta=Wrap(measured-actor->tx);
            if(Abs(delta)>Pi-.0001f && Abs(f->yawVelocity)>.001f)
                delta=f->yawVelocity>0?Pi:-Pi;
            f->yawLag-=delta;
            // 两种模式都消除采样跳变。只在求方向时折返角度，连续旋转期间保留角速度。
            float turnSeconds=soft ? .12f+.36f*amount : .05f+.12f*amount;
            if(dt>0)Spring(f->yawLag,f->yawVelocity,0,dt,turnSeconds);
            if(f->yawLag!=0){
                float angle=Wrap(f->yawLag);
                TurnXZ(si,co,Cos(angle),Sin(angle));
            }
        }
        actor->tx=measured;
    }
    if(reset || (change&4)){
        f->camera=camera;f->node=node;
        f->dx=q[0]-x;f->dy=q[1]-y;f->dz=q[2]-z;
        if(cmd&4)TurnXZ(f->dx,f->dz,co,-si);
        f->x=x;f->y=y;f->z=z;f->vx=f->vy=f->vz=0;
    }else if(dt>0){
        // Smooth the pivot separately; the offset and lens use the same eased yaw.
        float seconds=soft ? .10f+.32f*amount : .035f+.09f*amount;
        MoveAxis(f->x,f->vx,x,dt,seconds);MoveAxis(f->y,f->vy,y,dt,seconds);MoveAxis(f->z,f->vz,z,dt,seconds);
    }
    x=f->dx;y=f->dy;z=f->dz;
    if(cmd&4)TurnXZ(x,z,co,si);
    x+=(float)f->x;y+=(float)f->y;z+=(float)f->z;
    float ax=0,ay=0,az=0;
    if(cmd&24){
        // owner 3 never uses the manual tracking output fields.
        if(reset || (change&24)){
            actor->dx=d[0];actor->dy=d[1];actor->dz=d[2];
            if(cmd&8)TurnXZ(actor->dx,actor->dz,co,-si);
        }
        ax=actor->dx;ay=actor->dy;az=actor->dz;
        if(cmd&8)TurnXZ(ax,az,co,si);
        float len=ax*ax+ay*ay+az*az;
        if(!(len>.98f && len<1.02f))return false;
    }
    if(cmd!=f->command || actor->owner!=3 || !Coordinate(x)||!Coordinate(y)||!Coordinate(z))return false;
    q[0]=x;q[1]=y;q[2]=z;
    if(cmd&24){d[0]=ax;d[1]=ay;d[2]=az;PlayerAngles(camera,ax,ay,az);}
    f->tick=now;f->consumed=cmd;return true;
}
static bool FollowApply(ZoomState* s,U64 camera,U64 node){
    FollowState* f=Follow(s);unsigned cmd=f->command;
    f->ready=FollowPose(s,camera,node,f,cmd)?1:0;
    return f->ready && (cmd&24);
}
static float ZoomFrame(ZoomState* s, U64 camera, U64 node, float target, bool orbit=false) {
    unsigned suspension=s->suspended;
    if (suspension) {
        Follow(s)->ready=0;
        s->initialized=0;
        ((MotionState*)((char*)s+136))->initialized=0;
        ((MovementState*)((char*)s+264))->initialized=0;
        if (suspension==1) return target;
        s->suspended=0;
    }
    float* position=(float*)(node+0x130);
    float rawX=position[0],rawY=position[1],rawZ=position[2];
    if(!orbit){
    MovementApply(s,camera,node);
    if (FollowApply(s,camera,node) || PlayerManual(s,camera,node) || FocusApply(s,camera,node,rawX,rawY,rawZ)) ((MotionState*)((char*)s+136))->initialized=0;
    else MotionApply(s,camera,node);
    }
    // Zoom validity is independent of a fixed world target. A rejected FOV or
    // zoom keeps the exact native FOV, while validated pose effects continue.
    union { float value; unsigned bits; } zoom={s->zoom};
    if (!(target>=0.0625f && target<=Pi) || zoom.bits>0x3f800000) {
        s->initialized=0; return target;
    }
    if (!s->enabled) { s->initialized=0; return target; }
    U64 now = 0;
    unsigned mode = *(unsigned char*)(camera + 0x38);
    if (!s->counter || !s->frequency || !s->counter(&now)) { s->initialized = 0; return target; }
    U64 elapsed = now - s->tick;
    if (!s->initialized || s->generation != s->consumed || s->node != node || s->camera != camera || s->mode != mode
        || now < s->tick || elapsed > s->frequency / 4 || !(s->value >= 0.0625f && s->value <= 3.141593f)
        || !(s->seconds >= 0.042f && s->seconds <= 8.001f)) {
        s->tick = now; s->node = node; s->camera = camera; s->mode = mode;
        s->value = target; s->velocity = 0; s->initialized = 1; s->consumed = s->generation;
        return target;
    }
    if (!elapsed) return s->value;
    float dt = (float)((double)elapsed / (double)s->frequency);
    s->tick = now;
    float omega = 2.0f / s->seconds;
    // Pade [3/3] exponential with range reduction. Stable across render rates;
    // four squarings keep the approximation accurate even after a slow frame.
    float decay = Decay(omega * dt);
    float change = s->value - target;
    float temp = (s->velocity + omega * change) * dt;
    float output = target + (change + temp) * decay;
    float velocity = (s->velocity - omega * temp) * decay;
    if ((target - s->value > 0) == (output > target)) { output = target; velocity = 0; }
    if (!(output >= 0.0625f && output <= 3.141593f) || !(velocity > -1000 && velocity < 1000)) { output = target; velocity = 0; }
    if (output - target < 0.000001f && target - output < 0.000001f && velocity < 0.00001f && velocity > -0.00001f) {
        output = target; velocity = 0;
    }
    // Very slow responses can run out of float resolution before reaching the
    // ordinary settle epsilon. Finish only a stalled, sub-pixel correction;
    // never let that residual permanently hold the native zoom endpoint off.
    if (output == s->value && Abs(change) < 0.0001f && Abs(velocity) < 0.00001f) {
        output = target; velocity = 0;
    }
    s->value = output; s->velocity = velocity;
    return output;
}
extern "C" __declspec(dllexport) float ZoomSmooth(ZoomState* s,U64 camera,U64 node,float target) {
    if (s->suspended==1) return ZoomFrame(s,camera,node,target);
    if (RouteFrame(s,camera,node,target)) {Follow(s)->ready=0;return target;}
    if (ShotApply(s,camera,node,target)) {Follow(s)->ready=0;return target;}
    ShotTranslate(s,camera,node);
    if (OrbitFrame(s,camera,node)) { Follow(s)->ready=0;float output=ZoomFrame(s,camera,node,target,true);ShotCapture(s,camera,node,output);return output; }
    float output=ZoomFrame(s,camera,node,target);
    ShotCapture(s,camera,node,output);
    return output;
}

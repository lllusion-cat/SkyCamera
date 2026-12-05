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
static float ZoomFrame(ZoomState* s, U64 camera, U64 node, float target, bool orbit=false) {
    unsigned suspension=s->suspended;
    if (suspension) {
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
    if (PlayerManual(s,camera,node) || FocusApply(s,camera,node,rawX,rawY,rawZ)) ((MotionState*)((char*)s+136))->initialized=0;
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
    if (RouteFrame(s,camera,node,target)) return target;
    if (ShotApply(s,camera,node,target)) return target;
    ShotTranslate(s,camera,node);
    if (OrbitFrame(s,camera,node)) { float output=ZoomFrame(s,camera,node,target,true);ShotCapture(s,camera,node,output);return output; }
    float output=ZoomFrame(s,camera,node,target);
    ShotCapture(s,camera,node,output);
    return output;
}

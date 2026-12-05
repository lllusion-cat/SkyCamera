// Appended after the original 136-byte zoom state. The game publishes a unit
// forward vector at node+0x140, not a quaternion. Keep the input pose separate
// from our output so breathing can never feed back into the next frame.
struct MotionState {
    int cinematic; float seconds;
    int breathing; float amplitude;
    float frequency; unsigned generation;
    U64 tick, node, camera;
    unsigned mode, initialized, consumed;
    volatile unsigned sequence;
    unsigned applied;
    float yaw, pitch, yawVelocity, pitchVelocity;
    float inputX, inputY, inputZ;
    float outputX, outputY, outputZ;
    double phase;
    float envelope;
};
static_assert(sizeof(MotionState) == 128, "motion state layout");
static const float Pi = 3.14159265358979323846f, TwoPi = 6.2831853071795864769f;
static float Abs(float x) { return x < 0 ? -x : x; }
static float Wrap(float x) {
    // Angles and breathing phase are bounded before reaching this helper.
    while (x > Pi) x -= TwoPi;
    while (x < -Pi) x += TwoPi;
    return x;
}
static float Root(float x) {
    if (x<=0) return 0;
    union { float value; unsigned bits; } seed={x};
    seed.bits=(seed.bits>>1)+0x1fc00000;
    float result=seed.value;
    for (int i=0;i<4;i++) result=0.5f*(result+x/result);
    return result;
}
// Odd minimax approximation on [-1,1], max error < 0.000012 radians.
static float Atan(float x) {
    float x2=x*x;
    return x*(0.99997726f+x2*(-0.33262347f+x2*(0.19354346f+x2*(-0.11643287f+x2*(0.05265332f+x2*(-0.01172120f))))));
}
static float Atan2(float y, float x) {
    float ax=Abs(x), ay=Abs(y);
    if (ax+ay < 0.00000001f) return 0;
    float a = ax>=ay ? Atan(y/x) : (y>=0 ? Pi/2 : -Pi/2)-Atan(x/y);
    if (ax>=ay && x<0) a += y>=0 ? Pi : -Pi;
    return a;
}
static float Sin(float x) {
    x=Wrap(x);
    if (x>Pi/2) x=Pi-x;
    if (x<-Pi/2) x=-Pi-x;
    float x2=x*x;
    return x*(1+x2*(-1.0f/6+x2*(1.0f/120+x2*(-1.0f/5040+x2*(1.0f/362880+x2*(-1.0f/39916800))))));
}
static float Cos(float x) { return Sin(x+Pi/2); }
static float Decay(float x) {
    // Double intermediates avoid repeated squaring amplifying float roundoff
    // during long, high-frame-rate transitions at the expanded strengths.
    double reduced=(double)x/16, x2=reduced*reduced,x3=x2*reduced;
    double e=(120-60*reduced+12*x2-x3)/(120+60*reduced+12*x2+x3);
    e*=e; e*=e; e*=e; e*=e;
    return (float)e;
}
static void Spring(float& value,float& velocity,float target,float dt,float seconds) {
    float omega=2/seconds, change=value-target, temp=(velocity+omega*change)*dt;
    float decay=Decay(omega*dt), next=target+(change+temp)*decay;
    velocity=(velocity-omega*temp)*decay;
    if ((target-value>0)==(next>target)) { next=target; velocity=0; }
    // Slow angular damping can otherwise stall a few float steps from target.
    // This snap remains below 0.0005 degrees and restores exact native output.
    if (Abs(next-target)<0.000008f && Abs(velocity)<0.00005f) { next=target; velocity=0; }
    // At the slowest response a float can stall outside the ordinary epsilon.
    // Release the remaining <0.006 degree correction only when it stops moving.
    if (next==value && Abs(next-target)<0.0001f && Abs(velocity)<0.00005f) { next=target; velocity=0; }
    value=next;
}
static void MotionApply(ZoomState* shared,U64 camera,U64 node) {
    MotionState* s=(MotionState*)((char*)shared+136);
    if (!s->cinematic && !s->breathing) { s->initialized=0; return; }
    float* direction=(float*)(node+0x140);
    float nx=direction[0],ny=direction[1],nz=direction[2];
    float len=nx*nx+ny*ny+nz*nz;
    U64 now=0;
    // Strength 1..100 combined with response rate 10..300%.
    if (!(len>0.81f && len<1.21f) || !(s->seconds>=0.049f && s->seconds<=10.001f)
        || !(s->amplitude>=0 && s->amplitude<=0.020945f) || !(s->frequency>=0.0999f && s->frequency<=0.5001f)
        || !shared->counter || !shared->frequency || !shared->counter(&now)) { s->initialized=0; return; }
    unsigned mode=*(unsigned char*)(camera+0x38);
    bool reset=!s->initialized || s->consumed!=s->generation || s->node!=node || s->camera!=camera || s->mode!=mode
        || now<s->tick || now-s->tick>shared->frequency/4
        || !(s->yaw>=-Pi && s->yaw<=Pi && s->pitch>=-Pi/2 && s->pitch<=Pi/2)
        || !(s->phase>=0 && s->phase<=TwoPi*2 && s->envelope>=0 && s->envelope<=0.020946f)
        || !(s->yawVelocity>-1000 && s->yawVelocity<1000 && s->pitchVelocity>-1000 && s->pitchVelocity<1000);
    float dt=reset ? 0 : (float)((double)(now-s->tick)/(double)shared->frequency);
    float horizontal=Root(nx*nx+nz*nz);
    float targetYaw=horizontal>0.00001f ? Atan2(nx,nz) : (reset ? 0 : s->yaw);
    float targetPitch=Atan2(-ny,horizontal);
    s->sequence++;
    if (reset) {
        s->yaw=targetYaw; s->pitch=targetPitch; s->yawVelocity=s->pitchVelocity=0;
        s->phase=0; s->envelope=0;
        s->node=node; s->camera=camera; s->mode=mode; s->consumed=s->generation;
        s->initialized=1;
    }
    s->tick=now;
    if (s->cinematic) {
        // Express the target around the current angle, across the +/- PI seam.
        targetYaw=s->yaw+Wrap(targetYaw-s->yaw);
        Spring(s->yaw,s->yawVelocity,targetYaw,dt,s->seconds);
        Spring(s->pitch,s->pitchVelocity,targetPitch,dt,s->seconds);
        s->yaw=Wrap(s->yaw);
    } else { s->yaw=targetYaw; s->pitch=targetPitch; s->yawVelocity=s->pitchVelocity=0; }
    // Fade breathing in/out; keep the phase bounded and independent of render FPS.
    float wanted=s->breathing ? s->amplitude : 0;
    s->envelope = wanted+(s->envelope-wanted)*Decay(dt/0.3f);
    s->phase += (double)dt*s->frequency*TwoPi;
    if (s->phase>=TwoPi*2) s->phase-=TwoPi*2;
    float phase=(float)s->phase;
    float pitch=s->pitch+s->envelope*(0.8f*Sin(phase)+0.2f*Sin(2*Wrap(phase)));
    float yaw=s->yaw+s->envelope*0.45f*Sin(phase*0.5f);
    if (pitch>Pi/2-0.00001f) pitch=Pi/2-0.00001f;
    if (pitch<-Pi/2+0.00001f) pitch=-Pi/2+0.00001f;
    float cp=Cos(pitch),x=Sin(yaw)*cp,y=-Sin(pitch),z=Cos(yaw)*cp;
    float norm=Root(x*x+y*y+z*z); x/=norm; y/=norm; z/=norm;
    // Exact passthrough once settled: neutral output does not introduce even
    // approximation-level movement or alter the native vector's encoding.
    if ((!s->cinematic || (Abs(Wrap(s->yaw-targetYaw))<0.000001f && Abs(s->pitch-targetPitch)<0.000001f))
        && s->envelope<0.00000001f) { x=nx; y=ny; z=nz; }
    s->inputX=nx; s->inputY=ny; s->inputZ=nz;
    s->outputX=x; s->outputY=y; s->outputZ=z;
    direction[0]=x; direction[1]=y; direction[2]=z;
    s->applied++; s->sequence++;
}

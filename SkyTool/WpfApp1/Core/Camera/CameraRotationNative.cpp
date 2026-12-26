// Native final-view basis. No allocation, rendering API calls or blocking locks.
typedef unsigned long long U64;
extern "C" { int _fltused=0; }
struct State {
    volatile U64 config, lease;
    U64 context, player, frequency;
    int (*counter)(U64*);
    U64 (*foreground)();
    unsigned (*windowProcess)(U64,unsigned*);
    volatile U64 command; // 时间戳低两位：0 停止、1 左转、2 右转、3 回正
    unsigned pid, initialized;
    U64 tick;
    float target, value, velocity, output;
    volatile unsigned sequence;
    unsigned applied;
    unsigned consumed;
    unsigned rejection;
    volatile unsigned entries, accepted;
    U64 observedRenderer, observedCamera;
    U64 secondaryScope;
    U64 reserved[2];
    float bank;
    unsigned appliedGeneration;
    volatile U64 appliedTick;
};
static_assert(__builtin_offsetof(State,command)==64 && sizeof(State)==184,"rotation layout");
static const float Pi=3.14159265358979323846f,TwoPi=6.2831853071795864769f;
static float Wrap(float x) { if(x>Pi)x-=TwoPi;if(x< -Pi)x+=TwoPi;return x; }
// Bounded minimax atan, matching the camera motion helper. No CRT imports.
static float Atan(float x) {
    float q=x*x;
    return x*(0.99997726f+q*(-0.33262347f+q*(0.19354346f+q*(-0.11643287f+q*(0.05265332f+q*(-0.01172120f))))));
}
static float Atan2(float y,float x) {
    float ax=x<0?-x:x,ay=y<0?-y:y;
    float a=ax>=ay?Atan(y/x):(y>=0?Pi/2:-Pi/2)-Atan(x/y);
    if(ax>=ay&&x<0)a+=y>=0?Pi:-Pi;
    return a;
}
static float Sin(float x) {
    x=Wrap(x);if(x>Pi/2)x=Pi-x;if(x< -Pi/2)x=-Pi-x;
    float q=x*x;return x*(1+q*(-1.0f/6+q*(1.0f/120+q*(-1.0f/5040+q*(1.0f/362880+q*(-1.0f/39916800))))));
}
static float Decay(float x) {
    double r=(double)x/16,q=r*r,c=q*r,e=(120-60*r+12*q-c)/(120+60*r+12*q+c);
    e*=e;e*=e;e*=e;e*=e;return (float)e;
}
extern "C" __declspec(dllexport) void RotateFrame(State* s,U64 camera,U64 context,U64 renderer) {
    U64 config=s->config,now=0;
    if(!(config&1) || !s->counter || !s->frequency || !s->counter(&now) || now<s->lease || now-s->lease>s->frequency*3/2) {
        s->rejection=1;s->initialized=0;s->target=s->value=s->velocity=s->output=s->bank=0;return;
    }
    unsigned strength=(unsigned)(config>>32);
    if(strength>100) {s->rejection=2;return;}
    float* right=(float*)(camera+0xF0);float* up=(float*)(camera+0x100);
    float a=0,b=0,d=0;
    for(int i=0;i<3;i++) {a+=right[i]*right[i];b+=up[i]*up[i];d+=right[i]*up[i];}
    if(!(a>0.99f && a<1.01f && b>0.99f && b<1.01f && d> -0.01f && d<0.01f)) {s->rejection=3;return;}
    unsigned generation=(unsigned)(config>>16)&65535;
    if(s->consumed!=generation) {s->initialized=0;s->consumed=generation;}
    bool valid=s->target>=-Pi && s->target<=Pi && s->value>=-Pi && s->value<=Pi && s->velocity>-100 && s->velocity<100;
    bool reset=!s->initialized || !valid || now<s->tick || now-s->tick>s->frequency/4;
    float dt=reset ? 0 : (float)((double)(now-s->tick)/(double)s->frequency);
    if(reset) {s->velocity=0;if(!s->initialized || !valid)s->target=s->value=0;}
    s->tick=now;s->initialized=1;
    U64 command=s->command,stamp=command&~3ULL;
    unsigned action=(unsigned)(command&3),pid=0;
    // 独立短时效：后台暂停、失焦或账号切换时不能沿用旧指令继续旋转。
    if(!(config&8) && action && now>=stamp && now-stamp<=s->frequency/10 && s->foreground && s->windowProcess
        && s->windowProcess(s->foreground(),&pid) && pid==s->pid) {
        if(action==3) {
            // Home levels the displayed image, including native roll restored
            // by a saved rig or route. Clearing only our offset leaves it tilted.
            // At a vertical look direction no world horizon exists; retain the
            // current target instead of choosing an unstable roll from noise.
            if(right[1]*right[1]+up[1]*up[1]>0.00000001f)
                s->target=Wrap(-Atan2(right[1],up[1]));
        }
        else {
            int direction=action==1?1:-1;
            s->target=Wrap(s->target+direction*(Pi/4)*dt);
        }
    }
    if(!(config&2)) {s->value=s->target;s->velocity=0;}
    else if(dt>0) {
        float seconds=0.06f+0.94f*strength/100,omega=2/seconds;
        float change=Wrap(s->value-s->target),temp=(s->velocity+omega*change)*dt,decay=Decay(omega*dt);
        s->value=Wrap(s->target+(change+temp)*decay);
        s->velocity=(s->velocity-omega*temp)*decay;
        if(change<0.000008f && change> -0.000008f && s->velocity<0.00005f && s->velocity> -0.00005f) {s->value=s->target;s->velocity=0;}
    }
    float output=s->value;
    if(config&4) {
        // 只读本地动画最终模型坐标轴；不更改人物、速度或碰撞数据。
        U64 field=s->player+0x40;
        U64 animation=*(U64*)(field+(((unsigned)field>>9)&0x18));
        float wanted=0;
        if(animation>=0x10000 && animation<0x00007FFFFFFF0000ULL && *(U64*)(animation+0x53F8)==s->player
            && *(unsigned*)(animation+0x3468)==1) {
            float* modelRight=(float*)(animation+0x80);
            float* modelUp=(float*)(animation+0x90);
            float* modelForward=(float*)(animation+0xA0);
            float r2=0,u2=0,f2=0,ru=0,uf=0,fr=0,projectR=0,projectU=0;
            for(int i=0;i<3;i++) {
                r2+=modelRight[i]*modelRight[i];u2+=modelUp[i]*modelUp[i];f2+=modelForward[i]*modelForward[i];
                ru+=modelRight[i]*modelUp[i];uf+=modelUp[i]*modelForward[i];fr+=modelForward[i]*modelRight[i];
                projectR+=modelUp[i]*right[i];projectU+=modelUp[i]*up[i];
            }
            if(r2>0.0001f && r2<10000 && u2>0.0001f && u2<10000 && f2>0.0001f && f2<10000
                && ru*ru<r2*u2*.01f && uf*uf<u2*f2*.01f && fr*fr<f2*r2*.01f
                && projectR*projectR+projectU*projectU>u2*.01f) {
                wanted=-Atan2(projectR,projectU);
                // 限制最大侧倾为 75 度，避免视角接近垂直时翻转。
                if(wanted>1.308997f)wanted=1.308997f;
                if(wanted< -1.308997f)wanted=-1.308997f;
            }
        }
        // 使用独立的平滑量，避免把上帧输出再次累加到原生镜头。
        float previous=s->bank;
        if(reset || !(previous>=-Pi && previous<=Pi))previous=0;
        s->bank=wanted+(previous-wanted)*Decay(dt/.12f);
        output=Wrap(s->value+s->bank);
        if(*(U64*)(context+0x330)+0x30!=s->player) {s->rejection=4;return;}
    }
    float sn=Sin(output),cs=Sin(Wrap(output+Pi/2));
    // Recheck publication after the system calls. An account/actor handoff or
    // shutdown must not let an already-entered old trampoline write a new pose.
    if(s->config!=config || s->context!=context || *(U64*)(context+0xA0)!=camera
        || *(U64*)(context+0x1C0)!=renderer || *(U64*)(context+0x330)+0x30!=s->player) {s->rejection=4;return;}
    s->sequence++;
    for(int i=0;i<3;i++) {float r=right[i],u=up[i];right[i]=r*cs+u*sn;up[i]=u*cs-r*sn;}
    s->output=output;s->rejection=0;s->applied++;s->appliedGeneration=generation;s->appliedTick=now;s->sequence++;
}

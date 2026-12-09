// Bounded route table in the existing writable state page: no game-thread
// allocation, locks, loops over untrusted counts, or remote function calls.
struct RoutePoint {
    float x,y,z,dx,dy,dz,roll,zoom,blur,brightness,fov;
    float duration,hold; unsigned path,ease,aim;
    float tx,ty,tz,arc[9];
};
static_assert(sizeof(RoutePoint)==112,"route point layout");
struct RouteState {
    volatile int command; volatile unsigned status;
    unsigned count,index; double seconds; U64 tick;
    U64 context,player,scene,camera,node,mapAddress;
    unsigned mapHash,generation; volatile unsigned sequence; unsigned applied;
    float x,y,z,dx,dy,dz,roll,zoom,blur,brightness,fov;
    unsigned initialized; float yaw,pitch; unsigned reserved[10];
    RoutePoint points[24];
};
static_assert(__builtin_offsetof(RouteState,points)==192,"route header layout");
static_assert(sizeof(RouteState)+928<=4096,"route fits writable page");
static RouteState* Route(ZoomState* s){return (RouteState*)((char*)s+928);}
static bool RoutePointValid(RoutePoint* p){
    float len=p->dx*p->dx+p->dy*p->dy+p->dz*p->dz;
    if(!Coordinate(p->x)||!Coordinate(p->y)||!Coordinate(p->z)||!(len>.99f&&len<1.01f)
        ||!(p->roll>=-Pi&&p->roll<=Pi)||!(p->zoom>=0&&p->zoom<=1)||!(p->blur>=0&&p->blur<=1)||!(p->brightness>=0&&p->brightness<=1)
        ||!(p->duration>=.2f&&p->duration<=600)||!(p->hold>=0&&p->hold<=120)||p->path>2||p->ease>1||p->aim>4
        ||!Coordinate(p->tx)||!Coordinate(p->ty)||!Coordinate(p->tz)||p->arc[0]!=0)return false;
    for(unsigned i=1;i<9;i++)if(!(p->arc[i]>=p->arc[i-1]&&p->arc[i]<=10000000))return false;
    return true;
}
static float RouteLerp(float a,float b,float t){return a+(b-a)*t;}
static void RouteTangent(RouteState* r,unsigned i,float* v){
    if(r->points[i].path==2||(i&&r->points[i-1].path==2)){v[0]=v[1]=v[2]=0;return;}
    RoutePoint* p=&r->points[i];RoutePoint* a=&r->points[i?i-1:0];RoutePoint* b=&r->points[i+1<r->count?i+1:i];
    float ax=p->x-a->x,ay=p->y-a->y,az=p->z-a->z,bx=b->x-p->x,by=b->y-p->y,bz=b->z-p->z;
    if(!i){v[0]=bx;v[1]=by;v[2]=bz;return;}
    if(i+1==r->count){v[0]=ax;v[1]=ay;v[2]=az;return;}
    v[0]=(b->x-a->x)*.5f;v[1]=(b->y-a->y)*.5f;v[2]=(b->z-a->z)*.5f;
    float limit=Root(ax*ax+ay*ay+az*az),other=Root(bx*bx+by*by+bz*bz);if(other<limit)limit=other;
    float len=Root(v[0]*v[0]+v[1]*v[1]+v[2]*v[2]);if(len>limit&&len>0){v[0]*=limit/len;v[1]*=limit/len;v[2]*=limit/len;}
}
// Shared physical velocities and zero acceleration at smooth knots. All loops
// remain bounded to table neighbours; this path allocates nothing per frame.
static float RouteBlend(float a,float b,float m0,float m1,float u){
    if(u<=0)return a;if(u>=1)return b;
    if(u>.5f){float v=a;a=b;b=v;v=m0;m0=-m1;m1=-v;u=1-u;}
    float u3=u*u*u;
    return a+(b-a)*(u3*(10+u*(-15+6*u)))+m0*(u+u3*(-6+u*(8-3*u)))+m1*(u3*(-4+u*(7-3*u)));
}
static void RouteVelocity(RouteState* r,unsigned i,float* v){
    v[0]=v[1]=v[2]=0;if(!i||i+1==r->count||r->points[i].hold>0||r->points[i-1].path==2||r->points[i].path==2)return;
    RoutePoint* p=&r->points[i];RoutePoint* a=&r->points[i-1];RoutePoint* b=&r->points[i+1];
    float ax=p->x-a->x,ay=p->y-a->y,az=p->z-a->z,bx=b->x-p->x,by=b->y-p->y,bz=b->z-p->z;
    float al=Root(ax*ax+ay*ay+az*az),bl=Root(bx*bx+by*by+bz*bz);if(al<.00001f||bl<.00001f)return;
    ax/=al;ay/=al;az/=al;bx/=bl;by/=bl;bz/=bl;float dot=ax*bx+ay*by+az*bz;
    bool before=a->path==0,after=p->path==0;
    if(before&&after&&dot<.9999f)return;if((before||after)&&dot<=0)return;
    float x=before?ax:after?bx:ax+bx,y=before?ay:after?by:ay+by,z=before?az:after?bz:az+bz;
    float norm=Root(x*x+y*y+z*z);if(norm<.00001f)return;
    float left=al/a->duration,right=bl/p->duration,speed=2*left*right/(left+right);
    if(!before&&!after){float bend=(1+dot)*.5f;speed*=Root(bend>0?bend:0);}
    v[0]=x/norm*speed;v[1]=y/norm*speed;v[2]=z/norm*speed;
}
static float RouteChannel(RoutePoint* p,unsigned channel){
    if(channel==0)return Atan2(p->dx,p->dz);if(channel==1)return Atan2(-p->dy,Root(p->dx*p->dx+p->dz*p->dz));
    if(channel==2)return p->roll;if(channel==3)return p->zoom;if(channel==4)return p->blur;return p->brightness;
}
static float RouteDelta(float a,float b,unsigned channel){return channel==0||channel==2?Wrap(b-a):b-a;}
static float RouteChannelVelocity(RouteState* r,unsigned i,unsigned channel){
    if(!i||i+1==r->count||r->points[i].hold>0||r->points[i-1].path==2||r->points[i].path==2)return 0;
    float a=RouteDelta(RouteChannel(&r->points[i-1],channel),RouteChannel(&r->points[i],channel),channel)/r->points[i-1].duration;
    float b=RouteDelta(RouteChannel(&r->points[i],channel),RouteChannel(&r->points[i+1],channel),channel)/r->points[i].duration;
    return a*b>0?2*a*b/(a+b):0;
}
static float RouteChannelSample(RouteState* r,unsigned i,unsigned channel,float u){
    RoutePoint* p=&r->points[i];RoutePoint* q=&r->points[i+1<r->count?i+1:i];
    float a=RouteChannel(p,channel),b=a+RouteDelta(a,RouteChannel(q,channel),channel);
    if(i+1==r->count)return a;
    if(p->path==2)return a; // The double-precision timeline alone owns cut boundaries.
    if(!p->ease)return RouteLerp(a,b,u);
    float v=RouteBlend(a,b,RouteChannelVelocity(r,i,channel)*p->duration,RouteChannelVelocity(r,i+1,channel)*p->duration,u);
    return channel>=3?(v<0?0:v>1?1:v):v;
}
static float RouteArcTime(RoutePoint* a,float u){
    float length=a->arc[8];if(length<.00001f)return u;float distance=u*length;
    for(unsigned n=0;n<8;n++)if(distance<=a->arc[n+1]){
        float span=a->arc[n+1]-a->arc[n];if(span<.0000001f)return n/8.f;
        float slope=1/span,left=n==0?slope:2/(a->arc[n+1]-a->arc[n-1]),right=n==7?slope:2/(a->arc[n+2]-a->arc[n]);
        float x=(distance-a->arc[n])/span,x2=x*x,x3=x2*x;
        return (n+(-2*x3+3*x2)+(x3-2*x2+x)*left*span+(x3-x2)*right*span)/8;
    }return 1;
}
static void RoutePosition(RouteState* r,unsigned i,float t){
    RoutePoint* a=&r->points[i];RoutePoint* b=&r->points[i+1];
    if(a->path==2){r->x=a->x;r->y=a->y;r->z=a->z;return;}
    if(a->ease){float m0[3],m1[3];RouteVelocity(r,i,m0);RouteVelocity(r,i+1,m1);
        r->x=RouteBlend(a->x,b->x,m0[0]*a->duration,m1[0]*a->duration,t);
        r->y=RouteBlend(a->y,b->y,m0[1]*a->duration,m1[1]*a->duration,t);
        r->z=RouteBlend(a->z,b->z,m0[2]*a->duration,m1[2]*a->duration,t);return;}
    if(!a->path){r->x=RouteLerp(a->x,b->x,t);r->y=RouteLerp(a->y,b->y,t);r->z=RouteLerp(a->z,b->z,t);return;}
    float m0[3],m1[3];RouteTangent(r,i,m0);RouteTangent(r,i+1,m1);
    float t2=t*t,t3=t2*t,h0=2*t3-3*t2+1,h1=t3-2*t2+t,h2=-2*t3+3*t2,h3=t3-t2;
    r->x=a->x+h2*(b->x-a->x)+h1*m0[0]+h3*m1[0];r->y=a->y+h2*(b->y-a->y)+h1*m0[1]+h3*m1[1];r->z=a->z+h2*(b->z-a->z)+h1*m0[2]+h3*m1[2];
}
// Each endpoint owns its follow history. Blending the displayed view back into
// a soft target's history would otherwise add lag at every keyframe boundary.
// reserved[1..4] hold two fixed-target angle pairs; reserved[5] identifies them.
static bool RouteAim(ZoomState* s,RouteState* r,unsigned index,unsigned slot,U64 camera,U64 node,float dt,bool initialized,float& yaw,float& pitch){
    RoutePoint* p=&r->points[index];
    float* history=(float*)&r->reserved[1+slot*2];
    if(p->aim==1||p->aim==2){
        float x=p->tx-r->x,y=p->ty-r->y,z=p->tz-r->z;
        if(x*x+y*y+z*z>.0025f){yaw=Atan2(x,z);pitch=Atan2(-y,Root(x*x+z*z));}
        else if(initialized){yaw=history[0];pitch=history[1];}
        else if(r->initialized){yaw=r->yaw;pitch=r->pitch;}
        if(p->aim==2&&initialized){float alpha=dt>0?1-Decay(dt/.18f):0;yaw=Wrap(history[0]+Wrap(yaw-history[0])*alpha);pitch=RouteLerp(history[1],pitch,alpha);}
    }else if(p->aim>=3){
        float cp=Cos(pitch),x=Sin(yaw)*cp,y=-Sin(pitch),z=Cos(yaw)*cp;
        if(!PlayerAimWith(RoutePlayer(s,index),s,camera,node,2,r->x,r->y,r->z,x,y,z))return false;
        yaw=Atan2(x,z);pitch=Atan2(-y,Root(x*x+z*z));
    }
    history[0]=yaw;history[1]=pitch;return true;
}
static bool RouteFrame(ZoomState* s,U64 camera,U64 node,float& fov){
    RouteState* r=Route(s);int cmd=r->command;
    if(cmd==-1)return false; // busy publication; only after previous route acknowledgement
    if(cmd==4){r->status=5;r->command=0;ShotResetMotion(s);return false;}
    if(cmd!=1&&r->status!=1&&r->status!=2)return false;
    if(r->count<2||r->count>24||*(unsigned char*)(camera+0x38)!=4||r->context!=s->context||r->player!=s->player
        ||r->camera!=camera||r->node!=node||!r->scene||s->player+0x38+*(U64*)(s->player+0x38)!=r->scene
        ||!r->mapHash||ShotMapHash(r->mapAddress)!=r->mapHash){r->status=4;r->command=0;Rig(s)->enabled=0;return false;}
    if(cmd==1)for(unsigned n=0;n<r->count;n++)if(!RoutePointValid(&r->points[n])){r->status=4;r->command=0;return false;}
    U64 now=0;if(!s->counter||!s->frequency||!s->counter(&now)){r->status=4;r->command=0;return false;}
    r->sequence++;
    float dt=0;
    if(cmd==1){r->seconds=0;r->initialized=0;r->reserved[0]=0;r->reserved[5]=0;r->status=1;r->tick=now;FocusInvalidate((FocusState*)((char*)s+392),12);}
    else if(now<r->tick||now-r->tick>s->frequency/2){r->status=2;} // long stalls pause, never jump across a cut
    else if(r->status==1)dt=(float)((double)(now-r->tick)/(double)s->frequency);
    if(cmd==2){r->status=2;dt=0;}if(cmd==3){r->status=1;r->reserved[0]=0;dt=0;}
    r->tick=now;r->seconds+=dt;unsigned previousIndex=r->index;
    double remaining=r->seconds;unsigned i=0;float u=0;
    for(unsigned n=0;n<24;n++){
        i=n;if(n>=r->count-1){if(remaining>=r->points[n].hold)r->status=3;break;}
        RoutePoint* p=&r->points[n];
        if(!(p->duration>=.2f&&p->duration<=600)||!(p->hold>=0&&p->hold<=120)||p->path>2||p->ease>1||p->aim>4){r->status=4;r->sequence++;if(r->command==cmd)r->command=0;return false;}
        if(remaining<p->hold)break;remaining-=p->hold;
        if(remaining<p->duration){u=(float)(remaining/p->duration);break;}remaining-=p->duration;
    }
    r->index=i;RoutePoint* a=&r->points[i];RoutePoint* b=&r->points[i+1<r->count?i+1:i];
    bool hadView=r->initialized!=0;float lastYaw=r->yaw,lastPitch=r->pitch;
    bool cut=false;for(unsigned n=previousIndex;n<i&&n<r->count;n++)if(r->points[n].path==2)cut=true;
    if(cut){r->initialized=0;r->reserved[5]=0;PlayerTrack* selected=RoutePlayer(s,i);if(selected)selected->consumed=0;}
    for(unsigned n=i?i-1:0;n<r->count&&n<=i+2;n++)if(!RoutePointValid(&r->points[n])){r->status=4;r->sequence++;if(r->command==cmd)r->command=0;return false;}
    if(i+1<r->count){float t=a->ease||!a->path?u:RouteArcTime(a,u);RoutePosition(r,i,t);}
    else{r->x=a->x;r->y=a->y;r->z=a->z;}
    float yaw=Wrap(RouteChannelSample(r,i,0,u)),pitch=RouteChannelSample(r,i,1,u);
    if(r->reserved[5]!=i+1){
        bool carry=r->reserved[5]==i&&i&&!cut&&(r->reserved[6]&2);
        if(carry){r->reserved[1]=r->reserved[3];r->reserved[2]=r->reserved[4];}
        r->reserved[5]=i+1;r->reserved[6]=carry?1:0;
    }
    bool sourceReady=(r->reserved[6]&1)!=0,destinationReady=(r->reserved[6]&2)!=0;
    // A quintic weight has zero angular switch velocity and acceleration at
    // both ends. It is driven by route time, so pause and frame rate cannot
    // change transition duration. Cuts never inspect their future target.
    float weight=a->path==2?0:u*u*u*(10+u*(-15+6*u));
    bool blendAim=a->path!=2&&(a->aim||b->aim);
    // A locked endpoint's recorded pose is irrelevant. Feeding its recorded
    // angle into the free endpoint would create a detour or a long seam turn.
    if(blendAim){yaw=RouteChannel(a,0);pitch=RouteChannel(a,1);}
    bool valid=RouteAim(s,r,i,0,camera,node,dt,sourceReady,yaw,pitch);
    if(valid)r->reserved[6]|=1;
    if(i+1<r->count&&a->path!=2&&u>0){
        float nextYaw=Wrap(RouteChannelSample(r,i,0,u)),nextPitch=RouteChannelSample(r,i,1,u);
        if(blendAim){nextYaw=RouteChannel(b,0);nextPitch=RouteChannel(b,1);}
        bool nextValid=RouteAim(s,r,i+1,1,camera,node,dt,destinationReady,nextYaw,nextPitch);
        valid=valid&&nextValid;
        if(valid){yaw=Wrap(yaw+Wrap(nextYaw-yaw)*weight);pitch=RouteLerp(pitch,nextPitch,weight);}
        if(nextValid)r->reserved[6]|=2;
    }
    if(!valid){r->status=2;r->reserved[0]=1;}
    if(r->reserved[0]&&hadView){yaw=lastYaw;pitch=lastPitch;}
    float cp=Cos(pitch);r->dx=Sin(yaw)*cp;r->dy=-Sin(pitch);r->dz=Cos(yaw)*cp;
    r->yaw=yaw;r->pitch=pitch;r->initialized=1;
    float norm=Root(r->dx*r->dx+r->dy*r->dy+r->dz*r->dz);r->dx/=norm;r->dy/=norm;r->dz/=norm;
    r->roll=Wrap(RouteChannelSample(r,i,2,u));r->zoom=RouteChannelSample(r,i,3,u);
    r->blur=RouteChannelSample(r,i,4,u);r->brightness=RouteChannelSample(r,i,5,u);
    if(!Coordinate(r->x)||!Coordinate(r->y)||!Coordinate(r->z)||!(norm>.99f&&norm<1.01f)
        ||!(r->zoom>=0&&r->zoom<=1)||!(r->blur>=0&&r->blur<=1)||!(r->brightness>=0&&r->brightness<=1)){
        r->status=4;r->sequence++;if(r->command==cmd)r->command=0;Rig(s)->enabled=0;return false;}
    float* p=(float*)(node+0x130);ShotRig* rig=Rig(s);
    rig->enabled=0;rig->context=s->context;rig->player=s->player;rig->scene=r->scene;rig->camera=camera;rig->node=node;
    rig->mapAddress=r->mapAddress;rig->mapHash=r->mapHash;
    rig->inputX=p[0];rig->inputY=p[1];rig->inputZ=p[2];rig->x=r->x-p[0];rig->y=r->y-p[1];rig->z=r->z-p[2];
    p[0]=r->x;p[1]=r->y;p[2]=r->z;rig->enabled=1;
    float* d=(float*)(node+0x140);d[0]=r->dx;d[1]=r->dy;d[2]=r->dz;
    float* value=(float*)(camera+0x100);float* wanted=(float*)(camera+0x120);float* velocity=(float*)(camera+0x110);
    value[0]=wanted[0]=yaw;value[1]=wanted[1]=pitch;value[2]=wanted[2]=r->roll;velocity[0]=velocity[1]=velocity[2]=0;
    ShotRoll(camera,node,r->roll);
    float* zoom=(float*)(camera+0x130);zoom[0]=zoom[1]=r->zoom;zoom[2]=0;
    float* blur=(float*)(camera+0x150);blur[0]=blur[1]=r->blur;blur[2]=0;
    float* bright=(float*)(camera+0x160);bright[0]=bright[1]=r->brightness;bright[2]=0;
    union{unsigned bits;float value;} coefficient={0xBFBCFF8B};fov=Pi/2+coefficient.value*r->zoom+s->extension*(1-r->zoom);
    r->fov=fov;ShotResetMotion(s);r->applied++;r->sequence++;
    // Acknowledge only after the actual camera writes; preserve a new pause or
    // stop posted while this frame was running for consumption on the next one.
    if(r->command==cmd)r->command=0;return true;
}

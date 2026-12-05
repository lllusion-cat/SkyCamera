// Fixed state appended at shared+264. Process only the native camera node's
// freshly published world position, never the character or flight input state.
struct MovementState {
    int enabled; float seconds; unsigned generation, initialized;
    U64 tick, node, camera;
    unsigned mode, consumed;
    volatile unsigned sequence;
    unsigned applied;
    double x, y, z, vx, vy, vz;
    float inputX, inputY, inputZ, outputX, outputY, outputZ;
};
static_assert(sizeof(MovementState)==128,"movement state layout");
static bool Coordinate(double x) { return x > -1000000 && x < 1000000; }
static void MoveAxis(double& value,double& velocity,float target,float dt,float seconds) {
    // Keep sub-float motion in double state so world-space rounding cannot
    // strand the camera a few float steps away from its stationary target.
    double omega=2.0/seconds,change=value-target,temp=(velocity+omega*change)*dt;
    double decay=Decay((float)(omega*dt)),next=target+(change+temp)*decay;
    velocity=(velocity-omega*temp)*decay;
    if ((target-value>0)==(next>target)) { next=target; velocity=0; }
    value=next;
    if (value-target<0.000001 && target-value<0.000001 && velocity<0.00001 && velocity> -0.00001) {
        value=target; velocity=0;
    }
}
static void MovementApply(ZoomState* shared,U64 camera,U64 node) {
    MovementState* s=(MovementState*)((char*)shared+264);
    if (!s->enabled) { s->initialized=0; return; }
    float* position=(float*)(node+0x130);
    float x=position[0],y=position[1],z=position[2];
    U64 now=0;
    if (!Coordinate(x) || !Coordinate(y) || !Coordinate(z)
        || !(s->seconds>=0.024f && s->seconds<=5.001f)
        || !shared->counter || !shared->frequency || !shared->counter(&now)) { s->initialized=0; return; }
    unsigned mode=*(unsigned char*)(camera+0x38);
    float dx=x-s->inputX,dy=y-s->inputY,dz=z-s->inputZ;
    bool reset=!s->initialized || s->generation!=s->consumed || s->node!=node || s->camera!=camera || s->mode!=mode
        || now<s->tick || now-s->tick>shared->frequency/4
        || !Coordinate(s->x) || !Coordinate(s->y) || !Coordinate(s->z)
        || !Coordinate(s->vx) || !Coordinate(s->vy) || !Coordinate(s->vz)
        || !Coordinate(s->inputX) || !Coordinate(s->inputY) || !Coordinate(s->inputZ)
        // A teleport or large scene discontinuity must not become a long flight.
        || !(dx*dx+dy*dy+dz*dz<=625);
    float dt=reset ? 0 : (float)((double)(now-s->tick)/(double)shared->frequency);
    s->sequence++;
    if (reset) {
        s->x=x; s->y=y; s->z=z; s->vx=s->vy=s->vz=0;
        s->node=node; s->camera=camera; s->mode=mode; s->consumed=s->generation; s->initialized=1;
    } else {
        MoveAxis(s->x,s->vx,x,dt,s->seconds);
        MoveAxis(s->y,s->vy,y,dt,s->seconds);
        MoveAxis(s->z,s->vz,z,dt,s->seconds);
    }
    s->tick=now;
    s->inputX=x; s->inputY=y; s->inputZ=z;
    s->outputX=(float)s->x; s->outputY=(float)s->y; s->outputZ=(float)s->z;
    // The fourth position lane is owned by the native camera and stays intact.
    position[0]=s->outputX; position[1]=s->outputY; position[2]=s->outputZ;
    s->applied++; s->sequence++;
}

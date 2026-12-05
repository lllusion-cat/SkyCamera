using System;
using System.Numerics;

namespace InfiniteEnergy.Camera;

internal sealed partial record CameraRoute
{
    // Quintic Hermite interpolation: endpoint velocities are in units/second;
    // endpoint accelerations are zero on both sides of a smooth join. Do not
    // apply a second, per-segment arc/ease remapping to this time parameter.
    internal static float Blend(float a,float b,float m0,float m1,float u)
    {
        if(u<=0)return a;if(u>=1)return b;
        if(u>.5f){(a,b)=(b,a);(m0,m1)=(-m1,-m0);u=1-u;}
        float u2=u*u,u3=u2*u;
        return a+(b-a)*(u3*(10+u*(-15+6*u)))
            +m0*(u+u3*(-6+u*(8-3*u)))+m1*(u3*(-4+u*(7-3*u)));
    }
    private Vector3 SmoothPosition(int i,float u)
    {
        var a=V(Points[i].Pose);var b=V(Points[i+1].Pose);float duration=Points[i].Duration;
        var m0=Velocity(i)*duration;var m1=Velocity(i+1)*duration;
        return new(Blend(a.X,b.X,m0.X,m1.X,u),Blend(a.Y,b.Y,m0.Y,m1.Y,u),Blend(a.Z,b.Z,m0.Z,m1.Z,u));
    }
    private Vector3 Velocity(int i)
    {
        if(i==0||i+1==Points.Length||Points[i].Hold>0||Points[i-1].Path==CameraRoutePath.Cut||Points[i].Path==CameraRoutePath.Cut)return Vector3.Zero;
        var incoming=V(Points[i].Pose)-V(Points[i-1].Pose);var outgoing=V(Points[i+1].Pose)-V(Points[i].Pose);
        float a=incoming.Length(),b=outgoing.Length();if(a<.00001f||b<.00001f)return Vector3.Zero;
        incoming/=a;outgoing/=b;float dot=Vector3.Dot(incoming,outgoing);
        bool lineBefore=Points[i-1].Path==CameraRoutePath.Straight,lineAfter=Points[i].Path==CameraRoutePath.Straight;
        if(lineBefore&&lineAfter&&dot<.9999f)return Vector3.Zero;
        if((lineBefore||lineAfter)&&dot<=0)return Vector3.Zero;
        var direction=lineBefore?incoming:lineAfter?outgoing:incoming+outgoing;
        float norm=direction.Length();if(norm<.00001f)return Vector3.Zero;
        direction/=norm;
        float left=a/Points[i-1].Duration,right=b/Points[i].Duration;
        float speed=2*left*right/(left+right);
        // A straight segment has a prescribed direction. Curves use a unit
        // bisector, reducing speed on sharp bends without reversing either leg.
        if(!lineBefore&&!lineAfter)speed*=MathF.Sqrt(MathF.Max(0,(1+dot)*.5f));
        return direction*speed;
    }
    internal Vector3 SamplePosition(int i,float u)
    {
        if(Points[i].Ease==CameraRouteEase.Smooth||Points[i].Path!=CameraRoutePath.Curve)return Position(i,u);
        var arc=Arc(i);float length=arc[8];if(length<.00001f)return Position(i,u);
        float distance=u*length;
        for(int n=0;n<8;n++)if(distance<=arc[n+1]){
            float span=arc[n+1]-arc[n];if(span<.0000001f)return Position(i,n/8f);
            // Monotone inverse-distance interpolation removes the old speed
            // steps at the eight lookup-bin boundaries, without changing time.
            float slope=1/span,left=n==0?slope:2/(arc[n+1]-arc[n-1]),right=n==7?slope:2/(arc[n+2]-arc[n]);
            float x=(distance-arc[n])/span,x2=x*x,x3=x2*x;
            float t=n+(-2*x3+3*x2)+(x3-2*x2+x)*left*span+(x3-x2)*right*span;
            return Position(i,t/8);
        }
        return Position(i,1);
    }
    private float Channel(int point,int channel)
    {
        var p=Points[point].Pose;
        return channel switch{0=>MathF.Atan2(p.ForwardX,p.ForwardZ),1=>MathF.Atan2(-p.ForwardY,MathF.Sqrt(p.ForwardX*p.ForwardX+p.ForwardZ*p.ForwardZ)),2=>p.Roll,3=>p.Zoom,4=>p.Blur,_=>p.Brightness};
    }
    private static float Delta(float a,float b,int channel)
    {
        float d=b-a;if(channel is 0 or 2){if(d>MathF.PI)d-=2*MathF.PI;if(d< -MathF.PI)d+=2*MathF.PI;}return d;
    }
    private float ChannelVelocity(int i,int channel)
    {
        if(i==0||i+1==Points.Length||Points[i].Hold>0||Points[i-1].Path==CameraRoutePath.Cut||Points[i].Path==CameraRoutePath.Cut)return 0;
        float a=Delta(Channel(i-1,channel),Channel(i,channel),channel)/Points[i-1].Duration,
            b=Delta(Channel(i,channel),Channel(i+1,channel),channel)/Points[i].Duration;
        // A reversal (including equal values) must ease to zero to avoid
        // overshooting optical [0,1] ranges and to avoid angle extrema snapping.
        return a*b>0?2*a*b/(a+b):0;
    }
    internal float SampleChannel(int i,int channel,float u)
    {
        if(Points[i].Path==CameraRoutePath.Cut)return Channel(u>=1?i+1:i,channel);
        float a=Channel(i,channel),b=a+Delta(a,Channel(i+1,channel),channel);
        if(Points[i].Ease==CameraRouteEase.Linear)return a+(b-a)*u;
        float duration=Points[i].Duration;
        float value=Blend(a,b,ChannelVelocity(i,channel)*duration,ChannelVelocity(i+1,channel)*duration,u);
        return channel>=3?Math.Clamp(value,0,1):value;
    }
}

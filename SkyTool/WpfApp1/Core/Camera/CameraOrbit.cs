using System;
using System.IO;
using System.Numerics;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed record CameraOrbit(float Radius=10,float Speed=15,float Tilt=0,bool Reverse=false)
{
    internal void Validate() { if(!float.IsFinite(Radius)||Radius is < .1f or >200
        ||!float.IsFinite(Speed)||Speed is < .1f or >180||!float.IsFinite(Tilt)||Tilt is < -60 or >60)
        throw new InvalidDataException("环绕参数无效：半径 0.1～200，角速度 0.1～180°/秒，倾斜 -60～60°。"); }
    // Tilt about the world's X axis inclines the orbital plane in Y.
    internal Vector3 Offset(float phase)=>new(Radius*MathF.Cos(phase),Radius*MathF.Sin(phase)*MathF.Sin(Tilt*MathF.PI/180),Radius*MathF.Sin(phase)*MathF.Cos(Tilt*MathF.PI/180));
    internal CameraRoute Preview(CameraRouteTarget target)
    {
        var points=new CameraRoutePoint[17];
        for(int i=0;i<points.Length;i++){
            var eye=target.Position+Offset(i*MathF.Tau/16);var forward=Vector3.Normalize(target.Position-eye);
            points[i]=new(new Guid(i+1,0,0,new byte[8]),"环绕机位 "+(i+1),target.Map,
                new(eye.X,eye.Y,eye.Z,forward.X,forward.Y,forward.Z,0,.5f,0,.5f,MathF.PI/2),Path:CameraRoutePath.Curve,Aim:CameraRouteAim.Strict);
        }
        return new(points,target){IsOrbitPreview=true};
    }
}
internal sealed record CameraOrbitProgress(int Status=0,uint Applied=0,float X=0,float Y=0,float Z=0,float Phase=0)
{ internal bool Active=>Status==1; }
internal interface ICameraOrbitController
{
    void StartOrbit(CameraOrbit settings,CameraRouteTarget target,bool player,bool soft,CancellationToken token);
    void StopOrbit(CancellationToken token);
    CameraOrbitProgress ReadOrbit();
}

internal sealed partial class CameraController : ICameraOrbitController
{
    // End of the existing bounded player state allocation, outside all 24 bindings.
    internal const int OrbitOffset=5120,OrbitBytes=192;
    private long OrbitAddress=>_playerData==0?0:_playerData+OrbitOffset;
    public void StartOrbit(CameraOrbit settings,CameraRouteTarget target,bool player,bool soft,CancellationToken token)
    {
        settings.Validate();target.Validate();token.ThrowIfCancellationRequested();
        if(_routes?.Active==true||ReadOrbit().Active)throw new InvalidOperationException("请先停止当前运镜。");
        var s=RequireShotSession();if(target.Map!=s.Map)throw new InvalidDataException("环绕目标已不在当前地图。");
        if(player&&(_playerRequest.Owner!=CameraPlayerTrackOwner.Motion||_playerRequest.Player==null))throw new InvalidDataException("请先锁定人物追踪目标。");
        if(!player&&(!_motion.FixedPoint||ReadFocusTarget(token)!=target))throw new InvalidDataException("请先固定注视目标。");
        EnsurePlayerData();if(_zoomClock==0){_zoomClock=_memory.ResolvePerformanceCounter();_memory.Write(_cave+4160,BitConverter.GetBytes(_zoomClock));_memory.Write(_cave+4224,BitConverter.GetBytes(System.Diagnostics.Stopwatch.Frequency));}
        var bytes=new byte[OrbitBytes];
        void Q(int at,long v)=>BitConverter.GetBytes(v).CopyTo(bytes,at);
        void I(int at,int v)=>BitConverter.GetBytes(v).CopyTo(bytes,at);
        void F(int at,float v)=>BitConverter.GetBytes(v).CopyTo(bytes,at);
        Q(16,s.Actor.Context);Q(24,s.Actor.Player);Q(32,s.Actor.Position);Q(40,s.Camera);Q(48,s.Node);
        Q(56,_memory.ModuleBase+0x4867000);
        byte[] map=_memory.Read(_memory.ModuleBase+0x4867000,128);int end=Array.FindIndex(map,b=>b is 0 or 10);
        if(end<14)throw new InvalidDataException("地图记录未就绪。");uint hash=2166136261;for(int i=0;i<end;i++)hash=unchecked((hash^map[i])*16777619);
        I(64,unchecked((int)hash));I(68,player?1:0);I(72,soft?1:0);
        F(76,settings.Radius);F(80,settings.Speed*MathF.PI/180*(settings.Reverse?-1:1));F(84,settings.Tilt*MathF.PI/180);
        F(88,target.X);F(92,target.Y);F(96,target.Z);I(100,player?_memory.Int32(_playerData+4):unchecked((int)_focusGeneration));
        _memory.Write(OrbitAddress,BitConverter.GetBytes(-1));
        try{_memory.Write(OrbitAddress+4,bytes.AsSpan(4).ToArray());RequireSame(s);token.ThrowIfCancellationRequested();_memory.Write(OrbitAddress,BitConverter.GetBytes(1));WaitOrbit(1,token);}
        catch{_memory.Write(OrbitAddress,BitConverter.GetBytes(2));throw;}
    }
    public CameraOrbitProgress ReadOrbit()
    {
        if(OrbitAddress==0)return new();
        for(int retry=0;retry<8;retry++){
            uint seq=BitConverter.ToUInt32(_memory.Read(OrbitAddress+8,4));if((seq&1)!=0){Thread.Yield();continue;}
            var b=_memory.Read(OrbitAddress,OrbitBytes);
            if(seq==BitConverter.ToUInt32(b,8)&&seq==BitConverter.ToUInt32(_memory.Read(OrbitAddress+8,4)))
                return new(BitConverter.ToInt32(b,0)==2?2:BitConverter.ToInt32(b,4),BitConverter.ToUInt32(b,12),BitConverter.ToSingle(b,88),BitConverter.ToSingle(b,92),BitConverter.ToSingle(b,96),BitConverter.ToSingle(b,132));
        }
        throw new InvalidDataException("正在读取环绕帧，请稍后重试。");
    }
    public void StopOrbit(CancellationToken token)
    {if(OrbitAddress==0)return;_memory.Write(OrbitAddress,BitConverter.GetBytes(2));if(!_motionPaused&&_memory.Byte(_memory.Pointer(_memory.Pointer(_ownerContext+0x878)+0x70)+0x38)==4)WaitOrbit(2,token);}
    private void WaitOrbit(int expected,CancellationToken token)
    {
        long end=Environment.TickCount64+1500;
        while(true){token.ThrowIfCancellationRequested();var p=ReadOrbit();if(p.Status==expected&&_memory.Int32(OrbitAddress)==0)return;
            if(p.Status==3)throw new InvalidDataException("环绕已停止：无人机、地图或目标已变化。");
            if(Environment.TickCount64>=end)throw new InvalidDataException("等待环绕帧确认超时，请保持无人机取景。");token.WaitHandle.WaitOne(5);}
    }
}

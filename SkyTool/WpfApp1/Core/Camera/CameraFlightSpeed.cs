using System;
using System.IO;
namespace InfiniteEnergy.Camera;

internal interface ICameraFlightSpeed { void SetFlightSpeed(int percent); }
internal readonly record struct FlightOwner(long Camera,long Context,long Player);
internal sealed class FlightSpeedState
{
    internal const int Offset=0x260;
    internal static bool Valid(float value)=>float.IsFinite(value)&&value>0.001f&&value<=1000;
    private FlightOwner? owner;
    private float original,applied;
    private bool conflict;
    internal bool Pending=>owner.HasValue;
    internal void Update(FlightOwner? next,int percent,Func<FlightOwner,bool> owns,Func<FlightOwner,float> read,Action<FlightOwner,float> write)
    {
        if(percent is <20 or >500)throw new ArgumentOutOfRangeException(nameof(percent));
        if(next!=owner||percent==100){
            if(owner is {} previous&&!conflict&&owns(previous)&&read(previous)==applied&&applied!=original){
                write(previous,original);
                if(read(previous)!=original)throw new IOException("无人机移速还原未确认，请重试。");
            }
            owner=null; conflict=false;
        }
        if(percent==100||next is not {} current)return;
        if(!owns(current))throw new InvalidOperationException("机位归属已变化，等待无人机就绪。");
        float value=read(current);
        if(owner==null){
            if(!Valid(value))throw new InvalidDataException("原生飞行速度尚未就绪。");
            original=applied=value;owner=current;
        }
        // 原生参数由其他功能修改时不抢写，也不在退出时覆盖它。
        if(conflict||value!=applied&&value!=original){conflict=true;throw new InvalidOperationException("飞行速度已变化，请先调回 100%。");}
        float wanted=original*(percent/100f);
        if(value==wanted)return;
        write(current,wanted);applied=wanted;
        if(read(current)!=wanted)throw new IOException("无人机移速未能读回确认。");
    }
}
internal sealed partial class CameraController : ICameraFlightSpeed
{
    private readonly FlightSpeedState _flight=new();
    private int _flightPercent=100;
    public void SetFlightSpeed(int percent)=>_flightPercent=percent is >=20 and <=500?percent:throw new ArgumentOutOfRangeException(nameof(percent));
    private void UpdateFlight(FlightOwner? next)
    {
        bool Owns(FlightOwner o)=>BitConverter.ToInt64(_memory.Read(o.Camera+0x48,8))==o.Player;
        float Read(FlightOwner o)=>BitConverter.ToSingle(_memory.Read(o.Camera+FlightSpeedState.Offset,4));
        void Write(FlightOwner o,float speed)
        {
            if(!Owns(o))throw new InvalidOperationException("无人机归属已变化。");
            if(next==o&&_flightPercent!=100){
                var actor=LocalActorResolver.Resolve(_memory,_layout);
                if(actor.Context!=o.Context||actor.Player!=o.Player||_memory.Pointer(_memory.Pointer(actor.Context+0x878)+0x70)!=o.Camera||_memory.Byte(o.Camera+0x64)!=1||_memory.Byte(o.Camera+0x38)!=4)
                    throw new InvalidOperationException("已退出当前无人机。");
            }
            _memory.Write(o.Camera+FlightSpeedState.Offset,BitConverter.GetBytes(speed));
        }
        _flight.Update(next,_flightPercent,Owns,Read,Write);
    }
}

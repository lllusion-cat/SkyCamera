using System;
using System.Diagnostics;
using System.IO;

namespace InfiniteEnergy.Camera;

internal interface ICameraRouteMarkerController
{
    void SetRouteMarker(CameraRouteTarget target,bool seeThrough);
}

// Separate publication in the unused tail of the existing control data page.
// It is never consumed as a focus command and cannot move the camera.
internal static class CameraRouteMarker
{
    internal const int Offset=3840,Bytes=128,Slots=2;
    internal const long Magic=0x31544B4D5452;
    internal static byte[] Encode(CameraRouteTarget target,uint sequence,uint revision,long context,long player,
        long scene,long camera,long node,long map,uint mapHash,long tick,long frequency,long counter)
    {
        target.Validate();var b=new byte[Bytes];
        void Q(int at,long v)=>BitConverter.GetBytes(v).CopyTo(b,at);
        void I(int at,uint v)=>BitConverter.GetBytes(v).CopyTo(b,at);
        void F(int at,float v)=>BitConverter.GetBytes(v).CopyTo(b,at);
        Q(0,Magic);I(8,sequence);I(12,1);Q(16,context);Q(24,player);Q(32,scene);Q(40,camera);Q(48,node);
        Q(56,map);I(64,mapHash);I(68,revision);F(72,target.X);F(76,target.Y);F(80,target.Z);
        Q(88,tick);Q(96,frequency);Q(104,counter);return b;
    }
    internal static CameraFocusMarker Read(Func<long,int,byte[]> read,long shared,long context,long player,long now)
    {
        var b=read(shared,Bytes);uint seq=BitConverter.ToUInt32(b,8);
        long Q(int at)=>BitConverter.ToInt64(b,at);
        float F(int at)=>BitConverter.ToSingle(b,at);
        long frequency=Q(96),tick=Q(88);
        if(Q(0)!=Magic||(seq&1)!=0||BitConverter.ToInt32(b,12)!=1||Q(16)!=context||Q(24)!=player
            ||Q(32)==0||Q(40)==0||Q(48)==0||Q(56)==0||BitConverter.ToUInt32(b,64)==0||Q(104)==0
            ||frequency<=0||now<tick||now-tick>frequency+frequency/2
            ||!float.IsFinite(F(72))||!float.IsFinite(F(76))||!float.IsFinite(F(80))
            ||MathF.Abs(F(72))>1e6||MathF.Abs(F(76))>1e6||MathF.Abs(F(80))>1e6
            ||BitConverter.ToUInt32(read(shared+8,4))!=seq)return null;
        return new(F(72),F(76),F(80),BitConverter.ToUInt32(b,68),Q(32));
    }
}

internal sealed partial class CameraController : ICameraRouteMarkerController
{
    private CameraRouteTarget _routeMarkerTarget,_publishedRouteTarget;
    private bool _routeMarkerSeeThrough;
    private uint _routeMarkerSequence,_routeMarkerRevision;
    private long _routeMarkerOwner,_routeMarkerScene,_routeMarkerContext,_routeMarkerCamera,_routeMarkerNode;
    private uint _routeMarkerMapHash;
    private bool _routeMarkerPublished;
    private long _routeMarkerAddress;
    public void SetRouteMarker(CameraRouteTarget target,bool seeThrough)
    {
        target?.Validate();_routeMarkerTarget=target;_routeMarkerSeeThrough=seeThrough;
    }
    private long PublishRouteMarker(LocalActorTarget actor,long camera,bool available)
    {
        long shared=_cave+4096+CameraRouteMarker.Offset;
        var target=_routeMarkerTarget;
        if(target==null&&_visualRoute?.Points.Length>0&&(_visualPath||_visualCameras)) {
            var first=_visualRoute.Points[0];target=new(first.Map,first.Pose.X,first.Pose.Y,first.Pose.Z);
        }
        if(!available||target==null){DisableRouteMarker(shared);return 0;}
        string map=CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase);
        if(target.Map!=map){DisableRouteMarker(shared);return 0;}
        long node=_memory.Pointer(_memory.Pointer(camera+0x88)+0x10);
        byte[] mapLine=_memory.Read(_memory.ModuleBase+0x4867000,128);
        int end=Array.FindIndex(mapLine,b=>b is 0 or 10);if(end<14){DisableRouteMarker(shared);return 0;}
        uint hash=2166136261;for(int i=0;i<end;i++)hash=unchecked((hash^mapLine[i])*16777619);
        if(_zoomClock==0){_zoomClock=_memory.ResolvePerformanceCounter();_memory.Write(_cave+4160,BitConverter.GetBytes(_zoomClock));_memory.Write(_cave+4224,BitConverter.GetBytes(Stopwatch.Frequency));}
        bool changed=target!=_publishedRouteTarget||actor.Player!=_routeMarkerOwner||actor.Position!=_routeMarkerScene
            ||actor.Context!=_routeMarkerContext||camera!=_routeMarkerCamera||node!=_routeMarkerNode||hash!=_routeMarkerMapHash;
        if(!changed&&_routeMarkerPublished){
            // A stable point only needs an aligned heartbeat store. Do not hide
            // immutable geometry every time the external worker polls.
            _memory.Write(_routeMarkerAddress+88,BitConverter.GetBytes(Stopwatch.GetTimestamp()));return _routeMarkerAddress;
        }
        // Prepare the other snapshot while native rendering keeps reading the
        // previous complete point. The scene pointer switches only after this
        // publication is armed; movement never deliberately hides the marker.
        shared=_routeMarkerAddress==shared?shared+CameraRouteMarker.Bytes:shared;
        if(changed)_routeMarkerRevision++;
        _routeMarkerSequence+=2;
        byte[] payload=CameraRouteMarker.Encode(target,_routeMarkerSequence,_routeMarkerRevision,actor.Context,actor.Player,
            actor.Position,camera,node,_memory.ModuleBase+0x4867000,hash,Stopwatch.GetTimestamp(),Stopwatch.Frequency,_zoomClock);
        _memory.Write(shared+8,BitConverter.GetBytes(_routeMarkerSequence-1));
        // Keep enabled zero until all fields have been published. A render bind
        // can only choose matching immutable geometry after the final even sequence.
        BitConverter.GetBytes(0).CopyTo(payload,12);
        BitConverter.GetBytes(_routeMarkerSequence-1).CopyTo(payload,8);
        _memory.Write(shared,payload);
        _memory.Write(shared+8,BitConverter.GetBytes(_routeMarkerSequence));
        _memory.Write(shared+12,BitConverter.GetBytes(1));
        _publishedRouteTarget=target;_routeMarkerOwner=actor.Player;_routeMarkerScene=actor.Position;
        _routeMarkerContext=actor.Context;_routeMarkerCamera=camera;_routeMarkerNode=node;_routeMarkerMapHash=hash;
        _routeMarkerPublished=true;_routeMarkerAddress=shared;return shared;
    }
    private void DisableRouteMarker(long shared)
    {
        if(_routeMarkerPublished)
            for(int i=0;i<CameraRouteMarker.Slots;i++)_memory.Write(shared+i*CameraRouteMarker.Bytes+12,BitConverter.GetBytes(0));
        _routeMarkerPublished=false;
    }
}

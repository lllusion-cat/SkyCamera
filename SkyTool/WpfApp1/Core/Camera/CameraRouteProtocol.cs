using System;
using System.IO;
using System.Threading;

namespace InfiniteEnergy.Camera;
internal sealed record CameraRouteProgress(int Status=0,int Index=0,double Seconds=0,uint Applied=0)
{
    internal bool Active=>Status is 1 or 2;
}
internal interface ICameraRouteController
{
    void StartRoute(CameraRoute route,CancellationToken token);
    void RouteCommand(int command,CancellationToken token);
    CameraRouteProgress ReadRoute();
}
internal sealed class CameraRouteProtocol(Func<long,int,byte[]> read,Action<long,byte[]> write,long data,long module)
{
    internal const int Offset=928,HeaderBytes=192,PointBytes=112,Bytes=HeaderBytes+24*PointBytes;
    internal bool Active=>BitConverter.ToInt32(read(data+Offset+4,4)) is 1 or 2;
    internal void Disarm(){write(data+Offset,BitConverter.GetBytes(0));write(data+Offset+4,BitConverter.GetBytes(4));}
    internal CameraRouteProgress Read()
    {
        for(int retry=0;retry<16;retry++){
            uint before=BitConverter.ToUInt32(read(data+Offset+88,4));
            if((before&1)!=0){Thread.Yield();continue;}
            byte[] b=read(data+Offset,HeaderBytes);uint seq=BitConverter.ToUInt32(b,88);
            if(seq==before&&BitConverter.ToUInt32(read(data+Offset+88,4))==seq)
                return new(BitConverter.ToInt32(b,4),BitConverter.ToInt32(b,12),BitConverter.ToDouble(b,16),BitConverter.ToUInt32(b,92));
        }
        throw new InvalidDataException("巡航状态正在更新，请稍后重试");
    }
    internal static byte[] Encode(CameraRoute route,long context,long player,long scene,long camera,long node,long mapAddress,uint mapHash)
    {
        route.Validate(true);byte[] b=new byte[Bytes];
        void I(int at,int v)=>BitConverter.GetBytes(v).CopyTo(b,at);
        void Q(int at,long v)=>BitConverter.GetBytes(v).CopyTo(b,at);
        void F(int at,float v)=>BitConverter.GetBytes(v).CopyTo(b,at);
        I(8,route.Points.Length);Q(32,context);Q(40,player);Q(48,scene);Q(56,camera);Q(64,node);Q(72,mapAddress);I(80,unchecked((int)mapHash));
        for(int i=0;i<route.Points.Length;i++){
            var p=route.Points[i];var v=p.Pose;int at=HeaderBytes+i*PointBytes;
            float[] values={v.X,v.Y,v.Z,v.ForwardX,v.ForwardY,v.ForwardZ,v.Roll,v.Zoom,v.Blur,v.Brightness,v.FieldOfView,p.Duration,p.Hold};
            for(int n=0;n<values.Length;n++)F(at+n*4,values[n]);
            I(at+52,(int)p.Path);I(at+56,(int)p.Ease);I(at+60,p.NativeAim);
            F(at+64,route.Target?.X??0);F(at+68,route.Target?.Y??0);F(at+72,route.Target?.Z??0);
            if(i+1<route.Points.Length){float[] arc=route.Arc(i);for(int n=0;n<9;n++)F(at+76+n*4,arc[n]);}
        }
        return b;
    }
    internal void Start(CameraRoute route,long context,long player,long scene,long camera,long node,string map,CancellationToken token)
    {
        route.Validate(true);if(Active)throw new InvalidDataException("请先停止当前巡航");
        if(route.Points[0].Map!=map||CameraShotProtocol.Map(read,module)!=map)throw new InvalidDataException("路线属于其他地图");
        byte[] mapBytes=read(module+0x4867000,128);uint hash=2166136261;
        int end=Array.FindIndex(mapBytes,b=>b is 0 or 10);if(end<14)throw new InvalidDataException("地图记录未就绪");
        for(int i=0;i<end;i++)hash=unchecked((hash^mapBytes[i])*16777619);
        byte[] payload=Encode(route,context,player,scene,camera,node,module+0x4867000,hash);
        token.ThrowIfCancellationRequested();write(data+Offset,BitConverter.GetBytes(-1));
        try{write(data+Offset+4,payload.AsSpan(4).ToArray());token.ThrowIfCancellationRequested();Command(1,token);}
        catch{write(data+Offset,BitConverter.GetBytes(4));throw;}
    }
    internal void Command(int command,CancellationToken token)
    {
        if(command is <1 or >4)throw new ArgumentOutOfRangeException(nameof(command));
        token.ThrowIfCancellationRequested();write(data,BitConverter.GetBytes(120));write(data+Offset,BitConverter.GetBytes(command));
        try{
            long deadline=Environment.TickCount64+1500;
            while(true){token.ThrowIfCancellationRequested();var progress=Read();
                if(BitConverter.ToInt32(read(data+Offset,4))==0){
                    if(progress.Status!=(command==2?2:command==4?5:1))throw new InvalidDataException("巡航已中止：无人机、地图或机位状态已变化");return;}
                if(Environment.TickCount64>=deadline)throw new InvalidDataException("未收到巡航帧确认，请保持无人机取景");
                token.WaitHandle.WaitOne(5);
            }
        }catch{write(data+Offset,BitConverter.GetBytes(4));throw;}
    }
}

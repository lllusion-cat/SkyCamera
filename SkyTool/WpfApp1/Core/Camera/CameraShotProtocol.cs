using System;
using System.IO;
using System.Text;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal interface ICameraRigController
{
    CameraRigCapture CaptureRig(CancellationToken token);
    void SwitchRig(CameraRigCapture capture, CancellationToken token);
    void ResetRig(CancellationToken token);
}
// Worker-owned mailbox. The UI never writes poses or invokes native methods.
internal sealed class CameraShotProtocol(Func<long,int,byte[]> read, Action<long,byte[]> write, long data, long module)
{
    internal const int RequestOffset=576, RequestBytes=240, RigOffset=816;
    private uint _generation;
    internal bool Active => BitConverter.ToInt32(read(data+RigOffset,4))==1;
    internal void Disarm() { write(data+RequestOffset,BitConverter.GetBytes(0));write(data+RigOffset,BitConverter.GetBytes(0)); }
    internal void Cancel() => write(data+RequestOffset,BitConverter.GetBytes(0));
    internal static string Map(Func<long,int,byte[]> read,long module)
    {
        byte[] raw=read(module+0x4867000,128);
        int end=Array.FindIndex(raw,b=>b is 0 or 10);
        string text=end>0 ? new UTF8Encoding(false,true).GetString(raw,0,end).TrimEnd('\r') : "";
        if(!text.StartsWith("CurrentLevel=",StringComparison.Ordinal) || text.Length<=13)
            throw new InvalidDataException("地图尚未就绪");
        return text[13..];
    }
    internal CameraRigPose Execute(int command,long context,long player,long scene,long camera,long node,string map,
        CameraRigPose pose,CancellationToken token)
    {
        if(command is <1 or >3)throw new ArgumentOutOfRangeException(nameof(command));
        if(command==2) { if(pose==null)throw new InvalidDataException("没有可切换机位");pose.Validate(); }
        byte[] mapBytes=Encoding.UTF8.GetBytes("CurrentLevel="+map);
        byte[] actualMap=read(module+0x4867000,128);
        if(mapBytes.Length>124 || Map(read,module)!=map)throw new InvalidDataException("机位属于其他地图");
        byte[] request=new byte[RequestBytes];uint generation=++_generation;
        void I(int at,uint value)=>BitConverter.GetBytes(value).CopyTo(request,at);
        void Q(int at,long value)=>BitConverter.GetBytes(value).CopyTo(request,at);
        void F(int at,float value)=>BitConverter.GetBytes(value).CopyTo(request,at);
        I(4,generation);Q(16,context);Q(24,player);Q(32,scene);Q(40,camera);Q(48,node);Q(56,module+0x4867000);
        // Match the actual bounded line, including its native line terminator.
        int end=Array.FindIndex(actualMap,b=>b is 0 or 10);if(end<0)throw new InvalidDataException("地图记录未结束");
        Array.Copy(actualMap,0,request,108,end+1);
        if(pose!=null)
        {
            float[] values={pose.X,pose.Y,pose.Z,pose.ForwardX,pose.ForwardY,pose.ForwardZ,pose.Roll,pose.Zoom,pose.Blur,pose.Brightness,pose.FieldOfView};
            for(int i=0;i<values.Length;i++)F(64+4*i,values[i]);
        }
        token.ThrowIfCancellationRequested();
        write(data+RequestOffset,BitConverter.GetBytes(-1));
        try
        {
            write(data+RequestOffset+4,request.AsSpan(4).ToArray());
            token.ThrowIfCancellationRequested();
            write(data,BitConverter.GetBytes(120));
            write(data+RequestOffset,BitConverter.GetBytes(command));
            long deadline=Environment.TickCount64+1500;
            while(true)
            {
                token.ThrowIfCancellationRequested();
                byte[] reply=read(data+RequestOffset,RequestBytes);
                uint sequence=BitConverter.ToUInt32(reply,12);
                if(BitConverter.ToInt32(reply,0)==0 && BitConverter.ToUInt32(reply,4)==generation && (sequence&1)==0)
                {
                    if(BitConverter.ToUInt32(read(data+RequestOffset+12,4))!=sequence)continue;
                    int status=BitConverter.ToInt32(reply,8);
                    if(status!=2)throw new InvalidDataException(status==3 ? "无人机或地图已变化，机位操作已取消" : "当前镜头参数无效，未切换机位");
                    if(command!=1)return pose;
                    float R(int at)=>BitConverter.ToSingle(reply,at);
                    var captured=new CameraRigPose(R(64),R(68),R(72),R(76),R(80),R(84),R(88),R(92),R(96),R(100),R(104));
                    captured.Validate();return captured;
                }
                if(Environment.TickCount64>=deadline)throw new InvalidDataException("未收到无人机帧确认，请保持无人机取景并关闭机位锁定后重试");
                token.WaitHandle.WaitOne(5);
            }
        }
        finally { Cancel(); }
    }
}

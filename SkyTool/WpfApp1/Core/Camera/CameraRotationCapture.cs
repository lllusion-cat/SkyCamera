using System;
using System.IO;

namespace InfiniteEnergy.Camera;

internal static class CameraRotationCapture
{
    internal static float Combine(float native,float applied)
    {
        if(!float.IsFinite(native)||MathF.Abs(native)>MathF.PI||!float.IsFinite(applied)||MathF.Abs(applied)>MathF.PI)
            throw new InvalidDataException("镜头旋转角度无效，未记录关键帧");
        float roll=native+applied;if(roll>MathF.PI)roll-=2*MathF.PI;if(roll< -MathF.PI)roll+=2*MathF.PI;return roll;
    }
    internal static float Read(Func<long,int,byte[]> read,long data,long context,long player,long now)
        =>Read(read,data,context,player,()=>now);
    internal static float Read(Func<long,int,byte[]> read,long data,long context,long player,Func<long> timestamp)
    {
        // Read the actual rendered output, not the keyboard target or the UI
        // preference. A smoothing target can differ substantially from output.
        for(int retry=0;retry<16;retry++){
            byte[] a=read(data,144);uint seq=BitConverter.ToUInt32(a,104);if((seq&1)!=0)continue;
            byte[] b=read(data,144);
            long Q(byte[] bytes,int at)=>BitConverter.ToInt64(bytes,at);
            if(seq!=BitConverter.ToUInt32(b,104)||Q(a,0)!=Q(b,0)||Q(a,16)!=Q(b,16)||Q(a,24)!=Q(b,24)
                ||Q(a,8)!=Q(b,8)||Q(a,80)!=Q(b,80)||BitConverter.ToUInt32(a,116)!=BitConverter.ToUInt32(b,116))continue;
            long frequency=Q(b,32),tick=Q(b,80),lease=Q(b,8),now=timestamp();
            float output=BitConverter.ToSingle(b,100);
            if((Q(b,0)&1)==0||Q(b,16)!=context||Q(b,24)!=player||frequency<=0||now<tick||now-tick>frequency/4
                ||now<lease||now-lease>frequency+frequency/2||BitConverter.ToInt32(b,76)!=1
                ||BitConverter.ToUInt32(b,112)!=(uint)((Q(b,0)>>16)&65535)
                ||BitConverter.ToUInt32(b,108)==0||BitConverter.ToUInt32(b,116)!=0
                ||!float.IsFinite(output)||MathF.Abs(output)>MathF.PI)
                throw new InvalidDataException("镜头旋转尚未读回有效画面，请保持无人机取景后重试");
            return output;
        }
        throw new InvalidDataException("镜头旋转正在更新，请稍后重新记录");
    }
}

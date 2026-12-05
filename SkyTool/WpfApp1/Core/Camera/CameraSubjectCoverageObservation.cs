using System;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

// Tracks the selected owner's actual stencil material preparation. The native
// photo path can prepare this material several frames after avatar updates.
// This only supplies freshness; it does not add transparent fur coverage.
internal sealed class CameraSubjectCoverageObservation : IDisposable
{
    private readonly ActivityMemory memory;
    private long cave;
    private byte[] patch;
    private bool installed,everInstalled,disposed;
    private long State=>cave+CameraSubjectNativeCode.CodeBytes;
    internal CameraSubjectCoverageObservation(GameProcessIdentity target)
    {
        CameraCompatibilityChecker.RequireSubjectInterfaces(target, coverageOnly:true);
        memory=new(target.ProcessId,target);
    }
    internal void Install(long selection)
    {
        if(cave!=0||disposed||selection==0)throw new InvalidOperationException("Invalid subject coverage observer state");
        long site=memory.ModuleBase+CameraSubjectUniformObservation.Site;
        if(!memory.Read(site,5).SequenceEqual(CameraSubjectUniformObservation.Original)
            ||!memory.Read(memory.ModuleBase+0x1FD678E,9).SequenceEqual(Convert.FromHexString("4889DA4D89F1C5F877")))
            throw new InvalidDataException("Subject resource preparation entry changed");
        if(!ValidPublication(selection))
            throw new InvalidDataException("Selected subject is no longer active");
        if(CameraSubjectNativeCode.Bytes.Length+512>CameraSubjectNativeCode.CodeBytes)
            throw new InvalidDataException("Subject observer code exceeds capacity");
        cave=memory.AllocateNear(site,CameraSubjectNativeCode.CodeBytes+4096);
        byte[] state=new byte[40];BitConverter.GetBytes(selection).CopyTo(state,0);
        BitConverter.GetBytes(memory.ModuleBase+0x1FD44F0).CopyTo(state,32);memory.Write(State,state);
        memory.Write(cave+512,CameraSubjectNativeCode.Bytes);
        memory.Write(cave,CameraSubjectUniformObservation.Thunk(State,cave+512+CameraSubjectNativeCode.Coverage));
        memory.MakeExecutable(cave,CameraSubjectNativeCode.CodeBytes);
        patch=new byte[5];patch[0]=0xE8;BitConverter.GetBytes(checked((int)(cave-site-5))).CopyTo(patch,1);
        installed=everInstalled=true;memory.Patch(site,CameraSubjectUniformObservation.Original,patch);
        memory.Write(State+8,BitConverter.GetBytes(1));
    }
    internal void Select(long selection)
    {
        if(!installed||disposed)throw new InvalidOperationException("人物遮罩时序尚未启动。");
        if(!ValidPublication(selection))
            throw new InvalidDataException("所选人物遮罩已经失效。");
        if(!memory.Read(memory.ModuleBase+CameraSubjectUniformObservation.Site,5).SequenceEqual(patch))
            throw new InvalidDataException("人物遮罩时序入口发生冲突。");
        Disarm();memory.Write(State,BitConverter.GetBytes(selection));memory.Write(State+8,BitConverter.GetBytes(1));
    }
    internal void Disarm(){if(cave!=0&&!disposed&&!memory.HasExited)memory.Write(State+8,BitConverter.GetBytes(0));}
    private bool ValidPublication(long selection)=>selection!=0&&
        (BitConverter.ToInt64(memory.Read(selection,8))==0x5355424A47525031L
            ?memory.Int32(selection+8) is >=1 and <=16&&memory.Int32(selection+12)==1
            :memory.Pointer(selection)==memory.ModuleBase&&memory.Int32(selection+96)==1);
    internal object Read()
    {
        if(!installed||disposed)return null;
        byte[] data=memory.Read(State,32);
        return new{Calls=BitConverter.ToInt32(data,12),Matched=BitConverter.ToInt32(data,16),
            Frame=BitConverter.ToUInt32(data,20),Program=BitConverter.ToUInt32(data,24),Part=BitConverter.ToUInt32(data,28)};
    }
    public void Dispose()
    {
        if(disposed)return;
        if(cave!=0&&!memory.HasExited){
            memory.Write(State+8,BitConverter.GetBytes(0));
            if(installed){
                long site=memory.ModuleBase+CameraSubjectUniformObservation.Site;
                if(!memory.Read(site,5).SequenceEqual(CameraSubjectUniformObservation.Original))
                    memory.Patch(site,patch,CameraSubjectUniformObservation.Original);
                installed=false;
            }
            if(!everInstalled)memory.FreeUninstalled(cave);
        }
        disposed=true;memory.Dispose();
    }
}

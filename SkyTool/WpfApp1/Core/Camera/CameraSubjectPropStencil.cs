using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;

// Reading props have their own model renderer, outside the avatar part table.
// Resource creation and restoration run in its native update callback.
internal sealed class CameraSubjectPropStencil : IDisposable
{
    internal const int Site=0x12648F0;
    internal static readonly byte[] Original=Convert.FromHexString("5541574156415541545657534881ECF8010000");
    internal static readonly (int Rva,byte[] Bytes)[] Dependencies={
        (0x122BB0,Convert.FromHexString("55564883EC28488D6C24204889CE80B9E501000001")),
        (0x121CA0,Convert.FromHexString("5541574156415541545657534881ECD8000000")),
        (0x125CDD0,Convert.FromHexString("5541574156415541545657534883EC28488D6C24204C89CE")),
        (0xE303C0,Convert.FromHexString("554889E54863C24889C248C1E207488D04C24801C84883C0")),
        (0x1AE7F14,Convert.FromHexString("498D8690530000")),
        (0x1260E93,Convert.FromHexString("80BE4001000001"))
    };
    private readonly ActivityMemory memory;
    private long cave;
    private byte[] patch;
    private bool installed,everInstalled,disposed;
    private long State=>cave+CameraSubjectNativeCode.CodeBytes;
    internal CameraSubjectPropStencil(GameProcessIdentity target)
    {
        CameraCompatibilityChecker.RequireSubjectPropInterfaces(target);
        memory=new(target.ProcessId,target);
    }
    internal static byte[] Thunk(long state,long entry)
    {
        var code=new List<byte>(Convert.FromHexString("49B8"));code.AddRange(BitConverter.GetBytes(state));
        code.AddRange(Convert.FromHexString("48B8"));code.AddRange(BitConverter.GetBytes(entry));
        code.AddRange(Convert.FromHexString("FFE0"));return code.ToArray();
    }
    internal void Install(long selection)
    {
        if(cave!=0||disposed||selection==0)throw new InvalidOperationException("人物道具遮罩尚未恢复。");
        Require(Site,Original);foreach(var item in Dependencies)Require(item.Rva,item.Bytes);
        if(CameraSubjectNativeCode.Bytes.Length+512>CameraSubjectNativeCode.CodeBytes)
            throw new InvalidDataException("人物道具遮罩代码超过预留空间。");
        long site=memory.ModuleBase+Site;
        cave=memory.AllocateNear(site,CameraSubjectNativeCode.CodeBytes+8192);
        byte[] data=new byte[8192];
        void Q(int offset,long value)=>BitConverter.GetBytes(value).CopyTo(data,offset);
        Q(0,selection);Q(8,cave+256);Q(16,memory.ModuleBase+0x121CA0);
        Q(24,memory.ModuleBase+0xE303C0);Q(32,memory.ModuleBase+0x125CDD0);
        Q(72,memory.ModuleBase+0x122BB0);
        memory.Write(State,data);memory.Write(cave+512,CameraSubjectNativeCode.Bytes);
        memory.Write(cave,Thunk(State,cave+512+CameraSubjectNativeCode.PropUpdate));
        memory.Write(cave+256,Original.Concat(Convert.FromHexString("FF2500000000"))
            .Concat(BitConverter.GetBytes(site+Original.Length)).ToArray());
        memory.MakeExecutable(cave,CameraSubjectNativeCode.CodeBytes);
        patch=CameraAspectHookCode.Jump(site,cave,Original.Length);
        installed=everInstalled=true;memory.Patch(site,Original,patch);
        memory.Write(State+40,BitConverter.GetBytes(1));
    }
    internal void Select(long selection)
    {
        if(!installed||disposed||selection==0)throw new InvalidOperationException("人物道具遮罩未启动。");
        Require(Site,patch);Disarm();memory.Write(State,BitConverter.GetBytes(selection));
        memory.Write(State+40,BitConverter.GetBytes(1));
    }
    internal void Disarm(){if(cave!=0&&!disposed&&!memory.HasExited)memory.Write(State+40,BitConverter.GetBytes(0));}
    internal object Read()
    {
        if(!installed||disposed||memory.HasExited)return null;
        byte[] d=memory.Read(State+40,32);
        return new{Enabled=BitConverter.ToInt32(d),Busy=BitConverter.ToInt32(d,4),Calls=BitConverter.ToInt32(d,8),
            Matched=BitConverter.ToInt32(d,12),Pending=BitConverter.ToInt32(d,16),Records=BitConverter.ToInt32(d,20),
            Prepared=BitConverter.ToInt32(d,24),Rejected=BitConverter.ToInt32(d,28)};
    }
    private void Require(int rva,byte[] bytes)
    {if(!memory.Read(memory.ModuleBase+rva,bytes.Length).SequenceEqual(bytes))throw new InvalidDataException($"人物道具遮罩接口校验失败：0x{rva:X}。");}
    public void Dispose()
    {
        if(disposed)return;
        Disarm();
        if(cave!=0&&!memory.HasExited){
            // Keep the trampoline and immutable records alive if native work
            // has not acknowledged restoration; the owning controller retries.
            long until=Environment.TickCount64+2500;
            while(!memory.HasExited&&(memory.Int32(State+56)!=0||memory.Int32(State+44)!=0)
                &&Environment.TickCount64<until)Thread.Sleep(15);
            if(!memory.HasExited&&(memory.Int32(State+56)!=0||memory.Int32(State+44)!=0))
                throw new InvalidOperationException("书本道具遮罩正在等待游戏恢复，请保持游戏运行后重试关闭。");
            if(!memory.HasExited&&installed){Require(Site,patch);memory.Patch(memory.ModuleBase+Site,patch,Original);installed=false;}
            if(!everInstalled&&!memory.HasExited)memory.FreeUninstalled(cave);
        }
        disposed=true;memory.Dispose();
    }
}

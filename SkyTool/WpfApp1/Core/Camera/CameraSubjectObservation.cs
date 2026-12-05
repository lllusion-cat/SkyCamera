using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace InfiniteEnergy.Camera;

// Explicit experiment, deliberately absent from application feature toggles.
internal sealed class CameraSubjectObservation : IDisposable
{
    private readonly ActivityMemory memory;
    private long cave,context,player,renderer,backend;
    private byte[] patch;
    private bool installed,everInstalled,disposed;
    private long State => cave+CameraSubjectNativeCode.CodeBytes;
    internal CameraSubjectObservation(GameProcessIdentity target)
    {
        using var image=File.OpenRead(target.ImagePath);
        if(!GameImageVersions.Matches(Convert.ToHexString(SHA256.HashData(image)), CameraGameLayout.ImageSha256))
            throw new InvalidDataException("人物绘制观察尚未支持此游戏版本。");
        memory=new(target.ProcessId,target);
    }
    internal void Install()
    {
        if(cave!=0||disposed)throw new InvalidOperationException("不可重复安装人物绘制观察。");
        var actor=LocalActorResolver.Resolve(memory,CameraGameLayout.Create());
        context=actor.Context;player=actor.Player;renderer=memory.Pointer(context+0x1C0);backend=memory.Pointer(renderer+0x1840);
        if(memory.Pointer(backend)!=memory.ModuleBase+0x24D6560
            ||memory.Pointer(memory.ModuleBase+0x4868340)!=backend)throw new InvalidDataException("实验图形后端校验失败。");
        long site=memory.ModuleBase+CameraSceneController.BindSite;
        if(!memory.Read(site,CameraSceneController.BindOriginal.Length).SequenceEqual(CameraSceneController.BindOriginal))
            throw new InvalidDataException("原生绑定入口已占用或版本不匹配，请正常关闭工具。");
        if(CameraSubjectNativeCode.Bytes.Length+512>CameraSubjectNativeCode.CodeBytes)throw new InvalidDataException("人物绘制观察代码超过预算。");
        cave=memory.AllocateNear(site,(CameraSubjectNativeCode.CodeBytes+49216+4095)&~4095);
        var data=new byte[49216];
        foreach(var (offset,value) in new[]{(0,memory.ModuleBase),(8,context),(16,player),(24,renderer),(32,backend)})
            BitConverter.GetBytes(value).CopyTo(data,offset);
        memory.Read(renderer+0x17C0,4).CopyTo(data,44);
        memory.Write(State,data);memory.Write(cave+512,CameraSubjectNativeCode.Bytes);
        memory.Write(cave,CameraSceneController.BindThunk(State,cave+512+CameraSubjectNativeCode.Observe,site+CameraSceneController.BindOriginal.Length));
        memory.MakeExecutable(cave,CameraSubjectNativeCode.CodeBytes);
        patch=CameraAspectHookCode.Jump(site,cave,CameraSceneController.BindOriginal.Length);
        installed=everInstalled=true;memory.Patch(site,CameraSceneController.BindOriginal,patch);
        memory.Write(State+40,BitConverter.GetBytes(1));
    }
    internal ulong[] Read()
    {
        if(!installed||disposed)throw new InvalidOperationException("观察未启动。");
        var actor=LocalActorResolver.Resolve(memory,CameraGameLayout.Create());
        if(actor.Context!=context||actor.Player!=player||memory.Pointer(context+0x1C0)!=renderer
            ||memory.Pointer(renderer+0x1840)!=backend)throw new InvalidDataException("场景已切换，结束本次观察。");
        if(!memory.Read(memory.ModuleBase+CameraSceneController.BindSite,patch.Length).SequenceEqual(patch))
            throw new InvalidDataException("观察入口发生冲突。");
        memory.Write(State+44,memory.Read(renderer+0x17C0,4));
        byte[] data=memory.Read(State+64,4096*8);
        return Enumerable.Range(0,4096).Select(i=>BitConverter.ToUInt64(data,i*8)).ToArray();
    }
    public void Dispose()
    {
        if(disposed)return;
        if(cave!=0&&!memory.HasExited){
            memory.Write(State+40,BitConverter.GetBytes(0));
            if(installed){long site=memory.ModuleBase+CameraSceneController.BindSite;
                if(!memory.Read(site,CameraSceneController.BindOriginal.Length).SequenceEqual(CameraSceneController.BindOriginal))
                    memory.Patch(site,patch,CameraSceneController.BindOriginal);
                installed=false;
            }
            if(!everInstalled)memory.FreeUninstalled(cave);
        }
        disposed=true;memory.Dispose();
    }
}

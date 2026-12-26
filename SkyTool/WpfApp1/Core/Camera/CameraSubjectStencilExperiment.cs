using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace InfiniteEnergy.Camera;

// Selected-avatar stencil request, validated against the native render owner.
internal sealed class CameraSubjectStencilExperiment : IDisposable
{
    internal const int Site=0x1AACAFC;
    internal static readonly byte[] Original=Convert.FromHexString("89842470020000");
    private readonly ActivityMemory memory;
    private readonly GameProcessIdentity target;
    private long cave,selection,context,local,renderer,manager,avatar,selected;
    private readonly Dictionary<string,long> selections=new();
    private ScenePlayerTarget owner;
    private (ScenePlayerEntry Row,long State,long Avatar,int Slot)[] members=Array.Empty<(ScenePlayerEntry,long,long,int)>();
    private readonly Dictionary<string,long> groups=new();
    private CameraSubjectCoverageObservation coverage;
    // 看书道具尚未实机确认；普通发布只使用原人物遮罩。
    internal static bool IncludeExperimentalProps => false;
    private CameraSubjectPropStencil props;
    private byte[] patch;
    private bool attempted,installed,everInstalled,disposed;
    private long State=>cave+CameraSubjectNativeCode.CodeBytes;
    internal CameraSubjectStencilExperiment(GameProcessIdentity target)
    {
        this.target=target;
        CameraCompatibilityChecker.RequireSubjectInterfaces(target);
        memory=new(target.ProcessId,target);
    }
    internal static byte[] Thunk(long state,long entry,long continuation)
    {
        // The replaced MOV is not a native call boundary: preserve every
        // volatile register and XMM0..5 except EAX, its intended output.
        var b=new List<byte>(Convert.FromHexString("9C515241504151415241534881EC88000000"));
        for(int n=0;n<6;n++)b.AddRange(new byte[]{0xF3,0x0F,0x7F,(byte)(0x44+n*8),0x24,(byte)(0x20+n*16)});
        b.AddRange(Convert.FromHexString("4189C04C89E248B9"));b.AddRange(BitConverter.GetBytes(state));b.AddRange(Convert.FromHexString("488B09"));
        b.AddRange(new byte[]{0x48,0xB8});b.AddRange(BitConverter.GetBytes(entry));b.AddRange(new byte[]{0xFF,0xD0});
        for(int n=0;n<6;n++)b.AddRange(new byte[]{0xF3,0x0F,0x6F,(byte)(0x44+n*8),0x24,(byte)(0x20+n*16)});
        b.AddRange(Convert.FromHexString("4881C488000000415B415A415941585A599D"));
        b.AddRange(Original);b.AddRange(Convert.FromHexString("FF2500000000"));b.AddRange(BitConverter.GetBytes(continuation));
        return b.ToArray();
    }
    internal int RenderSlot{get;private set;}
    internal long SelectionState=>installed&&!disposed?selection:0;
    internal void Install(ScenePlayerEntry row)=>Install(new[]{row});
    internal void Install(ScenePlayerEntry[] rows)
    {
        if(rows==null||rows.Length is <1 or >16||rows.Any(r=>r?.Target==null)
            ||rows.Select(r=>r.Target).Distinct().Count()!=rows.Length)
            throw new InvalidDataException("请选择 1～16 名不同的有效人物。");
        Disarm();
        var prepared=new List<(ScenePlayerEntry Row,long State,long Avatar,int Slot)>();
        try{
            foreach(var row in rows){Prepare(row);prepared.Add((row,selection,avatar,RenderSlot));}
            string key=string.Join(",",prepared.Select(p=>p.State));
            if(!groups.TryGetValue(key,out long publication)){
                if(groups.Count>=128)throw new InvalidOperationException("本次注入人物组合缓存已达上限，请关闭注入后重试。");
                publication=State+33024+groups.Count*144;
                byte[] data=new byte[144];BitConverter.GetBytes(0x5355424A47525031L).CopyTo(data,0);
                BitConverter.GetBytes(prepared.Count).CopyTo(data,8);
                for(int n=0;n<prepared.Count;n++)BitConverter.GetBytes(prepared[n].State).CopyTo(data,16+n*8);
                memory.Write(publication,data);groups.Add(key,publication);
            }
            members=prepared.ToArray();selection=publication;
            memory.Write(selection+12,BitConverter.GetBytes(1));
            if(coverage==null){coverage=new(target);coverage.Install(selection);}else coverage.Select(selection);
            if(IncludeExperimentalProps){
                if(props==null){props=new(target);props.Install(selection);}else props.Select(selection);
            }
            memory.Write(State,BitConverter.GetBytes(selection));
        }catch{Disarm();throw;}
    }
    private void Prepare(ScenePlayerEntry row)
    {
        if(disposed||attempted&&!installed)throw new InvalidOperationException("人物遮罩安装未完成，请关闭注入后重试。");
        var actor=LocalActorResolver.Resolve(memory,CameraGameLayout.Create());
        context=actor.Context;local=actor.Player;manager=memory.Pointer(context+0x330);renderer=memory.Pointer(context+0x1C0);
        var t=row?.Target;
        if(t==null||t.ProcessId!=target.ProcessId||t.Context!=context||t.Manager!=manager
            ||t.MapKey!=CameraShotProtocol.Map(memory.Read,memory.ModuleBase)||t.Slot is <0 or >=63||t.IsLocal!=(t.Slot==0))
            throw new InvalidDataException("所选人物已失效，请重新获取并锁定。");
        selected=checked(manager+0x30+t.Slot*ScenePlayerDataReader.SlotStride);
        byte[] identity=memory.Read(selected+0xB930,20),active=memory.Read(selected+0x10AE0,4);
        if(ScenePlayerDataReader.Fingerprint(identity)!=t.Fingerprint||(BitConverter.ToUInt16(active)&0x18)!=8
            ||BitConverter.ToUInt16(active,2)!=t.Slot||identity[0]!=(t.IsLocal?1:0)
            ||memory.Pointer(selected)!=memory.ModuleBase+0x2495CC0)
            throw new InvalidDataException("所选人物已离场或身份发生变化。");
        Require(memory.ModuleBase+0x1BB1D00,Convert.FromHexString("554889E54885D20F8426010000488B81D04A4200"));
        var pool=memory.Read(manager+0x424AD0,128);var matches=new List<(int,long)>();
        for(int n=0;n<16;n++){
            long p=BitConverter.ToInt64(pool,n*8);
            if(p>=0x10000&&p<=0x7FFFFFFD0000&&BitConverter.ToInt64(memory.Read(p+0x16148,8))==selected)matches.Add((n,p));
        }
        if(matches.Count!=1)throw new InvalidDataException("所选人物尚未取得唯一的原生渲染对象。");
        (RenderSlot,avatar)=matches[0];
        Require(memory.ModuleBase+Site,installed?patch:Original);
        Require(memory.ModuleBase+Site-8,Convert.FromHexString("B8010000000F44C2"));
        if(CameraSubjectNativeCode.Bytes.Length+512>CameraSubjectNativeCode.CodeBytes)throw new InvalidDataException("人物实验代码超过执行区。");
        byte[] data=new byte[128];
        void Q(int at,long v)=>BitConverter.GetBytes(v).CopyTo(data,at);
        void I(int at,int v)=>BitConverter.GetBytes(v).CopyTo(data,at);
        Q(0,memory.ModuleBase);Q(8,context);Q(16,local);Q(24,renderer);Q(32,manager);Q(40,selected);Q(48,avatar);
        Q(56,checked(local+0x38+BitConverter.ToInt64(memory.Read(local+0x38,8))));Q(64,memory.ModuleBase+0x4867000);
        I(72,t.Slot);I(76,t.IsLocal?1:0);Array.Copy(identity,4,data,80,16);I(100,memory.Int32(renderer+0x17C0));I(108,RenderSlot);
        byte[] map=memory.Read(memory.ModuleBase+0x4867000,128);int end=Array.FindIndex(map,c=>c is 0 or 10);
        if(end<14)throw new InvalidDataException("人物实验地图尚未就绪。");
        uint hash=2166136261;for(int n=0;n<end;n++)hash=unchecked((hash^map[n])*16777619);
        I(104,unchecked((int)hash));
        if(!installed){
            attempted=true;cave=memory.AllocateNear(memory.ModuleBase+Site,CameraSubjectNativeCode.CodeBytes+65536);
            memory.Write(State,new byte[256]);memory.Write(cave+512,CameraSubjectNativeCode.Bytes);
            memory.Write(cave,Thunk(State,cave+512+CameraSubjectNativeCode.Stencil,memory.ModuleBase+Site+Original.Length));
            memory.MakeExecutable(cave,CameraSubjectNativeCode.CodeBytes);
            patch=CameraAspectHookCode.Jump(memory.ModuleBase+Site,cave,Original.Length);
            installed=everInstalled=true;memory.Patch(memory.ModuleBase+Site,Original,patch);
        }
        // Identity records are immutable: callbacks may still hold old pointers.
        string key=Convert.ToHexString(SHA256.HashData(data.AsSpan(0,96)))+":"+hash+":"+RenderSlot;
        if(!selections.TryGetValue(key,out selection)){
            if(selections.Count>=256)throw new InvalidOperationException("本次注入人物缓存已达上限，请关闭注入后重试。");
            selection=State+256+selections.Count*128;memory.Write(selection,data);selections.Add(key,selection);
        }
        memory.Write(selection+100,memory.Read(renderer+0x17C0,4));
        memory.Write(selection+124,BitConverter.GetBytes(unchecked(memory.Int32(renderer+0x17C0)-10)));
        memory.Write(selection+96,BitConverter.GetBytes(1));
        owner=t;
    }
    internal void Disarm(){props?.Disarm();coverage?.Disarm();if(cave!=0&&!disposed&&!memory.HasExited){
        memory.Write(State,BitConverter.GetBytes(0L));
        foreach(long group in groups.Values)memory.Write(group+12,BitConverter.GetBytes(0));
        foreach(long record in selections.Values)memory.Write(record+96,BitConverter.GetBytes(0));
    }}
    internal object ReadCoverage()=>new{Avatar=coverage?.Read(),Props=props?.Read()};
    internal (int Calls,int Selected,int Rejected) Read()
    {
        if(!installed||disposed)throw new InvalidOperationException("人物遮罩实验未启动。");
        var actor=LocalActorResolver.Resolve(memory,CameraGameLayout.Create());
        if(actor.Context!=context||actor.Player!=local||memory.Pointer(context+0x330)!=manager
            ||memory.Pointer(context+0x1C0)!=renderer)
            throw new InvalidDataException("场景或人物渲染对象已切换，结束本次实验。");
        Require(memory.ModuleBase+Site,patch);int calls=0,chosen=0,rejected=0;
        foreach(var member in members){
            var t=member.Row.Target;long player=manager+0x30+t.Slot*ScenePlayerDataReader.SlotStride;
            if(CameraShotProtocol.Map(memory.Read,memory.ModuleBase)!=t.MapKey
                ||ScenePlayerDataReader.Fingerprint(memory.Read(player+0xB930,20))!=t.Fingerprint
                ||(BitConverter.ToUInt16(memory.Read(player+0x10AE0,2))&0x18)!=8
                ||memory.Pointer(manager+0x424AD0+member.Slot*8)!=member.Avatar
                ||memory.Pointer(member.Avatar+0x16148)!=player)
                throw new InvalidDataException("所选人物已离场或场景变化。");
            memory.Write(member.State+100,memory.Read(renderer+0x17C0,4));
            byte[] result=memory.Read(member.State+112,12);calls+=BitConverter.ToInt32(result);chosen+=BitConverter.ToInt32(result,4);rejected+=BitConverter.ToInt32(result,8);
        }
        return(calls,chosen,rejected);
    }
    private void Require(long at,byte[] bytes)
    {if(!memory.Read(at,bytes.Length).SequenceEqual(bytes))throw new InvalidDataException("人物遮罩实验指令或归属校验失败。");}
    public void Dispose()
    {
        if(disposed)return;
        props?.Dispose();
        coverage?.Dispose();
        if(cave!=0&&!memory.HasExited){
            Disarm();
            if(installed){
                if(!memory.Read(memory.ModuleBase+Site,Original.Length).SequenceEqual(Original))memory.Patch(memory.ModuleBase+Site,patch,Original);
                installed=false;
            }
            if(!everInstalled)memory.FreeUninstalled(cave);
        }
        disposed=true;memory.Dispose();
    }
}

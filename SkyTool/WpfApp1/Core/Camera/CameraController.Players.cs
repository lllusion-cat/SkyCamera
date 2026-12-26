using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed partial class CameraController : ICameraPlayerTrackingController
{
    private CameraPlayerTrackRequest _playerRequest = new();
    private CameraPlayerTrackRequest _publishedPlayerRequest;
    private long _playerData, _playerScene;
    private uint _playerGeneration, _playerReadback;
    public string PlayerTrackingNotice { get; private set; } = "人物追踪未开启。";
    public bool PlayerTrackingActive { get; private set; }
    public void SetPlayerTracking(CameraPlayerTrackRequest request)
    {
        request??=new();
        if(!Enum.IsDefined(request.Owner)||!CameraPlayerGeometry.ValidHeight(request.Height))
            throw new ArgumentOutOfRangeException(nameof(request));
        _playerRequest=request;
    }
    public ScenePlayerSnapshot ReadScenePlayers(CancellationToken token)
    {
        if(_memory==null||!_mayBeInstalled)throw new InvalidOperationException("请先开启相机注入。");
        var actor=LocalActorResolver.Resolve(_memory,_layout);
        string map=CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase);
        var result=ScenePlayerDataReader.ReadValidatedInterfaces(_memory.Read,_memory.ModuleBase,map,map,target.ProcessId,token);
        if(actor!=LocalActorResolver.Resolve(_memory,_layout)||map!=CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase))
            throw new InvalidDataException("场景已变化，本次人物列表已丢弃。");
        return result;
    }
    private bool PublishPlayerTracking(long context,long player,long scene,bool inDrone,bool available,bool paused)
    {
        try{return PublishPlayerTrackingCore(context,player,scene,inDrone,available,paused);}
        catch(Exception ex)
        {
            DisarmPlayers();PlayerTrackingActive=false;
            PlayerTrackingNotice="人物追踪已暂停："+ex.Message;
            return _playerData!=0&&_memory.Int32(_playerData+132)!=0;
        }
    }
    private bool PublishPlayerTrackingCore(long context,long player,long scene,bool inDrone,bool available,bool paused)
    {
        var request=_playerRequest;
        PlayerTrackingActive=false;
        bool enabled=request.Owner!=CameraPlayerTrackOwner.None&&request.Player!=null&&inDrone&&available&&!paused;
        if(!enabled)
        {
            if(_playerData!=0)_memory.Write(_playerData,BitConverter.GetBytes(0));
            _publishedPlayerRequest=null;
            PlayerTrackingNotice=request.Owner==CameraPlayerTrackOwner.None?"人物追踪未开启。":paused?"机位锁定期间暂停人物追踪。":"等待进入无人机取景。";
            return _playerData!=0 && _memory.Int32(_playerData+132)!=0;
        }
        EnsurePlayerData();
        bool same=_publishedPlayerRequest is {} old && old.Owner==request.Owner && old.Height==request.Height
            && old.Soft==request.Soft && old.Player?.Target==request.Player?.Target;
        if(!same || _playerScene!=scene)
        {
            byte[] config=PlayerConfiguration(request,context,player,scene);
            // Runtime counters belong to the game thread. Generation selects a
            // fresh pose without an external write racing its runtime outputs.
            _memory.Write(_playerData,BitConverter.GetBytes(-1));
            _memory.Write(_playerData+16,config.AsSpan(16).ToArray());
            _memory.Write(_playerData+4,BitConverter.GetBytes(++_playerGeneration));
            _memory.Write(_playerData,BitConverter.GetBytes((int)request.Owner));
            _publishedPlayerRequest=request;_playerScene=scene;
        }
        byte[] readback=_memory.Read(_playerData,184);
        uint sequence=BitConverter.ToUInt32(readback,12);
        int status=BitConverter.ToInt32(readback,8),count=BitConverter.ToInt32(readback,132);
        bool advanced=unchecked((uint)count)!=_playerReadback;_playerReadback=unchecked((uint)count);
        bool consistent=(sequence&1)==0&&_memory.Int32(_playerData+12)==unchecked((int)sequence)
            &&BitConverter.ToUInt32(readback,128)==_playerGeneration;
        PlayerTrackingActive=consistent&&advanced&&status is 1 or 3
            &&(request.Owner!=CameraPlayerTrackOwner.Route||_routes?.Active==true);
        PlayerTrackingNotice=status==2?"人物追踪失效：人物离场或相机状态已变化，请重新获取后开启。"
            :paused?"机位锁定期间暂停人物追踪。"
            :request.Owner==CameraPlayerTrackOwner.Route&&!(_routes?.Active==true)?"轨迹人物追踪已就绪；播放／暂停轨迹时生效。"
            :PlayerTrackingActive?"正在追踪所选人物"+(status==3?"；已到目标附近，保持上次朝向。":"。")
            :"等待人物追踪帧确认…";
        return true;
    }
    private void EnsurePlayerData()
    {
        if(_playerData!=0)return;
        // One bounded pool for manual tracking and all 24 per-segment bindings.
        _playerData=_memory.AllocateNear(_cave,8192);
        _memory.Write(_playerData,new byte[8192]);
        _memory.Write(_cave+4096+520,BitConverter.GetBytes(_playerData));
    }
    private byte[] PlayerConfiguration(CameraPlayerTrackRequest request,long context,long player,long scene)
    {
        var row=request.Player;var t=row.Target;
        if(t==null||t.ProcessId!=target.ProcessId||t.Context!=context||t.Manager!=_memory.Pointer(context+0x330)
            ||t.MapKey!=CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase)||t.Slot is <0 or >=63||t.IsLocal!=(t.Slot==0))
            throw new InvalidDataException("所选人物已失效，请重新获取。");
        long selected=checked(t.Manager+0x30+t.Slot*ScenePlayerDataReader.SlotStride);
        byte[] identity=_memory.Read(selected+0xB930,20),state=_memory.Read(selected+0x10AE0,4);
        if(ScenePlayerDataReader.Fingerprint(identity)!=t.Fingerprint||(BitConverter.ToUInt16(state)&0x18)!=8
            ||BitConverter.ToUInt16(state,2)!=t.Slot||_memory.Pointer(selected)!=_memory.ModuleBase+_layout.PlayerVtable)
            throw new InvalidDataException("所选人物已离场或槽位被替换，请重新获取。");
        if(row.Uid!=null&&ScenePlayerUid.Decode(selected,identity)!=row.Uid)
            throw new InvalidDataException("玩家 UID 与当前槽位不一致，请重新获取。");
        long node=_memory.Pointer(selected+0x78),position=checked(selected+0x38+BitConverter.ToInt64(_memory.Read(selected+0x38,8)));
        if(_memory.Pointer(node)!=selected||_memory.Pointer(node+0x658)!=selected||position<0x10000||position>0x00007FFFFFFFEFFF)
            throw new InvalidDataException("人物空间节点已变化。");
        byte[] config=new byte[128];
        void Q(int at,long v)=>BitConverter.GetBytes(v).CopyTo(config,at);
        void I(int at,int v)=>BitConverter.GetBytes(v).CopyTo(config,at);
        Q(16,context);Q(24,player);Q(32,scene);Q(40,t.Manager);Q(48,selected);Q(56,position);Q(64,node);
        Q(72,_memory.ModuleBase+_layout.PlayerVtable);Q(80,_memory.ModuleBase+0x4867000);
        byte[] map=_memory.Read(_memory.ModuleBase+0x4867000,128);int end=Array.FindIndex(map,b=>b is 0 or 10);
        if(end<0)throw new InvalidDataException("地图状态未就绪。");
        uint hash=2166136261;for(int i=0;i<end;i++)hash=unchecked((hash^map[i])*16777619);
        I(88,unchecked((int)hash));I(92,t.Slot);I(96,t.IsLocal?1:0);Array.Copy(identity,4,config,100,16);
        BitConverter.GetBytes(request.Height).CopyTo(config,116);I(120,request.Soft?1:0);
        return config;
    }
    // 8192 字节的绑定区内，手动注视、24 个轨迹段、环绕之后独立存放跟随目标。
    internal const int FollowBindingOffset=5376;
    private void BindFollowActor(long follow,CameraMotion motion,long context,long player,long scene)
    {
        var config=PlayerConfiguration(new(Player:motion.FollowActor,Height:0),context,player,scene);
        long model=0;
        if(motion.NeedsHeading){
            long selected=BitConverter.ToInt64(config,48),slot=selected+0x40;
            model=_memory.Pointer(slot+((slot>>9)&0x18));
            if(model<0x10000 || model>0x00007FFFFFFF9000 || _memory.Pointer(model+0x53F8)!=selected)
                throw new InvalidDataException("演员模型归属已变化，等待重新绑定。");
            _memory.Read(model+0xA0,12);
        }
        EnsurePlayerData();
        long binding=_playerData+FollowBindingOffset;
        _memory.Write(binding,BitConverter.GetBytes(0));
        BitConverter.GetBytes(++_followGeneration).CopyTo(config,4);
        _memory.Write(binding,config);
        _memory.Write(follow+16,BitConverter.GetBytes(model));
        _memory.Write(follow+48,BitConverter.GetBytes(0));
        _memory.Write(binding,BitConverter.GetBytes(3)); // 独立的跟随绑定，不复用追踪目标。
        _memory.Write(follow+8,BitConverter.GetBytes(binding));
    }
    private void PrepareRoutePlayers(CameraRoute route,long context,long player,long scene,CancellationToken token)
    {
        if(!route.Points.Any(p=>p.TargetKind==CameraRouteLook.Player))return;
        if(_routes?.Active==true)throw new InvalidDataException("请先停止当前巡航。");
        var snapshot=ReadScenePlayers(token);
        if(!snapshot.Available)throw new InvalidDataException(snapshot.Status);
        byte[] table=new byte[24*192];
        for(int n=0;n<route.Points.Length;n++)
        {
            var p=route.Points[n];if(p.TargetKind!=CameraRouteLook.Player)continue;
            var row=snapshot.Players.FirstOrDefault(e=>e.SessionIdentity==p.PlayerIdentity);
            if(row==null)throw new InvalidDataException("关键帧“"+p.Name+"”的追踪人物已离场，请重新选择。");
            var config=PlayerConfiguration(new(CameraPlayerTrackOwner.Route,row,p.PlayerHeight,p.Aim==CameraRouteAim.Soft),context,player,scene);
            BitConverter.GetBytes(2).CopyTo(config,0);BitConverter.GetBytes(++_playerGeneration).CopyTo(config,4);
            config.CopyTo(table,n*192);
        }
        token.ThrowIfCancellationRequested();EnsurePlayerData();
        _memory.Write(_playerData+192,BitConverter.GetBytes(0));
        _memory.Write(_playerData+256,table);
        _memory.Write(_playerData+192,BitConverter.GetBytes(route.Points.Length));
    }
    private void DisarmPlayers()
    {
        if(_playerData!=0){_memory.Write(_playerData,BitConverter.GetBytes(0));_memory.Write(_playerData+OrbitOffset,BitConverter.GetBytes(2));}
        _publishedPlayerRequest=null;
    }
}

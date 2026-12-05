using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;
internal sealed partial class CameraController
{
    private CameraShotProtocol _shots;
    private (LocalActorTarget Actor,long Camera,long Node,string Map) RequireShotSession()
    {
        if(_memory==null || !_mayBeInstalled || _memory.HasExited || _shots==null)throw new InvalidDataException("请先开启相机注入");
        if(!_droneAvailable)throw new InvalidDataException("当前账号无人机尚不可用");
        if(_droneDetach?.Enabled==true)throw new InvalidDataException("请先关闭“锁定无人机”，恢复飞行操控");
        if(!_memory.Read(_memory.ModuleBase+CameraHookCode.Site,_jump.Length).SequenceEqual(_jump))throw new InvalidDataException("相机注入已变化");
        var actor=LocalActorResolver.Resolve(_memory,_layout);
        long camera=_memory.Pointer(_memory.Pointer(actor.Context+0x878)+0x70);
        if(_memory.Byte(camera+0x38)!=4 || _memory.Byte(camera+0x64)!=1 || _memory.Pointer(camera+0x48)!=actor.Player)
            throw new InvalidDataException("多机位仅在无人机取景中可用");
        // Pin the native producers of angular, zoom, blur and brightness damping.
        foreach(var (rva,bytes) in new[]{
            (0x1937FED,"C5F8298E20010000"),(0x19380E1,"C5F8299610010000"),(0x19380F3,"C5F8298600010000"),
            (0x193917D,"C5FA118634010000"),(0x1936687,"C5FA118654010000"),(0x19366CA,"C5FA118664010000")})
            if(!_memory.Read(_memory.ModuleBase+rva,8).SequenceEqual(Convert.FromHexString(bytes)))
                throw new InvalidDataException("原生机位参数指令校验失败");
        foreach (long rva in new long[] { 0x1938358,0x193868C,0x1938CEA,0x1939112 })
            if (!_memory.Read(_memory.ModuleBase+rva,8).SequenceEqual(Convert.FromHexString("C5F8298030010000")))
                throw new InvalidDataException("原生机位位置指令校验失败");
        foreach (long rva in new long[] { 0x1938675,0x1938CFD,0x1939125 })
            if (!_memory.Read(_memory.ModuleBase+rva,8).SequenceEqual(Convert.FromHexString("C578299040010000")))
                throw new InvalidDataException("原生机位朝向指令校验失败");
        if(!_memory.Read(_memory.ModuleBase+0x192606A,8).SequenceEqual(Convert.FromHexString("C5FA109E54010000")))
            throw new InvalidDataException("原生机位旋转合成指令校验失败");
        long node=_memory.Pointer(_memory.Pointer(camera+0x88)+0x10);
        string map=CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase);
        if(LocalActorResolver.Resolve(_memory,_layout)!=actor)throw new InvalidDataException("角色正在换图");
        return(actor,camera,node,map);
    }
    public CameraRigCapture CaptureRig(CancellationToken token)
    {
        var s=RequireShotSession();
        var pose=_shots.Execute(1,s.Actor.Context,s.Actor.Player,s.Actor.Position,s.Camera,s.Node,s.Map,null,token);
        if(_rotationSettings.Enabled)pose=pose with{Roll=CameraRotationCapture.Combine(pose.Roll,RequireAppliedRoll(s.Actor.Context,s.Actor.Player))};
        RequireSame(s); return new(s.Map,pose);
    }
    public void SwitchRig(CameraRigCapture capture,CancellationToken token)
    {
        capture.Pose.Validate();var s=RequireShotSession();
        if(capture.Map!=s.Map)throw new InvalidDataException("该机位属于其他地图，请先进入 "+capture.Map);
        // A saved pose contains the total visible roll. If the independent
        // final-view rotation is still active, compensate rather than add twice.
        var pose=capture.Pose;
        if(_rotationSettings.Enabled)pose=pose with{Roll=CameraRotationCapture.Combine(pose.Roll,-RequireAppliedRoll(s.Actor.Context,s.Actor.Player))};
        _shots.Execute(2,s.Actor.Context,s.Actor.Player,s.Actor.Position,s.Camera,s.Node,s.Map,pose,token);
        RequireSame(s);
        // Require the native writer's completed state, not a UI-only success.
        byte[] rig=_memory.Read(_cave+4096+CameraShotProtocol.RigOffset,88);
        if(BitConverter.ToInt32(rig)!=1 || BitConverter.ToInt64(rig,8)!=s.Node || BitConverter.ToInt64(rig,16)!=s.Camera
            || BitConverter.ToInt64(rig,24)!=s.Actor.Context || BitConverter.ToInt64(rig,32)!=s.Actor.Player
            || BitConverter.ToInt64(rig,40)!=s.Actor.Position || BitConverter.ToInt64(rig,72)!=_memory.ModuleBase+0x4867000
            || BitConverter.ToUInt32(rig,80)==0
            || new[]{48,52,56,60,64,68}.Any(at=>!float.IsFinite(BitConverter.ToSingle(rig,at))))
            throw new InvalidDataException("虚拟机位读回失败");
    }
    public void ResetRig(CancellationToken token)
    {
        var s=RequireShotSession();
        _shots.Execute(3,s.Actor.Context,s.Actor.Player,s.Actor.Position,s.Camera,s.Node,s.Map,null,token);RequireSame(s);
        if (_shots.Active) throw new InvalidDataException("原生机位恢复读回失败");
    }
    private float RequireAppliedRoll(long context,long player)=>_rotation==null
        ?throw new InvalidDataException("镜头旋转尚未就绪，请保持取景后重试"):_rotation.ReadAppliedRoll(context,player);
    private void RequireSame((LocalActorTarget Actor,long Camera,long Node,string Map) before)
    {
        var after=RequireShotSession();
        if(after!=before)throw new InvalidDataException("机位操作期间无人机或地图已变化");
    }
}

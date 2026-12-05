using System;
using System.IO;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed partial class CameraController : ICameraFocusTargetController
{
    public CameraRouteTarget ReadFocusTarget(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(_memory==null||_cave==0||!_motion.FixedPoint||_memory.HasExited)throw new InvalidDataException("固定点尚未生效。");
        var actor=LocalActorResolver.Resolve(_memory,_layout);
        long camera=_memory.Pointer(_memory.Pointer(actor.Context+0x878)+0x70);
        long node=_memory.Pointer(_memory.Pointer(camera+0x88)+0x10);
        string map=CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase);
        for(int attempt=0;attempt<4;attempt++){
            byte[] state=_memory.Read(_cave+4488,120);
            int sequence=BitConverter.ToInt32(state,76);
            if((sequence&1)!=0||BitConverter.ToInt32(state,0) is not (1 or 2)
                ||BitConverter.ToUInt32(state,72)!=_focusGeneration||BitConverter.ToInt32(state,12) is not (1 or 3)
                ||BitConverter.ToInt64(state,16)!=actor.Position||BitConverter.ToInt64(state,24)!=node||BitConverter.ToInt64(state,32)!=camera
                ||BitConverter.ToInt64(state,40)!=actor.Context||BitConverter.ToInt64(state,48)!=actor.Player||BitConverter.ToInt64(state,56)!=actor.Position
                ||_memory.Int32(_cave+4564)!=sequence)continue;
            var target=new CameraRouteTarget(map,BitConverter.ToSingle(state,84),BitConverter.ToSingle(state,88),BitConverter.ToSingle(state,92));target.Validate();
            token.ThrowIfCancellationRequested();
            if(_memory.Byte(camera+0x38)!=4||_memory.Pointer(camera+0x48)!=actor.Player||_memory.Byte(camera+0x64)!=1
                ||LocalActorResolver.Resolve(_memory,_layout)!=actor
                ||camera!=_memory.Pointer(_memory.Pointer(actor.Context+0x878)+0x70)
                ||node!=_memory.Pointer(_memory.Pointer(camera+0x88)+0x10)
                ||map!=CameraShotProtocol.Map(_memory.Read,_memory.ModuleBase))break;
            return target;
        }
        throw new InvalidDataException("固定点读回暂不可用，请保持无人机取景。");
    }
}

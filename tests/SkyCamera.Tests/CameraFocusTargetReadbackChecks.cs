using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraFocusTargetReadbackChecks
{
    [DllImport("kernel32.dll")] private static extern IntPtr VirtualAlloc(IntPtr address,nuint size,uint type,uint protect);
    [DllImport("kernel32.dll")] private static extern bool VirtualFree(IntPtr address,nuint size,uint type);
    internal static void Run(Action<bool,string> check)
    {
        using var process=Process.GetCurrentProcess();
        var identity=GameProcessIdentity.Capture(process);
        using var memory=new ActivityMemory(process.Id,identity);
        var blocks=new List<IntPtr>();
        long Alloc(int bytes=4096){var pointer=VirtualAlloc(IntPtr.Zero,(nuint)bytes,0x3000,4);if(pointer==IntPtr.Zero)throw new Exception("focus fixture allocation");blocks.Add(pointer);return pointer.ToInt64();}
        void Q(long at,long value)=>memory.Write(at,BitConverter.GetBytes(value));
        void I(long at,int value)=>memory.Write(at,BitConverter.GetBytes(value));
        void Set(object instance,string field,object value)=>instance.GetType().GetField(field,BindingFlags.Instance|BindingFlags.NonPublic).SetValue(instance,value);
        try{
            long module=Alloc(0x4868000),context=Alloc(),avatar=Alloc(0xC000),player=avatar+0x30,
                position=Alloc(),actorNode=Alloc(),manager=Alloc(),camera=Alloc(),wrapper=Alloc(),node=Alloc(),cave=Alloc(8192);
            var layout=CameraGameLayout.Create();Set(memory,"<ModuleBase>k__BackingField",module);
            Q(module+layout.ContextGlobal,context);Q(context,module+layout.ContextVtable);Q(context+0x330,avatar);
            Q(player,module+layout.PlayerVtable);memory.Write(player+layout.LocalPlayerFlag,[1]);
            Q(player+0x38,position-(player+0x38));Q(module+layout.PositionRelative,position-(module+layout.PositionRelative));
            Q(player+0x78,actorNode);Q(actorNode,player);Q(actorNode+0x658,player);
            Q(context+0x878,manager);Q(manager+0x70,camera);Q(camera+0x48,player);memory.Write(camera+0x38,[4]);memory.Write(camera+0x64,[1]);
            Q(camera+0x88,wrapper);Q(wrapper+0x10,node);
            memory.Write(module+0x4867000,System.Text.Encoding.UTF8.GetBytes("CurrentLevel=CandleSpace\0"));
            long state=cave+4488;I(state,2);I(state+8,7);I(state+12,1);Q(state+16,position);Q(state+24,node);Q(state+32,camera);
            Q(state+40,context);Q(state+48,player);Q(state+56,position);I(state+72,7);I(state+76,2);
            var point=new CameraRouteTarget("CandleSpace",12.5f,35,-8);
            memory.Write(state+84,BitConverter.GetBytes(point.X).Concat(BitConverter.GetBytes(point.Y)).Concat(BitConverter.GetBytes(point.Z)).ToArray());
            var controller=new CameraController(identity);Set(controller,"_memory",memory);Set(controller,"_cave",cave);Set(controller,"_motion",new CameraMotion(FixedPoint:true));Set(controller,"_focusGeneration",7u);
            bool Rejected(){try{controller.ReadFocusTarget(CancellationToken.None);return false;}catch(System.IO.InvalidDataException){return true;}}
            var before=memory.Read(cave,8192);
            check(controller.ReadFocusTarget(CancellationToken.None)==point&&before.SequenceEqual(memory.Read(cave,8192)),
                "production focus readback returns the captured XYZ without writing control memory");
            I(state+76,3);check(Rejected(),"focus readback rejects an in-flight native seqlock");I(state+76,4);
            I(state,-1);check(Rejected(),"focus readback rejects a partially published target request");I(state,2);
            I(state+72,6);check(Rejected(),"focus readback rejects an earlier target generation");I(state+72,7);
            Q(state+24,node+16);check(Rejected(),"focus readback rejects a replaced camera node");Q(state+24,node);
            Q(state+48,player+16);check(Rejected(),"focus readback rejects another player's target");Q(state+48,player);
            Q(state+56,position+16);check(Rejected(),"focus readback rejects a former scene identity");Q(state+56,position);
            memory.Write(camera+0x38,[1]);check(Rejected(),"focus readback only exposes drone targets");memory.Write(camera+0x38,[4]);
            I(state+12,2);check(Rejected(),"invalidated focus state cannot enter manual preview");I(state+12,3);
            check(controller.ReadFocusTarget(CancellationToken.None)==point,"near-target hold preserves the same world-coordinate readback");
            using var cancel=new CancellationTokenSource();cancel.Cancel();bool canceled=false;
            try{controller.ReadFocusTarget(cancel.Token);}catch(OperationCanceledException){canceled=true;}
            check(canceled,"focus target observation respects session cancellation");
            var publish=controller.GetType().GetMethod("PublishRouteMarker",BindingFlags.Instance|BindingFlags.NonPublic);
            var actor=new LocalActorTarget(context,player,avatar,position);
            long Publish()=> (long)publish.Invoke(controller,[actor,camera,true]);
            controller.SetRouteMarker(point,true);long active=Publish();
            bool stable=true,alternating=true;
            for(int i=0;i<100;i++){
                byte[] previous=memory.Read(active,CameraRouteMarker.Bytes);
                var moved=point with{X=point.X+i+1};controller.SetRouteMarker(moved,true);
                long next=Publish();
                stable&=previous.SequenceEqual(memory.Read(active,CameraRouteMarker.Bytes));
                alternating&=active!=next&&CameraFocusMarker.Read(memory,next,context,player)?.X==moved.X;
                active=next;
            }
            check(stable&&alternating,"production route marker movement alternates complete snapshots without disabling or overwriting the currently displayed point");
            long stableAddress=Publish();
            check(stableAddress==active&&memory.Int32(active+12)==1,"stable route marker polling refreshes the selected snapshot heartbeat");
            controller.SetRouteMarker(null,false);
            check(Publish()==0&&Enumerable.Range(0,CameraRouteMarker.Slots).All(i=>memory.Int32(cave+4096+CameraRouteMarker.Offset+i*CameraRouteMarker.Bytes+12)==0),
                "disabling route highlight revokes both snapshots so no previous point can reappear");
        }finally{foreach(var block in blocks)VirtualFree(block,0,0x8000);}
    }
}

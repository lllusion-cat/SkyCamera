using System.IO;
using System.Text;
using InfiniteEnergy.Camera;

internal static class CameraDroneOwnershipChecks
{
    internal static void Run(Action<bool,string> check)
    {
        const long module=0x180000000,context=0x100000,manager=0x110000,camera=0x120000,player=0x130000,owner=0x200000,ready=0x300000,map1=0x400000,map2=0x410000;
        var memory=new Dictionary<long,byte>();
        void Put(long at,byte[] bytes){for(int i=0;i<bytes.Length;i++)memory[at+i]=bytes[i];}
        void Q(long at,long value)=>Put(at,BitConverter.GetBytes(value));
        void I(long at,int value)=>Put(at,BitConverter.GetBytes(value));
        Action<long,int> duringRead=null;
        byte[] Read(long at,int count){duringRead?.Invoke(at,count);return Enumerable.Range(0,count).Select(i=>memory.TryGetValue(at+i,out byte b)?b:throw new IOException("fixture missing read")).ToArray();}
        foreach(var(site,bytes) in CameraDroneOwnershipReader.Fingerprints)Put(module+site,Convert.FromHexString(bytes));
        Q(context+0x878,manager);Q(manager+0x70,camera);Q(camera+0x48,player);Put(camera+0x64,new byte[]{1});
        Q(context+0x4B8,0); // Regression: the game context is not the native camera root.
        Q(camera+0x4B8,owner);Q(owner+0x38,ready);I(ready+0x590,1);Q(owner+0x8B0,map1);Q(owner+0x8B8,map2);
        void Empty(long map){
            Put(map+0x1E0,new byte[0x38]);long head=map+0x1000,buckets=map+0x2000;
            Q(map+0x1E0,head);Q(map+0x1E8,0);Q(map+0x1F0,buckets);Q(map+0x1F8,buckets+128);Q(map+0x200,buckets+128);Q(map+0x208,7);Q(map+0x210,8);
            for(int i=0;i<8;i++){Q(buckets+i*16,head);Q(buckets+i*16+8,head);}
        }
        long Bucket(long map)=>map+0x2000+(long)(CameraDroneOwnershipReader.UpgradeHash&7)*16;
        void Item(long map,string key){
            long node=map+0x3000,text=map+0x4000;Put(node,new byte[0x30]);Put(text,Encoding.ASCII.GetBytes(key+"\0"));
            Q(node+0x10,text);Q(node+0x20,key.Length);Q(node+0x28,Math.Max(47,key.Length));
            Q(map+0x1E8,1);Q(Bucket(map),node);Q(Bucket(map)+8,node);Q(node+8,map+0x1000);
        }
        Empty(map1);Empty(map2);var reader=new CameraDroneOwnershipReader(Read,module);
        check(reader.Read(context,player)==CameraDroneOwnership.NotOwned,"empty synchronized native upgrade maps report not owned");
        Item(map1,CameraDroneOwnershipReader.Upgrade);
        check(reader.Read(context,player)==CameraDroneOwnership.Owned,"permanent account upgrade enables drone without a temporary gate");
        check(new CameraStatus(true,true,"",DroneOwnership:reader.Read(context,player)).DroneAvailable,
            "real native camera-root ownership enables dependent controls with hidden gate off");
        Q(camera+0x48,player+8);
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"another player's active camera never grants this account ownership");Q(camera+0x48,player);
        Put(camera+0x64,new byte[]{0});
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"non-local camera never grants ownership");Put(camera+0x64,new byte[]{1});
        foreach(long bad in new[]{0L,0x123L}){
            Q(manager+0x70,bad);check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"missing or malformed active camera stays unknown: "+bad);
        }
        Q(manager+0x70,camera);
        int activeReads=0;
        duringRead=(at,_)=>{if(at==manager+0x70&&++activeReads==2)Q(manager+0x70,camera+8);};
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"camera switch invalidates a previously owned sample");duringRead=null;Q(manager+0x70,camera);
        duringRead=(at,_)=>{if(at==owner+0x8B0)Q(camera+0x48,player+8);};
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"player handover during inventory lookup invalidates ownership");duringRead=null;Q(camera+0x48,player);
        check(reader.Read(0,player)==CameraDroneOwnership.Unknown && reader.Read(context,0)==CameraDroneOwnership.Unknown,
            "invalid actor roots cannot grant native drone access");
        check(reader.Read(context,player)==CameraDroneOwnership.Owned,"valid native ownership recovers after camera and player handovers");
        Empty(map1);Item(map2,CameraDroneOwnershipReader.Upgrade);
        check(reader.Read(context,player)==CameraDroneOwnership.Owned,"pending account upgrade uses the same native ownership predicate");
        Empty(map2);Item(map1,CameraDroneOwnershipReader.Upgrade.Replace("Drone","Other"));
        check(reader.Read(context,player)==CameraDroneOwnership.NotOwned,"similar upgrade names never grant drone access");
        Empty(map1);I(ready+0x590,0);
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"unsynchronized inventory remains unknown instead of declaring not owned");I(ready+0x590,1);
        foreach(long bad in new[]{0L,0x123L}){
            Q(owner+0x8B8,bad);check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"invalid upgrade-map pointer fails closed: "+bad);Q(owner+0x8B8,map2);
        }
        Q(map1+0x208,6);check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"malformed native hash mask fails closed");Empty(map1);
        Q(map1+0x1F8,map1+0x2080-8);check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"truncated bucket vector fails closed");Empty(map1);
        Item(map1,"unrelated-upgrade");Q(map1+0x1E8,2);Q(Bucket(map1),map1+0x3050);Q(map1+0x3008,map1+0x3000);
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"cyclic collision lists are bounded and fail closed");Empty(map1);
        Item(map1,CameraDroneOwnershipReader.Upgrade);Q(map1+0x3028,0);
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"invalid string capacity cannot produce an owned result");Empty(map1);
        int rootReads=0;
        duringRead=(at,_)=>{if(at==camera+0x4B8&&++rootReads==2)Q(camera+0x4B8,owner+8);};
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"account handover invalidates the entire ownership sample");duringRead=null;Q(camera+0x4B8,owner);
        duringRead=(at,_)=>{if(at==owner+0x8B0)throw new System.ComponentModel.Win32Exception(299);};
        check(reader.Read(context,player)==CameraDroneOwnership.Unknown,"native inventory read failures remain unknown without interrupting unrelated effects");duringRead=null;
        Put(module+CameraDroneOwnershipReader.Fingerprints[0].Site,new byte[]{0x90});
        check(new CameraDroneOwnershipReader(Read,module).Read(context,player)==CameraDroneOwnership.Unknown,"unsupported ownership-query instructions never infer inventory ownership");
        check(new CameraStatus(true,true,"",DroneOwnership:CameraDroneOwnership.Owned).DroneAvailable
            && !new CameraStatus(true,true,"").DroneAvailable
            && new CameraStatus(true,true,"",Features:new(Drone:true)).DroneAvailable,
            "drone availability accepts confirmed native ownership or a confirmed hidden gate only");
    }
}

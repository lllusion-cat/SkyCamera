using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text;

namespace InfiniteEnergy.Camera;

internal enum CameraDroneOwnership { Unknown, NotOwned, Owned }

// Read the same two account upgrade maps as the native availability predicate.
// The temporary debug gate is deliberately excluded: it is not inventory data.
internal sealed class CameraDroneOwnershipReader(Func<long,int,byte[]> read, long module)
{
    internal const string Upgrade = "CharSkyKid_Prop_Camera_DroneUpgrade";
    internal static readonly (long Site,string Bytes)[] Fingerprints = {
        (0x193B07D,"488BB1B8040000488B463883B89005000000747D"),
        (0x193B0DA,"4889F1C5F877E8CB0A620089C6"),
        (0x1F5BBC2,"488B89B8080000E892B7EFFF4889C1B0014885C97515488B8FB00800004889F2E879B7EFFF4885C00F95C0"),
        (0x1E573B6,"48238108020000488B99E0010000488B89F00100004989C049C1E0044E8B740108")
    };
    private bool _validated;
    internal static ulong UpgradeHash {
        get { ulong hash=14695981039346656037UL; foreach(byte b in Encoding.ASCII.GetBytes(Upgrade))hash=unchecked((hash^b)*1099511628211UL); return hash; }
    }
    private static bool Pointer(long value)=>value>=0x10000 && value<0x0000800000000000 && (value&7)==0;
    private long Q(long address)=>BitConverter.ToInt64(read(address,8),0);
    private long P(long address) { long value=Q(address);if(!Pointer(value))throw new InvalidDataException("无人机拥有状态尚未就绪");return value; }
    internal CameraDroneOwnership Read(long context, long player)
    {
        try {
            if(!Pointer(context)||!Pointer(player))return CameraDroneOwnership.Unknown;
            long manager=P(context+0x878),camera=P(manager+0x70);
            if(read(camera+0x64,1)[0]!=1 || Q(camera+0x48)!=player)return CameraDroneOwnership.Unknown;
            if(!_validated){
                foreach(var (site,bytes) in Fingerprints)
                    if(!read(module+site,bytes.Length/2).SequenceEqual(Convert.FromHexString(bytes)))
                        throw new InvalidDataException("无人机拥有状态查询指令已变化");
                _validated=true;
            }
            // Native availability receives the local camera, not the game context.
            long owner=P(camera+0x4B8),ready=P(owner+0x38);
            if(BitConverter.ToInt32(read(ready+0x590,4),0)==0)return CameraDroneOwnership.Unknown;
            byte[] maps=read(owner+0x8B0,16);
            long permanent=BitConverter.ToInt64(maps,0),pending=BitConverter.ToInt64(maps,8);
            if(!Pointer(permanent)||!Pointer(pending))return CameraDroneOwnership.Unknown;
            bool owned=Contains(pending)||Contains(permanent);
            if(Q(context+0x878)!=manager || Q(manager+0x70)!=camera
                || read(camera+0x64,1)[0]!=1 || Q(camera+0x48)!=player
                || Q(camera+0x4B8)!=owner || Q(owner+0x38)!=ready || !read(owner+0x8B0,16).SequenceEqual(maps)
                || BitConverter.ToInt32(read(ready+0x590,4),0)==0)return CameraDroneOwnership.Unknown;
            return owned?CameraDroneOwnership.Owned:CameraDroneOwnership.NotOwned;
        }
        catch(Exception ex) when(ex is InvalidDataException or IOException or Win32Exception or ArgumentException or OverflowException){return CameraDroneOwnership.Unknown;}
    }
    private bool Contains(long map)
    {
        byte[] header=read(map+0x1E0,0x38);
        long head=BitConverter.ToInt64(header,0),count=BitConverter.ToInt64(header,8),buckets=BitConverter.ToInt64(header,16);
        long end=BitConverter.ToInt64(header,24),capacity=BitConverter.ToInt64(header,32);
        ulong mask=BitConverter.ToUInt64(header,40),size=BitConverter.ToUInt64(header,48);
        if(!Pointer(head)||!Pointer(buckets)||count<0||count>1000000||size<8||size>1048576
            || size!=mask+1 || (size&(size-1))!=0 || end!=checked(buckets+(long)size*16) || capacity<end)
            throw new InvalidDataException("无人机升级列表结构无效");
        long bucket=checked(buckets+(long)(UpgradeHash&mask)*16);
        byte[] bounds=read(bucket,16);
        long first=BitConverter.ToInt64(bounds,0),node=BitConverter.ToInt64(bounds,8);
        if(!Pointer(first)||!Pointer(node))throw new InvalidDataException("无人机升级索引无效");
        bool found=false;
        if(node!=head){
            var seen=new HashSet<long>();
            for(int i=0;;i++){
                if(i>=128 || i>=count || !Pointer(node)||node==head||!seen.Add(node))
                    throw new InvalidDataException("无人机升级索引正在变化");
                byte[] entry=read(node,0x30);
                long length=BitConverter.ToInt64(entry,0x20),reserved=BitConverter.ToInt64(entry,0x28);
                if(length<0||length>4096||reserved<length||reserved>1048576)
                    throw new InvalidDataException("无人机升级名称无效");
                if(length==Upgrade.Length){
                    long text=reserved<16?node+0x10:BitConverter.ToInt64(entry,0x10);
                    // Heap strings may be byte-aligned, unlike account objects.
                    if(text<0x10000||text>=0x0000800000000000)throw new InvalidDataException("无人机升级名称指针无效");
                    found=read(text,Upgrade.Length+1).SequenceEqual(Encoding.ASCII.GetBytes(Upgrade+"\0"));
                    if(!read(node,0x30).SequenceEqual(entry))throw new InvalidDataException("无人机升级名称正在变化");
                    if(found)break;
                }
                if(node==first)break;
                node=BitConverter.ToInt64(entry,8);
            }
        } else if(first!=head)throw new InvalidDataException("无人机升级空索引不一致");
        if(!read(map+0x1E0,0x38).SequenceEqual(header)||!read(bucket,16).SequenceEqual(bounds))
            throw new InvalidDataException("无人机升级列表正在变化");
        return found;
    }
}

using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

// 只申请查询与读取权限；不注入、不占用相机控制权，日志仅保留 UID 摘要。
internal static class CameraPlayerUidLiveCheck
{
    [DllImport("kernel32.dll",SetLastError=true)] private static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool ReadProcessMemory(IntPtr process,IntPtr address,byte[] data,nuint count,out nuint read);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    internal static int Run(int pid,string folder)
    {
        Directory.CreateDirectory(folder);
        IntPtr handle=IntPtr.Zero;
        try {
            using var process=Process.GetProcessById(pid);
            var target=GameProcessIdentity.Capture(process);
            // 与正式相机相同的接口、权限和资源准入校验，不用旧诊断的固定整文件摘要替代它。
            CameraCompatibilityChecker.Check(target).RequirePassed();
            handle=OpenProcess(0x1010,false,pid);
            if(handle==IntPtr.Zero)throw new System.ComponentModel.Win32Exception();
            long module=process.MainModule.BaseAddress.ToInt64();
            byte[] Read(long address,int count) {
                byte[] bytes=new byte[count];
                if(!ReadProcessMemory(handle,(IntPtr)address,bytes,(nuint)count,out var got)||got!=(nuint)count)
                    throw new System.ComponentModel.Win32Exception();
                return bytes;
            }
            long Q(long address)=>BitConverter.ToInt64(Read(address,8));
            string Key(string uid)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(uid)));
            using var log=new StreamWriter(Path.Combine(folder,"samples.jsonl"),append:true){AutoFlush=true};
            var timer=Stopwatch.StartNew();
            while(timer.Elapsed.TotalMinutes<12&&!process.HasExited&&!File.Exists(Path.Combine(folder,"stop.request"))) {
                try {
                    string map=CameraShotProtocol.Map(Read,module);
                    var roster=ScenePlayerDataReader.ReadValidatedInterfaces(Read,module,map,map,pid);
                    long context=Q(module+0x4728460),account=Q(context+0x1F8),friends=Q(account+0x818);
                    int count=BitConverter.ToInt32(Read(friends+0x1C8,4));
                    if(count<0||count>150)throw new InvalidDataException("Friend count invalid");
                    var ids=Enumerable.Range(0,count).Select(i=>Convert.ToHexString(Read(friends+0x1D0+i*0x510,16))).ToHashSet();
                    if(Q(module+0x4728460)!=context||Q(context+0x1F8)!=account||Q(account+0x818)!=friends)
                        throw new InvalidDataException("Scene changed");
                    var sample=new {Utc=DateTime.UtcNow,Map=map,Context=context,Manager=Q(context+0x330),
                        Players=roster.Players.Select(p=>new{p.Slot,p.IsLocal,UidKey=Key(p.Uid),Valid=ScenePlayerUid.Normalize(p.Uid)!=null,MatchesFriend=ids.Contains(p.Uid)}).ToArray()};
                    log.WriteLine(JsonSerializer.Serialize(sample));
                    File.WriteAllText(Path.Combine(folder,"latest.json"),JsonSerializer.Serialize(sample,new JsonSerializerOptions{WriteIndented=true}));
                } catch(Exception ex) {log.WriteLine(JsonSerializer.Serialize(new{Utc=DateTime.UtcNow,Error=ex.Message}));}
                Thread.Sleep(1000);
            }
            File.WriteAllText(Path.Combine(folder,"finished.json"),JsonSerializer.Serialize(new{ReadOnly=true,Seconds=timer.Elapsed.TotalSeconds}));
            return 0;
        } catch(Exception ex) {File.WriteAllText(Path.Combine(folder,"error.json"),ex.ToString());return 1;}
        finally {if(handle!=IntPtr.Zero)CloseHandle(handle);}
    }
}

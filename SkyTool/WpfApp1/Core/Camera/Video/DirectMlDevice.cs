using System.Runtime.InteropServices;

namespace Sky.Camera.Video;

/// <summary>DirectML 设备编号必须使用 DXGI 索引。</summary>
internal static class DirectMlDevice
{
    internal sealed record Adapter(int Index,string Name,uint Vendor,ulong VideoMemory,bool Software);
    [DllImport("dxgi.dll",ExactSpelling=true)] private static extern int CreateDXGIFactory1(in Guid riid,out IntPtr factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int EnumAdapters(IntPtr factory,uint index,out IntPtr adapter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetDescription(IntPtr adapter,out Description description);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct Description
    {
        [MarshalAs(UnmanagedType.ByValTStr,SizeConst=128)] public string Name;
        public uint Vendor,Device,Subsystem,Revision;
        public UIntPtr DedicatedVideo,DedicatedSystem,SharedSystem;
        public uint LuidLow; public int LuidHigh; public uint Flags;
    }
    private static T Method<T>(IntPtr obj,int slot) where T:Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj),slot*IntPtr.Size));
    internal static IReadOnlyList<Adapter> Enumerate()
    {
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(new Guid("770aae78-f26f-4dba-a829-253c83d1b387"),out var factory));
        try
        {
            var result=new List<Adapter>(); var next=Method<EnumAdapters>(factory,12);
            for(uint index=0;index<64;index++)
            {
                int hr=next(factory,index,out var adapter);
                if(hr==unchecked((int)0x887A0002))break;
                Marshal.ThrowExceptionForHR(hr);
                try
                {
                    Marshal.ThrowExceptionForHR(Method<GetDescription>(adapter,10)(adapter,out var d));
                    result.Add(new((int)index,d.Name,d.Vendor,d.DedicatedVideo.ToUInt64(),(d.Flags&2)!=0));
                }
                finally{Marshal.Release(adapter);}
            }
            return result;
        }
        finally{Marshal.Release(factory);}
    }
    internal static int Select(IReadOnlyList<Adapter> adapters) => adapters.Where(x=>!x.Software)
        .OrderByDescending(x=>x.VideoMemory>0 && (x.Vendor is 0x10de or 0x1002))
        .ThenByDescending(x=>x.VideoMemory).Select(x=>x.Index).DefaultIfEmpty(0).First();
    internal static int Resolve(int requested,Action<string> log)
    {
        try
        {
            var adapters=Enumerate(); int selected=requested<0?Select(adapters):requested;
            var info=adapters.FirstOrDefault(x=>x.Index==selected);
            log(info==null?$"DirectML 请求 DXGI 设备 {selected}。":$"DirectML 设备 {selected}：{info.Name}，专用显存 {info.VideoMemory/1073741824d:F1} GB。");
            return selected;
        }
        catch(Exception ex) when(ex is COMException or DllNotFoundException or EntryPointNotFoundException)
        {
            log("DXGI 显卡枚举失败，尝试指定索引或默认设备 0："+ex.Message);return Math.Max(0,requested);
        }
    }
}

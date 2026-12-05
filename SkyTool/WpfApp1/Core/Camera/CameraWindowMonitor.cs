using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using System.Text;

namespace InfiniteEnergy.Camera;

internal readonly record struct CameraMonitorStats(uint Width, uint Height, bool Closed,
    ulong Received, ulong Shared, ulong Presented, ulong Dropped, ulong Opens, ulong Rebuilds,
    ulong LastFrame, int Error, long AdapterLow, long AdapterHigh)
{
    internal static CameraMonitorStats Empty => default;
    internal string Describe() => Error != 0 ? $"捕获错误 HRESULT 0x{Error:X8}" :
        $"{Width}×{Height} · 收到 {Received} · GPU 共享 {Shared} · 显示 {Presented} · 丢弃 {Dropped}";
}

internal interface ICameraMonitor : IDisposable
{
    bool IsRunning { get; }
    string Status { get; }
    CameraMonitorStats ReadStats();
    void Attach(IntPtr host);
}

internal sealed class CameraWindowMonitor : ICameraMonitor
{
    [StructLayout(LayoutKind.Sequential)] private struct NativeStats
    {
        public uint Size, Width, Height, Closed;
        public ulong Received, Shared, Presented, Dropped, Opens, Rebuilds, LastFrame;
        public int Error, Reserved;
        public uint AdapterLow;
        public int AdapterHigh;
    }
    [DllImport("SkyCamera.Monitor.dll", CallingConvention = CallingConvention.StdCall)] private static extern int SkyMonitorCreate(IntPtr source, uint pid, out IntPtr handle);
    [DllImport("SkyCamera.Monitor.dll", CallingConvention = CallingConvention.StdCall)] private static extern int SkyMonitorAttach(IntPtr handle, IntPtr host);
    [DllImport("SkyCamera.Monitor.dll", CallingConvention = CallingConvention.StdCall)] private static extern int SkyMonitorRead(IntPtr handle, ref NativeStats stats);
    [DllImport("SkyCamera.Monitor.dll", CallingConvention = CallingConvention.StdCall)] private static extern int SkyMonitorClose(IntPtr handle);
    private IntPtr _handle;
    private readonly object _gate=new();
    private readonly SafeProcessHandle _process;
    [DllImport("kernel32.dll",SetLastError=true)] private static extern SafeProcessHandle OpenProcess(uint rights,bool inherit,int pid);
    [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)] private static extern bool QueryFullProcessImageName(SafeProcessHandle process,uint flags,StringBuilder path,ref int size);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetProcessTimes(SafeProcessHandle process,out long created,out long exited,out long kernel,out long user);
    [DllImport("kernel32.dll",SetLastError=true)] private static extern bool GetExitCodeProcess(SafeProcessHandle process,out uint code);
    // Window capture needs only a query handle, including when the game runs elevated.
    // Compare path and creation time on this retained handle, never by a later PID lookup.
    internal static GameProcessIdentity CaptureIdentity(int pid)
    {
        using var handle=OpenProcess(0x1000,false,pid);
        if(handle.IsInvalid)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        var path=new StringBuilder(32768);int size=path.Capacity;
        if(!GetProcessTimes(handle,out long created,out _,out _,out _)||!QueryFullProcessImageName(handle,0,path,ref size))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        using var process=Process.GetProcessById(pid);
        return new(pid,created,System.IO.Path.GetFileNameWithoutExtension(path.ToString()),path.ToString(),process.MainWindowTitle);
    }
    internal CameraWindowMonitor(GameProcessIdentity target)
    {
        _process=OpenProcess(0x1000,false,target.ProcessId);
        try
        {
            using var process = Process.GetProcessById(target.ProcessId);
            if(_process.IsInvalid)throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            var path=new StringBuilder(32768);int size=path.Capacity;
            if(!GetProcessTimes(_process,out long created,out _,out _,out _)||created!=target.CreatedFileTime
                ||!QueryFullProcessImageName(_process,0,path,ref size)
                ||!string.Equals(System.IO.Path.GetFullPath(path.ToString()),target.ImagePath,StringComparison.OrdinalIgnoreCase)
                ||!string.Equals(System.IO.Path.GetFileNameWithoutExtension(path.ToString()),target.ProcessName,StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("所选游戏进程身份已变化，未连接监视。");
            if (process.MainWindowHandle == IntPtr.Zero) throw new InvalidOperationException("游戏窗口句柄不可用");
            int hr = SkyMonitorCreate(process.MainWindowHandle, checked((uint)target.ProcessId), out _handle);
            if (hr < 0) Marshal.ThrowExceptionForHR(hr);
            Status = "当前游戏窗口已连接，等待 GPU 帧。";
        }
        catch { _process.Dispose();throw; }
    }
    public bool IsRunning { get {lock(_gate)return _handle!=IntPtr.Zero;} }
    public string Status { get; private set; }
    public void Attach(IntPtr host)
    {
        lock(_gate){
        if (_handle == IntPtr.Zero) return;
        int hr = SkyMonitorAttach(_handle, host);
        if (hr < 0) { Status = $"显示绑定失败：0x{hr:X8}"; Marshal.ThrowExceptionForHR(hr); }
        }
    }
    public CameraMonitorStats ReadStats()
    {
        lock(_gate){
        if (_handle == IntPtr.Zero) return CameraMonitorStats.Empty;
        var value = new NativeStats { Size = (uint)Marshal.SizeOf<NativeStats>() };
        int hr = SkyMonitorRead(_handle, ref value);
        if (hr < 0) return CameraMonitorStats.Empty with { Error = hr };
        return new(value.Width, value.Height, value.Closed != 0, value.Received, value.Shared, value.Presented,
            value.Dropped, value.Opens, value.Rebuilds, value.LastFrame, value.Error, value.AdapterLow, value.AdapterHigh)
            {Closed=value.Closed!=0||!GetExitCodeProcess(_process,out uint code)||code!=259};
        }
    }
    public void Dispose()
    {
        lock(_gate){
            if (_handle != IntPtr.Zero){int hr=SkyMonitorClose(_handle);if(hr<0)Marshal.ThrowExceptionForHR(hr);_handle=IntPtr.Zero;}
            _process.Dispose();
        }
    }
}

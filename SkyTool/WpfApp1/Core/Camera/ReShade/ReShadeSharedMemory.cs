using System.IO;
using System.IO.MemoryMappedFiles;

namespace Sky.Camera.ReShade;

public sealed class ReShadeSharedMemory : IDisposable
{
    private readonly MemoryMappedFile _map;
    private readonly MemoryMappedViewAccessor _view;
    private readonly Mutex _mutex;
    private readonly int _pid;
    private readonly long _created;
    private readonly ulong _token = unchecked((ulong)Random.Shared.NextInt64(1, long.MaxValue));
    private bool _claimed;
    private bool _disposed;
    private readonly object _gate = new();

    public ReShadeSharedMemory(int pid, long created)
    {
        _pid = pid; _created = created;
        string name = ReShadePacket.Name(pid, created);
        _mutex = Mutex.OpenExisting(name + ".Lock");
        try {
            _map = MemoryMappedFile.OpenExisting(name, MemoryMappedFileRights.ReadWrite);
            try { _view = _map.CreateViewAccessor(0, ReShadePacket.ByteSize, MemoryMappedFileAccess.ReadWrite); }
            catch { _map.Dispose(); throw; }
        } catch { _mutex.Dispose(); throw; }
    }

    public ReShadePacket Exchange(ReShadeSettings settings, ReShadeCommand command, uint sequence,
        ReShadeParameter parameter = ReShadeParameter.Sharpen, float value = 0, ReShadeCaptureTarget capture = default)
    {
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return ExchangeCore(settings, command, sequence, parameter, value, capture);
        }
    }
    private ReShadePacket ExchangeCore(ReShadeSettings settings, ReShadeCommand command, uint sequence,
        ReShadeParameter parameter, float value, ReShadeCaptureTarget capture)
    {
        settings.Validate();
        bool entered;
        try { entered = _mutex.WaitOne(30); } catch (AbandonedMutexException) { entered = true; }
        if (!entered) throw new TimeoutException("ReShade 通信忙，稍后重试。");
        try {
            _view.Read(0, out ReShadePacket packet);
            if (!packet.Matches(_pid, _created)) throw new InvalidDataException("ReShade Add-on 协议或进程身份不匹配。");
            if(settings.PresetIndex>=3 && (packet.Capabilities&2)==0)
                throw new InvalidOperationException("游戏仍加载旧版 ReShade Add-on，尚不支持新增预设。请正常退出游戏，使用“更新预设 / Add-on”更新后重启游戏。");
            ulong now = (ulong)Environment.TickCount64;
            if (packet.ControllerToken != 0 && packet.ControllerToken != _token && now >= packet.ControllerHeartbeat && now - packet.ControllerHeartbeat < 3000)
                throw new InvalidOperationException("该游戏的 ReShade 已由另一个控制器管理。");
            packet.Command = command; packet.Sequence = sequence; packet.PresetIndex = settings.PresetIndex;
            packet.ParameterId = (int)parameter; packet.ParameterValue = value; packet.Enabled = settings.Enabled ? 1u : 0;
            packet.Sharpen = settings.Sharpen; packet.Saturation = settings.Saturation; packet.Bloom = settings.Bloom;
            packet.Contrast = settings.Contrast; packet.FilmGrain = settings.FilmGrain;
            packet.CapturePolicy = settings.ApplyToCapture ? 1u : 0;
            packet.CaptureModule = capture.Module; packet.CaptureContext = capture.Context;
            packet.CapturePlayer = capture.Player; packet.CaptureRenderer = capture.Renderer; packet.CaptureHeartbeat = capture.Heartbeat;
            packet.ControllerToken = _token; packet.ControllerHeartbeat = now;
            _view.Write(0, ref packet); _claimed = true;
            return packet;
        }
        finally { _mutex.ReleaseMutex(); }
    }

    public void Dispose()
    {
        lock (_gate) {
        if (_disposed) return;
        _disposed = true;
        try {
        if (_claimed) {
            bool entered = false;
            try {
                try { entered = _mutex.WaitOne(100); } catch (AbandonedMutexException) { entered = true; }
                if (entered) {
                    _view.Read(0, out ReShadePacket packet);
                    if (packet.Matches(_pid, _created) && packet.ControllerToken == _token) {
                        packet.Command = ReShadeCommand.Release; packet.Sequence++; packet.ControllerHeartbeat = 0;
                        _view.Write(0, ref packet);
                    }
                }
            } finally { if (entered) _mutex.ReleaseMutex(); }
        }
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException) {
            // 即使退出命令写入失败，Add-on 也会在心跳租约到期后恢复；句柄仍须释放。
        }
        finally { _view.Dispose(); _map.Dispose(); _mutex.Dispose(); }
        }
    }
}

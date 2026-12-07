using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace Sky.Camera.ReShade;

public sealed record ReShadeTarget(int ProcessId, long CreatedFileTime, string ImagePath)
{
    public Process Open()
    {
        var p = Process.GetProcessById(ProcessId);
        try {
            if (p.HasExited || p.StartTime.ToUniversalTime().ToFileTimeUtc() != CreatedFileTime
                || !string.Equals(Path.GetFullPath(p.MainModule?.FileName ?? ""), Path.GetFullPath(ImagePath), StringComparison.OrdinalIgnoreCase)
                || !p.ProcessName.Equals("sky", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("游戏已退出或身份变化，请重新选择进程。");
            return p;
        } catch { p.Dispose(); throw; }
    }
}

public sealed record ReShadeConnection(bool Connected, bool Active, string Message, uint AppliedSequence = 0);

/// <summary>每个捕获的游戏身份拥有独立后台循环；切页或切账号不改变其目标。</summary>
public sealed class ReShadeController : IAsyncDisposable
{
    private readonly ReShadeTarget _target;
    private readonly IReShadeCaptureSource? _capture;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private Task? _disposeTask;
    private ReShadeSettings _settings = new();
    private ReShadeCommand _command = ReShadeCommand.None;
    private ReShadeParameter _parameter;
    private float _value;
    private uint _sequence = 1;
    private ReShadeConnection _connection = new(false, false, "正在检测 ReShade Add-on…");
    public ReShadeSettings Settings { get { lock (_gate) return _settings; } }
    public ReShadeConnection Connection => Volatile.Read(ref _connection);
    public ReShadeController(ReShadeTarget target, ReShadeSettings? initial = null, IReShadeCaptureSource? capture = null) {
        _target = target; _capture = capture; _settings = (initial ?? new()) with { Enabled = false }; _settings.Validate(); _loop = Task.Run(RunAsync);
    }

    public void Set(ReShadeSettings value, ReShadeCommand command = ReShadeCommand.Parameter, ReShadeParameter parameter = ReShadeParameter.Sharpen, float parameterValue = 0)
    {
        value.Validate();
        lock (_gate) { ObjectDisposedException.ThrowIf(_disposeTask != null, this); _settings = value; _command = command; _parameter = parameter; _value = parameterValue; _sequence++; }
    }
    private async Task RunAsync()
    {
        ReShadeSharedMemory? ipc = null;
        long lastProbe = long.MinValue / 2;
        string detection = "未发现 ReShade Add-on，请按部署说明安装后重启游戏。";
        try {
            while (!_stop.IsCancellationRequested) {
                try {
                    using var process = _target.Open();
                    if (ipc is null) {
                        if (Environment.TickCount64 - lastProbe >= 3000) {
                            lastProbe = Environment.TickCount64;
                            bool reshade = process.Modules.Cast<ProcessModule>().Any(m => (m.FileVersionInfo.ProductName ?? "").Contains("ReShade", StringComparison.OrdinalIgnoreCase));
                            detection = (reshade ? "已加载 ReShade，但未连接 Add-on。" : "当前进程未加载 ReShade。") + ReShadeDeployment.DescribeMissingDependencies(_target.ImagePath);
                        }
                        ipc = new(_target.ProcessId, _target.CreatedFileTime);
                    }
                    ReShadeSettings settings; ReShadeCommand command; ReShadeParameter parameter; float value; uint sequence;
                    lock (_gate) { settings = _settings; command = _command; parameter = _parameter; value = _value; sequence = _sequence; }
                    ReShadeCaptureTarget capture = default;
                    string? captureError = null;
                    if (settings.Enabled && _capture != null) {
                        try { capture = _capture.Read(); }
                        catch (Exception ex) when (ex is InvalidDataException or IOException or Win32Exception or InvalidOperationException) { captureError = ex.Message; }
                    }
                    var status = ipc.Exchange(settings, command, sequence, parameter, value, capture);
                    ulong now = (ulong)Environment.TickCount64;
                    bool alive = status.AddonHeartbeat > 0 && now >= status.AddonHeartbeat && now - status.AddonHeartbeat < 3000;
                    bool applied = alive && status.AppliedSequence == sequence && status.Status == ReShadeStatus.Applied;
                    string message = !alive ? "Add-on 心跳中断；游戏可能最小化或暂停渲染，恢复后自动重连。"
                        : command == ReShadeCommand.None ? "已连接 ReShade Add-on；开启后由 WPF 调整效果。"
                        : status.Status == ReShadeStatus.MissingEffects ? $"缺少效果或参数（掩码 0x{status.MissingMask:X}）；检查部署包及 ReShade.log。"
                        : status.Status == ReShadeStatus.MissingPreset ? "预设文件缺失，请重新复制部署包中的 SkyCamera/Presets。"
                        : applied ? !settings.Enabled ? "全部 ReShade 效果已关闭。"
                            : captureError != null ? "拍摄联动暂缓：" + captureError
                            : status.CaptureState == 0 ? "等待有效角色与拍摄状态；暂缓 ReShade。"
                            : !settings.ApplyToCapture && status.CaptureState >= 2 ? "取景期间已暂停 ReShade；退出取景后自动恢复。"
                            : status.CaptureError != 0 ? $"显示滤镜已应用；拍摄滤镜尚未就绪（状态 {status.CaptureError}），请等待准备完成后重试。"
                            : $"ReShade 已应用；拍摄滤镜{(settings.ApplyToCapture ? "开启" : "关闭")}。" : "已连接，等待游戏应用当前参数…";
                    bool suspended = settings.Enabled && !settings.ApplyToCapture && status.CaptureState >= 2;
                    Volatile.Write(ref _connection, new(alive, applied && settings.Enabled && (status.ActualEnabled != 0 || suspended), message, status.AppliedSequence));
                }
                catch (Exception ex) when (ex is FileNotFoundException or WaitHandleCannotBeOpenedException) {
                    Volatile.Write(ref _connection, new(false, false, detection));
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or Win32Exception or UnauthorizedAccessException or IOException or TimeoutException) {
                    ipc?.Dispose(); ipc = null;
                    Volatile.Write(ref _connection, new(false, false, "ReShade 未就绪：" + ex.Message));
                }
                await Task.Delay(100, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        finally { ipc?.Dispose(); _capture?.Dispose(); }
    }
    public ValueTask DisposeAsync() {
        lock (_gate) return new(_disposeTask ??= StopCoreAsync());
    }
    private async Task StopCoreAsync() {
        _stop.Cancel();
        try { await _loop.ConfigureAwait(false); } finally { _stop.Dispose(); }
    }
}

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace InfiniteEnergy.Camera;

// Local, bounded evidence for intermittent hangs. This observer never patches,
// resumes, disarms or terminates the game. Its lifetime belongs to the injection
// session, and it stops before that session disposes its memory reader.
internal sealed class CameraRuntimeDiagnostics : IAsyncDisposable
{
    internal const int MaxLogBytes = 4 * 1024 * 1024;
    private static readonly SemaphoreSlim DumpGate = new(1, 1);
    private readonly GameProcessIdentity _target;
    private readonly Func<object> _settings, _native;
    private readonly Action<object> _observer;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    internal string Folder { get; }

    internal CameraRuntimeDiagnostics(GameProcessIdentity target, Func<object> settings, Func<object> native, Action<object> observer = null)
    {
        _target = target; _settings = settings; _native = native; _observer = observer;
        Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SkySaki", "SkyCamera", "diagnostics", $"{DateTime.Now:yyyyMMdd-HHmmss}-{target.ProcessId}-{Guid.NewGuid():N}");
        _worker = Task.Run(ObserveAsync);
    }

    private async Task ObserveAsync()
    {
        try
        {
            using var process = Process.GetProcessById(_target.ProcessId);
            _target.Require(process);
            Directory.CreateDirectory(Folder);
            Append(new { Event = "started", Target = _target, Version = typeof(CameraRuntimeDiagnostics).Assembly.GetName().Version?.ToString() });
            var watch = Stopwatch.StartNew();
            var detector = new CameraHangDetector();
            while (!_stop.IsCancellationRequested)
            {
                try
                {
                    process.Refresh();
                    if (process.HasExited) { Append(new { Event = "game-exited" }); break; }
                    _target.Require(process);
                    bool responding = WindowResponding(process.MainWindowHandle);
                    object native;
                    try { native = _native(); }
                    catch (Exception ex) { native = new { ReadError = ex.Message }; }
                    Append(new { Event = "sample", Responding = responding, CpuMilliseconds = process.TotalProcessorTime.TotalMilliseconds,
                        PrivateBytes = process.PrivateMemorySize64, WorkingSet = process.WorkingSet64,
                        Settings = _settings(), Native = native });
                    if (detector.Observe(watch.ElapsedMilliseconds, responding))
                    {
                        // This is a sparse thread/module/stack dump, without the
                        // process heap or full video memory. It stays local.
                        Append(new { Event = "hang-dump-started" });
                        try
                        {
                            await DumpGate.WaitAsync(_stop.Token).ConfigureAwait(false);
                            try { WriteDump(_target, Path.Combine(Folder, "hang.dmp")); }
                            finally { DumpGate.Release(); }
                            Append(new { Event = "hang-dump-saved" });
                        }
                        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { break; }
                        catch (Exception ex) { Append(new { Event = "hang-dump-failed", Error = ex.Message }); }
                    }
                }
                catch (Exception ex)
                {
                    // Identity changes and inaccessible/exited processes stop
                    // this observer; it never follows another same-name game.
                    Append(new { Event = "observer-stopped", Error = ex.Message }); break;
                }
                await Task.Delay(1000, _stop.Token).ConfigureAwait(false);
            }
            Append(new { Event = "stopped" });
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch { /* Diagnostic I/O failure must never stop camera restoration. */ }
    }

    private void Append(object value)
    {
        try { _observer?.Invoke(value); } catch { /* An external log sink cannot interrupt this observer. */ }
        try
        {
            string line = JsonSerializer.Serialize(new { Time = DateTimeOffset.Now, Data = value });
            AppendBounded(Folder, line);
        }
        catch { /* Read-only diagnostics cannot become a camera failure. */ }
    }

    internal static void AppendBounded(string folder, string line)
    {
        string path = Path.Combine(folder, "session.jsonl");
        if (File.Exists(path) && new FileInfo(path).Length + Encoding.UTF8.GetByteCount(line) + 2 > MaxLogBytes)
            File.Move(path, Path.Combine(folder, "session.previous.jsonl"), true);
        File.AppendAllText(path, line + Environment.NewLine, new UTF8Encoding(false));
    }

    internal static bool WindowResponding(IntPtr window) => window == IntPtr.Zero
        || SendMessageTimeout(window, 0, UIntPtr.Zero, IntPtr.Zero, 0x22, 200, out _) != IntPtr.Zero;

    internal static void WriteDump(GameProcessIdentity target, string path)
    {
        if (target.ProcessId == Environment.ProcessId) throw new InvalidOperationException("只允许从外部进程采集诊断");
        using var process = Process.GetProcessById(target.ProcessId);
        target.Require(process);
        using var handle = OpenProcess(0x410, false, target.ProcessId);
        if (handle.IsInvalid) throw new Win32Exception(Marshal.GetLastWin32Error(), "无法读取未响应游戏的线程诊断");
        TargetProcessSelection.RequireHandle(handle.DangerousGetHandle(), target.CreatedFileTime);
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
        // MiniDumpWithThreadInfo | MiniDumpWithUnloadedModules |
        // MiniDumpIgnoreInaccessibleMemory; no full-memory/handle-data flags.
        if (!MiniDumpWriteDump(handle, (uint)target.ProcessId, file.SafeFileHandle, 0x21020,
                IntPtr.Zero, IntPtr.Zero, IntPtr.Zero))
            throw new Win32Exception(Marshal.GetLastWin32Error(), "保存线程诊断失败");
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        try { await _worker.ConfigureAwait(false); }
        finally { _stop.Dispose(); }
    }

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW", SetLastError = true)]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, UIntPtr wParam, IntPtr lParam, uint flags, uint timeout, out UIntPtr result);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("Dbghelp.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MiniDumpWriteDump(SafeProcessHandle process, uint pid, SafeFileHandle file, uint type,
        IntPtr exception, IntPtr streams, IntPtr callback);
}

internal sealed class CameraHangDetector
{
    private long? _since;
    private bool _captured;
    internal bool Observe(long milliseconds, bool responding)
    {
        if (responding) _since = null;
        else _since ??= milliseconds;
        if (_captured || !_since.HasValue || milliseconds - _since.Value < 10000) return false;
        _captured = true; return true;
    }
}

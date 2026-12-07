#nullable enable
using System.ComponentModel;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Sky.Camera.Imaging;

namespace WpfApp1;

// 每个账号一份；导航仅显示此对象，后台任务由主窗口关闭流程统一取消并等待。
public sealed class ImageRepairViewModel : INotifyPropertyChanged
{
    private static readonly SemaphoreSlim InferenceGate = new(1, 1);
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private bool _stopping;
    private readonly SemaphoreSlim _watchGate = new(1, 1);
    private CancellationTokenSource? _watchStop;
    private Task _watch = Task.CompletedTask, _pending = Task.CompletedTask;
    private bool _enabled, _busy;
    private double _strength = .65, _progress;
    private int _tileSize = 256, _overlap = 16;
    private string _status = "选择原生截图手动修复，或开启后自动修复新拍摄的截图。", _outputPath = "";
    private BitmapSource? _preview;
    public event PropertyChangedEventHandler? PropertyChanged;
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    public double Strength { get => _strength; set { if (!double.IsFinite(value) || value < 0 || value > 1) return; _strength = value; Changed(); } }
    public int TileSize { get => _tileSize; set { if (value is < 32 or > 1024) return; _tileSize = value; Changed(); } }
    public int Overlap { get => _overlap; set { if (value is < 12 or > 16) return; _overlap = value; Changed(); } }
    public IReadOnlyList<Int32Rect> UiRegions { get; set; } = Array.Empty<Int32Rect>();
    public bool Enabled { get => _enabled; private set { _enabled = value; Changed(); } }
    public bool Busy { get => _busy; private set { _busy = value; Changed(); } }
    public double Progress { get => _progress; private set { _progress = value; Changed(); } }
    public string Status { get => _status; private set { _status = value; Changed(); } }
    public string OutputPath { get => _outputPath; private set { _outputPath = value; Changed(); } }
    public BitmapSource? Preview { get => _preview; private set { _preview = value; Changed(); } }
    private CancellationTokenSource? _jobStop;

    public async Task RepairAsync(string path)
    {
        if (Busy || _stopping) return;
        Busy = true; Progress = 0;
        var options = new UpscaleOptions { Strength = Strength, TileSize = TileSize, Overlap = Overlap, UiRegions = UiRegions.ToArray() };
        _jobStop = CancellationTokenSource.CreateLinkedTokenSource(_watchStop?.Token ?? CancellationToken.None);
        var token = _jobStop.Token;
        var progress = new Progress<UpscaleProgress>(p => { Progress = p.Fraction * 100; Status = p.Message; });
        _pending = Run();
        try { await _pending; }
        finally { _jobStop.Dispose(); _jobStop = null; Busy = false; }

        async Task Run()
        {
            try {
                // 解码、ONNX、PNG 编码都在后台；Dispatcher 只接收冻结图像和少量状态。
                var result = await Task.Run(async () => {
                    await InferenceGate.WaitAsync(token).ConfigureAwait(false);
                    try {
                        token.ThrowIfCancellationRequested();
                        using var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        var decoder = BitmapDecoder.Create(input, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                        var source = decoder.Frames[0]; source.Freeze();
                        using var upscaler = new ImageUpscaler();
                        var repaired = upscaler.Upscale(source, options, progress, token);
                        string folder = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "AI修复");
                        Directory.CreateDirectory(folder);
                        string target = Path.Combine(folder, Path.GetFileNameWithoutExtension(path) + "-AI-" + Guid.NewGuid().ToString("N")[..8] + ".png");
                        string staging = target + ".tmp";
                        try {
                            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(repaired.Image));
                            using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None)) encoder.Save(output);
                            token.ThrowIfCancellationRequested(); File.Move(staging, target);
                        } finally { if (File.Exists(staging)) File.Delete(staging); }
                        return (repaired, target);
                    } finally { InferenceGate.Release(); }
                }, token);
                await _dispatcher.InvokeAsync(() => {
                    Preview = result.repaired.Image; OutputPath = result.target; Progress = 100;
                    Status = "已另存 4× PNG · " + result.repaired.Provider + (result.repaired.Notices.Count == 0 ? "" : "\n" + string.Join("\n", result.repaired.Notices));
                });
            }
            catch (OperationCanceledException) { Status = "已取消；原始截图保持不变。"; }
            catch (Exception ex) { Status = "修复失败：" + ex.Message; }
        }
    }

    public void Cancel() => _jobStop?.Cancel();
    internal void DisableAutomatic() { Enabled = false; _watchStop?.Cancel(); }
    public async Task SetEnabledAsync(bool enabled, string photoDirectory)
    {
        await _watchGate.WaitAsync();
        try {
        if (_stopping) return;
        if (!enabled) {
            Enabled = false; _watchStop?.Cancel(); await _watch;
            _watchStop?.Dispose(); _watchStop = null; return;
        }
        if (Enabled) return;
        if (_watchStop != null) { _watchStop.Cancel(); await _watch; _watchStop.Dispose(); _watchStop = null; }
        if (!File.Exists(ImageUpscaler.DefaultModelPath)) { Status = "缺少 Assets/Models/realesr-general-x4v3.onnx，无法启用。"; return; }
        if (!Directory.Exists(photoDirectory)) { Status = "照片目录不存在，请先在设置中保存该游戏的照片目录。"; return; }
        Enabled = true;
        _watchStop = new CancellationTokenSource();
        var token = _watchStop.Token;
        Status = "正在监听新截图；已有截图可使用“选择截图修复”。";
        _watch = Watch();
        async Task Watch()
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var stable = new Dictionary<string, (long Length, DateTime Time)>(StringComparer.OrdinalIgnoreCase);
            try {
                // 先建立基线，再监听新文件；不递归扫描 AI 输出子目录。
                foreach (var f in await Task.Run(() => Directory.GetFiles(photoDirectory), token)) seen.Add(f);
                while (!token.IsCancellationRequested) {
                    await Task.Delay(1000, token);
                    var files = await Task.Run(() => new DirectoryInfo(photoDirectory).GetFiles()
                        .Where(f => f.Extension.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".bmp").Select(f => (f.FullName, f.Length, f.LastWriteTimeUtc)).ToArray(), token);
                    foreach (var f in files) {
                        token.ThrowIfCancellationRequested();
                        if (seen.Contains(f.FullName) || f.Length == 0 || Busy) continue;
                        var stamp = (f.Length, f.LastWriteTimeUtc);
                        if (stable.TryGetValue(f.FullName, out var previous) && previous == stamp) {
                            seen.Add(f.FullName); stable.Remove(f.FullName);
                            await RepairAsync(f.FullName);
                        } else stable[f.FullName] = stamp;
                    }
                }
            } catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex) { Enabled = false; Status = "截图监听已停止：" + ex.Message; }
        }
        } finally { _watchGate.Release(); }
    }
    public async Task StopAsync()
    {
        _stopping = true;
        await _watchGate.WaitAsync();
        try {
        _watchStop?.Cancel(); _jobStop?.Cancel();
        await _watch;
        await _pending;
        _watchStop?.Dispose(); _watchStop = null;
        Preview = null; Enabled = false;
        } finally { _stopping = false; _watchGate.Release(); }
    }
}

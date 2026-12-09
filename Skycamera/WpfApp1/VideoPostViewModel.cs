#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using Sky.Camera.Video;
using InfiniteEnergy.Camera;

namespace WpfApp1;


/// <summary>离线视频任务与账号无关；切换页面不中断，关闭窗口时取消并等待。</summary>
public sealed class VideoPostViewModel : INotifyPropertyChanged
{
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
    private readonly Stopwatch _elapsed = new();
    private readonly DispatcherTimer _clock;
    private long _generation;
    private string _elapsedText = "已用时间 00:00:00";
    private CancellationTokenSource? _cancel;
    private Task _pending = Task.CompletedTask;
    private bool _busy, _stopping;
    private string _input = "", _output = "", _modelRoot = ModelManager.DefaultRoot, _workRoot = "";
    private string _ffmpeg = "ffmpeg.exe", _ffprobe = "ffprobe.exe";
    private string _status = "选择游戏录像目录中的原生录像；修复结果自动保存至同目录的“高清修复”文件夹。", _stage = "就绪", _notices = "";
    private double _progress;
    private int _factor = 2, _tile = 512;
    private string _backend = "插帧设备：尚未运行";
    private readonly List<VideoCommand> _commands = [];
    internal Func<string?> CurrentInstallation { get; set; } = () => null;
    internal CameraMediaPathStore MediaStore { get; set; } = new();
    public event PropertyChangedEventHandler? PropertyChanged;
    public string InputPath { get => _input; set { _input = value; Changed(); Changed(nameof(SelectedVideo)); } }
    public string SelectedVideo => string.IsNullOrEmpty(InputPath) ? "尚未选择录像" : Path.GetFileName(InputPath);
    public string OutputPath { get => _output; set { _output = value; Changed(); } }
    public string ModelRoot { get => _modelRoot; set { _modelRoot = value; Changed(); } }
    public string WorkRoot { get => _workRoot; set { _workRoot = value; Changed(); } }
    public string FfmpegPath { get => _ffmpeg; set { _ffmpeg = value; Changed(); } }
    public string FfprobePath { get => _ffprobe; set { _ffprobe = value; Changed(); } }
    public int InterpolationFactor { get => _factor; set { _factor = value; Changed(); Changed(nameof(ProcessingFormulaNote)); Changed(nameof(PerformanceHint)); } }
    public string PipelineDescription => "拆帧 → RIFE 插帧 → MP4 编码（提升视频流畅度）";
    public string ProcessingFormulaNote =>
        $"备注：输出分辨率 = 原视频分辨率，不放大或缩小。输出帧率 = 源平均帧率 × {_factor}；相邻真实帧之间生成 {_factor - 1} 帧，播放时长保持不变。\n" +
        $"例如：1920×1080 / 30 fps → 1920×1080 / {30 * _factor} fps。原音轨直接复制封装，不重新编码。";
    public int RifeTileSize { get => _tile; set { _tile = value; Changed(); Changed(nameof(PerformanceHint)); } }
    public string PerformanceHint => (RifeTileSize < 512 ? "当前小分块会增加调度与重复边缘计算；显存允许时优先选 512。" : "512 分块可减少推理调度开销。") +
        (InterpolationFactor > 2 ? $" 当前 {InterpolationFactor}× 每对帧需计算 {InterpolationFactor - 1} 张中间帧，耗时明显高于 2×。" : " 建议先使用 2× 插帧。");
    public string ExecutionBackend { get => _backend; private set { _backend = value; Changed(); } }
    public int[] FactorChoices { get; } = [2, 3, 4, 5, 6, 7, 8];
    public int[] TileChoices { get; } = [128, 256, 512];
    public bool Busy { get => _busy; private set { _busy = value; Changed(); Changed(nameof(CanEdit)); foreach (var command in _commands) command.Refresh(); } }
    public bool CanEdit => !Busy && !_stopping;
    public double Progress { get => _progress; private set { _progress = value; Changed(); } }
    public string Status { get => _status; private set { _status = value; Changed(); } }
    public string Stage { get => _stage; private set { _stage = value; Changed(); } }
    public string Notices { get => _notices; private set { _notices = value; Changed(); } }
    public string ElapsedText { get => _elapsedText; private set { _elapsedText = value; Changed(); } }
    internal bool ClockRunning => _clock.IsEnabled;
    public ICommand SelectInputCommand { get; }
    public ICommand SelectModelsCommand { get; }
    public ICommand SelectWorkCommand { get; }
    public ICommand SelectFfmpegCommand { get; }
    public ICommand SelectFfprobeCommand { get; }
    public ICommand StartCommand { get; }
    public ICommand CancelCommand { get; }
    public ICommand OpenOutputCommand { get; }

    public VideoPostViewModel()
    {
        _clock = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => UpdateTiming(), _dispatcher);
        _clock.Stop();
        SelectInputCommand = Command(() => {
            string preferred = VideoDirectory;
            var dialog = new OpenFileDialog { Filter = "视频|*.mp4;*.mkv;*.mov;*.avi;*.webm|所有文件|*.*", Title = "选择待修复录像",
                InitialDirectory = Directory.Exists(preferred) ? preferred : Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), CheckFileExists = true };
            if (dialog.ShowDialog() != true) return;
            InputPath = dialog.FileName; OutputPath = ""; Status = "已选择录像，点击开始处理；结果将自动保存至“高清修复”文件夹。";
        });
        SelectModelsCommand = Command(() => { var d = new OpenFolderDialog { Title = "选择包含 RIFE/rife49.onnx 的模型根目录" }; if (d.ShowDialog() == true) ModelRoot = d.FolderName; });
        SelectWorkCommand = Command(() => { var d = new OpenFolderDialog { Title = "选择空间充足的临时目录" }; if (d.ShowDialog() == true) WorkRoot = d.FolderName; });
        SelectFfmpegCommand = Command(() => ChooseTool(false)); SelectFfprobeCommand = Command(() => ChooseTool(true));
        StartCommand = Command(() => _ = StartAsync());
        CancelCommand = Command(Cancel, () => Busy);
        OpenOutputCommand = Command(() => {
            string? directory = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory)) Process.Start(new ProcessStartInfo("explorer.exe", directory) { UseShellExecute = true });
        }, () => !Busy && !string.IsNullOrEmpty(OutputPath) && Directory.Exists(Path.GetDirectoryName(OutputPath)));
    }
    private void ChooseTool(bool probe)
    {
        var d = new OpenFileDialog { Filter = "Windows 程序|*.exe", Title = probe ? "选择 ffprobe.exe" : "选择 ffmpeg.exe" };
        if (d.ShowDialog() != true) return;
        if (probe) FfprobePath = d.FileName;
        else { FfmpegPath = d.FileName; string adjacent = Path.Combine(Path.GetDirectoryName(d.FileName)!, "ffprobe.exe"); if (File.Exists(adjacent)) FfprobePath = adjacent; }
    }
    public string VideoDirectory
    {
        get
        {
            var store = MediaStore;
            string installation = CurrentInstallation() ?? store.LastInstallation;
            string saved = store.Load(installation).Videos;
            if (Directory.Exists(saved)) return saved;
            return string.IsNullOrWhiteSpace(installation) ? "" : CameraMediaPaths.Detect(installation).Videos;
        }
    }
    private VideoCommand Command(Action action, Func<bool>? can = null)
    {
        var command = new VideoCommand(() => {
            try { action(); }
            catch (Exception ex) { Stage = "操作失败"; Status = ex.Message; }
        }, can ?? (() => CanEdit)); _commands.Add(command); return command;
    }
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    public Task StartAsync()
    {
        if (!CanEdit) return Task.CompletedTask;
        Busy = true; Progress = 0; Notices = ""; _cancel = new();
        ExecutionBackend = "插帧设备：等待实际推理验证";
        _elapsed.Restart(); UpdateTiming(); _clock.Start();
        _pending = RunAsync(_cancel.Token, ++_generation); return _pending;
    }
    private void UpdateTiming()
    {
        ElapsedText = "已用时间 " + FormatElapsed(_elapsed.Elapsed);
    }
    private static string FormatElapsed(TimeSpan time) => $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
    private async Task RunAsync(CancellationToken token, long generation)
    {
        try
        {
            var options = new VideoOptions { ModelRoot = ModelRoot, WorkRoot = WorkRoot, FfmpegPath = FfmpegPath, FfprobePath = FfprobePath,
                InterpolationFactor = InterpolationFactor, RifeTileSize = RifeTileSize };
            options.Validate();
            if (!File.Exists(InputPath)) throw new FileNotFoundException("请先选择存在的视频文件。");
            // 每次开始按当前倍数生成新名称；不在文件选择/取消时创建目录，也不覆盖已有成片。
            string outputDirectory = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(InputPath))!, "高清修复");
            string stem = Path.GetFileNameWithoutExtension(InputPath) + "-RIFE" + InterpolationFactor + "x-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            OutputPath = Path.Combine(outputDirectory, stem + ".mp4");
            for (int suffix = 1; File.Exists(OutputPath); suffix++) OutputPath = Path.Combine(outputDirectory, stem + "-" + suffix + ".mp4");
            _ = FfmpegTools.Resolve(options.FfmpegPath); _ = FfmpegTools.Resolve(options.FfprobePath);
            string input = InputPath, output = OutputPath;
            var manager = new ModelManager(ModelRoot);
            var missing = await Task.Run(manager.MissingFiles, token);
            if (missing.Count > 0)
            {
                throw new FileNotFoundException("程序内置视频模型不完整：" + string.Join("、", missing) + "。请检查完整安装包或所选自备模型目录；无需单独下载依赖。");
            }
            token.ThrowIfCancellationRequested(); Progress = 0;
            var progress = new Progress<VideoProgress>(p => {
                if (!Busy || generation != _generation || token.IsCancellationRequested) return;
                Progress = p.Fraction * 100; Stage = p.Stage; Status = p.Message;
                if (!string.IsNullOrEmpty(p.Backend)) ExecutionBackend = "插帧设备：" + p.Backend;
                UpdateTiming();
            });
            void Notice(string text) => _dispatcher.BeginInvoke(() => {
                if (!Busy || generation != _generation) return;
                Notices += text + Environment.NewLine;
                if (Notices.Length > 14000) Notices = Notices[^14000..];
            });
            // UI 线程只负责状态；模型加载、推理、拆帧和编码均从线程池启动。
            var result = await Task.Run(() => new VideoPipeline().RunAsync(input, output, options, progress, Notice, token), token);
            await _dispatcher.InvokeAsync(() => {
                Progress = 100; Stage = "已完成";
                Status = $"已生成 {result.Width}×{result.Height} · {result.FrameRate:0.###} fps，已保存至“高清修复”文件夹。\n日志：{result.LogPath}";
            });
        }
        catch (OperationCanceledException) { Stage = "已取消"; Status = "处理已取消，临时帧与未完成输出已清理。"; }
        catch (Exception ex) { Stage = "处理失败"; Status = ex.Message; }
        finally {
            _clock.Stop(); _elapsed.Stop();
            ElapsedText = "已用时间 " + FormatElapsed(_elapsed.Elapsed);
            _generation++;
            _cancel?.Dispose(); _cancel = null; Busy = false;
        }
    }
    public void Cancel() => _cancel?.Cancel();
    public async Task StopAsync()
    {
        _stopping = true; Changed(nameof(CanEdit)); foreach (var command in _commands) command.Refresh();
        Cancel(); await _pending;
        _stopping = false; Changed(nameof(CanEdit)); foreach (var command in _commands) command.Refresh();
    }
    private sealed class VideoCommand(Action execute, Func<bool> canExecute) : ICommand
    {
        public event EventHandler? CanExecuteChanged;
        public bool CanExecute(object? parameter) => canExecute();
        public void Execute(object? parameter) { if (CanExecute(parameter)) execute(); }
        public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
    }
}

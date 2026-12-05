using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class StartupAnimationWindow : Window
{
    internal static readonly TimeSpan PlaybackDuration = TimeSpan.FromMilliseconds(2600);
    private readonly Stopwatch _clock = new();
    private readonly DispatcherTimer _completion = new(DispatcherPriority.Normal);
    private bool _finished;
    private bool _minimumElapsed, _checksFinished;
    private bool _scanFinished, _skipPresentation;
    private readonly TimeSpan _presentationDuration;
    private int _generation;
    private int[] _spokes = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly Func<CameraProcessEntry[]> _discover;
    private readonly Func<GameProcessIdentity,CancellationToken,IProgress<InterfaceCheckProgress>,CompatibilityReport> _check;
    private readonly List<CompatibilityReport> _reports = new();
    internal Task Pending { get; private set; } = Task.CompletedTask;
    internal bool CloseWhenReady { get; set; } = true;
    internal IReadOnlyList<int> Spokes => _spokes;
    internal IReadOnlyList<CompatibilityReport> Reports => _reports;
    internal bool ChecksFinished => _checksFinished;
    internal bool ScanFinished => _scanFinished;

    public StartupAnimationWindow() : this(CameraProcessCatalog.Enumerate, CameraCompatibilityChecker.Check, PlaybackDuration) { }
    internal StartupAnimationWindow(Func<CameraProcessEntry[]> discover,
        Func<GameProcessIdentity,CancellationToken,IProgress<InterfaceCheckProgress>,CompatibilityReport> check, TimeSpan duration)
    {
        InitializeComponent();
        _discover = discover; _check = check;
        _presentationDuration = duration > TimeSpan.Zero ? duration : TimeSpan.Zero;
        // Keep the splash within the working area, including small screens / high DPI.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width * 0.9);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height * 0.9);
        _completion.Interval = duration > TimeSpan.Zero ? duration : TimeSpan.FromMilliseconds(1);
        _completion.Tick += MinimumElapsed;
        ContentRendered += BeginPlayback;
        Closed += ReleasePlayback;
    }

    private void BeginPlayback(object sender, EventArgs e)
    {
        ContentRendered -= BeginPlayback;
        _clock.Start();
        // A separate timer also completes playback if rendering pauses while hidden.
        _completion.Start();
        Pending = RunChecksAsync();
        if (SystemParameters.ClientAreaAnimation)
            CompositionTarget.Rendering += RenderFrame;
        else
            Scene.Seek(2.1);
    }

    private void RenderFrame(object sender, EventArgs e) =>
        Scene.Seek(_clock.Elapsed.TotalSeconds);

    private void MinimumElapsed(object sender, EventArgs e)
    {
        _completion.Stop(); _minimumElapsed = true; TryComplete();
    }
    private void TryComplete()
    {
        if (_minimumElapsed && _checksFinished && _reports.All(r => r.Passed)) Complete();
    }
    private void Complete()
    {
        if (_finished || !CloseWhenReady) return;
        _finished = true;
        DialogResult = true;
    }

    private async Task RunChecksAsync()
    {
        int generation = ++_generation;
        using var presentationLifetime = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        Task presentation = Task.CompletedTask;
        _scanFinished = false;
        _checksFinished = false; _reports.Clear();
        FailurePanel.Visibility = Visibility.Collapsed;
        CheckStatusText.Text = "正在查找游戏进程…";
        CheckProgressText.Text = "只读检测，不启用注入";
        _spokes = []; Scene.SetProgress(_spokes);
        try
        {
            var entries = await Task.Run(_discover, _lifetime.Token);
            if (_finished || _lifetime.IsCancellationRequested) return;
            int count = CameraCompatibilityChecker.InterfaceCount;
            _spokes = new int[checked(entries.Length * count)];
            Scene.SetProgress(_spokes);
            var observed = new int[_spokes.Length];
            var names = new string[_spokes.Length];
            presentation = PresentProgressAsync(entries, count, observed, names, presentationLifetime.Token);
            if (entries.Length == 0)
            {
                CheckStatusText.Text = "未检测 · 未找到运行中的游戏";
                CheckProgressText.Text = "启动游戏后，选择进程并开启注入时将重新校验。";
            }
            for (int account = 0; account < entries.Length; account++)
            {
                var entry = entries[account]; int start = account * count; bool accountComplete = false;
                var progress = new Progress<InterfaceCheckProgress>(item =>
                {
                    if (_finished || generation != _generation || _checksFinished || accountComplete) return;
                    int index = start + Math.Clamp(item.Result == null ? item.Completed : item.Completed - 1, 0, count - 1);
                    observed[index] = item.Result == null ? 1 : item.Result.Passed ? 2 : 3;
                    names[index] = item.Name;
                });
                CompatibilityReport report;
                try
                {
                    report = entry.Identity == null ? new("未知", [new("process", "游戏进程与模块", false, entry.Failure)])
                        : await Task.Run(() => _check(entry.Identity, _lifetime.Token, progress), _lifetime.Token);
                }
                catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { throw; }
                catch (Exception ex) { report = new("未知", [new("process", "游戏进程与模块", false, ex.Message)]); }
                accountComplete = true;
                if (_finished || _lifetime.IsCancellationRequested) return;
                _reports.Add(report);
                for (int i = 0; i < count; i++)
                {
                    observed[start+i] = i < report.Interfaces.Length ? report.Interfaces[i].Passed ? 2 : 3 : 4;
                    names[start+i] = i < report.Interfaces.Length ? report.Interfaces[i].Name : "未执行的接口";
                }
                SkyCameraDebug.Record("app.startup-compatibility", new { entry.ProcessId, Report = report });
            }
            _scanFinished = true;
            await presentation;
            if (_finished || _lifetime.IsCancellationRequested) return;
            _checksFinished = true;
            if (_reports.Any(r => !r.Passed))
            {
                CheckStatusText.Text = "检测完成 · 存在未通过的关键接口";
                CheckProgressText.Text = "可重新检测，或进入程序后选择进程；接口通过前不会启用注入。";
                FailureText.Text = string.Join(Environment.NewLine + Environment.NewLine,
                    _reports.Select((report,index) => (report, index)).Where(item => !item.report.Passed)
                        .Select(item => $"PID {entries[item.index].ProcessId} · 游戏版本（仅参考）：{item.report.VersionHint}" + Environment.NewLine
                            + string.Join(Environment.NewLine, item.report.Interfaces.Where(i => !i.Passed).Select(i => i.Name + "：" + i.Reason))));
                FailurePanel.Visibility = Visibility.Visible;
                Height = Math.Min(660, SystemParameters.WorkArea.Height * .9);
            }
            else if (_reports.Count > 0)
            {
                CheckStatusText.Text = "已适配 · 关键接口检测通过";
                CheckProgressText.Text = $"{_spokes.Length} / {_spokes.Length} · {_reports.Count} 个游戏进程，未启用注入";
            }
            TryComplete();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested) { }
        catch (Exception ex)
        {
            _scanFinished = true;
            _checksFinished = true;
            _reports.Add(new("未知", [new("discovery", "游戏进程发现", false, ex.Message)]));
            CheckStatusText.Text = "接口检测未完成"; FailureText.Text = "游戏进程发现：" + ex.Message;
            FailurePanel.Visibility = Visibility.Visible; Height = Math.Min(660, SystemParameters.WorkArea.Height * .9);
        }
        finally
        {
            presentationLifetime.Cancel();
            try { await presentation; }
            catch (OperationCanceledException) when (presentationLifetime.IsCancellationRequested) { }
        }
    }

    // Scan at full speed, then reveal only observed results at a readable pace.
    // Slow checks hold the active spoke; elapsed animation time never grants a pass.
    private async Task PresentProgressAsync(CameraProcessEntry[] entries, int count, int[] observed,
        string[] names, CancellationToken token)
    {
        if (observed.Length == 0) return;
        double milliseconds = _presentationDuration.TotalMilliseconds;
        await PresentationDelayAsync(milliseconds * .10, token);
        double step = milliseconds * .80 / observed.Length;
        for (int i = 0; i < observed.Length; i++)
        {
            while (observed[i] == 0) await Task.Delay(16, token);
            token.ThrowIfCancellationRequested();
            int pid = entries[i / count].ProcessId;
            if (observed[i] != 4)
            {
                _spokes[i] = 1; Scene.SetProgress(_spokes);
                CheckStatusText.Text = $"PID {pid} · 校验{names[i]}";
                CheckProgressText.Text = $"{i} / {_spokes.Length} · 绿色通过，红色失败";
                await PresentationDelayAsync(step * .65, token);
                while (observed[i] == 1) await Task.Delay(16, token);
            }
            token.ThrowIfCancellationRequested();
            _spokes[i] = observed[i]; Scene.SetProgress(_spokes);
            string result = observed[i] switch { 2 => "通过", 3 => "失败", _ => "未检测" };
            CheckStatusText.Text = $"PID {pid} · {names[i]} · {result}";
            CheckProgressText.Text = $"{i + 1} / {_spokes.Length} · 绿色通过，红色失败";
            await PresentationDelayAsync(step * .35, token);
        }
        await PresentationDelayAsync(milliseconds * .10, token);
    }
    private Task PresentationDelayAsync(double milliseconds, CancellationToken token) =>
        _skipPresentation || milliseconds < 1 ? Task.CompletedTask : Task.Delay(TimeSpan.FromMilliseconds(milliseconds), token);
    private void RetryClicked(object sender, RoutedEventArgs e) { if (_checksFinished) Pending = RunChecksAsync(); }
    private void ContinueClicked(object sender, RoutedEventArgs e) { if (_checksFinished) Complete(); }
    private void CloseClicked(object sender, RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        _skipPresentation = true;
        _minimumElapsed = true; _completion.Stop(); TryComplete();
    }

    private void ReleasePlayback(object sender, EventArgs e)
    {
        _finished = true;
        _generation++; _lifetime.Cancel();
        _ = Pending.ContinueWith(_ => _lifetime.Dispose(), TaskScheduler.Default);
        _completion.Stop();
        _completion.Tick -= MinimumElapsed;
        _clock.Stop();
        CompositionTarget.Rendering -= RenderFrame;
        ContentRendered -= BeginPlayback;
        Closed -= ReleasePlayback;
    }
}

/// <summary>A short, entirely vector-drawn ident; no video decoder or game resources.</summary>
internal sealed class StartupAnimationVisual : FrameworkElement
{
    private static readonly SolidColorBrush White = Brush("#ECF5F4");
    private static readonly SolidColorBrush Mint = Brush("#B5F3D5");
    private static readonly SolidColorBrush Blue = Brush("#83BBD2");
    private static readonly SolidColorBrush Muted = Brush("#90A7B4");
    private static readonly SolidColorBrush Failure = Brush("#FFB7B7");
    private static readonly SolidColorBrush PendingBrush = Brush("#526775");
    private static readonly Pen GridPen = Line("#20313F", 0.65);
    private static readonly Pen OrbitPen = Line("#547E88", 0.9);
    private static readonly Pen EdgePen = Line("#B5F3D5", 1.2);
    private static readonly Pen SoftPen = Line("#537D80", 0.85);
    private static readonly Pen TickPen = Line("#70969E", 0.8);
    private static readonly (int A, int B)[] CubeEdges =
    [ (0,1), (1,2), (2,3), (3,0), (4,5), (5,6), (6,7), (7,4), (0,4), (1,5), (2,6), (3,7) ];
    private readonly Dictionary<string, FormattedText> _labels = new();
    private double _seconds;
    private int[] _progress = [];
    internal void SetProgress(IEnumerable<int> states) { _progress = states.ToArray(); InvalidateVisual(); }

    internal void Seek(double seconds)
    {
        _seconds = Math.Max(0, seconds);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double t = Math.Min(_seconds, 2.6);
        double appear = Smooth(t / 0.38);
        double settle = Smooth((t - 1.35) / 0.8);
        dc.PushOpacity(appear);

        Text(dc, "S K Y C A M E R A", 11, Muted, 34, 26);
        Text(dc, "G E O M E T R Y   /   S P A C E", 9, Muted, 726, 27, right: true);
        // Perspective plane: a spatial reference, receding behind the subject.
        dc.PushOpacity(0.65 * (1 - settle * 0.65));
        for (int i = -5; i <= 5; i++)
            dc.DrawLine(GridPen, new Point(380 + i * 18, 184), new Point(380 + i * 85, 294));
        for (int i = 1; i <= 6; i++)
        {
            double y = 184 + Math.Pow(i / 6.0, 1.8) * 110;
            double spread = (y - 184) * 3.9;
            dc.DrawLine(GridPen, new Point(380 - spread, y), new Point(380 + spread, y));
        }
        dc.Pop();

        double expansion = Smooth(t / 0.65);
        double angle = 0.55 + t * 0.85 - settle * 0.22;
        double radius = (1 - settle) * 76 + settle * 48;
        Point Project(double x, double y, double z)
        {
            double rx = x * Math.Cos(angle) + z * Math.Sin(angle);
            double rz = -x * Math.Sin(angle) + z * Math.Cos(angle);
            double tilt = -0.38 + settle * 0.1;
            double ry = y * Math.Cos(tilt) - rz * Math.Sin(tilt);
            double depth = y * Math.Sin(tilt) + rz * Math.Cos(tilt);
            double perspective = 420 / (420 + depth);
            return new Point(380 + rx * perspective * expansion, 174 + ry * perspective * expansion);
        }

        // Two intersecting orbital planes and their moving time particles.
        dc.PushOpacity(0.78 - settle * 0.4);
        for (int plane = 0; plane < 2; plane++)
        {
            Point Orbit(double a) => plane == 0
                ? Project(132 * Math.Cos(a), 0, 132 * Math.Sin(a))
                : Project(108 * Math.Cos(a), 108 * Math.Sin(a), 30 * Math.Sin(a));
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                path.BeginFigure(Orbit(0), false, true);
                for (int i = 1; i <= 96; i++) path.LineTo(Orbit(i * Math.Tau / 96), true, false);
            }
            geometry.Freeze();
            dc.DrawGeometry(null, OrbitPen, geometry);
            Point particle = Orbit(t * (plane == 0 ? 1.8 : -1.2) + plane * 1.4);
            dc.DrawEllipse(plane == 0 ? Mint : Blue, null, particle, 3, 3);
        }
        dc.Pop();

        // The wire volume folds into a flat hexagonal lens / aperture.
        var vertices = new Point[8];
        double[,] cube = { { -1,-1,-1 }, { 1,-1,-1 }, { 1,1,-1 }, { -1,1,-1 },
                           { -1,-1,1 }, { 1,-1,1 }, { 1,1,1 }, { -1,1,1 } };
        for (int i = 0; i < 8; i++)
            vertices[i] = Project(cube[i,0] * radius, cube[i,1] * radius, cube[i,2] * radius);
        dc.PushOpacity(1 - settle);
        foreach (var edge in CubeEdges) dc.DrawLine(EdgePen, vertices[edge.A], vertices[edge.B]);
        foreach (Point vertex in vertices) dc.DrawEllipse(Mint, null, vertex, 2, 2);
        dc.Pop();
        dc.PushOpacity(settle);
        dc.DrawEllipse(null, SoftPen, new Point(380, 174), 65, 65);
        for (int i = 0; i < 6; i++)
        {
            double a = i * Math.Tau / 6 - Math.PI / 2 + (1 - settle) * 0.4;
            Point outer = Polar(a, 54);
            Point next = Polar(a + Math.Tau / 6, 54);
            Point inner = Polar(a + 0.52, 23);
            dc.DrawLine(EdgePen, outer, next);
            dc.DrawLine(SoftPen, outer, inner);
            dc.DrawLine(EdgePen, inner, Polar(a + Math.Tau / 6 + 0.52, 23));
        }
        dc.Pop();

        dc.DrawEllipse(White, null, new Point(380, 174), 2, 2);
        dc.PushOpacity(Smooth((t - 0.45) / 0.7));
        Text(dc, "S K Y · C", 32, White, 380, 304, center: true);
        Text(dc, "几 何    ·    运 动    ·    空 间    ·    时 间", 11, Muted, 380, 354, center: true);
        dc.Pop();

        // Each spoke is a real critical interface. Time never marks one passed.
        for (int i = 0; i < _progress.Length; i++)
        {
            double a = -Math.PI / 2 + i * Math.Tau / _progress.Length;
            Brush color = _progress[i] switch { 1 => Blue, 2 => Mint, 3 => Failure, _ => PendingBrush };
            var pen = new Pen(color, _progress[i] is 1 or 2 or 3 ? 4 : 2);
            if (_progress[i] == 1)
            {
                dc.PushOpacity(.20 + .14 * Math.Sin(_seconds * 9));
                dc.DrawLine(new Pen(Blue, 12), Polar(a, 103), Polar(a, 119));
                dc.Pop();
                dc.DrawEllipse(Blue, null, Polar(a, 124), 2.5, 2.5);
            }
            dc.DrawLine(pen, Polar(a, 105), Polar(a, 117));
        }
        dc.Pop();
    }

    private static Point Polar(double angle, double radius) =>
        new(380 + Math.Cos(angle) * radius, 174 + Math.Sin(angle) * radius);

    private void Text(DrawingContext dc, string value, double size, Brush brush, double x, double y,
        bool center = false, bool right = false)
    {
        if (!_labels.TryGetValue(value, out var text))
        {
            text = new FormattedText(value, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Microsoft YaHei UI"), size, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            _labels[value] = text;
        }
        dc.DrawText(text, new Point(x - (center ? text.Width / 2 : right ? text.Width : 0), y));
    }

    private static double Smooth(double value)
    {
        double p = Math.Clamp(value, 0, 1);
        return p * p * (3 - 2 * p);
    }

    private static SolidColorBrush Brush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static Pen Line(string hex, double width)
    {
        var pen = new Pen(Brush(hex), width);
        pen.Freeze();
        return pen;
    }
}

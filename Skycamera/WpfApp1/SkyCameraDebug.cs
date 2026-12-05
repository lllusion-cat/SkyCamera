using System.Diagnostics;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using InfiniteEnergy.Camera;
using InfiniteEnergy;

namespace WpfApp1;

internal static class SkyCameraDebug
{
    private static CameraDebugLog _log;
    private static readonly ConcurrentDictionary<(int, long), GameProcessIdentity> Targets = new();
    private static readonly CancellationTokenSource Stop = new();
    private static Task _health = Task.CompletedTask;
    private static System.Windows.Threading.DispatcherTimer _pulse;
    private static long _lastPulse;
    private static string _preferencePath;
    private static string _root;
    private static string PreferencePath => _preferencePath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SkySaki", "SkyCamera", "debug.json");
    internal static string Root => _root ?? Path.Combine(SkyCamera.Update.InstallationPaths.WritableRoot(AppContext.BaseDirectory), "SkyCameraLog");
    internal static string Folder => _log?.Folder ?? Root;
    internal static bool Enabled => _log?.Enabled == true;
    internal static string Error => _log?.LastError ?? "";
    internal static void Record(string name, object data = null) => _log?.Record(name, data);
    internal static void Changed(string key, string name, object data) => _log?.Changed(key, name, data);
    internal static void Exception(string name, Exception error, object context = null) => Record(name, new { Context = context, Error = error.ToString() });

    internal static void Initialize(string root = null, string preferencePath = null)
    {
        if (_log != null) return;
        _root = root; _preferencePath = preferencePath;
        _log = new CameraDebugLog(Root);
        _lastPulse = Environment.TickCount64;
        _pulse = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _pulse.Tick += (_, _) => Interlocked.Exchange(ref _lastPulse, Environment.TickCount64);
        _pulse.Start();
        _health = Task.Run(ObserveHealthAsync);
        Record("app.starting", new { Version = AppInformation.Version, PID = Environment.ProcessId });
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Record("exception.unhandled", new { Error = e.ExceptionObject.ToString(), e.IsTerminating });
            // Best effort only; a failing logger must not delay process termination.
            _log.DisableAsync().Wait(TimeSpan.FromSeconds(2));
        };
        TaskScheduler.UnobservedTaskException += (_, e) => Exception("exception.unobserved-task", e.Exception);
        EventManager.RegisterClassHandler(typeof(UIElement), ButtonBase.ClickEvent, new RoutedEventHandler(Click), true);
        EventManager.RegisterClassHandler(typeof(UIElement), ToggleButton.CheckedEvent, new RoutedEventHandler(Toggle), true);
        EventManager.RegisterClassHandler(typeof(UIElement), ToggleButton.UncheckedEvent, new RoutedEventHandler(Toggle), true);
        EventManager.RegisterClassHandler(typeof(UIElement), RangeBase.ValueChangedEvent,
            new RoutedPropertyChangedEventHandler<double>(Range), true);
        EventManager.RegisterClassHandler(typeof(UIElement), Selector.SelectionChangedEvent,
            new SelectionChangedEventHandler(Selection), true);
        try
        {
            if (File.Exists(PreferencePath) && JsonSerializer.Deserialize<Preference>(File.ReadAllText(PreferencePath))?.Enabled == true)
                Enable();
        }
        catch (Exception ex) { Exception("debug.preference-read-failed", ex); }
    }
    private sealed class Preference { public bool Enabled { get; set; } }
    internal static bool Enable() => _log != null && _log.Enable(EnvironmentInfo());
    internal static Task DisableAsync() => _log?.DisableAsync() ?? Task.CompletedTask;
    internal static void Watch(GameProcessIdentity target)
    { if (target != null && _log != null) Targets[(target.ProcessId, target.CreatedFileTime)] = target; }
    internal static async Task ShutdownAsync()
    {
        _pulse?.Stop(); Stop.Cancel();
        await _health.ConfigureAwait(false);
        await DisableAsync().ConfigureAwait(false);
    }
    private static async Task ObserveHealthAsync()
    {
        try
        {
            using var app = Process.GetCurrentProcess();
            while (!Stop.IsCancellationRequested)
            {
                if (Enabled)
                {
                    try
                    {
                        app.Refresh();
                        Record("app.health", new { CpuMilliseconds = app.TotalProcessorTime.TotalMilliseconds,
                            app.WorkingSet64, app.PrivateMemorySize64, ManagedBytes = GC.GetTotalMemory(false),
                            UiPulseAgeMs = Environment.TickCount64 - Interlocked.Read(ref _lastPulse) });
                    }
                    catch (Exception ex) { Exception("app.health-failed", ex); }
                    foreach (var pair in Targets)
                    {
                        var target = pair.Value;
                        try
                        {
                            using var game = Process.GetProcessById(target.ProcessId);
                            // Never follow a recycled PID or a different executable.
                            target.Require(game);
                            Record("game.health", new { Target = target, Responding = CameraRuntimeDiagnostics.WindowResponding(game.MainWindowHandle),
                                CpuMilliseconds = game.TotalProcessorTime.TotalMilliseconds, game.WorkingSet64, game.PrivateMemorySize64, game.Threads.Count });
                        }
                        catch (Exception ex)
                        {
                            Exception("game.exited-or-unavailable", ex, target);
                            Targets.TryRemove(pair.Key, out _);
                        }
                    }
                }
                await Task.Delay(1000, Stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (Stop.IsCancellationRequested) { }
    }
    internal static void SavePreference(bool enabled)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath));
        string temporary = PreferencePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temporary, JsonSerializer.Serialize(new Preference { Enabled = enabled })); File.Move(temporary, PreferencePath, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    private static object EnvironmentInfo()
    {
        string admin;
        try { using var identity = WindowsIdentity.GetCurrent(); admin = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator).ToString(); }
        catch (Exception ex) { admin = ex.Message; }
        return new { Version = AppInformation.Version, OS = RuntimeInformation.OSDescription,
            Runtime = RuntimeInformation.FrameworkDescription, Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            CPUCount = Environment.ProcessorCount, PID = Environment.ProcessId, Executable = Environment.ProcessPath,
            BaseDirectory = AppContext.BaseDirectory, Administrator = admin, Culture = System.Globalization.CultureInfo.CurrentCulture.Name,
            ScreenWidth = SystemParameters.PrimaryScreenWidth, ScreenHeight = SystemParameters.PrimaryScreenHeight,
            RenderingTier = RenderCapability.Tier >> 16, Theme = ThemeSettings.Current.ToString(),
            AvailableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, GraphicsAdapters = ReadGraphicsAdapters(),
            NativeMonitorPresent = File.Exists(Path.Combine(AppContext.BaseDirectory, "SkyCamera.Monitor.dll")) };
    }
    private static object ReadGraphicsAdapters()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (key == null) return null;
            var adapters = new List<object>();
            foreach (var name in key.GetSubKeyNames().Where(n => n.Length == 4 && n.All(char.IsDigit)))
            {
                using var adapter = key.OpenSubKey(name);
                if (adapter?.GetValue("DriverDesc") is string description)
                    adapters.Add(new { Description = description, DriverVersion = adapter.GetValue("DriverVersion"), Provider = adapter.GetValue("ProviderName") });
            }
            return adapters;
        }
        catch (Exception ex) { return new { ReadError = ex.Message }; }
    }
    // Handle each routed event once at its source, including popup controls.
    // Names and numeric choices are enough; do not collect text entry or keystrokes.
    private static bool Source(object sender, RoutedEventArgs e) => ReferenceEquals(sender, e.Source);
    private static object Control(object sender)
    {
        var element = sender as FrameworkElement;
        string label = sender is ContentControl { Content: string text } ? text : AutomationProperties.GetName((DependencyObject)sender);
        return new { Type = sender.GetType().Name, Name = element?.Name, Label = label };
    }
    private static void Click(object sender, RoutedEventArgs e) { if (Source(sender, e)) Record("ui.click", Control(sender)); }
    private static void Toggle(object sender, RoutedEventArgs e)
    { if (Source(sender, e)) Record("ui.toggle", new { Control = Control(sender), Checked = (sender as ToggleButton)?.IsChecked }); }
    private static void Range(object sender, RoutedPropertyChangedEventArgs<double> e)
    { if (Source(sender, e) && sender is RangeBase range && (range.IsKeyboardFocusWithin || range.IsMouseCaptureWithin))
        Record("ui.range", new { Control = Control(sender), e.OldValue, e.NewValue }); }
    private static void Selection(object sender, SelectionChangedEventArgs e)
    { if (Source(sender, e) && sender is Selector selector) Record("ui.selection", new { Control = Control(sender), selector.SelectedIndex }); }
}

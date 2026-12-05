using System.IO;
using System.Windows;
using SkyCamera.Update;
namespace WpfApp1;
public partial class App : Application
{
    internal bool TestMode { get; init; }
    private HostUpdateSession _updateSession;
    private System.Windows.Threading.DispatcherTimer _updateTimer;
    protected override void OnStartup(StartupEventArgs e)
    {
        if (!TestMode && e.Args.Length == 3 && e.Args[0] == "--update-health")
        {
            // This branch never initializes logging, preferences, compatibility scanning or injection.
            try
            {
                string root = Path.GetFullPath(e.Args[1]);
                if (!Guid.TryParseExact(e.Args[2], "N", out _)) throw new InvalidDataException("更新事务标识无效");
                var journal = UpdateJson.Read<UpdateJournal>(SafePath.Under(root, ".updates/" + e.Args[2] + "/journal.json"));
                string expected = SafePath.Under(root, "releases/" + journal.CandidateRelease);
                if (journal.TransactionId != e.Args[2] || journal.Stage != "Checking" || !Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar).Equals(expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("更新健康检查路径不匹配");
                base.OnStartup(e);
                var preview = new MainWindow(preview: true);
                preview.ApplyTemplate();
                UpdateJson.WriteAtomic(SafePath.Under(root, ".updates/" + e.Args[2] + "/health.json"), e.Args[2]);
                Shutdown(0);
            }
            catch { Shutdown(1); }
            return;
        }
        if (!TestMode)
        {
            try
            {
                string root = e.Args.Length == 2 && e.Args[0] == "--installation-root" ? e.Args[1] : null;
                string parent = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))?.Parent?.FullName;
                if (root == null && parent != null && File.Exists(Path.Combine(parent, "active.json"))) root = parent;
                if (root != null) _updateSession = HostUpdateSession.Register(root, Environment.ProcessPath);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "SkyCamera 启动失败"); Shutdown(1); return; }
        }
        if (!TestMode)
        {
            SkyCameraDebug.Initialize();
            DispatcherUnhandledException += (_, args) => SkyCameraDebug.Exception("exception.dispatcher", args.Exception);
        }
        if (!TestMode)
            ThemeSettings.Initialize(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SkySaki", "SkyCamera", "appearance.json"));
        base.OnStartup(e);
        if (!TestMode)
        {
            // The opening checks are read-only. No controller or injection is
            // created before this launch's disclaimer is accepted.
            // Closing the temporary startup window must not shut down an accepted launch.
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            bool animationCompleted = new StartupAnimationWindow().ShowDialog() == true;
            SkyCameraDebug.Record("app.startup-animation", new { Completed = animationCompleted });
            if (!animationCompleted)
            {
                Shutdown();
                return;
            }
            bool accepted = new DisclaimerWindow().ShowDialog() == true;
            SkyCameraDebug.Record("app.disclaimer", new { Accepted = accepted });
            if (!accepted)
            {
                Shutdown();
                return;
            }
            MainWindow = new MainWindow();
            if (_updateSession != null)
            {
                ((MainWindow)MainWindow).ConfirmUpdateRelease = _updateSession.ConfirmReleased;
                _updateTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
                _updateTimer.Tick += (_, _) =>
                {
                    try { if (_updateSession.IsShutdownRequested()) MainWindow.Close(); }
                    catch (Exception ex) { SkyCameraDebug.Exception("update.shutdown-request-failed", ex); }
                };
                _updateTimer.Start();
            }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
            CameraUpdateInfo.Show(MainWindow, onlyIfNew: true);
            ((MainWindow)MainWindow).ShowStartupGuide();
            SkyCameraDebug.Record("app.ready");
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        _updateTimer?.Stop();
        _updateSession?.Dispose();
        if (!TestMode)
        {
            SkyCameraDebug.Record("app.exit", new { e.ApplicationExitCode });
            SkyCameraDebug.ShutdownAsync().GetAwaiter().GetResult();
        }
        base.OnExit(e);
    }
}

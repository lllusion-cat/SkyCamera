#nullable enable
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
namespace WpfApp1;
public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly CameraPage _camera = new();
    private readonly DisplayPage _display;
    private readonly CameraActionPage _actions;
    private readonly CameraFilterPage _filters;
    private readonly CameraMotionPage _motion;
    private readonly CameraMonitorPage _monitor;
    private readonly CameraSettingsPage _settings;
    internal Wpf.Ui.Controls.NavigationViewItem SettingsItem { get; }
    // Internal fixture access keeps restoration regression coverage while the
    // production entry remains blocked. There is no user preference to bypass it.
    internal bool AllowExperimentalMonitor { get; set; }
    private readonly DispatcherTimer _experimentalTimer=new(){Interval=TimeSpan.FromSeconds(2.5)};
    private readonly DispatcherTimer _toastTimer = new() { Interval = TimeSpan.FromSeconds(2.5) };
    private uint? _middleTimestamp;
    private Point _middlePosition;
    private GameProcessIdentity? _gestureTarget, _toastTarget;
    private readonly Dictionary<Type, FrameworkElement> _pages;
    private bool _closed, _closing, _updating, _refreshing;
    internal Func<CameraProcessEntry[]> EnumerateProcesses = CameraProcessCatalog.Enumerate;
    public MainWindow() : this(false) { }
    internal MainWindow(bool preview, CameraMediaPathStore? mediaStore = null, CameraHotkeyStore? hotkeyStore = null,CameraRouteExportSettings? routeExportStore=null)
    {
        InitializeComponent();
        Title = "SkyCamera " + AppInformation.Version + " · 相机增强";
        AppTitleBar.Title = "SkyCamera " + AppInformation.Version;
        if (!preview) _camera.ConfigureUserStore(new());
        if(routeExportStore!=null)_camera.RouteExportSettings=routeExportStore;
        _settings = new CameraSettingsPage(_camera, mediaStore);
        _settings.ShowGuide = () => ShowStartupGuide(false);
        ThemeSettings.Attach(this, _settings.ThemeSelector);
        _display = new DisplayPage(_camera);
        _actions = new CameraActionPage(_camera);
        _filters = new CameraFilterPage(_camera);
        _motion = new CameraMotionPage(_camera);
        if (mediaStore != null) _motion.VideoPanel.ViewModel.MediaStore = mediaStore;
        _monitor = new CameraMonitorPage(_camera);
        InitializeHotkeys(hotkeyStore,preview);
        _pages = new() { [typeof(CameraPage)] = _camera, [typeof(DisplayPage)] = _display, [typeof(CameraFilterPage)] = _filters, [typeof(CameraMotionPage)] = _motion, [typeof(CameraMonitorPage)] = _monitor };
        _pages[typeof(CameraSettingsPage)] = _settings;
        _pages[typeof(CameraActionPage)] = _actions;
        Navigation.SetServiceProvider(new Provider(_pages));
        Navigation.Navigating+=(_,e)=>{
            if(!AllowExperimentalMonitor&&(e.Page is CameraMonitorPage||e.Page is Type type&&type==typeof(CameraMonitorPage))){
                e.Cancel=true;ShowExperimentalDisabled();
            }
        };
        Add("相机增强", typeof(CameraPage), Wpf.Ui.Controls.SymbolRegular.Camera24);
        Add("画面表现", typeof(DisplayPage), Wpf.Ui.Controls.SymbolRegular.Desktop24);
        Add("相机滤镜", typeof(CameraFilterPage), Wpf.Ui.Controls.SymbolRegular.Color24);
        Add("运镜系统", typeof(CameraMotionPage), Wpf.Ui.Controls.SymbolRegular.Video24);
        Add("动作优化", typeof(CameraActionPage), Wpf.Ui.Controls.SymbolRegular.Person24);
        Add("机位监视窗口", typeof(CameraMonitorPage), Wpf.Ui.Controls.SymbolRegular.Desktop24);
        var monitorItem=(Wpf.Ui.Controls.NavigationViewItem)Navigation.MenuItems[Navigation.MenuItems.Count-1]!;
        monitorItem.PreviewMouseDown+=(_,e)=>{if(!AllowExperimentalMonitor&&e.ChangedButton==MouseButton.Left){e.Handled=true;ShowExperimentalDisabled();}};
        monitorItem.PreviewKeyDown+=(_,e)=>{if(!AllowExperimentalMonitor&&e.Key is Key.Enter or Key.Space){e.Handled=true;ShowExperimentalDisabled();}};
        SettingsItem = new Wpf.Ui.Controls.NavigationViewItem { Content = "设置", TargetPageType = typeof(CameraSettingsPage),
            ToolTip = "设置", Icon = new Wpf.Ui.Controls.SymbolIcon(Wpf.Ui.Controls.SymbolRegular.Settings24),
            NavigationCacheMode = Wpf.Ui.Controls.NavigationCacheMode.Disabled };
        SettingsItem.PreviewMouseDown += SettingsMouseDown;
        Navigation.FooterMenuItems.Add(SettingsItem);
        _toastTimer.Tick += (_, _) => HideDroneToast();
        _experimentalTimer.Tick+=(_,_)=>{_experimentalTimer.Stop();ExperimentalToast.Visibility=Visibility.Collapsed;};
        _camera.HiddenDroneEnabled += target => { if (!_closing && _camera.CurrentTarget == target) ShowDroneToast(); };
        _camera.StateChanged += () => {
            RefreshGuide();
            if (_gestureTarget != _camera.CurrentTarget) _middleTimestamp = null;
            if (_toastTarget != _camera.CurrentTarget || !_camera.InjectionActive) HideDroneToast();
        };
        Loaded += async (_, _) =>
        {
            Navigation.Navigate(typeof(CameraPage));
            if (!preview) await RefreshAsync();
        };
        Closing += OnClosing;
        Closed += (_, _) => { _closed = true; _toastTimer.Stop(); _experimentalTimer.Stop(); };
    }
    private void SettingsMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) { _middleTimestamp = null; return; }
        e.Handled = true;
        SettingsGesture(e.ChangedButton, unchecked((uint)e.Timestamp), e.GetPosition(SettingsItem));
    }
    internal void SettingsGesture(MouseButton button, uint timestamp, Point position)
    {
        if (button != MouseButton.Middle) { _middleTimestamp = null; return; }
        if (_gestureTarget != _camera.CurrentTarget) _middleTimestamp = null;
        _gestureTarget = _camera.CurrentTarget;
        if (_middleTimestamp is uint last && unchecked(timestamp-last) <= 400
            && Math.Abs(position.X-_middlePosition.X) <= 6
            && Math.Abs(position.Y-_middlePosition.Y) <= 6)
        {
            _middleTimestamp = null;
            _camera.EnableHiddenDrone();
        }
        else { _middleTimestamp = timestamp; _middlePosition = position; }
    }
    private void ShowDroneToast()
    {
        _toastTarget = _camera.CurrentTarget;
        _toastTimer.Stop(); DroneToast.Visibility = Visibility.Visible; _toastTimer.Start();
    }
    private void HideDroneToast() { _toastTimer.Stop(); DroneToast.Visibility = Visibility.Collapsed; }
    private void ShowExperimentalDisabled(){_experimentalTimer.Stop();ExperimentalToast.Visibility=Visibility.Visible;_experimentalTimer.Start();}
    private void Add(string name, Type type, Wpf.Ui.Controls.SymbolRegular icon) => Navigation.MenuItems.Add(
        new Wpf.Ui.Controls.NavigationViewItem { Content = name, TargetPageType = type, ToolTip = name,
            Icon = new Wpf.Ui.Controls.SymbolIcon(icon), NavigationCacheMode = Wpf.Ui.Controls.NavigationCacheMode.Disabled });
    private sealed class Provider(Dictionary<Type, FrameworkElement> pages) : IServiceProvider
    { public object? GetService(Type serviceType) => pages.GetValueOrDefault(serviceType); }
    private async void RefreshClick(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async Task RefreshAsync()
    {
        if (_refreshing || _closing) return;
        _refreshing = true; RefreshButton.IsEnabled = false;
        try
        {
            var previous = (ProcessPicker.SelectedItem as CameraProcessEntry)?.Identity;
            var discovered = await Task.Run(EnumerateProcesses);
            SkyCameraDebug.Record("account.discovery", discovered);
            if (_closing) return;
            // Retain the captured identity even after exit. Refresh never selects a replacement account.
            var entries = CameraProcessCatalog.RetainSelection(discovered, previous);
            int inaccessible = discovered.Count(p => p.Identity == null);
            _updating = true;
            try
            {
                ProcessPicker.ItemsSource = new[] { CameraProcessEntry.Placeholder }.Concat(entries).ToArray();
                ProcessPicker.SelectedIndex = previous == null ? 0 : Array.FindIndex(entries, p => ReferenceEquals(p.Identity, previous)) + 1;
            }
            finally { _updating = false; }
            FooterText.Text = inaccessible > 0
                ? $"已发现 {discovered.Length} 个游戏进程，其中 {inaccessible} 个身份读取失败；请关闭后重新运行 SkyCamera，并允许管理员权限。"
                : previous != null ? $"当前账号 PID {previous.ProcessId} · 进入相机并开启注入即可操作"
                : discovered.Length == 0 ? "未找到 Sky.exe，请先启动游戏，再刷新。"
                : $"已发现 {discovered.Length} 个游戏进程，请从右上角列表选择账号。";
        }
        catch (Exception ex) { SkyCameraDebug.Exception("account.discovery-failed", ex); FooterText.Text = "刷新失败：" + ex.Message; }
        finally { _refreshing = false; if (!_closing) RefreshButton.IsEnabled = true; }
    }
    private void ProcessChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating || ProcessPicker.SelectedItem is not CameraProcessEntry option) return;
        _camera.Select(option.Identity);
        _middleTimestamp = null; HideDroneToast();
        FooterText.Text = option.Identity is { } target
            ? $"当前账号 PID {target.ProcessId} · 进入相机并开启注入即可操作"
            : option.ProcessId != 0 ? $"PID {option.ProcessId} 身份读取失败：{option.Failure}。请重新打开程序并允许管理员权限。"
            : "未选择账号 · 所有功能默认关闭";
    }
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closed) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true; IsEnabled = false;
        SkyCameraDebug.Record("app.close-requested");
        _middleTimestamp = null; HideDroneToast();
        FooterText.Text = "正在停止相机控制并恢复原版指令…";
        await _motion.StopVideoAsync();
        var shutdown = new Sky.Camera.Application.ShutdownCoordinator([_camera]);
        if (!(await shutdown.StopAsync()).Released)
        {
            _closing = false; IsEnabled = true;
            FooterText.Text = "相机恢复失败，资源与占用锁已保留，请再次关闭窗口重试。";
            SkyCameraDebug.Record("app.close-blocked", new { Reason = FooterText.Text });
            return;
        }
        await Task.Yield(); // Let the original Closing event unwind, including an idle reader.
        try { ConfirmUpdateRelease?.Invoke(); }
        catch (Exception ex)
        {
            _closing = false; IsEnabled = true;
            FooterText.Text = "相机已恢复，但更新释放凭据写入失败，请再次关闭重试：" + ex.Message;
            SkyCameraDebug.Exception("update.receipt-failed", ex);
            return;
        }
        _closed = true; Close();
    }
    internal Action? ConfirmUpdateRelease { get; set; }
}

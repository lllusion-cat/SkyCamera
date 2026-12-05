using System.Windows.Controls;
using System.Windows;
using System.Diagnostics;
using System.IO;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraSettingsPage : Page
{
    private readonly CameraPage _camera;
    private GameProcessIdentity _target;
    private long _generation;
    private CameraMediaPaths _paths = new();
    private readonly CameraMediaPathStore _mediaStore;
    private readonly Dictionary<string, CameraMediaPaths> _drafts = new(StringComparer.OrdinalIgnoreCase);
    private string _pathKey = "";
    private bool _pathsInitialized, _refreshingPaths, _detecting;
    private readonly System.Windows.Threading.DispatcherTimer _debugTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _debugUpdating, _debugBusy;
    private string _debugPreferenceError = "";
    internal Func<string, CameraMediaPaths> DetectPaths = CameraMediaPaths.Detect;
    internal Action<Window> ShowUpdates = owner => CameraUpdateInfo.Show(owner);
    internal Action<string> OpenFolder = path => Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true, Verb = "open" });
    public CameraSettingsPage() : this(null) { }
    internal CameraSettingsPage(CameraPage camera, CameraMediaPathStore mediaStore = null)
    {
        _mediaStore = mediaStore ?? new();
        InitializeComponent(); PageScrolling.Attach((ScrollViewer)Content);
        InitializeOnlineUpdates();
        _camera = camera;
        if (_camera != null) _camera.StateChanged += RefreshConfig;
        RefreshConfig();
        InitializeRouteExport();
        VersionText.Text = "程序版本 " + AppInformation.Version;
        AuthorText.Text = DouyinText.Text = AppInformation.Author;
        FrameworkText.Text = AppInformation.Framework;
        if (_camera != null) _camera.StateChanged += SynchronizeTarget;
        SynchronizeTarget();
        _debugTimer.Tick += (_, _) => RefreshDebug();
        Loaded += (_, _) => { RefreshDebug(); _debugTimer.Start(); };
        Unloaded += (_, _) => _debugTimer.Stop();
        RefreshDebug();
    }
    internal ComboBox ThemeSelector => ThemePicker;
    private void RefreshDebug()
    {
        if (_debugBusy) return;
        _debugUpdating = true;
        try
        {
            DebugSwitch.IsChecked = SkyCameraDebug.Enabled;
            DebugPathText.Text = SkyCameraDebug.Folder;
            DebugPathText.ToolTip = SkyCameraDebug.Folder;
            DebugNotice.Text = SkyCameraDebug.Error.Length > 0 ? "日志写入失败，游戏控制不受影响。请检查程序目录写入权限或磁盘空间。\n" + SkyCameraDebug.Error
                : SkyCameraDebug.Enabled ? "正在记录；复现问题后可关闭 Debug，再发送本次运行的整个日志文件夹。"
                : "Debug 未启用。启用时会补入本次启动最近的操作摘要；关闭后停止写入。";
            if (_debugPreferenceError.Length > 0) DebugNotice.Text += "\n开关偏好未保存：" + _debugPreferenceError;
        }
        finally { _debugUpdating = false; }
    }
    private async void DebugChanged(object sender, RoutedEventArgs e)
    {
        if (_debugUpdating || _debugBusy) return;
        _debugBusy = true; DebugSwitch.IsEnabled = false;
        try
        {
            bool enabled = DebugSwitch.IsChecked == true;
            // Drain a failed or previous writer before opening a new segment.
            await SkyCameraDebug.DisableAsync();
            if (enabled) enabled = SkyCameraDebug.Enable();
            try { SkyCameraDebug.SavePreference(enabled); _debugPreferenceError = ""; }
            catch (Exception ex) { _debugPreferenceError = ex.Message; SkyCameraDebug.Exception("debug.preference-save-failed", ex); }
        }
        finally { _debugBusy = false; DebugSwitch.IsEnabled = true; RefreshDebug(); }
    }
    private void OpenDebugFolderClick(object sender, RoutedEventArgs e)
    {
        try
        {
            string folder = Directory.Exists(SkyCameraDebug.Folder) ? SkyCameraDebug.Folder : SkyCameraDebug.Root;
            Directory.CreateDirectory(folder); OpenFolder(folder);
        }
        catch (Exception ex) { DebugNotice.Text = "无法打开日志文件夹：" + ex.Message; SkyCameraDebug.Exception("debug.open-folder-failed", ex); }
    }
    private void SynchronizeTarget()
    {
        var target = _camera?.CurrentTarget;
        if (_pathsInitialized && _target == target) return;
        if (_pathsInitialized) _drafts[_pathKey] = new(PhotoPathText.Text, VideoPathText.Text);
        _target = target; ++_generation;
        _pathKey = target?.ImagePath ?? _mediaStore.LastInstallation;
        _paths = _mediaStore.Load(_pathKey); _pathsInitialized = true; _detecting = false;
        RefreshPaths();
        MediaInstallationText.Text = target != null ? "当前游戏：" + _pathKey
            : _pathKey.Length > 0 ? "上次保存的游戏：" + _pathKey : "尚未选择游戏；手动保存的路径可在下次启动时恢复。";
        MediaNotice.Text = _mediaStore.Error.Length > 0 ? "读取保存的路径失败：" + _mediaStore.Error
            : target == null ? "可手动修改并保存；自动识别需要在右上角选择游戏进程。" : "已载入此游戏保存的路径，可自动识别或手动修改。";
    }
    private void RefreshPaths()
    {
        _refreshingPaths = true;
        try
        {
            var draft = _drafts.GetValueOrDefault(_pathKey) ?? _paths;
            PhotoPathText.Text = draft.Photos; VideoPathText.Text = draft.Videos;
        }
        finally { _refreshingPaths = false; }
        RefreshPathButtons();
    }
    private void RefreshPathButtons()
    {
        if (SaveMediaButton == null) return;
        bool dirty = PhotoPathText.Text != _paths.Photos || VideoPathText.Text != _paths.Videos;
        SaveMediaButton.IsEnabled = !_detecting && dirty;
        DetectMediaButton.IsEnabled = !_detecting && _target != null;
        PhotoPathText.IsEnabled = VideoPathText.IsEnabled = !_detecting;
        PhotoPathText.ToolTip = PhotoPathText.Text; VideoPathText.ToolTip = VideoPathText.Text;
        OpenPhotosButton.IsEnabled = !_detecting && PhotoPathText.Text == _paths.Photos && _paths.Photos.Length > 0;
        OpenVideosButton.IsEnabled = !_detecting && VideoPathText.Text == _paths.Videos && _paths.Videos.Length > 0;
    }
    private void MediaPathChanged(object sender, TextChangedEventArgs e)
    {
        if (_refreshingPaths || !_pathsInitialized) return;
        _drafts[_pathKey] = new(PhotoPathText.Text, VideoPathText.Text);
        RefreshPathButtons();
        MediaNotice.Text = "路径已修改，点击“保存路径”后生效。";
    }
    private void SaveMediaClick(object sender, RoutedEventArgs e)
    {
        if (_detecting) return;
        try
        {
            _paths = _mediaStore.Save(_pathKey, new(PhotoPathText.Text, VideoPathText.Text));
            _drafts.Remove(_pathKey); RefreshPaths();
            MediaNotice.Text = "媒体路径已保存，下次启动自动恢复。";
            SkyCameraDebug.Record("media.saved", new { Installation = _pathKey, Paths = _paths, Automatic = false });
        }
        catch (Exception ex) { MediaNotice.Text = "保存失败：" + ex.Message; SkyCameraDebug.Exception("media.save-failed", ex); }
    }
    private async void DetectMediaClick(object sender, RoutedEventArgs e) => await DetectMediaAsync();
    internal async Task DetectMediaAsync()
    {
        var target = _target;
        if (target == null || !DetectMediaButton.IsEnabled) return;
        long generation = ++_generation;
        _detecting = true; RefreshPathButtons(); MediaNotice.Text = "正在识别当前游戏的媒体目录…";
        try
        {
            var paths = await Task.Run(() => DetectPaths(target.ImagePath));
            SkyCameraDebug.Record("media.detected", new { Target = target, Paths = paths });
            if (generation != _generation || _target != target) return;
            if (paths.Photos.Length == 0 && paths.Videos.Length == 0)
            { MediaNotice.Text = "尚未找到媒体目录，原有路径保持不变。可手动填写，或拍照／录像保存后重新识别。"; return; }
            var draft = _drafts.GetValueOrDefault(_pathKey) ?? _paths;
            var detected = new CameraMediaPaths(paths.Photos.Length > 0 ? paths.Photos : draft.Photos,
                paths.Videos.Length > 0 ? paths.Videos : draft.Videos);
            _drafts[_pathKey] = detected; RefreshPaths();
            try
            {
                _paths = _mediaStore.Save(_pathKey, detected); _drafts.Remove(_pathKey); RefreshPaths();
                MediaNotice.Text = paths.Photos.Length > 0 && paths.Videos.Length > 0 ? "照片与视频目录已识别并自动保存。"
                    : "已识别的目录已自动保存；未识别部分保留原有路径，可手动修改。";
                SkyCameraDebug.Record("media.saved", new { Installation = _pathKey, Paths = _paths, Automatic = true });
            }
            catch (Exception ex) { MediaNotice.Text = "已识别，但自动保存失败：" + ex.Message; SkyCameraDebug.Exception("media.save-failed", ex); }
        }
        catch (Exception ex) { SkyCameraDebug.Exception("media.detect-failed", ex, target); if (generation == _generation) MediaNotice.Text = "识别失败：" + ex.Message; }
        finally { if (generation == _generation) { _detecting = false; RefreshPathButtons(); } }
    }
    private void UpdateInfoClick(object sender, RoutedEventArgs e) => ShowUpdates(Window.GetWindow(this));
    private void OpenMediaClick(object sender, RoutedEventArgs e)
    {
        string path = (sender as Button)?.Tag?.ToString() == "Photos" ? _paths.Photos : _paths.Videos;
        try
        {
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path)) { MediaNotice.Text = "目录不存在或暂不可访问，请检查路径或重新自动识别。"; return; }
            OpenFolder(path);
        }
        catch (Exception ex) { MediaNotice.Text = "无法打开文件夹：" + ex.Message; }
    }
}

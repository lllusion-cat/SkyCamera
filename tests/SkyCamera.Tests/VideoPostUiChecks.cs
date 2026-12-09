using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.IO;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task VideoPostUi()
    {
        var window = new MainWindow(preview: true); window.Show(); await Task.Delay(100);
        var navigation = (Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");
        navigation.Navigate(typeof(CameraMotionPage)); await Task.Delay(100);
        var page = await VisiblePage<CameraMotionPage>(window);
        var actors = (RadioButton)page.FindName("ActorsPageButton");
        var video = (RadioButton)page.FindName("VideoPageButton");
        Check(((Panel)video.Parent).Children.IndexOf(video) == ((Panel)video.Parent).Children.IndexOf(actors) + 1, "video post-processing follows actors in same navigation row");
        video.IsChecked = true; window.UpdateLayout();
        Check(((Grid)page.FindName("VideoWorkspace")).IsVisible && !((Grid)page.FindName("RouteWorkspace")).IsVisible
            && !((Grid)page.FindName("ManualWorkspace")).IsVisible && !((Grid)page.FindName("ActorsWorkspace")).IsVisible, "video workspace hides both editors and actor preview");
        var panel = (VideoPostPanel)page.FindName("VideoPanel"); var model = panel.ViewModel;
        Check(model.InterpolationFactor == 2 && model.RifeTileSize == 512 && !model.Busy, "video defaults to original-size RIFE 2x with 512 tiles");
        Check(!model.ClockRunning && model.PipelineDescription == "拆帧 → RIFE 插帧 → MP4 编码（提升视频流畅度）", "RIFE-only description and idle timer");
        Check(All<ComboBox>(panel).Count() == 2 && All<Button>(panel).Any(b => Equals(b.Content, "取消")), "video exposes only interpolation and RIFE tile settings");
        Check(!All<TextBlock>(panel).Any(t => t.Text.Contains("BasicVSR") || t.Text.Contains("预计剩余") || t.Text.Contains("时序窗口")), "removed super-resolution and forecast are absent");
        Check(All<TextBlock>(panel).Any(t=>t.Text.Contains("4K 视频遇到显存不足")), "tile memory guidance remains visible");
        model.RifeTileSize=128; model.InterpolationFactor=8;
        Check(model.PerformanceHint.Contains("小分块") && model.PerformanceHint.Contains("7 张"),"small tiles and high interpolation factors have explicit cost guidance");
        model.RifeTileSize=512; model.InterpolationFactor=2;
        Check(All<TextBlock>(panel).Any(t=>BindingOperations.GetBinding(t,TextBlock.TextProperty)?.Path.Path=="ExecutionBackend"),"verified runtime inference device has a dedicated visible row");
        Check(!All<TextBox>(panel).Any(t => BindingOperations.GetBinding(t, TextBox.TextProperty)?.Path.Path is "InputPath" or "OutputPath")
            && All<Button>(panel).Any(b => Equals(b.Content, "选择游戏录像")), "video paths are hidden behind the game-recording picker");
        string mediaRoot = Path.Combine(Path.GetTempPath(), "SkyCamera-video-media-" + Guid.NewGuid().ToString("N"));
        try
        {
            string first = Path.Combine(mediaRoot, "first", "Sky.exe"), second = Path.Combine(mediaRoot, "second", "Sky.exe");
            string firstVideos = Path.Combine(mediaRoot, "first-records"), secondVideos = Path.Combine(mediaRoot, "second-records");
            Directory.CreateDirectory(firstVideos); Directory.CreateDirectory(secondVideos);
            var store = new CameraMediaPathStore(Path.Combine(mediaRoot, "media.json"));
            store.Save(first, new(Videos: firstVideos)); store.Save(second, new(Videos: secondVideos));
            model.MediaStore = store; model.CurrentInstallation = () => first;
            Check(model.VideoDirectory == firstVideos, "video picker uses selected account rather than last configured account");
            model.InputPath = Path.Combine(firstVideos, "game-recording.mp4");
            Check(model.SelectedVideo == "game-recording.mp4", "video summary exposes basename only");
            model.CurrentInstallation = () => second;
            Check(model.VideoDirectory == secondVideos && model.InputPath == Path.Combine(firstVideos, "game-recording.mp4"), "account switch changes picker default without replacing selected video");
            model.CurrentInstallation = () => null;
            Check(model.VideoDirectory == secondVideos, "offline picker falls back to last configured installation");
            model.CurrentInstallation = () => Path.Combine(mediaRoot, "unknown", "Sky.exe");
            Check(model.VideoDirectory == "", "unconfigured account does not borrow another account recording directory");
            Check(!Directory.Exists(Path.Combine(firstVideos, "高清修复")), "selection and navigation do not create output folders");
        }
        finally { Directory.Delete(mediaRoot, true); }
        var factorPicker=All<ComboBox>(panel).Single(c=>BindingOperations.GetBinding(c,ComboBox.SelectedItemProperty)?.Path.Path=="InterpolationFactor");
        factorPicker.SelectedItem=3;
        Check(model.InterpolationFactor==3 && model.ProcessingFormulaNote.Contains("1920×1080 / 90 fps") && model.ProcessingFormulaNote.Contains("生成 2 帧"), "factor updates frame-rate formula without changing resolution");
        ThemeSettings.Set(ThemeChoice.Light); await Task.Delay(400); window.UpdateLayout(); Render(window, "video-post-light");
        actors.IsChecked = true; video.IsChecked = true;
        Check(ReferenceEquals(model, ((VideoPostPanel)page.FindName("VideoPanel")).ViewModel) && model.InterpolationFactor == 3, "tab navigation preserves offline job and parameters");
        model.InputPath = "X:/SkyCamera-missing-video-test.mp4"; await model.StartAsync();
        Check(!model.Busy && model.Stage == "处理失败" && model.Status.Contains("选择"), "invalid video reports error and re-enables UI without loading models");
        Check(!model.ClockRunning, "failed job stops elapsed timer without forecasts");
        await model.StartAsync();
        Check(!model.ClockRunning && !model.Busy, "repeated failed start does not leave duplicate timers");
        ThemeSettings.Set(ThemeChoice.Dark); window.Width = window.MinWidth; window.Height = window.MinHeight; await Task.Delay(100);
        Check(panel.ActualWidth > 500 && All<Button>(panel).Where(b => Equals(b.Content, "开始处理")).All(b => b.IsVisible), "video start remains visible at minimum window size");
        Render(window, "video-post-small-dark");
        await model.StopAsync(); Check(!model.ClockRunning, "shutdown leaves no countdown timer running"); window.Close(); await Task.Delay(100);
    }
}

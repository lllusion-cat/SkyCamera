using System.IO;
using System.Windows;

namespace WpfApp1;

internal sealed class CameraGuideStore(string path = null)
{
    private readonly string _path = path ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SkySaki", "SkyCamera", "Config", "guide-completed.txt");
    internal bool Seen => File.Exists(_path);
    internal void Complete()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path))!);
        File.WriteAllText(_path, "1");
    }
}

public partial class MainWindow
{
    internal CameraGuideStore GuideStore = new();
    private int _guideStep;
    private bool _guideSaved;
    internal void ShowStartupGuide(bool onlyFirst = true)
    {
        if (onlyFirst && GuideStore.Seen) return;
        _guideStep = 0; _guideSaved = false; GuideCard.Visibility = Visibility.Visible;
        Navigation.Navigate(typeof(CameraPage)); RefreshGuide();
    }
    private void RefreshGuide()
    {
        if (GuideCard.Visibility != Visibility.Visible) return;
        if (_guideStep == 0 && _camera.CurrentTarget != null) _guideStep = 1;
        if (_guideStep > 0 && _camera.CurrentTarget == null) _guideStep = 0;
        if (_camera.InjectionActive) _guideStep = 3;
        GuideTitle.Text = _guideStep switch { 0 => "1 / 3 · 选择游戏进程", 1 => "2 / 3 · 进入游戏相机", 2 => "3 / 3 · 开启注入相机", _ => "已就绪，开始拍摄" };
        GuideDescription.Text = _guideStep switch {
            0 => "先启动游戏。在右上角的“游戏进程”中选择要使用的账号；找不到时点击刷新。多开时请核对 PID。",
            1 => "在游戏内手持相机，进入原生取景界面。准备好后点击下方按钮。",
            2 => "回到“相机增强”，点击“注入相机”。显示“已生效”后，再按需开启滤镜、画质或运镜功能。",
            _ => "注入已生效。相机功能可在左侧页面中配置；本指引也可在设置中重新查看。"
        };
        GuideNext.Content = _guideStep switch { 0 => "请选择右上角进程", 1 => "已进入取景，下一步", 2 => "请开启注入相机", _ => "完成" };
        GuideNext.IsEnabled = _guideStep is 1 or 3;
        if (_guideStep == 3 && !_guideSaved) MarkGuideSeen();
    }
    private void MarkGuideSeen()
    {
        _guideSaved = true;
        try { GuideStore.Complete(); }
        catch (Exception ex) { SkyCameraDebug.Exception("guide.save-failed", ex); }
    }
    private void GuideNextClicked(object sender, RoutedEventArgs e)
    {
        if (_guideStep == 1) { _guideStep = 2; Navigation.Navigate(typeof(CameraPage)); RefreshGuide(); }
        else if (_guideStep == 3) GuideCard.Visibility = Visibility.Collapsed;
    }
    private void GuideSkipClicked(object sender, RoutedEventArgs e)
    { MarkGuideSeen(); GuideCard.Visibility = Visibility.Collapsed; }
}

using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace WpfApp1;

public partial class CameraSettingsPage
{
    internal Action ShowGuide = () => { };
    private void RefreshConfig()
    {
        ConfigPathText.Text = _camera?.ConfigPath ?? "";
        ConfigNoticeText.Text = _camera?.ConfigNotice ?? "配置保存尚未初始化。";
    }
    private void ExportConfigClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog { Filter = "SkyCamera 配置|*.skyconfig", DefaultExt = ".skyconfig",
            FileName = "SkyCamera-" + AppInformation.Version + ".skyconfig" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { _camera?.ExportConfig(dialog.FileName); ConfigNoticeText.Text = "配置已导出。新版可读取旧配置，旧版不能读取新版配置。"; }
        catch (Exception ex) { ConfigNoticeText.Text = "导出失败：" + ex.Message; }
    }
    private void ImportConfigClicked(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "SkyCamera 配置|*.skyconfig;*.json", CheckFileExists = true };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { _camera?.ImportConfig(dialog.FileName); RefreshConfig(); }
        catch (Exception ex) { ConfigNoticeText.Text = "导入失败：" + ex.Message; }
    }
    private void OpenConfigClicked(object sender, RoutedEventArgs e)
    {
        try { string folder = Path.GetDirectoryName(_camera.ConfigPath)!; Directory.CreateDirectory(folder); OpenFolder(folder); }
        catch (Exception ex) { ConfigNoticeText.Text = "无法打开 Config：" + ex.Message; }
    }
    private void GuideClicked(object sender, RoutedEventArgs e) => ShowGuide();
    private void ResetConfigClicked(object sender, RoutedEventArgs e)
    {
        try {
            if (_camera == null) return;
            _camera.ResetUserConfig((CameraConfigArea)ResetConfigArea.SelectedIndex); RefreshConfig();
        } catch (Exception ex) { ConfigNoticeText.Text = "未恢复：" + ex.Message; }
    }
}

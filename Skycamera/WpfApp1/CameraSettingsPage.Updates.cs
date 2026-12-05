using System.Diagnostics;
using System.IO;
using System.Windows;
using Microsoft.Win32;
using SkyCamera.Update;
namespace WpfApp1;

public partial class CameraSettingsPage
{
    private async void InstallLocalUpdateClicked(object sender, RoutedEventArgs e)
    {
        var picker = new OpenFileDialog { Title = "选择可信的 SkyCamera 完整更新包", Filter = "SkyCamera 完整更新包 (*.zip)|*.zip", CheckFileExists = true };
        if (picker.ShowDialog(Window.GetWindow(this)) != true) return;
        InstallLocalUpdateButton.IsEnabled = false;
        try
        {
            string root = Directory.GetParent(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))?.Parent?.FullName;
            if (root == null || !File.Exists(Path.Combine(root, "active.json"))) throw new InvalidOperationException("请从模块化安装目录中的 SkyCamera.exe 启动后再安装更新。");
            string updaterId = UpdateJson.Read<string>(SafePath.Under(root, "updater/active.json"));
            string updater = SafePath.Under(root, "updater/" + updaterId + "/SkyCamera.Updater.exe");
            if (!File.Exists(updater)) throw new FileNotFoundException("独立更新器缺失，请重新解压完整安装包。");
            string package = picker.FileName;
            // Hand off the selected local package. Staging and verification occur before any close request.
            var start = new ProcessStartInfo(updater) { UseShellExecute = true, WorkingDirectory = root };
            start.ArgumentList.Add("--install"); start.ArgumentList.Add(package); start.ArgumentList.Add("--root"); start.ArgumentList.Add(root);
            Process.Start(start);
            UpdateInstallNotice.Text = "独立更新器已启动。校验通过后将请求恢复所有账号并关闭程序；若恢复失败，原窗口会保留以便重试。";
            await Task.CompletedTask;
        }
        catch (Exception ex) { UpdateInstallNotice.Text = "无法开始更新：" + ex.Message; SkyCameraDebug.Exception("update.start-failed", ex); }
        finally { InstallLocalUpdateButton.IsEnabled = true; }
    }
}

using System.Diagnostics;
using System.IO;
using System.Windows;
using SkyCamera.Update;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        try
        {
            string root = AppContext.BaseDirectory;
            using var gate = InstallationGate.Enter(root, TimeSpan.FromSeconds(120));
            InstallationRecovery.Recover(root);
            var active = UpdateJson.Read<ActiveRelease>(SafePath.Under(root, "active.json"));
            if (active.Schema != 1) throw new InvalidDataException("安装协议不兼容。");
            string release = SafePath.Under(root, "releases/" + active.ReleaseId);
            ReleaseRuntimeArtifacts.QuarantineLegacyOnnxProfiles(release, Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkySaki", "SkyCamera", "diagnostics", "legacy-onnx-profiles"));
            var manifest = ReleaseVerifier.Verify(release);
            if (manifest.ReleaseId != active.ReleaseId || manifest.Version != active.Version) throw new InvalidDataException("激活版本与文件清单不匹配。");
            var start = new ProcessStartInfo(Path.Combine(release, manifest.EntryPoint)) { UseShellExecute = true, WorkingDirectory = release };
            start.ArgumentList.Add("--installation-root"); start.ArgumentList.Add(root); Process.Start(start);
            return 0;
        }
        catch (Exception ex) { MessageBox.Show("无法启动 SkyCamera：" + ex.Message, "SkyCamera", MessageBoxButton.OK, MessageBoxImage.Error); return 1; }
    }
}

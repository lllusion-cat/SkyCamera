using System.Diagnostics;
using SkyCamera.Update;
using SkyCamera.Updater;

try
{
    if ((args.Length != 4 && !(args.Length == 5 && args[4] == "--no-launch")) || args[0] is not ("--install" or "--apply") || args[2] != "--root") throw new ArgumentException("用法：SkyCamera.Updater --install 更新包.zip / --apply prepared.json --root 安装目录 [--no-launch]");
    string root = Path.GetFullPath(args[3]);
    var installer = new ExternalUpdateInstaller(new PackageVerifier(), new CandidateHealthCheck(), Console.WriteLine);
    string installed = args[0] == "--apply"
        ? await installer.InstallPreparedAsync(Path.GetFullPath(args[1]), root)
        : await installer.InstallAsync(Path.GetFullPath(args[1]), root);
    if (args.Length == 4)
    {
        var start = new ProcessStartInfo(Path.Combine(installed, "SkyCamera.exe")) { UseShellExecute = true, WorkingDirectory = installed };
        start.ArgumentList.Add("--installation-root"); start.ArgumentList.Add(root); Process.Start(start);
    }
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine("更新未完成：" + ex.Message + "\n旧版不会被覆盖。更新记录保留在安装目录 .updates 中。");
    return 1;
}

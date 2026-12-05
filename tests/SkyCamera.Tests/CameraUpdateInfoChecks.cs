using System.IO;
using WpfApp1;

internal static class CameraUpdateInfoChecks
{
    internal static void Run(Action<bool,string> check,string output)
    {
        string root=Path.Combine(output,"update-info",Guid.NewGuid().ToString("N"));
        string file=Path.Combine(root,"updates.json");
        var store=new CameraUpdateNoticeStore(file);
        check(!store.HasSeen(AppInformation.Version) && !Directory.Exists(root),"first update check neither hides the release nor writes preferences");
        store.MarkSeen(AppInformation.Version);
        check(new CameraUpdateNoticeStore(file).HasSeen(AppInformation.Version),"viewed update is remembered across application restarts");
        string futureVersion=new Version(Version.Parse(AppInformation.Version).Major+1,0,0,0).ToString(4);
        check(!store.HasSeen(futureVersion),"a future release retains its own first-launch update notice");
        store.MarkSeen(futureVersion);
        check(store.HasSeen(futureVersion) && store.HasSeen(AppInformation.Version),"viewing another release preserves earlier read markers");
        check(CameraUpdateInfo.Changelog.Contains("v"+AppInformation.Version) && CameraUpdateInfo.Changelog.Contains("三维人物脚底锚点")
            && CameraUpdateInfo.Changelog.Contains("GeneralUpdate OSS") && CameraUpdateInfo.Changelog.Contains("社区运镜脚本分享")
            && CameraUpdateInfo.Changelog.Split('\n').Count(line=>line.StartsWith("## "))==3,
            "bundled update text identifies the actual release and retains only its three latest update entries");
        File.WriteAllText(file,"invalid json");
        check(!store.HasSeen(AppInformation.Version),"unreadable update preference cannot block application startup");
        store.MarkSeen(AppInformation.Version);
        check(new CameraUpdateNoticeStore(file).HasSeen(AppInformation.Version),"reading the update repairs its corrupt read marker");
    }
}

using System.IO;
using InfiniteEnergy.Camera;

internal static class CameraMediaPathsChecks
{
    internal static void Run(Action<bool,string> check,string folder)
    {
        string root=Path.Combine(folder,"media-paths",Guid.NewGuid().ToString("N"));
        string executable=Path.Combine(root,"中文 账号 A","Sky.exe");
        var empty=CameraMediaPaths.Detect(executable);
        check(empty.Photos=="" && empty.Videos=="","missing media directories remain unknown and are never created by detection");
        check(!Directory.Exists(Path.GetDirectoryName(executable)),"media detection does not create game folders");
        string data=Path.Combine(Path.GetDirectoryName(executable),"data","ThatGameCompany","com.netease.sky");
        string photos=Path.Combine(data,"images"),record=Path.Combine(data,"Record");
        Directory.CreateDirectory(photos);
        var partial=CameraMediaPaths.Detect(executable);
        check(partial.Photos==photos && partial.Videos=="","media detection accepts an existing photo directory before the first recording");
        Directory.CreateDirectory(record);
        check(CameraMediaPaths.Detect(executable).Videos==record,"native recording root remains accessible before its subfolder is created");
        Directory.CreateDirectory(Path.Combine(record,"Record"));
        var complete=CameraMediaPaths.Detect(executable);
        check(complete.Photos==photos && complete.Videos==Path.Combine(record,"Record"),"native videos resolve to Record/Record rather than recording log files");
        var other=CameraMediaPaths.Detect(Path.Combine(root,"账号 B","Sky.exe"));
        check(other.Photos=="" && other.Videos=="","another installation never borrows existing media directories");
        bool rejected=false;try{CameraMediaPaths.Detect("Sky.exe");}catch(ArgumentException){rejected=true;}
        check(rejected,"media detection requires a selected absolute game executable path");
        string file=Path.Combine(root,"settings","media-paths.json");
        var store=new CameraMediaPathStore(file);
        check(store.Load(executable)==new CameraMediaPaths() && store.LastInstallation=="" && !File.Exists(file),
            "reading missing media preferences is side-effect free");
        var saved=store.Save(executable,complete);
        var restarted=new CameraMediaPathStore(file);
        check(restarted.Load(executable)==saved && restarted.LastInstallation==Path.GetFullPath(executable),
            "media directories and selected installation survive tool restart");
        check(restarted.Load(executable.ToUpperInvariant())==saved,"installation persistence uses Windows path case semantics");
        string otherExecutable=Path.Combine(root,"账号 B","Sky.exe");
        check(restarted.Load(otherExecutable)==new CameraMediaPaths(),"saved media directories never leak into a different installation");
        var normalized=store.Save(otherExecutable,new(" \""+photos+"\" ",""));
        check(normalized.Photos==photos && normalized.Videos=="" && store.Load(executable)==saved,
            "manual paths accept pasted quotes and a blank video path while preserving other games");
        var offline=new CameraMediaPaths(Path.Combine(root,"offline-photo-folder"),"");
        store.Save("",offline);
        check(new CameraMediaPathStore(file).Load("")==offline && !Directory.Exists(offline.Photos),
            "manual settings can persist without a running game and do not create media folders");
        string before=File.ReadAllText(file);
        bool invalid=false;try{store.Save(executable,new("relative/images",""));}catch(ArgumentException){invalid=true;}
        check(invalid && File.ReadAllText(file)==before,"invalid relative paths cannot overwrite saved directories");
        File.WriteAllText(file,"{bad json");
        check(store.Load(executable)==new CameraMediaPaths() && store.Error.Length>0,"corrupt media settings are reported without preventing startup");
        bool corrupt=false;try{store.Save(executable,complete);}catch(InvalidDataException){corrupt=true;}
        check(corrupt && File.ReadAllText(file)=="{bad json","saving never silently destroys a corrupt settings document");
        File.WriteAllText(file,"{\"LastInstallation\":\"relative.exe\",\"Installations\":{}}");
        check(store.LastInstallation=="" && store.Error.Length>0,"malformed last-installation preferences cannot crash settings startup");
        File.WriteAllText(file,before);
        using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.Read))
        {
            bool failed=false;try{store.Save(executable,new(photos,""));}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException){failed=true;}
            check(failed && File.ReadAllText(file)==before,"failed atomic media save preserves the prior settings file");
        }
        check(!Directory.GetFiles(Path.GetDirectoryName(file),"*.tmp").Any(),"failed saves clean up their temporary file");
    }
}

using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraRouteLibraryChecks
{
    internal static void Run(Action<bool,string> check)
    {
        string root=Path.Combine(Path.GetTempPath(),"camera-route-library-"+Guid.NewGuid().ToString("N"));
        var identity=new GameProcessIdentity(101,998,"Sky","C:/tracks/Sky.exe","");
        bool Bad(Action action){try{action();return false;}catch(Exception ex)when(ex is InvalidDataException or JsonException){return true;}}
        try{
            var store=new CameraRouteStore(identity,root);var original=CameraRouteChecks.Line();store.Save(original);
            string path=Directory.GetFiles(root,"*.json").Single();
            string legacy=JsonSerializer.Serialize(new{Version=1,ImageVersion=CameraGameLayout.Create().ImageSha256,Route=original});File.WriteAllText(path,legacy);
            var migrated=store.LoadLibrary();
            check(migrated.Tracks.Length==1&&migrated.Current.Name=="轨迹 1"&&migrated.Current.Route.Points.SequenceEqual(original.Points),"legacy route is retained as the first named track");
            check(File.ReadAllText(path)==legacy&&!File.Exists(path+".v1.bak"),"loading legacy tracks is read-only until an actual edit");
            var first=migrated.Current with{SelectedPoint=original.Points[1].Id};
            var different=original with{Points=original.Points.Select(p=>p with{Map="Prairie",Pose=p.Pose with{Roll=.63f,Zoom=.77f}}).ToArray(),Target=new("Prairie",7,8,9)};
            var second=new CameraRouteTrack(Guid.NewGuid(),"远景环绕",different,different.Points[0].Id);
            var library=new CameraRouteLibrary(new[]{first,second},second.Id);store.SaveLibrary(library);var read=store.LoadLibrary();
            check(read.Selected==second.Id&&read.Current.Route.Points.SequenceEqual(different.Points)&&read.Current.Route.Target==different.Target&&read.Current.SelectedPoint==second.SelectedPoint,"multiple tracks round-trip active selection, roll, optics, map and immutable target independently");
            check(read.Tracks[0].Route.Points.SequenceEqual(original.Points)&&read.Tracks[0].SelectedPoint==first.SelectedPoint&&File.ReadAllText(path+".v1.bak")==legacy,"migration preserves original keyframes and creates an exact legacy recovery backup");
            store.SaveLibrary(read with{Selected=first.Id});store.Save(original);
            check(store.LoadLibrary().Tracks[1].Route.Points.SequenceEqual(different.Points)&&File.ReadAllText(path+".v1.bak")==legacy,"legacy single-route save API preserves other tracks and original backup");
            string valid=File.ReadAllText(path);
            foreach(var invalid in new[]{library with{Tracks=Array.Empty<CameraRouteTrack>()},library with{Selected=Guid.NewGuid()},
                library with{Tracks=new[]{first,second with{Name=first.Name.ToUpperInvariant()}}},library with{Tracks=new[]{first,second with{Id=first.Id}}},
                library with{Tracks=new[]{first,second with{SelectedPoint=Guid.NewGuid()}}},
                library with{Tracks=Enumerable.Range(0,33).Select(i=>new CameraRouteTrack(Guid.NewGuid(),"轨迹 "+i,CameraRoute.Empty)).ToArray()}})
                check(Bad(()=>store.SaveLibrary(invalid))&&File.ReadAllText(path)==valid,"invalid track libraries cannot replace saved data");
            var max=Enumerable.Range(0,32).Select(i=>new CameraRouteTrack(Guid.NewGuid(),"轨迹 "+i,original with{Points=Enumerable.Range(0,24).Select(n=>original.Points[0] with{Id=Guid.NewGuid(),Name="关键帧 "+n}).ToArray()})).ToArray();
            store.SaveLibrary(new(max,max[31].Id));check(store.LoadLibrary().Current.Route.Points.Length==24&&store.LoadLibrary().Tracks.Length==32,"full 32-track by 24-frame library round-trips within bounded file size");
            check(new CameraRouteStore(identity with{ProcessId=102},root).LoadLibrary().Tracks.Length==1&&new CameraRouteStore(identity with{CreatedFileTime=999},root).Load().Points.Length==0,"track libraries remain isolated by account process and session");
            File.WriteAllText(path,"{broken");check(Bad(()=>store.SaveLibrary(library))&&File.ReadAllText(path)=="{broken","corrupt multi-track data is preserved instead of being silently replaced");
            string mismatch=JsonSerializer.Serialize(new{Version=2,ImageVersion="wrong",Library=library});File.WriteAllText(path,mismatch);
            check(Bad(()=>store.LoadLibrary())&&Bad(()=>store.SaveLibrary(library))&&File.ReadAllText(path)==mismatch,"game-version mismatch refuses both load and overwrite");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}

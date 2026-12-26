using System.IO;
using System.Text.Json.Nodes;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static class CameraRouteScriptChecks
{
    internal static void Run(Action<bool,string> check,string output)
    {
        string root=Path.Combine(output,"route-sharing",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var line=CameraRouteChecks.Line();
        var route=line with{Points=[line.Points[0] with{Look=CameraRouteLook.Player,PlayerIdentity="private-session-identity",PlayerBody=CameraPlayerBody.Lower,PlayerHeight=.65f,Aim=CameraRouteAim.Soft,Path=CameraRoutePath.Cut,Hold=1.2f,Duration=8,Pose=line.Points[0].Pose with{Roll=.65f,Zoom=.6f,Blur=.4f,Brightness=.7f}},line.Points[1] with{Look=CameraRouteLook.Fixed,Aim=CameraRouteAim.Strict}],Target=new(line.Points[0].Map,7,8,9)};
        var track=new CameraRouteTrack(Guid.NewGuid(),"社区 / 环绕",route,route.Points[1].Id);
        var script=CameraRouteScript.Create(track,AppInformation.Version,true,false,65);
        string file=script.Write(root,AppInformation.Version);var read=CameraRouteScript.Read(file,AppInformation.Version);
        check(read.Track.Route.Points.SequenceEqual(route.Points.Select(p=>p with{PlayerIdentity=null}))&&read.Track.Route.Target==route.Target
            &&read.Track.Name==track.Name&&read.Track.SelectedPoint==track.SelectedPoint&&read.ShowTargetMarker&&!read.TargetSeeThrough&&read.TargetDistance==65,
            "shared scripts round-trip frame order, names, full optics, roll, motion timing, targets, body settings and marker configuration");
        check(!File.ReadAllText(file).Contains("private-session-identity")&&read.Track.Route.Points[0].TargetKind==CameraRouteLook.Player&&read.Track.Route.Points[0].PlayerIdentity==null,
            "portable scripts omit session identities without silently disabling player tracking");
        check(Path.GetFileName(file)=="社区 _ 环绕.skyroute"&&Path.GetDirectoryName(file)==root,"export derives a safe file name from the track without escaping the configured directory");
        string same=script.Write(root,AppInformation.Version);
        check(Path.GetFileName(same)=="社区 _ 环绕（2）.skyroute"&&File.ReadAllText(file)==File.ReadAllText(same),"repeated exports receive a numbered name and preserve existing community scripts");
        var origin=route.Points[0].Pose;
        string relativeFile=script.Relative().Write(root,AppInformation.Version);
        var relative=CameraRouteScript.Read(relativeFile,AppInformation.Version);
        check(!File.ReadAllText(relativeFile).Contains("\"Map\"") && relative.IsRelative && CameraRoute.V(relative.Track.Route.Points[0].Pose)==System.Numerics.Vector3.Zero,"portable file has no map or absolute origin");
        var placed=relative.Place(new("NewMap",origin with{X=origin.X+15,Y=origin.Y-20,Z=origin.Z+3})).Track.Route;
        check(placed.Target==new CameraRouteTarget("NewMap",22,-12,12) && placed.Points.All(p=>p.Map=="NewMap")
            && placed.Points[0].Pose==origin with{X=origin.X+15,Y=origin.Y-20,Z=origin.Z+3}
            && placed.Points[1].Pose.X==route.Points[1].Pose.X+15,"placement translates both camera and focus but retains optics");
        string futureVersion=new Version(Version.Parse(AppInformation.Version).Major+1,0,0,0).ToString(4);
        check(CameraRouteScript.Read(file,futureVersion).Track.Route.Target==route.Target,"a newer application reads the established older script format");
        bool Bad(Action action){try{action();return false;}catch(Exception ex)when(ex is InvalidDataException or System.Text.Json.JsonException){return true;}}
        check(Bad(()=>CameraRouteScript.Read(file,"0.8.5")),"an older application refuses scripts created by a newer application");
        string original=File.ReadAllText(file);string edited=Path.Combine(root,"edited.skyroute");
        void Mutate(Action<JsonObject> edit){var node=JsonNode.Parse(original)!.AsObject();edit(node);File.WriteAllText(edited,node.ToJsonString());}
        Mutate(n=>n["SchemaVersion"]=2);check(Bad(()=>CameraRouteScript.Read(edited,AppInformation.Version)),"unknown future script schemas are rejected before importing a track");
        Mutate(n=>n["CreatedWithVersion"]=futureVersion);check(Bad(()=>CameraRouteScript.Read(edited,AppInformation.Version)),"producer version cannot bypass reader compatibility through an older minimum version");
        Mutate(n=>n["Format"]="other");check(Bad(()=>CameraRouteScript.Read(edited,AppInformation.Version)),"unrelated JSON is not treated as a camera route");
        Mutate(n=>n.Remove("SchemaVersion"));check(Bad(()=>CameraRouteScript.Read(edited,AppInformation.Version)),"missing required schema metadata cannot silently default to a supported version");
        Mutate(n=>n["Track"]!["Route"]!["Points"]![0]!["Pose"]!["Zoom"]=200);check(Bad(()=>CameraRouteScript.Read(edited,AppInformation.Version)),"shared scripts preserve normal camera parameter validation");
        File.WriteAllText(edited,new string(' ',CameraRouteScript.MaximumBytes+1));check(Bad(()=>CameraRouteScript.Read(edited,AppInformation.Version)),"oversized community scripts are rejected before deserialization");
        File.WriteAllText(edited,"{broken");check(Bad(()=>CameraRouteScript.Read(edited,AppInformation.Version)),"malformed community scripts are rejected");
        var settings=new CameraRouteExportSettings(Path.Combine(root,"settings.json"));settings.Load();check(settings.DirectoryPath=="","new export settings begin with no chosen directory");
        settings.Save(root);var restored=new CameraRouteExportSettings(Path.Combine(root,"settings.json"));restored.Load();
        check(restored.DirectoryPath==root,"the export directory survives restarting the application");
        check(Bad(()=>settings.Save("relative"))&&settings.DirectoryPath==root,"invalid directory drafts preserve the previously saved export location");
        settings.Save("");check(settings.DirectoryPath=="","clearing the export location requests a picker on the next export");
    }
}

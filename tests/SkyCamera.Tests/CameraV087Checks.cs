using System.IO;
using System.Numerics;
using System.Text.Json.Nodes;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static class CameraV087Checks
{
    internal static void Run(Action<bool,string> check,string output)
    {
        string folder=Path.Combine(output,"v087-config",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"old.skyconfig");
        var curve=CameraToneCurve.Identity.Insert(430,680,out _);
        var config=new CameraUserPreferences{Filter=CameraFilter.Sketch,Aspect=CameraAspect.Square,FilterStrength=93,
            RecordingFps=60,RecordingHours=12,GameFps=165, Professional=new(){Enabled=true,Temperature=7200,Contrast=27,RedCurve=curve,HueDegrees=-70},
            Quality=new(){Enabled=true,Detail=71,RenderPercent=150,SceneResolution=true},
            RepairStrength=.42,RepairTileSize=512,RepairOverlap=12,
            ReShade=Sky.Camera.ReShade.ReShadeSettings.Preset(2,true) with { Sharpen=.75f, ApplyToCapture=false },
            Motion=new(Cinematic:true,Smoothness:88,MovementRate:140,FixedPoint:true,FocusTarget:new("old",1,2,3)),
            Zoom=new(true,82,160),Rotation=new(){Enabled=true,Smooth=true,Strength=85}};
        CameraConfigDocument.Create(config,"0.8.6").Write(file,"0.8.6");
        var value=CameraConfigDocument.Read(file,"0.8.7");
        check(value.RecordingHours==12 && config.Reset(CameraConfigArea.Display).RecordingHours==1,
            "Config persists duration preference and resets it from user settings");
        check(value.Professional.RedCurve==curve&&value.Professional.Temperature==7200&&value.Professional.Contrast==27
            &&value.Professional.HueDegrees==-70&&value.Quality.Detail==71&&value.Quality.RenderPercent==150
            &&value.Zoom.Strength==82&&value.Zoom.Rate==160&&value.Motion.MovementRate==140&&value.GameFps==165,
            "Config preserves internal professional/quality properties, arbitrary curves and movement preferences across versions");
        check(!value.Professional.Enabled&&!value.Quality.Enabled&&!value.Quality.SceneResolution&&!value.Motion.Active
            &&value.Motion.FocusTarget==null&&!value.Zoom.Enabled&&!value.Rotation.Enabled&&!value.Rotation.Smooth,
            "Config never restores injection, activation flags or a previous scene's fixed target");
        check(value.RepairStrength==.42 && value.RepairTileSize==512 && value.RepairOverlap==12
            &&value.ReShade.PresetIndex==2&&value.ReShade.Sharpen==.75f&&!value.ReShade.Enabled&&!value.ReShade.ApplyToCapture,
            "Config persists AI repair and ReShade preferences while forcing ReShade off on restart");
        check(config.Reset(CameraConfigArea.Quality).RepairStrength==.65
            &&config.Reset(CameraConfigArea.Quality).ReShade==config.ReShade
            &&config.Reset(CameraConfigArea.Display).ReShade==new Sky.Camera.ReShade.ReShadeSettings()
            &&config.Reset(CameraConfigArea.Display).RepairStrength==.42,
            "AI and ReShade regional resets preserve the other independent module");
        bool Bad(Action action){try{action();return false;}catch(InvalidDataException){return true;}}
        string futureVersion=new Version(Version.Parse(AppInformation.Version).Major+1,0,0,0).ToString(4);
        string future=Path.Combine(folder,"future.skyconfig");CameraConfigDocument.Create(config,futureVersion).Write(future,futureVersion);
        check(Bad(()=>CameraConfigDocument.Read(future,"0.8.7")),"older Config readers refuse files emitted by newer releases");
        string original=File.ReadAllText(future);var store=new CameraUserConfigStore(future);store.Load();
        check(store.ReadBlocked&&Bad(()=>store.Save(config))&&File.ReadAllText(future)==original,
            "automatic Config saving preserves unreadable or newer documents without overwriting them");
        string valid=File.ReadAllText(file);var node=JsonNode.Parse(valid)!.AsObject();node["SchemaVersion"]=2;File.WriteAllText(file,node.ToJsonString());
        check(Bad(()=>CameraConfigDocument.Read(file,"0.8.7")),"unknown Config schemas fail before applying preferences");
        node=JsonNode.Parse(valid)!.AsObject();node["Preferences"]!["Professional"]!["Contrast"]=101;File.WriteAllText(file,node.ToJsonString());
        check(Bad(()=>CameraConfigDocument.Read(file,"0.8.7")),"Config validates disabled professional values before normalization");
        node=JsonNode.Parse(valid)!.AsObject();node["Preferences"]!["RepairOverlap"]=2;File.WriteAllText(file,node.ToJsonString());
        check(Bad(()=>CameraConfigDocument.Read(file,"0.8.7")),"Config rejects invalid AI tile overlap before applying preferences");
        node=JsonNode.Parse(valid)!.AsObject();node["Preferences"]!["ReShade"]!["Sharpen"]=9;File.WriteAllText(file,node.ToJsonString());
        check(Bad(()=>CameraConfigDocument.Read(file,"0.8.7")),"Config rejects invalid ReShade uniform range even when disabled");
        store=new(Path.Combine(folder,"user-config.json"));store.Save(config);
        check(new CameraUserConfigStore(store.FilePath).Load().Professional.RedCurve==curve,"atomically saved user preferences survive restarting the store");
        foreach (var area in Enum.GetValues<CameraConfigArea>()) {
            var reset = config.Reset(area).Normalize();
            check(reset == CameraConfigDocument.Create(reset,"0.8.7").Preferences,
                "reset preferences remain serializable and inactive: " + area);
            if (area is not (CameraConfigArea.All or CameraConfigArea.Professional or CameraConfigArea.RedCurve))
                check(reset.Professional.RedCurve == curve && reset.Professional.Contrast == 27,
                    "regional reset preserves professional curves and contrast: " + area);
        }
        check(config.Reset(CameraConfigArea.All).Normalize()==new CameraUserPreferences().Normalize(),"full reset restores canonical defaults");
        var hslReset=config.Reset(CameraConfigArea.Hsl);
        check(!hslReset.Professional.HasHsl&&hslReset.Professional.Temperature==7200&&hslReset.Professional.RedCurve==curve
            &&hslReset.Professional.Enabled&&hslReset.ReShade==config.ReShade,"HSL defaults preserve independent exposure, curves and activation");
        var curves=config with{Professional=config.Professional with{MasterCurve=curve,GreenCurve=curve,BlueCurve=curve}};
        foreach(var area in new[]{CameraConfigArea.MasterCurve,CameraConfigArea.RedCurve,CameraConfigArea.GreenCurve,CameraConfigArea.BlueCurve}){
            var reset=curves.Reset(area).Professional;
            var values=new[]{reset.MasterCurve,reset.RedCurve,reset.GreenCurve,reset.BlueCurve};
            int index=(int)area-(int)CameraConfigArea.MasterCurve;
            check(values[index].IsIdentity&&values.Where((_,i)=>i!=index).All(c=>c==curve)&&reset.HueDegrees==-70&&reset.Enabled,
                "resetting a curve affects only its selected channel: "+area);
        }
        check(config.Reset(CameraConfigArea.Professional).Filter==CameraFilter.Sketch
            &&config.Reset(CameraConfigArea.Display).Quality.RenderPercent==150
            &&config.Reset(CameraConfigArea.Motion).GameFps==165,
            "professional, display and motion defaults do not leak into adjacent feature parameters");
        byte[] brokenShader=CameraFilterChecks.Source();BitConverter.GetBytes(0u).CopyTo(brokenShader,20);
        check(Bad(()=>CameraSubjectProbe.Inspect("broken",brokenShader)),"subject experiment rejects truncated or zero-length SPIR-V instructions");
        var inspection=CameraSubjectProbe.Inspect("fixture",CameraFilterChecks.Source());
        check(inspection.Bytes>20&&inspection.Sha256.Length==64&&inspection.Bindings.Length>0,
            "subject experiment records shader interface evidence without assuming it identifies a player");
        var guide=new CameraGuideStore(Path.Combine(folder,"guide.txt"));
        check(!guide.Seen,"new installations have a first-run guide");guide.Complete();
        check(new CameraGuideStore(Path.Combine(folder,"guide.txt")).Seen,"completed or skipped guides persist independently of application versions");

        var route=CameraRouteChecks.Line();var points=Enumerable.Range(0,24).Select(i=>route.Points[0] with{Id=Guid.NewGuid(),Name="机位 "+i,Pose=route.Points[0].Pose with{X=i*3,Y=MathF.Sin(i),Roll=.4f}}).ToArray();
        var full=new CameraRoute(points);
        var lines=CameraRouteVisuals.Build(full,true,true);
        check(lines.Length<=192&&lines.Count(l=>l.Kind==CameraStationModel.ModelKind)==24
            &&lines.Count(l=>l.Kind==CameraStationModel.BasisKind)==24&&lines.Count(l=>l.Kind==2)==24,
            "all 24 solid camera models, roll-aware bases and curved segments retain the fixed GPU geometry budget");
        var cut=full with{Points=points.Select(p=>p with{Path=CameraRoutePath.Cut}).ToArray()};
        check(CameraRouteVisuals.Build(cut,true,false).Length==0,"quick-cut segments do not show fictitious flight paths in the game");
        var encoded=CameraRouteVisuals.Encode(lines,24);
        check(encoded.Length==8192&&BitConverter.ToUInt32(encoded)==24&&BitConverter.ToInt32(encoded,4)==lines.Length,
            "route geometry publishes a bounded snapshot without changing shader configuration");
        var target=new CameraFocusMarker(0,0,0,0,0,Dynamic:true,RouteVisuals:true,ShowTarget:false);
        var source=CameraFilterChecks.Source(worldFrame:true);
        byte[] shader=CameraSceneShader.Build(source,new(0,0,200,200),200,200,marker:target);
        var frame=new float[39][];frame[17]=new[]{0f,0,0};frame[34]=new[]{-2f,0,0};frame[36]=new[]{0f,-2,0};frame[38]=new[]{1f,1,1};
        float[] color={.2f,.3f,.4f,1};CameraWorldLine[] horizontal=[new(new(-1,0,10),new(1,0,10),0)];
        float[] Pixel(byte[] code,float u,float v,float depth,CameraWorldLine[] geometry)=>CameraFilterChecks.Grade(code,color,new[]{u,v},worldFrame:frame,sceneDepthAlpha:depth/1000,worldLines:geometry);
        check(!Pixel(shader,.5f,.5f,20,horizontal).SequenceEqual(color)&&Pixel(shader,.5f,.6f,20,horizontal).SequenceEqual(color),
            "generated route shader projects actual world lines rather than a fixed screen overlay");
        check(Pixel(shader,.5f,.5f,5,horizontal).SequenceEqual(color)&&Pixel(shader,.5f,.5f,20,[]).SequenceEqual(color),
            "foreground scene depth occludes routes and an empty snapshot draws no accidental target sphere");
        check(Pixel(shader,.5f,.5f,20,[new(new(0,0,-10),new(1,0,-10),1)]).SequenceEqual(color),
            "camera models behind the eye leave the image unchanged");
        CameraWorldLine[] Model(System.Numerics.Vector3 position,System.Numerics.Vector3 direction,float roll=0){
            var basis=CameraStationModel.Basis(direction,roll);
            return [new(position,basis.Forward,CameraStationModel.ModelKind),new(basis.Right,basis.Up,CameraStationModel.BasisKind)];
        }
        var camera=Model(new(0,0,10),-System.Numerics.Vector3.UnitZ);
        var lens=Pixel(shader,.5f,.5f,20,camera);var body=Pixel(shader,.4925f,.5f,20,camera);
        check(!lens.SequenceEqual(color)&&!body.SequenceEqual(color)&&!lens.SequenceEqual(body),
            "world camera renders a solid cuboid body and a distinct coaxial cylindrical lens");
        check(Pixel(shader,.485f,.5f,20,camera).SequenceEqual(color)
            &&Pixel(shader,.5f,.5f,9,camera).SequenceEqual(color)
            &&Pixel(shader,.5f,.5f,20,Model(new(0,0,-10),System.Numerics.Vector3.UnitZ)).SequenceEqual(color),
            "camera geometry preserves its world silhouette, foreground occlusion and behind-eye rejection");
        check(Pixel(shader,.4925f,.5f,20,Model(new(0,0,10),-System.Numerics.Vector3.UnitZ,MathF.PI/2)).SequenceEqual(color),
            "camera body follows recorded roll instead of remaining screen aligned");
        check(Pixel(shader,.5f,.5f,20,Model(new(0,0,10),System.Numerics.Vector3.UnitY)).All(float.IsFinite),
            "vertical camera orientation produces finite box and cylinder intersections");
        check(Pixel(shader,.5f,.5f,20,Model(System.Numerics.Vector3.Zero,System.Numerics.Vector3.UnitZ)).SequenceEqual(color),
            "entering a saved station hides its enclosing camera body instead of covering the active view");
        var maximal=Pixel(shader,.5f,.5f,20,Enumerable.Repeat(horizontal[0],192).ToArray());
        check(maximal.All(float.IsFinite)&&maximal[3]==1,"maximum geometry loop completes with finite output and preserved native alpha");
        check(CameraSceneLayout.StateBytes==218632&&CameraSceneLayout.VisualShared==202144&&CameraSceneLayout.SubjectSamples==218536
            &&CameraSceneLayout.RecordingBinds==218584&&CameraSceneLayout.RecordingApplied==218592,
            "extended visualization state retains all earlier native offsets and matches the generated helper ABI");
    }
}

using System.IO;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraPlayerUidChecks
{
    internal static void Run(Action<bool,string> check)
    {
        string owner=new('1',32),actor=new('A',32),other=new('2',32);
        byte[] Encode(long player,string uid) {
            byte[] data=new byte[20],raw=Convert.FromHexString(uid);uint key=unchecked((uint)(player+0xB934));
            for(int n=0;n<4;n++)BitConverter.GetBytes(BitConverter.ToUInt32(raw,n*4)^key).CopyTo(data,4+n*4);
            return data;
        }
        const long first=0x200100030,second=0x700123450;
        string uuid="00112233445566778899AABBCCDDEEFF";
        check(ScenePlayerUid.Decode(first,Encode(first,uuid))==uuid&&ScenePlayerUid.Decode(second,Encode(second,uuid))==uuid,
            "UID decoding preserves all 128 bits in native byte order across addresses and slot changes");
        check(!Encode(first,uuid).SequenceEqual(Encode(second,uuid))&&ScenePlayerUid.Decode(first,Encode(first,new string('0',32)))==null,
            "address-dependent encoded identities are not UIDs and zero identities remain excluded");
        check(ScenePlayerUid.Normalize(actor.ToLowerInvariant())==actor&&ScenePlayerUid.Normalize(new string('G',32))==null
            &&ScenePlayerUid.Normalize("slot-3")==null&&ScenePlayerUid.Normalize(new string('0',32))==null,
            "only nonzero canonical 16-byte UIDs may be persisted");
        ScenePlayerEntry Row(int slot,string uid)=>new(slot,slot==0,1,2,3,slot){Uid=uid,SessionIdentity="obsolete-session-key",
            Target=new(55,"map",100,200,slot,slot==0,"fingerprint-"+slot)};
        ScenePlayerSnapshot Snapshot(params ScenePlayerEntry[] rows)=>new(){Available=true,ProcessId=55,MapKey="map",Players=rows};
        var self=Row(0,owner);var player=Row(1,actor);
        check(player.SessionIdentity==actor&&!JsonSerializer.Serialize(player).Contains(actor),
            "all shared-list consumers use UID while regular diagnostics omit private identity");
        var session=new CameraPlayerTrackingSession();session.Apply(Snapshot(self,player));
        session.Select(CameraPlayerTrackOwner.Motion,actor);session.Rename(actor,"演员甲");
        session.Apply(Snapshot(self,player with{Slot=7,Target=player.Target with{Slot=7,Fingerprint="new-instance"}}));
        check(session.Motion.Identity==actor&&session.Rows[1].Name=="演员甲"&&session.Request.Player==null,
            "UID selection and names follow slot migration without enabling tracking");
        session.Enable(CameraPlayerTrackOwner.Motion,true);
        check(session.Request.Player.Slot==7&&session.Request.Player.Target.Fingerprint=="new-instance",
            "tracking resolves UID to the newly validated slot and instance");
        session.Apply(Snapshot(self,Row(7,other)));
        check(session.Owner==CameraPlayerTrackOwner.None&&session.Motion.Identity==null,
            "another UID reusing the selected slot cannot inherit active tracking");

        string root=Path.Combine(Path.GetTempPath(),"camera-uid-check-"+Guid.NewGuid().ToString("N"));
        try {
            var list=new CameraPlayerWhitelist(root);list.Apply(Snapshot(self,player));
            var rows=new[]{new CameraPlayerRow(self,"自己"),new CameraPlayerRow(player,"演员甲")};
            check(list.Ready&&list.Filter(rows).Length==0&&list.Items(rows).Length==2,"new account whitelist is empty and offers all validated players");
            check(!list.Set("slot-1","错误",true)&&list.Filter(rows).Length==0,"slot and legacy session keys cannot enter persistent whitelist");
            check(list.Set(actor,"演员甲",true)&&list.Filter(rows).Single().Entry.Uid==actor,"whitelist admits only selected UID");
            check(ReferenceEquals(list.Filter(rows),list.Filter(rows)),"unchanged whitelist reuses preview rows so high-frequency refresh cannot reset interpolation");
            var loaded=new CameraPlayerWhitelist(root);loaded.Apply(Snapshot(self,player));
            check(loaded.Contains(actor)&&!loaded.Contains(owner),"whitelist restores automatically in a new workspace");
            loaded.Apply(Snapshot(self));
            check(loaded.Items([rows[0]]).Single(r=>r.Uid==actor) is{Present:false,Selected:true},"departed whitelist member remains removable and does not lose UID");
            loaded.Apply(Snapshot(self,Row(7,actor)));
            check(loaded.Filter([rows[0],new(Row(7,actor),"玩家 07")]).Single().Entry.Slot==7,"whitelist follows UID when player returns in another slot");
            loaded.Apply(Snapshot(Row(0,other),player));
            check(!loaded.Contains(actor)&&loaded.Filter(rows).Length==0,"a different local account cannot inherit the first account whitelist");
            loaded.Apply(Snapshot(self,player));check(loaded.Contains(actor),"returning local account reloads its own whitelist");
            loaded.Apply(ScenePlayerSnapshot.Unavailable("transition"));check(!loaded.Ready&&loaded.Filter(rows).Length==0,"invalid scene hides stale preview markers");
            loaded.Apply(Snapshot(self,player));check(loaded.Set(actor,"演员甲",false)&&!loaded.Contains(actor),"removing whitelist entry persists immediately");
            var again=new CameraPlayerWhitelist(root);again.Apply(Snapshot(self,player));check(!again.Contains(actor),"removed UID stays removed after reload");
            string ownerPath=Directory.GetFiles(root).Single(p=>File.ReadAllText(p).Contains(owner));
            File.WriteAllText(ownerPath,"broken");var damaged=new CameraPlayerWhitelist(root);damaged.Apply(Snapshot(self,player));
            check(!damaged.Ready&&!damaged.Set(actor,"演员甲",true)&&File.ReadAllText(ownerPath)=="broken","damaged whitelist remains intact and cannot be silently overwritten");
            string blocked=Path.Combine(root,"blocked");File.WriteAllText(blocked,"keep");
            var denied=new CameraPlayerWhitelist(blocked);denied.Apply(Snapshot(self,player));
            check(!denied.Set(actor,"演员甲",true)&&!denied.Contains(actor)&&File.ReadAllText(blocked)=="keep","save failure preserves original file and does not publish an unsaved preview choice");

            var route=CameraRouteChecks.Line();route=route with{Points=route.Points.Select(p=>p with{Look=CameraRouteLook.Player,PlayerIdentity=actor}).ToArray()};
            var restored=JsonSerializer.Deserialize<CameraRoute>(JsonSerializer.Serialize(route));
            check(restored.Points.All(p=>p.PlayerIdentity==actor)&&restored.Points[0].PlayerUid==actor,"local keyframe data round-trips UID bindings");
            var legacy=route with{Points=route.Points.Select(p=>p with{PlayerIdentity="temporary-session"}).ToArray()};
            check(JsonSerializer.Deserialize<CameraRoute>(JsonSerializer.Serialize(legacy)).Points.All(p=>p.PlayerIdentity==null),"legacy transient identities never become saved UIDs");
            var track=new CameraRouteTrack(Guid.NewGuid(),"UID 轨迹",route,null);
            var script=CameraRouteScript.Create(track,"0.8.12.0",false,false,50);
            check(script.Track.Route.Points.All(p=>p.PlayerIdentity==null)&&!JsonSerializer.Serialize(script).Contains(actor),"shared scripts strip account UIDs from every keyframe");
        } finally {Directory.Delete(root,true);}
    }
}

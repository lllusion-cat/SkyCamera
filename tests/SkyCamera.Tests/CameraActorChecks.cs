using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraActorChecks
{
    internal static void Run(Action<bool,string> check)
    {
        string selfUid=new('1',32),uid=new('A',32),otherUid=new('B',32);
        ScenePlayerEntry Player(int slot,string id,bool self=false)=>new(slot,self,slot,2,3,slot){Uid=id,
            Target=new(77,"map",1,2,slot,self,"instance"+slot)};
        var self=Player(0,selfUid,true);var actor=Player(1,uid);var other=Player(2,otherUid);
        ScenePlayerSnapshot Snap(params ScenePlayerEntry[] players)=>new(){Available=true,ProcessId=77,MapKey="map",Players=players};
        string root=Path.Combine(Path.GetTempPath(),"actors-check-"+Guid.NewGuid().ToString("N"));
        try{
            var roster=new CameraActorRoster(root);roster.Apply(Snap(self,actor,other));
            check(roster.Ready&&roster.Items.Length==3&&roster.Rows.Length==3,"actors enumerate all current validated players with an empty display allowlist");
            check(!roster.Update("slot-1",starred:true)&&!roster.Update(new string('C',32),routeVisible:true),"actors cannot persist temporary identities or fabricate absent players");
            check(roster.Update(uid,"主演",true,true,false),"actor name, star and route flag save as one atomic edit");
            check(roster.Filter(true).Single().Entry.Uid==uid&&roster.Filter(false).Length==0&&roster.Rows.Single(r=>r.Entry.Uid==uid).Starred,
                "independent preview filters retain the star tint and do not filter the shared full roster");
            check(ReferenceEquals(roster.Filter(true),roster.Filter(true)),"preview filter cache does not restart model interpolation on a UI-only refresh");
            check(!roster.Update(uid,"\n")&&roster.Items.Single(r=>r.Uid==uid).Name=="主演","invalid actor nickname cannot replace the saved name");
            roster.Update(otherUid,"临时演员",routeVisible:true,manualVisible:true);
            roster.Apply(Snap(self));
            check(roster.Items.Length==2&&roster.Items.Single(r=>r.Uid==uid) is{Present:false,Name:"主演",Entry:null},"only starred departed actors stay in the list without a stale live instance");
            check(roster.Filter(true).Length==0&&roster.Filter(false).Length==0,"departed actors never enter previews or active targeting");
            check(roster.Update(uid,"离场主演",manualVisible:true),"offline starred actors can be renamed and configured");
            var moved=actor with{Slot=9,X=22,Target=actor.Target with{Slot=9,Fingerprint="new-instance"}};
            roster.Apply(Snap(self,moved,other));
            check(roster.Items.Single(r=>r.Uid==uid) is{Present:true,Name:"离场主演",Starred:true}&&roster.Rows.Single(r=>r.Entry.Uid==uid).Entry.Slot==9,
                "returning UID follows a new slot and instance with its saved nickname and star");
            check(roster.Items.Single(r=>r.Uid==otherUid).Name=="临时演员","unstarred actor settings persist without retaining an offline list row");
            var loaded=new CameraActorRoster(root);loaded.Apply(Snap(self,moved));
            check(loaded.Items.Single(r=>r.Uid==uid) is{Starred:true,RouteVisible:true,ManualVisible:true,Name:"离场主演"},"actor settings round-trip across program restarts");
            loaded.Apply(ScenePlayerSnapshot.Unavailable("transition"));
            check(!loaded.Ready&&loaded.Rows.Length==0&&loaded.Items.Single() is{Present:false,Starred:true},"scene read failure clears positions while retaining starred actors as offline");
            loaded.Apply(Snap(self,moved));loaded.Update(uid,starred:false);loaded.Apply(Snap(self));
            check(loaded.Items.All(p=>p.Uid!=uid),"removing a star removes the actor after departure even when preview flags are set");
            loaded.Apply(Snap(Player(0,new string('2',32),true),moved));
            check(loaded.Items.Single(r=>r.Uid==uid) is{Starred:false,RouteVisible:false,ManualVisible:false}&&loaded.Items.Single(r=>r.Uid==uid).Name!="离场主演",
                "different local accounts never inherit actor metadata");
            loaded.Apply(Snap(self,moved));
            check(loaded.Items.Single(r=>r.Uid==uid).Name=="离场主演","returning local account restores its own actor metadata");
            string path=Path.Combine(root,Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(selfUid)))+".json");
            File.WriteAllText(path,JsonSerializer.Serialize(new{Version=1,Owner=selfUid,Players=new Dictionary<string,string>{{uid,"旧白名单"}}}));
            var migrated=new CameraActorRoster(root);migrated.Apply(Snap(self,moved));
            check(migrated.Items.Single(r=>r.Uid==uid) is{Name:"旧白名单",Starred:true,RouteVisible:true,ManualVisible:true},"legacy UID allowlist migrates without losing selected actors or names");
            migrated.Update(uid,manualVisible:false);
            check(JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("Version").GetInt32()==2,"first actor edit atomically upgrades legacy storage to schema two");
            foreach(string damaged in new[]{"broken","{}","{\"Version\":\"oops\"}","{\"Version\":3}"}){
                File.WriteAllText(path,damaged);var broken=new CameraActorRoster(root);broken.Apply(Snap(self,moved));
                check(!broken.Ready&&!broken.Update(uid,starred:true)&&File.ReadAllText(path)==damaged,"invalid actor storage remains intact and disables edits: "+damaged);
            }
            string blocked=Path.Combine(root,"blocked");File.WriteAllText(blocked,"keep");
            var denied=new CameraActorRoster(blocked);denied.Apply(Snap(self,moved));
            check(!denied.Update(uid,"未保存",true,true,true)&&!denied.Rows.Any(r=>r.Starred)&&denied.Filter(true).Length==0&&File.ReadAllText(blocked)=="keep",
                "failed save cannot publish unsaved names, stars or preview flags");
        }finally{if(Directory.Exists(root))Directory.Delete(root,true);}
    }
}

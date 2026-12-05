#nullable enable
using InfiniteEnergy;
using InfiniteEnergy.Camera;
namespace WpfApp1;
public partial class CameraPage
{
    internal readonly record struct SubjectPanelState(bool CanEdit,CameraPlayerRow[] Rows,string[] SelectedIdentities,bool Locked,bool Enabled,bool Active,CameraSubjectColor Color,CameraSubjectOutline Outline,string Notice)
    {internal string? Selected=>SelectedIdentities.FirstOrDefault();}
    internal SubjectPanelState SubjectPanel => new(GameFrameRate.CanEdit,_workspace?.Players.Rows??Array.Empty<CameraPlayerRow>(),
        _workspace?.SubjectIdentities??Array.Empty<string>(),_workspace?.SubjectLocked==true,_workspace?.SubjectRequest.Enabled==true,_workspace?.SubjectActive==true,
        _workspace?.SubjectRequest.Color??CameraSubjectColor.Green,_workspace?.SubjectRequest.Outline??CameraSubjectOutline.None,_workspace?.SubjectNotice??"先开启相机注入，再获取场景人物。");
    internal void SelectSubject(string? identity)=>SelectSubjects(identity==null?Array.Empty<string>():new[]{identity});
    internal void SelectSubjects(string[] identities)
    {
        var w=_workspace;if(w==null||!GameFrameRate.CanEdit||w.SubjectLocked)return;
        var selected=w.Players.Rows.Where(r=>r.Entry.Target!=null&&identities.Contains(r.Entry.SessionIdentity,StringComparer.Ordinal)).Select(r=>r.Entry.SessionIdentity).Distinct().ToArray();
        if(selected.Length>16){w.SubjectNotice="一次最多保留 16 名人物；请减少选择。";Refresh();return;}
        w.SubjectIdentities=selected;
        w.SubjectNotice=selected.Length==0?"请获取并勾选场景人物。":$"已选择 {selected.Length} 人；锁定后可渲染幕布。";Refresh();
    }
    internal void LockSubject(bool locked)
    {
        var w=_workspace;if(w==null||!GameFrameRate.CanEdit)return;
        var rows=w.Players.Rows.Where(r=>w.SubjectIdentities.Contains(r.Entry.SessionIdentity)&&r.Entry.Target!=null).Select(r=>r.Entry).ToArray();
        w.SubjectLocked=locked&&rows.Length>0&&rows.Length==w.SubjectIdentities.Length;
        w.SubjectRequest=w.SubjectRequest with{Enabled=false,Player=null,Players=w.SubjectLocked?rows:Array.Empty<ScenePlayerEntry>()};w.SubjectActive=false;
        w.SubjectNotice=w.SubjectLocked?$"已锁定 {rows.Length} 人；点击幕布按钮开始渲染。":"锁定已解除；幕布已关闭。";Refresh();
    }
    internal void SetSubjectEnabled(bool enabled)
    {
        var w=_workspace;if(w==null||!GameFrameRate.CanEdit)return;
        if(enabled&&(!w.SubjectLocked||w.SubjectRequest.SelectedPlayers.Length==0)){w.SubjectNotice="请先获取、选择人物，并勾选锁定。";Refresh();return;}
        w.SubjectRequest=w.SubjectRequest with{Enabled=enabled};w.SubjectActive=false;
        w.SubjectNotice=enabled?"等待原生相机人物合成…":"幕布已关闭；保留锁定人物。";Refresh();
    }
    internal void SetSubjectColor(CameraSubjectColor color)
    {
        var w=_workspace;if(w==null||!GameFrameRate.CanEdit||!Enum.IsDefined(color))return;
        w.SubjectRequest=w.SubjectRequest with{Color=color};Refresh();
    }
    internal void SetSubjectOutline(CameraSubjectOutline outline)
    {
        var w=_workspace;if(w==null||!GameFrameRate.CanEdit||!Enum.IsDefined(outline))return;
        w.SubjectRequest=w.SubjectRequest with{Outline=outline};Refresh();
    }
    private static void ClearSubject(Workspace w,string notice)
    {
        w.SubjectIdentities=Array.Empty<string>();w.SubjectLocked=false;w.SubjectRequest=w.SubjectRequest with{Enabled=false,Player=null,Players=Array.Empty<ScenePlayerEntry>()};w.SubjectActive=false;w.SubjectNotice=notice;
    }
    private static void ValidateSubjectRoster(Workspace w,ScenePlayerSnapshot snapshot)
    {
        if(w.SubjectIdentities.Length==0)return;
        bool valid=snapshot.Available&&w.SubjectIdentities.All(id=>{
            var row=w.Players.Rows.FirstOrDefault(r=>r.Entry.SessionIdentity==id);
            return row?.Entry.Target!=null&&(!w.SubjectLocked||w.SubjectRequest.SelectedPlayers.Any(p=>p.SessionIdentity==id&&p.Target==row.Entry.Target));
        });
        if(!valid)
            ClearSubject(w,"所选人物已离场或场景暂不可用；已停止幕布，请重新获取并锁定。");
    }
}

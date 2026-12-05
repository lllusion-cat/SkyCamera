using System;
using System.Linq;
namespace InfiniteEnergy.Camera;

internal sealed record CameraSubjectRequest(bool Enabled=false,ScenePlayerEntry Player=null,CameraSubjectColor Color=CameraSubjectColor.Green)
{
    internal ScenePlayerEntry[] Players { get; init; }
    internal CameraSubjectOutline Outline { get; init; }
    internal ScenePlayerEntry[] SelectedPlayers=>Players??(Player==null?Array.Empty<ScenePlayerEntry>():new[]{Player});
}
internal interface ICameraSubjectController
{
    void SetSubject(CameraSubjectRequest request);
    bool SubjectActive { get; }
    bool SubjectRejected { get; }
    string SubjectNotice { get; }
}
internal sealed partial class CameraController : ICameraSubjectController
{
    private CameraSubjectRequest _subjectRequest=new();
    private CameraSubjectRequest _subjectSource;
    private CameraSubjectStencilExperiment _subject;
    private ScenePlayerTarget[] _subjectOwner;
    private CameraSubjectRequest _subjectFailure;
    internal long SubjectSelectionForDiagnostics=>_subject?.SelectionState??0;
    internal object SubjectCoverageForDiagnostics=>_subject?.ReadCoverage();
    public bool SubjectActive { get; private set; }
    public bool SubjectRejected { get; private set; }
    public string SubjectNotice { get; private set; }="先获取场景人物，选中并锁定，再启用纯色背景。";
    public void SetSubject(CameraSubjectRequest request)
    {
        request??=new();
        if(ReferenceEquals(request,_subjectSource))return;
        var players=request.SelectedPlayers;
        if(!Enum.IsDefined(request.Color)||!Enum.IsDefined(request.Outline)||players.Length>16||players.Any(p=>p?.Target==null)
            ||players.Select(p=>p.Target).Distinct().Count()!=players.Length||request.Enabled&&players.Length==0)
            throw new ArgumentException("请先锁定 1～16 名有效的场景人物。");
        _subjectSource=request;
        if(request.Players!=null)request=request with{Players=players.ToArray()};
        _subjectRequest=request;
    }
    private long UpdateSubject(bool inCamera)
    {
        SubjectActive=false;SubjectRejected=false;var request=_subjectRequest;
        if(!request.Enabled||!inCamera){
            _subject?.Disarm();_subjectOwner=null;
            SubjectNotice=request.Enabled?"已锁定人物，等待进入原生相机取景。":"纯色背景已关闭。";
            if(!request.Enabled)_subjectFailure=null;
            return 0;
        }
        if(ReferenceEquals(_subjectFailure,request)){SubjectRejected=true;return 0;}
        try{
            _subject??=new(target);
            var owners=request.SelectedPlayers.Select(p=>p.Target).ToArray();
            if(_subjectOwner==null||!_subjectOwner.SequenceEqual(owners)){_subject.Install(request.SelectedPlayers);_subjectOwner=owners;}
            _subject.Read();SubjectNotice=$"正在合成 {owners.Length} 名选中人物；取景、照片与原生录像使用纯色背景（实验）。";return _subject.SelectionState;
        }catch(Exception ex){
            _subject?.Disarm();_subjectOwner=null;_subjectFailure=request;SubjectRejected=true;
            SubjectNotice="纯色背景已停止："+ex.Message+" 请重新获取并锁定人物。";return 0;
        }
    }
}

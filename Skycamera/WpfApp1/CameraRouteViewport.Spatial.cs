#nullable enable
using System.Diagnostics;
using System.Numerics;
using System.Windows;
using System.Windows.Media;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public sealed partial class CameraRouteViewport
{
    private readonly CameraSpatialInterpolation _players=new();
    private CameraPlayerRow[]? _lastRows;
    private CameraPlayerRow[]? _targetRows;
    private string? _spatialScope;
    private CameraSpatialPose? _livePose;
    private bool _renderSubscribed;
    internal bool IsSpatialPreview { get; set; }
    internal bool CanPickPlayers { get; set; }
    internal event Action<string>? PlayerSelected;
    private string? _selectedPlayer;
    private readonly Dictionary<string,Rect> _playerLabels=new(StringComparer.Ordinal);
    internal void SelectPlayer(string? uid){if(_selectedPlayer==uid)return;_selectedPlayer=uid;InvalidateVisual();}
    internal string? HitPlayer(Point screen)
    {
        if(!CanPickPlayers)return null;
        return _players.Sample(Now).Select(p=>{
            var feet=Project(CameraPlayerGeometry.Feet(p.Position));var head=Project(p.Position+Vector3.UnitY*.8f);
            var body=new Rect(feet,head);body.Inflate(12,10);
            bool hit=body.Contains(screen)||_playerLabels.TryGetValue(p.Identity,out var label)&&label.Contains(screen);
            return (p.Identity,Hit:hit,Distance:(Project(p.Position)-screen).LengthSquared,Depth:System.Windows.Media.Media3D.Vector3D.DotProduct(V(p.Position)-_center,Eye));
        }).Where(p=>p.Hit).OrderBy(p=>p.Distance).ThenByDescending(p=>p.Depth).Select(p=>p.Identity).FirstOrDefault();
    }
    internal bool PickPlayer(Point screen)
    {
        if(HitPlayer(screen) is not {} uid)return false;
        SelectPlayer(uid);PlayerSelected?.Invoke(uid);return true;
    }
    internal int VisiblePlayerCount=>_players.Count;
    internal Color PlayerTint(string uid,bool local)=>_lastRows?.Any(r=>r.Entry.SessionIdentity==uid&&r.Starred)==true
        ?Color.FromRgb(64,145,255):local?Color.FromRgb(49,190,137):Color.FromRgb(238,181,56);
    internal bool HasLiveCamera=>_livePose!=null;
    internal bool AnimationSubscribed=>_renderSubscribed;
    private static double Now=>Stopwatch.GetTimestamp()/(double)Stopwatch.Frequency;
    internal void UpdateSpatial(string scope,CameraPlayerRow[] rows,CameraSpatialPose? pose,CameraPlayerRow[]? targetRows=null)
    {
        bool scopeChanged=scope!=_spatialScope;
        bool targetsChanged=!ReferenceEquals(_targetRows,targetRows??rows);
        _targetRows=targetRows??rows;
        bool first=_players.Count==0&&(rows.Length>0||_livePose==null&&pose!=null);
        double now=Now;
        if(scopeChanged||!ReferenceEquals(rows,_lastRows))
        {_playerLabels.Clear();_players.Update(scope,rows,now);_lastRows=rows;}
        bool cameraChanged=scopeChanged||pose!=_livePose;
        _livePose=pose;_spatialScope=scope;
        if((IsSpatialPreview||_route.Points.Length==0&&_route.Target==null)&&(scopeChanged||first))Fit();
        else if(cameraChanged||targetsChanged)InvalidateVisual();
        UpdateAnimation();
    }
    private Vector3? LivePosition=>_livePose is {} pose?new Vector3(pose.X,pose.Y,pose.Z):null;
    internal Vector3? LiveCameraPosition=>LivePosition;
    // Both previews use unmodified game-world XYZ. The model tip, fitting
    // bounds and grid reference use the same chest-to-feet conversion as aim.
    internal Vector3? PlayerFeetPosition(string identity)=>_players.Sample(Now).FirstOrDefault(p=>p.Identity==identity) is {} p
        ?CameraPlayerGeometry.Feet(p.Position):null;
    internal double ReferenceFloor=>_players.Count>0
        ?_players.Sample(Now).Min(p=>(double)CameraPlayerGeometry.Feet(p.Position).Y)
        :_route.Points.Length>0?_route.Points.Min(p=>(double)p.Pose.Y):LivePosition?.Y??_route.Target?.Y??0;
    private IEnumerable<Vector3> SpatialPositions()=>_players.Sample(Now).SelectMany(p=>new[]{CameraPlayerGeometry.Feet(p.Position),p.Position+Vector3.UnitY*.8f})
        .Concat(LivePosition is {} pos?[pos]:Array.Empty<Vector3>());
    private void UpdateAnimation()
    {
        bool wanted=IsVisible&&IsLoaded&&_players.Count>0;
        if(wanted==_renderSubscribed)return;
        if(wanted)CompositionTarget.Rendering+=SpatialFrame;else CompositionTarget.Rendering-=SpatialFrame;
        _renderSubscribed=wanted;
    }
    private void SpatialFrame(object? sender,EventArgs e){InvalidateVisual();UpdateAnimation();}
    private void DrawSpatial(DrawingContext dc,Brush foreground,Brush muted,double arrowLength)
    {
        double now=Now;
        var players=_players.Sample(now);
        var labels=new List<Rect>();
        _playerLabels.Clear();
        foreach(var player in players.OrderBy(p=>System.Windows.Media.Media3D.Vector3D.DotProduct(V(p.Position)-_center,Eye)))
        {
            Color tint=PlayerTint(player.Identity,player.Local);
            Brush color=new SolidColorBrush(tint);
            var head=DrawPlayerModel(dc,player.Position,tint,now);
            if(player.Identity==_selectedPlayer){var feet=Project(CameraPlayerGeometry.Feet(player.Position));
                dc.DrawEllipse(null,new Pen(Brushes.DodgerBlue,2.5),feet,12,6);}
            // Opaque label backing keeps text readable against route and grid.
            var label=Formatted(player.Local&&player.Name!="自己"?player.Name+" · 自己":player.Name,foreground,11);
            var origin=new Point(head.X+8,head.Y-14);
            var bounds=new Rect(origin.X-3,origin.Y-1,label.Width+6,label.Height+2);
            for(int attempt=0;attempt<players.Length&&labels.Any(r=>r.IntersectsWith(bounds));attempt++)
                bounds.Offset(0,-label.Height-4);
            labels.Add(bounds);origin=new(bounds.X+3,bounds.Y+1);
            _playerLabels[player.Identity]=bounds;
            if(Math.Abs(origin.Y-(head.Y-14))>1)
                dc.DrawLine(new Pen(color,1),head,new Point(bounds.Left,bounds.Bottom));
            dc.DrawRoundedRectangle((Brush)GetValue(BackgroundProperty),null,bounds,3,3);
            dc.DrawText(label,origin);
        }
        if(_livePose is {} pose&&LivePosition is {} position)
        {
            var q=Project(position);
            var direction=new Vector3(pose.ForwardX,pose.ForwardY,pose.ForwardZ);
            Arrow(dc,q,Project(position+direction*(float)arrowLength),Brushes.DarkTurquoise,3);
            DrawCameraModel(dc,position,direction,0,Color.FromRgb(76,183,177));
            Text(dc,"当前无人机",new Point(q.X+10,q.Y+8),foreground,11);
        }
        if(IsSpatialPreview&&players.Length==0&&_livePose==null)
            Text(dc,"进入无人机取景可显示机位；开启人物显示可查看场景玩家。",new Point(14,35),muted,12);
        else if(players.Length>0)Text(dc,$"场景人物 {players.Length} · 蓝色为星标 · 绿色为自己",new Point(12,30),muted,11);
    }
}

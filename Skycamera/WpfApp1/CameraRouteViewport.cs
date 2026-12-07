#nullable enable
using System.Globalization;
using System.Numerics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using InfiniteEnergy.Camera;
using Vector = System.Windows.Vector;

namespace WpfApp1;

// An orthographic 3D schematic: all projection, picking and dragging use the
// same camera basis. Screen coordinates are never saved as game coordinates.
public sealed partial class CameraRouteViewport : FrameworkElement
{
    public static readonly DependencyProperty BackgroundProperty=System.Windows.Controls.Panel.BackgroundProperty.AddOwner(typeof(CameraRouteViewport),new FrameworkPropertyMetadata(Brushes.WhiteSmoke,FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty ForegroundProperty=System.Windows.Documents.TextElement.ForegroundProperty.AddOwner(typeof(CameraRouteViewport),new FrameworkPropertyMetadata(Brushes.DimGray,FrameworkPropertyMetadataOptions.AffectsRender));
    private CameraRoute _route=CameraRoute.Empty, _display=CameraRoute.Empty;
    private Guid? _selected;
    private bool _editable;
    private CameraRouteProgress _progress=new();
    private Vector3D _center;
    private double _width=40, _yaw=.65, _pitch=.55;
    private CameraRoute? _dragRoute;
    private Guid _dragId;
    private bool _dragTarget;
    private Point _start, _last;
    private Vector3 _origin, _draft;
    private bool _moved;
    private int _navigation;
    private Vector3D _dragRight, _dragUp;
    private double _dragScale;
    internal event Action<Guid>? PointSelected;
    internal event Action<CameraRoute,Guid,Vector3>? PositionCommitted;
    internal event Action<CameraRoute,Vector3>? TargetCommitted;
    internal event Action<CameraRoute,Vector3?>? TargetPreviewed;
    internal bool Dragging=>_dragRoute!=null;
    internal Vector3 DraftPosition=>_draft;
    internal double ViewWidth=>_width;
    // 0: horizontal X/Z plane; 1: world Y axis.
    internal int MoveMode { get; private set; }
    private static Vector3D V(Vector3 p)=>new(p.X,p.Y,p.Z);
    private Vector3D Right=>new(Math.Cos(_yaw),0,-Math.Sin(_yaw));
    private Vector3D Up=>new(-Math.Sin(_yaw)*Math.Sin(_pitch),Math.Cos(_pitch),-Math.Cos(_yaw)*Math.Sin(_pitch));
    private Vector3D Eye=>Vector3D.CrossProduct(Right,Up);
    private double Scale=>Math.Max(1,ActualWidth)/_width;

    public CameraRouteViewport()
    {
        Focusable=true;ClipToBounds=true;MinHeight=280;
        SetResourceReference(BackgroundProperty,"ControlFillColorDefaultBrush");
        SetResourceReference(ForegroundProperty,"TextFillColorPrimaryBrush");
        SizeChanged+=(_,_)=>InvalidateVisual();
        IsVisibleChanged+=(_,_)=>{if(!IsVisible)CancelInteraction();UpdateAnimation();};
        Loaded+=(_,_)=>UpdateAnimation();
        Unloaded+=(_,_)=>{CancelInteraction();if(_renderSubscribed)System.Windows.Media.CompositionTarget.Rendering-=SpatialFrame;_renderSubscribed=false;};
        ToolTip="左键拖动关键帧或橙色目标点。右键旋转，中键平移，滚轮缩放。Esc 取消拖动。";
    }
    internal void Update(CameraRoute route,Guid? selected,bool editable,CameraRouteProgress progress)
    {
        bool changed=!ReferenceEquals(_route,route);
        if(changed||_selected!=selected||_editable&&!editable)CancelInteraction();
        // Target edits must not reframe a live spatial view. Keep the same
        // world projection while dragging/typing, just as for route points.
        bool fit=changed&&(route.Points.Length>0
            ?_route.Points.Length==0||route.Points.Length>_route.Points.Length
                ||route.Points[0].Map!=_route.Points[0].Map
                ||!route.Points.Any(p=>_route.Points.Any(old=>old.Id==p.Id))
            :_route.Points.Length>0||_route.Target==null&&route.Target!=null&&_players.Count==0&&_livePose==null);
        bool redraw=changed||_selected!=selected||_editable!=editable||_progress.Status!=progress.Status||Math.Abs(_progress.Seconds-progress.Seconds)>.03;
        _route=route;if(!Dragging)_display=route;_selected=selected;_editable=editable;_progress=progress;
        if(fit)Fit();else if(redraw)InvalidateVisual();
    }
    internal void SetMoveMode(int mode){CancelInteraction();MoveMode=mode==1?1:0;InvalidateVisual();}
    internal void SetView(int view)
    {
        CancelInteraction();
        (_yaw,_pitch)=view switch{1=>(0,Math.PI/2),2=>(0,0),_=>(.65,.55)};
        InvalidateVisual();
    }
    internal void Fit()
    {
        CancelInteraction();
        var samples=Samples(_route);samples.AddRange(Samples(_orbitOverlay));if(_route.Target is {} target)samples.Add(target.Position);
        samples.AddRange(SpatialPositions());
        if(samples.Count==0){_center=new();_width=40;InvalidateVisual();return;}
        double minX=samples.Min(p=>(double)p.X),maxX=samples.Max(p=>(double)p.X),
            minY=samples.Min(p=>(double)p.Y),maxY=samples.Max(p=>(double)p.Y),minZ=samples.Min(p=>(double)p.Z),maxZ=samples.Max(p=>(double)p.Z);
        _center=new((minX+maxX)/2,(minY+maxY)/2,(minZ+maxZ)/2);
        // Fit the bounding sphere for every orbit angle, including a tall route.
        double diameter=Math.Sqrt(Math.Pow(maxX-minX,2)+Math.Pow(maxY-minY,2)+Math.Pow(maxZ-minZ,2));
        _width=Math.Clamp(Math.Max(10,diameter)*1.35*Math.Max(1,ActualWidth/Math.Max(1,ActualHeight)),.1,8e6);
        InvalidateVisual();
    }
    internal void Orbit(double x,double y){if(Dragging)return;_yaw+=x;_pitch=Math.Clamp(_pitch+y,-Math.PI/2,Math.PI/2);InvalidateVisual();}
    internal void Zoom(double steps){if(Dragging)return;_width=Math.Clamp(_width*Math.Pow(.83,steps),.1,8e6);InvalidateVisual();}
    internal Point Project(Vector3 point)=>Project(V(point));
    private Point Project(Vector3D point)
    {
        var p=point-_center;return new(ActualWidth/2+Vector3D.DotProduct(p,Right)*Scale,ActualHeight/2-Vector3D.DotProduct(p,Up)*Scale);
    }
    internal Guid? HitPoint(Point screen)
    {
        return _display.Points.Select(p=>(p.Id,Screen:Project(CameraRoute.V(p.Pose)),Depth:Vector3D.DotProduct(V(CameraRoute.V(p.Pose))-_center,Eye)))
            .Select(p=>(p.Id,p.Depth,Distance:(p.Screen-screen).LengthSquared)).Where(p=>p.Distance<=18*18)
            .OrderBy(p=>p.Distance).ThenByDescending(p=>p.Depth).Select(p=>(Guid?)p.Id).FirstOrDefault();
    }
    internal bool BeginPointDrag(Guid id,Point screen)
    {
        if(!_editable||_route.Points.FirstOrDefault(p=>p.Id==id) is not {} point)return false;
        var expected=_route;
        PointSelected?.Invoke(id); // Selection may synchronously refresh the route.
        if(!_editable||_selected!=id||!ReferenceEquals(expected,_route))return false;
        _dragTarget=false;_dragRoute=_route;_dragId=id;_start=screen;_origin=CameraRoute.V(point.Pose);_draft=_origin;_moved=false;
        _dragRight=Right;_dragUp=Up;_dragScale=Scale;InvalidateVisual();return true;
    }
    internal bool HitTarget(Point screen)=>_display.Target is {} target&&(Project(target.Position)-screen).LengthSquared<=14*14;
    internal bool BeginTargetDrag(Point screen)
    {
        if(!_editable||_route.Target is not {} target)return false;
        _dragTarget=true;_dragRoute=_route;_start=screen;_origin=target.Position;_draft=_origin;_moved=false;
        _dragRight=Right;_dragUp=Up;_dragScale=Scale;InvalidateVisual();return true;
    }
    internal void MovePointDrag(Point screen)
    {
        if(_dragRoute==null)return;
        var delta=screen-_start;if(!_moved&&delta.Length<4)return;
        _moved=true;Vector3D shift;
        if(MoveMode==1){
            // Y-axis projects onto screen up; exact top view uses vertical screen drag.
            double factor=Math.Abs(_dragUp.Y)>.15?_dragUp.Y:1;
            shift=new(0,-delta.Y/(_dragScale*factor),0);
        }else{
            // Intersect orthographic rays with the starting X/Z plane. At an
            // edge-on side view use a stable plan-view gesture instead.
            double x=delta.X/_dragScale,y=-delta.Y/_dragScale;
            var horizontalUp=new Vector3D(_dragUp.X,0,_dragUp.Z);
            double h=horizontalUp.LengthSquared;
            if(h>.025)shift=_dragRight*x+horizontalUp*(y/h);
            else shift=_dragRight*x+new Vector3D(-_dragRight.Z,0,_dragRight.X)*(-y);
        }
        var next=V(_origin)+shift;
        if(!double.IsFinite(next.X)||!double.IsFinite(next.Y)||!double.IsFinite(next.Z)
            ||Math.Abs(next.X)>1e6||Math.Abs(next.Y)>1e6||Math.Abs(next.Z)>1e6)return;
        _draft=new((float)next.X,(float)next.Y,(float)next.Z);
        _display=_dragTarget?_dragRoute with{Target=_dragRoute.Target! with{X=_draft.X,Y=_draft.Y,Z=_draft.Z}}
            :_dragRoute with{Points=_dragRoute.Points.Select(p=>p.Id==_dragId?p with{Pose=p.Pose with{X=_draft.X,Y=_draft.Y,Z=_draft.Z}}:p).ToArray()};
        if(_dragTarget)TargetPreviewed?.Invoke(_dragRoute,_draft);
        InvalidateVisual();
    }
    internal void EndPointDrag(bool commit)
    {
        var route=_dragRoute;var id=_dragId;var position=_draft;bool target=_dragTarget,apply=commit&&_moved&&position!=_origin;
        _dragRoute=null;_display=_route;_moved=false;ReleaseMouseCapture();InvalidateVisual();
        if(route!=null&&apply){if(target)TargetCommitted?.Invoke(route,position);else PositionCommitted?.Invoke(route,id,position);}
        if(route!=null&&target)TargetPreviewed?.Invoke(route,null);
    }
    internal void CancelInteraction(){_navigation=0;EndPointDrag(false);}
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);Focus();_last=e.GetPosition(this);
        if(e.ChangedButton==MouseButton.Left&&HitTarget(_last)){
            if(BeginTargetDrag(_last))CaptureMouse();e.Handled=true;
        }
        else if(e.ChangedButton==MouseButton.Left&&HitPoint(_last) is {} id){if(BeginPointDrag(id,_last))CaptureMouse();e.Handled=true;}
        else if(e.ChangedButton==MouseButton.Left&&PickPlayer(_last)){e.Handled=true;}
        else if(e.ChangedButton is MouseButton.Right or MouseButton.Middle){CancelInteraction();_navigation=e.ChangedButton==MouseButton.Right?1:2;CaptureMouse();e.Handled=true;}
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);var p=e.GetPosition(this);
        if(Dragging){MovePointDrag(p);e.Handled=true;}
        else if(_navigation!=0){var delta=p-_last;if(_navigation==1)Orbit(-delta.X*.008,delta.Y*.008);
            else{_center+=Right*(-delta.X/Scale)+Up*(delta.Y/Scale);InvalidateVisual();}e.Handled=true;}
        _last=p;Cursor=Dragging?Cursors.SizeAll:((HitPoint(p)!=null||HitTarget(p))&&_editable||HitPlayer(p)!=null)?Cursors.Hand:Cursors.Arrow;
    }
    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);if(e.ChangedButton==MouseButton.Left&&Dragging){EndPointDrag(true);e.Handled=true;}
        else if(_navigation!=0&&e.ChangedButton is MouseButton.Right or MouseButton.Middle){_navigation=0;ReleaseMouseCapture();e.Handled=true;}
    }
    protected override void OnLostMouseCapture(MouseEventArgs e){base.OnLostMouseCapture(e);if(Dragging)EndPointDrag(false);_navigation=0;}
    protected override void OnMouseWheel(MouseWheelEventArgs e){base.OnMouseWheel(e);Zoom(e.Delta/120.0);e.Handled=true;}
    protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(e.Key==Key.Escape){CancelInteraction();e.Handled=true;}}

    private static List<Vector3> Samples(CameraRoute route)
    {
        var points=new List<Vector3>();if(route.Points.Length==1)points.Add(CameraRoute.V(route.Points[0].Pose));
        for(int i=0;i+1<route.Points.Length;i++)for(int n=0;n<=32;n++)points.Add(route.Position(i,n/32f));return points;
    }
    private Brush ResourceBrush(string key,Brush fallback)=>TryFindResource(key) as Brush??fallback;
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);dc.DrawRectangle((Brush)GetValue(BackgroundProperty),null,new Rect(RenderSize));
        if(ActualWidth<1||ActualHeight<1)return;
        var foreground=(Brush)GetValue(ForegroundProperty);
        var muted=ResourceBrush("TextFillColorSecondaryBrush",Brushes.Gray);
        if(_display.Points.Length==0&&_display.Target==null&&!IsSpatialPreview&&_players.Count==0){
            var hint=Formatted("记录无人机关键帧，或开启人物显示查看三维空间",foreground,13);
            hint.MaxTextWidth=Math.Max(1,ActualWidth-32);dc.DrawText(hint,new Point(16,20));return;
        }
        double extent=_width*.5;
        double spacing=Math.Pow(10,Math.Floor(Math.Log10(Math.Max(.01,extent/8))));if(extent/spacing>16)spacing*=5;
        double floor=ReferenceFloor;
        double cx=Math.Round(_center.X/spacing)*spacing,cz=Math.Round(_center.Z/spacing)*spacing;
        var grid=new Pen(new SolidColorBrush(Color.FromArgb(100,110,120,135)),1);
        for(int n=-8;n<=8;n++){
            dc.DrawLine(grid,Project(new Vector3D(cx+n*spacing,floor,cz-8*spacing)),Project(new Vector3D(cx+n*spacing,floor,cz+8*spacing)));
            dc.DrawLine(grid,Project(new Vector3D(cx-8*spacing,floor,cz+n*spacing)),Project(new Vector3D(cx+8*spacing,floor,cz+n*spacing)));
        }
        DrawOrbit(dc);
        var pen=new Pen(Brushes.DodgerBlue,2.5){LineJoin=PenLineJoin.Round};
        for(int i=0;i+1<_display.Points.Length;i++){
            if(_display.Points[i].Path==CameraRoutePath.Cut){
                var from=Project(CameraRoute.V(_display.Points[i].Pose));var to=Project(CameraRoute.V(_display.Points[i+1].Pose));
                dc.DrawLine(new Pen(muted,1.5){DashStyle=DashStyles.Dash},from,to);
                Text(dc,"快切",new Point((from.X+to.X)/2+5,(from.Y+to.Y)/2+5),foreground,11);
            }else for(int n=1;n<=32;n++)dc.DrawLine(pen,Project(_display.Position(i,(n-1)/32f)),Project(_display.Position(i,n/32f)));
        }
        double arrowLength=Math.Clamp(_width*.045,.05,1e5);
        foreach(var item in _display.Points.OrderBy(p=>Vector3D.DotProduct(V(CameraRoute.V(p.Pose))-_center,Eye))){
            var pos=CameraRoute.V(item.Pose);var q=Project(pos);bool selected=item.Id==_selected;
            if(Math.Abs(pos.Y-floor)>.01){
                var foot=Project(new Vector3D(pos.X,floor,pos.Z));
                dc.DrawLine(new Pen(selected?Brushes.Orange:muted,1){DashStyle=DashStyles.Dot},q,foot);
                dc.DrawEllipse(null,new Pen(selected?Brushes.Orange:muted,1),foot,3,3);
            }
            var forward=new Vector3(item.Pose.ForwardX,item.Pose.ForwardY,item.Pose.ForwardZ);
            if(item.TargetKind==CameraRouteLook.Fixed&&_display.Target is {} t&&Vector3.DistanceSquared(t.Position,pos)>.0001f)forward=Vector3.Normalize(t.Position-pos);
            if(item.TargetKind==CameraRouteLook.Player&&_targetRows?.FirstOrDefault(r=>r.Entry.SessionIdentity==item.PlayerIdentity) is {} person){
                var targetPosition=new Vector3(person.Entry.X,person.Entry.Y+item.PlayerHeight,person.Entry.Z);
                if(Vector3.DistanceSquared(targetPosition,pos)>.0001f)forward=Vector3.Normalize(targetPosition-pos);
            }
            Arrow(dc,q,Project(V(pos)+V(forward)*arrowLength),selected?Brushes.Orange:Brushes.DodgerBlue,selected?2.5:1.5);
            if(selected&&_display.Target is {} aim&&item.TargetKind==CameraRouteLook.Fixed)dc.DrawLine(new Pen(Brushes.Orange,1){DashStyle=DashStyles.Dash},q,Project(aim.Position));
            DrawCameraModel(dc,pos,forward,item.Pose.Roll,selected?Color.FromRgb(255,182,61):Color.FromRgb(90,160,215));
            string number=(Array.IndexOf(_display.Points,item)+1).ToString(CultureInfo.InvariantCulture);
            Text(dc,number,new Point(q.X+16,q.Y+8),foreground,12);
            if(selected)Text(dc,item.Name,new Point(q.X+19,q.Y-26),foreground,12);
        }
        if(_display.Target is {} target){var p=Project(target.Position);dc.DrawEllipse(Brushes.Orange,new Pen(Brushes.DarkOrange,2),p,9,9);Text(dc,"固定目标 · 可拖动",new Point(p.X+13,p.Y+3),foreground,11);}
        if(_progress.Active){var cursor=Project(PlaybackPosition(_route,_progress.Seconds));dc.DrawEllipse(Brushes.LimeGreen,new Pen(Brushes.DarkGreen,1),cursor,5,5);}
        DrawSpatial(dc,foreground,muted,arrowLength);
        // A screen-space orientation triad conveys vertical depth even on a flat route.
        var anchor=new Point(44,ActualHeight-42);var right=Right;var up=Up;
        foreach(var (axis,label,color) in new[]{(new Vector3D(1,0,0),"X",Brushes.IndianRed),(new Vector3D(0,1,0),"Y",Brushes.MediumSeaGreen),(new Vector3D(0,0,1),"Z",Brushes.DodgerBlue)}){
            var end=anchor+new Vector(Vector3D.DotProduct(axis,right)*26,-Vector3D.DotProduct(axis,up)*26);Arrow(dc,anchor,end,color,2);Text(dc,label,end+new Vector(3,-7),color,10);}
        Text(dc,$"网格 {spacing:0.###} 单位 · {(CanPickPlayers?"点击人物选择":MoveMode==0?"拖动：水平 X/Z":"拖动：升降 Y")}",new Point(12,10),muted,11);
        if(Dragging)Text(dc,$"{(_moved?"松开保存 · Esc 取消":"拖动修改位置")}   X {_draft.X:0.##}  Y {_draft.Y:0.##}  Z {_draft.Z:0.##}",new Point(92,ActualHeight-25),foreground,11);
    }
    private FormattedText Formatted(string text,Brush brush,double size)=>new(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,new Typeface("Microsoft YaHei UI"),size,brush,VisualTreeHelper.GetDpi(this).PixelsPerDip);
    private void Text(DrawingContext dc,string text,Point p,Brush brush,double size)=>dc.DrawText(Formatted(text,brush,size),p);
    private static void Arrow(DrawingContext dc,Point a,Point b,Brush brush,double width)
    {
        var delta=b-a;if(delta.Length<1)return;dc.DrawLine(new Pen(brush,width),a,b);delta.Normalize();var side=new Vector(-delta.Y,delta.X);
        dc.DrawLine(new Pen(brush,width),b,b-delta*6+side*3);dc.DrawLine(new Pen(brush,width),b,b-delta*6-side*3);
    }
    internal static Vector3 PlaybackPosition(CameraRoute route,double seconds)
    {
        if(route.Points.Length==0)return Vector3.Zero;
        double remaining=seconds;Vector3 p=CameraRoute.V(route.Points[^1].Pose);
        for(int i=0;i<route.Points.Length;i++){
            var point=route.Points[i];if(remaining<point.Hold)return CameraRoute.V(point.Pose);remaining-=point.Hold;
            if(i+1==route.Points.Length)break;
            if(remaining<point.Duration)return point.Path==CameraRoutePath.Cut?CameraRoute.V(point.Pose):route.SamplePosition(i,(float)(remaining/point.Duration));
            remaining-=point.Duration;
        }return p;
    }
}

using System.Numerics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task ManualFocusTargetUi(CameraPage session,CameraMotionPage page,CameraRouteViewport viewport,FakeCamera native,GameProcessIdentity account)
    {
        var manualDistance=(Slider)page.FindName("FocusDistanceSlider");
        var routeDistance=(Slider)page.FindName("RouteTargetDistance");
        Check(manualDistance.Value==50&&routeDistance.Value==50,"manual and keyframe focus distances both initialize to fifty");
        routeDistance.Value=75.1;
        Check(Math.Abs(manualDistance.Value-75.1)<.001,"route distance edits synchronize the manual slider");
        manualDistance.Value=50;
        await Wait(()=>native.Motion.FocusDistance==50);
        Check(routeDistance.Value==50,"manual distance edits synchronize the keyframe slider");
        native.ObservedFocus=new(native.Map,32,35,80);
        session.SetMotion(session.MotionControls.Settings with{FixedPoint=true});
        await Wait(()=>session.ManualFocusPoint==native.ObservedFocus);
        var original=session.ManualFocusPoint;
        var x=(TextBox)page.FindName("FocusTargetXInput");var y=(TextBox)page.FindName("FocusTargetYInput");var z=(TextBox)page.FindName("FocusTargetZInput");
        Check(x.Text=="32"&&y.Text=="35"&&z.Text=="80"&&x.IsEnabled,
            "XYZ fields show the observed world target instead of recalculating a ray every camera sample");
        void Commit()=>x.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(page),0,Key.Enter){RoutedEvent=Keyboard.KeyDownEvent});
        x.Text="40.5";y.Text="36";z.Text="82";Commit();
        await Wait(()=>native.Motion.FocusTarget?.X==40.5f);
        var typed=session.ManualFocusPoint;
        Check(typed==new CameraRouteTarget(native.Map,40.5f,36,82),"typing XYZ publishes an explicit world target through the worker");
        x.Text="NaN";Commit();Check(session.ManualFocusPoint==typed,"invalid coordinate input preserves the previous target");
        x.Text="40.5";Commit();
        viewport.Fit();var start=viewport.Project(typed.Position);
        Check(viewport.HitTarget(start)&&viewport.BeginTargetDrag(start),"manual 3D preview exposes the fixed target for direct picking");
        viewport.MovePointDrag(start+new System.Windows.Vector(32,-16));var draft=viewport.DraftPosition;
        await Task.Delay(320);
        Check(viewport.Dragging&&ReferenceEquals(typed,session.ManualFocusPoint),"stable world-coordinate readbacks preserve an in-progress manual drag");
        await Wait(()=>native.Motion.FocusTarget?.Position==draft);
        var manualDistanceText=(TextBlock)page.FindName("FocusDistanceText");
        var observedPose=session.SpatialPreview.Pose!;
        Check(viewport.LiveCameraPosition==new Vector3(observedPose.X,observedPose.Y,observedPose.Z)
            &&Math.Abs(session.ManualFocusDistance-Vector3.Distance(draft,new Vector3(observedPose.X,observedPose.Y,observedPose.Z)))<.001
            &&Math.Abs(manualDistance.Value-session.ManualFocusDistance)<.11
            &&manualDistanceText.Text==session.ManualFocusDistance.ToString("0.0")+" 游戏单位"
            &&x.Text==draft.X.ToString("R")&&y.Text==draft.Y.ToString("R")&&z.Text==draft.Z.ToString("R"),
            "manual target drag publishes its live XYZ and refreshes measured drone-to-target distance");
        viewport.EndPointDrag(true);await Wait(()=>native.Motion.FocusTarget?.Position==draft);
        Check(session.ManualFocusPoint?.Position==draft&&draft.Y==typed.Y,"manual horizontal drag commits world XZ without changing height");
        var moved=session.ManualFocusPoint;
        viewport.SetMoveMode(1);start=viewport.Project(moved.Position);viewport.BeginTargetDrag(start);
        viewport.MovePointDrag(start+new System.Windows.Vector(0,-24));viewport.EndPointDrag(true);
        var raised=session.ManualFocusPoint;await Wait(()=>native.Motion.FocusTarget==raised);
        Check(raised.Y>moved.Y&&raised.X==moved.X&&raised.Z==moved.Z,"manual height drag edits only Y");
        start=viewport.Project(raised.Position);viewport.BeginTargetDrag(start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-24));viewport.EndPointDrag(false);
        await Wait(()=>native.Motion.FocusTarget?.Position==raised.Position);
        Check(ReferenceEquals(raised,session.ManualFocusPoint)&&native.Motion.FocusTarget?.Position==raised.Position,
            "canceling manual target movement restores the game marker and preserves XYZ");
        Check(!session.SetManualFocusPoint(Vector3.Zero,original),"a stale manual edit cannot overwrite a newer target");
        viewport.BeginTargetDrag(start);viewport.MovePointDrag(start+new System.Windows.Vector(0,-24));
        session.Select(account with{ProcessId=account.ProcessId+10});viewport.EndPointDrag(true);
        Check(!viewport.Dragging&&session.ManualFocusPoint==null&&!session.SetManualFocusPoint(Vector3.Zero,raised),
            "account switching cancels the manual drag and rejects its stale commit");
        session.Select(account);await Wait(()=>session.ManualFocusPoint==raised);
        session.SetMotion(session.MotionControls.Settings with{FixedPoint=false});
        await Wait(()=>!native.Motion.FixedPoint);
        Check(session.ManualFocusPoint==null&&!viewport.HitTarget(viewport.Project(raised.Position)),"disabling fixed focus removes its preview target");
        Render(page,"manual-fixed-target-xyz-light");
    }
}

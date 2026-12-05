using System.Windows;
using System.Windows.Input;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static void FreeCurveUi(ToneCurveEditor live)
    {
        // Separate editor exercises keyboard and cancellation without changing
        // the live account used by the remaining UI regressions.
        var editor=new ToneCurveEditor();editor.Measure(new Size(600,260));editor.Arrange(new Rect(0,0,600,260));
        var plot=new Rect(32,12,552,216);var scope=new object();int commits=0;
        editor.CurveChanged+=_=>commits++;
        Point At(double x,double y)=>new(plot.X+plot.Width*x,plot.Bottom-plot.Height*y);
        void Key(Key key)=>editor.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(live),Environment.TickCount,key){RoutedEvent=Keyboard.KeyDownEvent});
        editor.Show(CameraProfessional.Default,0,scope);
        Check(!editor.BeginDrag(At(.25,.85)) && editor.Curve.Count==2 && commits==0,"blank curve plot clicks never move the nearest node");
        Check(editor.BeginDrag(At(.333,.333)),"clicking arbitrary curve location inserts a new editable point");
        editor.DragTo(At(.4,.7));editor.CancelEdit();
        Check(editor.Curve.Count==2 && commits==0,"Escape or capture cancellation removes an uncommitted inserted point");
        editor.BeginDrag(At(.333,.333));editor.EndDrag(At(.4,.7));
        Check(editor.Curve.Count==3 && editor.Curve.Points[1]==new CameraCurvePoint(400,700) && commits==1,"arbitrary insertion and drag commits one new point");
        var before=editor.Curve;editor.BeginDrag(At(.4,.7));editor.EndDrag(At(.4,.7));
        Check(editor.Curve==before && commits==1,"clicking an existing point selects without moving or publishing");
        Key(System.Windows.Input.Key.Delete);
        Check(editor.Curve==CameraToneCurve.Identity && commits==2,"Delete removes only selected interior point");
        editor.BeginDrag(At(0,0));editor.EndDrag(At(0,0));Key(System.Windows.Input.Key.Delete);
        Check(editor.Curve.Count==2 && commits==2,"Delete keeps the black endpoint");
        editor.BeginDrag(At(1,1));editor.EndDrag(At(1,1));Key(System.Windows.Input.Key.Delete);
        Check(editor.Curve.Count==2 && commits==2,"Delete keeps the white endpoint");
        editor.Show(CameraProfessional.Default with{RedCurve=CurveFixtures.Dense},1,scope);
        var dense=editor.Curve;float x=.01f;var at=At(x,dense.Evaluate(x));
        Check(!editor.BeginDrag(at) && editor.Curve==dense && commits==2,"full curve refuses additional points without losing data");
        editor.Show(CameraProfessional.Default,2,new object());Key(System.Windows.Input.Key.Delete);Key(System.Windows.Input.Key.Up);
        Check(editor.Curve.Count==2 && commits==2,"switching channel and account clears stale point selection");
    }
}

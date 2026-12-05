using System.Windows;
using System.Windows.Input;
using WpfApp1;

internal static partial class Program
{
    private static void HslWheelUi(HslWheel live)
    {
        foreach(var kind in Enum.GetValues<HslWheelKind>())
        {
            int limit=kind==HslWheelKind.Hue?180:100;
            var wheel=new HslWheel{Kind=kind,Minimum=-limit,Maximum=limit};
            wheel.Measure(new Size(210,190));wheel.Arrange(new Rect(0,0,210,190));
            var scope=new object();wheel.Show(0,scope);int commits=0;
            wheel.ValueChanged+=(_,_)=>commits++;
            Point At(double angle) {double a=angle*Math.PI/180;return new Point(105+79*Math.Sin(a),95-79*Math.Cos(a));}
            double sweep=kind==HslWheelKind.Hue?360:270;
            Check(!wheel.BeginDrag(new Point(105,95)) && !wheel.BeginDrag(new Point(double.NaN,95)),"wheel rejects center and invalid pointer input: "+kind);
            Check(wheel.BeginDrag(At(0)),"HSL wheel begins dragging on its ring: "+kind);
            for(int i=0;i<250;i++){wheel.DragTo(At(i/249d*sweep/4));wheel.Show(0,scope);}
            Check(commits==0 && wheel.Value==0 && wheel.DisplayValue==limit/2 && wheel.IsEditing,"250 wheel packets and status polls keep a local preview without compiling transient effects: "+kind);
            wheel.EndDrag(At(sweep/4));
            Check(commits==1 && wheel.Value==limit/2 && !wheel.IsEditing,"wheel mouse release commits the selected signed HSL value once: "+kind);
            wheel.BeginDrag(At(0));wheel.DragTo(At(-sweep/4));wheel.CancelEdit();
            Check(commits==1 && wheel.Value==limit/2 && wheel.DisplayValue==limit/2,"cancelled wheel drag restores the original readout without changing camera settings: "+kind);
            wheel.BeginDrag(At(0));wheel.DragTo(At(-sweep/4));wheel.Show(limit/2,new object());wheel.EndDrag(At(-sweep/4));
            Check(commits==1 && wheel.Value==limit/2 && !wheel.IsEditing,"account change cancels wheel preview and prevents stale publication: "+kind);
            wheel.BeginDrag(At(0));wheel.DragTo(At(-sweep/4));wheel.Show(0,scope);wheel.EndDrag(At(-sweep/4));
            Check(commits==2 && wheel.Value==0 && !wheel.IsEditing,"new external settings cancel an obsolete wheel gesture: "+kind);
            wheel.BeginDrag(At(sweep/2));wheel.EndDrag(At(sweep/2));
            Check(wheel.Value==limit,"wheel reaches upper HSL bound: "+kind);
            wheel.BeginDrag(At(-sweep/2));wheel.EndDrag(At(-sweep/2));
            Check(wheel.Value==-limit,"wheel reaches lower HSL bound: "+kind);
            void Key(Key key)=>wheel.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(live),Environment.TickCount,key){RoutedEvent=Keyboard.KeyDownEvent});
            Key(System.Windows.Input.Key.Home);Key(System.Windows.Input.Key.Up);
            Check(wheel.Value==1,"wheel supports neutral reset and keyboard fine adjustment: "+kind);
            wheel.BeginDrag(At(0));wheel.DragTo(At(sweep/4));wheel.IsEnabled=false;
            Check(wheel.Value==1 && !wheel.IsEditing && !wheel.BeginDrag(At(0)),"disabled professional mode cancels and gates wheel editing: "+kind);
        }
    }
}

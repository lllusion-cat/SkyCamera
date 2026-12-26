using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Controls;
using WpfApp1;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern int ReleaseDC(nint window,nint dc);
    [System.Runtime.InteropServices.DllImport("gdi32.dll")] private static extern uint GetPixel(nint dc,int x,int y);
    private static int SampleWall(CameraMonitorTile tile)
    {
        var screen=tile.Screen;
        var colors=new HashSet<uint>();
        var dc=GetDC(0);
        try
        {
            for(int i=1;i<10;i++) for(int j=1;j<6;j++)
            {
                var p=screen.PointToScreen(new Point(screen.ActualWidth*i/10,screen.ActualHeight*j/6));
                uint pixel=GetPixel(dc,(int)p.X,(int)p.Y);
                if(pixel!=uint.MaxValue) colors.Add(pixel);
            }
        }
        finally {ReleaseDC(0,dc);}
        return colors.Count;
    }
    private static async Task WallUi()
    {
        var path=Path.Combine(Output,Guid.NewGuid().ToString("N"),"wall.json");
        var wall=new CameraMonitorWall(path);
        var host=new Window {Width=1024,Height=650,Content=wall,ShowActivated=false};
        var windows=new List<Window>();
        try
        {
            var sources=new List<MonitorSource>();
            for(int i=0;i<9;i++)
            {
                var source=new Window {Width=240,Height=140,Title=$"Test {i}",Content=new TextBlock {Text=$"Source {i}"},ShowActivated=false,ShowInTaskbar=false,Left=-600,Top=20};
                windows.Add(source); source.Show();
                sources.Add(new MonitorSource(i+1,i+50,new WindowInteropHelper(source).Handle));
            }
            wall.Discover=()=>sources.ToArray(); host.Show(); await Wait(()=>wall.Slots[0].Sources.Items.Count==10);
            wall.LayoutChoice.SelectedIndex=3;
            for(int i=0;i<9;i++) wall.Slots[i].Sources.SelectedIndex=i+1;
            wall.Slots[8].Alias.Text="远景";
            await Task.Delay(150);
            foreach(int layout in new[]{3,0,1,2,3})
            {
                wall.LayoutChoice.SelectedIndex=layout;
                await Task.Delay(100);
                int n=new[]{2,4,6,9}[layout];
                Check(wall.Slots.Count(t=>t.Live)==n && wall.Tiles.Columns*wall.Tiles.Rows==n,$"DWM layout {n} releases hidden sources");
            }
            Render(host,"monitor-nine");
            wall.Slots[0].Sources.SelectedIndex=9;
            Check(wall.Slots[0].Alias.Text=="远景" && wall.Slots[8].Source==sources[0],"moving a source swaps its label and prevents duplicates");
            sources[8]=sources[8] with{ Started=222 };
            await wall.RefreshAsync();
            Check(!wall.Slots[0].Live && wall.Slots[0].Source==null,"reused process IDs never inherit live views");
            host.Content=null; await Task.Delay(80);
            Check(!wall.Slots.Any(t=>t.Live),"leaving the wall releases every thumbnail");
            var loaded=new CameraMonitorWall(path);
            Check(loaded.LayoutChoice.SelectedIndex==3 && loaded.Slots[0].Seat.Name=="远景","persist layout and per-account label");
            var actual=MonitorSource.Discover();
            if(Environment.GetEnvironmentVariable("SKYCAMERA_TEST_LIVE_WALL")=="1" && actual.Any(a=>!a.Minimized))
            {
                host.WindowStartupLocation=WindowStartupLocation.Manual;
                host.Left=30; host.Top=30; host.Topmost=true;
                host.Content=loaded;
                await Wait(()=>loaded.Slots[0].Sources.Items.Count>=3);
                loaded.LayoutChoice.SelectedIndex=0;
                int count=0;
                foreach(var s in actual.Where(a=>!a.Minimized).Take(2)) loaded.Slots[count++].Sources.SelectedItem=s;
                await Wait(()=>loaded.Slots.Count(t=>t.Live)==count);
                Check(loaded.Slots.Count(t=>t.Live)==count,$"real Sky windows registered via DWM: {count}");
                await Task.Delay(480);
                for(int i=0;i<count;i++)
                {
                    int colors=SampleWall(loaded.Slots[i]);
                    Check(colors>3,$"visible DWM game image {i+1}, sampled distinct colors: {colors}");
                }
            }
        }
        finally { host.Close();foreach(var w in windows) w.Close(); }
    }
}

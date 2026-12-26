#nullable enable
using System.Windows;
using System.Windows.Controls;

namespace WpfApp1;
public partial class CameraMonitorPage : Page
{
    internal CameraMonitorWall Wall { get; } = new();
    private Window? floating;

    internal CameraMonitorPage()
    {
        InitializeComponent();
        MonitorDock.Content = Wall;
        Wall.PopOut.Click += (_, _) => ToggleWindow();
    }

    private void DockAgain(object sender,RoutedEventArgs e)=>floating?.Close();
    private void ToggleWindow()
    {
        if (floating!=null) { floating.Close(); return; }
        MonitorDock.Content=null;
        BringBack.Visibility=Visibility.Visible;
        Wall.PopOut.Content="移回主窗口";
        Wall.Margin=new Thickness(12);
        floating=new Window { Title="SkyCamera · 机位监视窗口", Owner=Window.GetWindow(this),
            Width=1060, Height=684, MinWidth=720, MinHeight=460, Content=Wall,
            WindowStartupLocation=WindowStartupLocation.CenterOwner };
        floating.SetResourceReference(BackgroundProperty,"SolidBackgroundFillColorBaseBrush");
        floating.SetResourceReference(ForegroundProperty,"TextFillColorPrimaryBrush");
        floating.Closed+=(_,_)=>{
            floating!.Content=null;
            floating=null;
            Wall.Margin=default;
            Wall.PopOut.Content="独立窗口";
            BringBack.Visibility=Visibility.Collapsed;
            MonitorDock.Content=Wall;
        };
        floating.Show();
    }
}

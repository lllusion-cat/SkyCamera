#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WpfApp1;

internal sealed record MonitorSeat(string Name="", int Pid=0, long Started=0)
{
    internal bool Matches(MonitorSource source) => Pid==source.Pid && Started==source.Started;
}

public partial class CameraMonitorTile : UserControl
{
    private readonly MonitorThumbnail image=new();
    private bool binding;
    internal MonitorSeat Seat { get; private set; } = new();
    internal MonitorSource? Source { get; private set; }
    internal bool Live => image.Active;
    internal event Action<CameraMonitorTile,MonitorSource?>? Selected;
    internal event Action? Renamed;
    internal CameraMonitorTile(int index,MonitorSeat seat)
    {
        InitializeComponent();
        Seat=seat;
        Alias.PlaceholderText=$"机位 {index+1:00}";
        Alias.Text=seat.Name;
        Alias.TextChanged+=(_,_)=>{ Seat=Seat with{Name=Alias.Text}; Renamed?.Invoke(); };
        Sources.SelectionChanged+=(_,_)=>{
            if(!binding && Sources.SelectedIndex>=0 && (Sources.SelectedIndex==0 || Sources.SelectedItem is MonitorSource))
                Selected?.Invoke(this,Sources.SelectedItem as MonitorSource);
        };
        IsVisibleChanged+=(_,_)=>Draw();
        Unloaded+=(_,_)=>image.Dispose();
    }
    internal void Bind(MonitorSource[] list,MonitorSource? choice=null,bool replace=false)
    {
        if(replace) Seat=Seat with{Pid=choice?.Pid??0,Started=choice?.Started??0};
        Source=list.FirstOrDefault(Seat.Matches);
        binding=true;
        try
        {
            Sources.Items.Clear();
            Sources.Items.Add("选择账号");
            foreach(var s in list) Sources.Items.Add(s);
            if(Source==null && Seat.Pid!=0) Sources.Items.Add($"离线 · {Seat.Pid}");
            Sources.SelectedIndex=Source!=null?Sources.Items.IndexOf(Source):Seat.Pid==0?0:Sources.Items.Count-1;
            Sources.ToolTip=Sources.SelectedItem?.ToString();
        }
        finally { binding=false; }
        Draw();
    }
    internal void Draw()
    {
        if(!IsVisible || !IsLoaded || Source==null || Source.Minimized)
        {
            image.Dispose();
            Hint.Text=Source!=null?"窗口已最小化 · 双击还原":Seat.Pid!=0?"账号已离线，请重新选择":"在上方选择账号";
            return;
        }
        Hint.Text=image.Show(Screen,Source.Window)?"":"预览不可用 · 请检查窗口状态";
    }
    private void KeyActivate(object sender,KeyEventArgs e) { if(e.Key==Key.Enter) Activate(); }
    private void OpenSource(object sender,MouseButtonEventArgs e)
    {
        if(e.ClickCount==2) { e.Handled=true; Activate(); }
    }
    private void Activate()
    {
        if(Source==null) Sources.IsDropDownOpen=true;
        else if(!Source.Activate()) System.Media.SystemSounds.Beep.Play();
    }
}

#nullable enable
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace WpfApp1;

public partial class CameraMonitorWall : UserControl
{
    private sealed record Settings(int Layout, MonitorSeat[] Seats);
    private readonly string path;
    private readonly DispatcherTimer scan = new(){ Interval=TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer save = new(){ Interval=TimeSpan.FromMilliseconds(400) };
    internal Func<MonitorSource[]> Discover=MonitorSource.Discover;
    internal readonly CameraMonitorTile[] Slots;
    private MonitorSource[] sources=[];
    private bool scanning, dirty, initialized;
    private int capacity;
    private const string Help="选择账号后可在左侧改名。双击画面可将游戏窗口切到前台。";
    internal CameraMonitorWall(string? settingsPath=null)
    {
        InitializeComponent();
        path=settingsPath??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SkySaki","SkyCamera","monitor-wall.json");
        Settings? settings=null;
        Status.Text=Help;
        try { if(File.Exists(path)) settings=JsonSerializer.Deserialize<Settings>(File.ReadAllText(path)); }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or JsonException) { Status.Text="无法读取上次的监视布局，已采用默认布局。"; }
        Slots=Enumerable.Range(0,9).Select(i=>new CameraMonitorTile(i,settings?.Seats?.ElementAtOrDefault(i)??new())).ToArray();
        foreach(var tile in Slots)
        {
            tile.Selected+=Assign;
            tile.Renamed+=Changed;
            tile.Bind(sources);
            Tiles.Children.Add(tile);
        }
        LayoutChoice.SelectedIndex=settings?.Layout is >=0 and <4 ? settings.Layout : 0;
        initialized=true;
        scan.Tick+=async (_,_)=>await RefreshAsync();
        save.Tick+=(_,_)=>Save();
        Loaded+=(_,_)=>VisibilityChanged();
        IsVisibleChanged+=(_,_)=>VisibilityChanged();
        Unloaded+=(_,_)=>{ scan.Stop(); Save(); };
        // 调整大小、切换 DPI 和导航栏展开时都可能改变物理坐标。
        Tiles.LayoutUpdated+=(_,_)=>{ if(IsVisible && IsLoaded) Draw(); };
    }
    private void VisibilityChanged()
    {
        if(IsVisible && IsLoaded) { scan.Start(); _=RefreshAsync(); }
        else { scan.Stop(); Save(); }
    }
    private void ChooseLayout(object sender,SelectionChangedEventArgs e)
    {
        (int columns,int rows)=LayoutChoice.SelectedIndex switch {1=>(2,2),2=>(3,2),3=>(3,3),_=>(2,1)};
        Tiles.Columns=columns; Tiles.Rows=rows;
        capacity=columns*rows;
        for(int i=0;i<Slots.Length;i++) Slots[i].Visibility=i<capacity?Visibility.Visible:Visibility.Collapsed;
        CountSources();
        if(initialized) Changed();
    }
    private void Draw() { for(int i=0;i<capacity;i++) Slots[i].Draw(); }
    private void CountSources()=>Counter.Text=$"本机 {sources.Length} 个窗口  ·  已选 {Slots.Take(capacity).Count(t=>t.Source!=null)} / {capacity}";
    internal async Task RefreshAsync()
    {
        if(scanning) return;
        scanning=true;
        try
        {
            var found=await Task.Run(Discover);
            if (!IsLoaded || !IsVisible) return;
            if(!found.SequenceEqual(sources) && !Slots.Any(t=>t.Sources.IsDropDownOpen))
            {
                sources=found;
                foreach(var tile in Slots) tile.Bind(sources);
                CountSources();
            }
            Draw();
        }
        catch(Exception e) when(e is InvalidOperationException or System.ComponentModel.Win32Exception)
        { Status.Text="无法刷新游戏窗口："+e.Message; }
        finally { scanning=false; }
    }
    private void Assign(CameraMonitorTile tile,MonitorSource? source)
    {
        if(source!=null && Slots.FirstOrDefault(t=>t!=tile && t.Source==source) is {} old)
        {
            var name=old.Alias.Text;
            old.Alias.Text=tile.Alias.Text;
            tile.Alias.Text=name;
            old.Bind(sources,tile.Source,true);
        }
        tile.Bind(sources,source,true);
        CountSources(); Changed();
    }
    private void Fill(object sender,RoutedEventArgs e)
    {
        var available=new Queue<MonitorSource>(sources.Where(s=>!Slots.Any(t=>t.Source==s)));
        foreach(var tile in Slots.Take(capacity))
            if(tile.Seat.Pid==0 && available.TryDequeue(out var source)) Assign(tile,source);
        Status.Text=sources.Length==0?"未发现游戏窗口，请先启动游戏。":Help;
    }
    private void Changed() { dirty=true; save.Stop(); save.Start(); }
    private void Save()
    {
        save.Stop();
        if(!dirty) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path+".tmp",JsonSerializer.Serialize(new Settings(LayoutChoice.SelectedIndex,Slots.Select(t=>t.Seat).ToArray())));
            File.Move(path+".tmp",path,true);
            dirty=false;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException) { Status.Text="监视配置保存失败："+e.Message; }
    }
}

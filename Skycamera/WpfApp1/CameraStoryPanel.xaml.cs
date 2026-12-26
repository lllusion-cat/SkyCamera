#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy.Camera;

namespace WpfApp1;
public partial class CameraStoryPanel : UserControl
{
    private CameraPage? session;
    private StoryBoard? board;
    private bool updating;
    private StoryKey? selected;
    private string? error;
    private Guid? playingBoard;
    private bool playingAll;
    private readonly Dictionary<int,Guid> markerIds=new();
    private int TimeMs=>(int)Math.Round(CursorTime.Value);
    public CameraStoryPanel()
    {
        InitializeComponent(); Track.ItemsSource=StoryClip.Titles; Track.SelectedIndex=0;
        Preview.IsSpatialPreview=true; Preview.MinHeight=0;
    }
    internal void Connect(CameraPage page){session=page;Refresh();}
    internal void Refresh()
    {
        if(session==null||Visibility!=Visibility.Visible||updating)return;
        updating=true;
        try {
            var spatial=session.SpatialPreview;var state=session.Routes;
            if(!ReferenceEquals(board,session.Story)){
                bool reset=board?.Current.Id!=session.Story?.Current.Id;
                board=session.Story;error=null; ClipList.ItemsSource=board?.Clips;ClipList.SelectedIndex=board?.Index??-1;
                ClipName.Text=board?.Current.Name??""; LengthBox.Text=board==null?"":(board.Current.Length/1000d).ToString("0.###");
                CursorTime.Maximum=board?.Current.Length??0;if(reset){CursorTime.Value=0;markerIds.Clear();}
                ShowTime();
            }
            int count=board?.Current.Keys.Count(k=>k.Track==Track.SelectedIndex)??0;
            TrackSummary.Text=$"{Track.SelectedItem}  ·  {count} 个关键帧";
            CursorTime.IsEnabled=board!=null;
            bool ready=session.CanRecordStory,has=board?.Current.Start!=null;
            Tools.IsEnabled=Editor.IsEnabled=session.CanEditStory;
            Inspector.IsEnabled=has;Undo.IsEnabled=session.CanUndoStory;Redo.IsEnabled=session.CanRedoStory;
            Capture.IsEnabled=ready;Single.IsEnabled=AllClips.IsEnabled=ready&&has;
            Stop.IsEnabled=state.Progress.Active&&!state.Busy;
            Empty.Text=!has?"空镜头 · 进入无人机后记录当前机位":board!.Current.Start!.Map==spatial.Pose?.Map?"":"此机位来自其他地图或尚未连接";
            Preview.UpdateSpatial(spatial.Scope,spatial.Route?spatial.Rows:[],spatial.Pose);
            if(!state.Progress.Active&&!state.Busy)playingBoard=null;
            if(state.Progress.Active&&board!=null&&playingBoard==board.Current.Id){
                int elapsed=(int)Math.Round(state.Progress.Seconds*1000);
                var (index,local)=board.Locate(elapsed+(playingAll?0:board.Offset));
                Notice.Text=$"试飞中 · {board.Clips[index].Name} · 本镜 {local/1000d:0.00} 秒 · 已播放 {state.Progress.Seconds:0.00} 秒";
            } else Notice.Text=error??(state.Progress.Active?$"试飞中 · {state.Progress.Seconds:0.00} 秒":session.StoryMessage);
        } finally { updating=false; }
    }
    private void ShowTime()
    {
        selected=null; Marks.Children.Clear();
        if(board==null){KeyValue.Clear();KeyTime.Clear();Clock.Text="";Preview.Update(CameraRoute.Empty,null,false,new());return;}
        var c=board.Current;int t=TimeMs,track=Track.SelectedIndex;
        Clock.Text=$"本镜 {t/1000d:0.000} / {c.Length/1000d:0.###} s    全片 {(board.Offset+t)/1000d:0.000} / {board.Clips.Sum(x=>x.Length)/1000d:0.###} s";
        if(c.Start==null||track<0){AutoKey.IsChecked=true;RemoveKey.IsEnabled=false;KeyValue.Clear();KeyTime.Clear();Preview.Update(CameraRoute.Empty,null,false,new());return;}
        selected=c.Keys.FirstOrDefault(k=>k.Track==track&&k.Milliseconds==t);
        AutoKey.IsChecked=(c.AutoMask&(1<<track))!=0;
        KeyTime.Text=(t/1000d).ToString("0.###"); KeyValue.Text=(selected?.Value??StoryClip.Values(c.Sample(t))[track]).ToString("G8");
        Ease.SelectedIndex=(int)(selected?.Ease??StoryEase.Smooth);RemoveKey.IsEnabled=selected!=null;
        SaveKey.Content=selected==null?"添加关键帧":"更新关键帧";
        DrawMarks();
        if(markerIds.Count>256)markerIds.Clear();
        Guid Marker(int ms){if(!markerIds.TryGetValue(ms,out var id))markerIds[ms]=id=Guid.NewGuid();return id;}
        var samples=c.Keys.Select(k=>k.Milliseconds).Distinct().Where(x=>x!=t).Take(CameraRoute.MaximumPoints-1).Append(t).Order()
            .Select(ms=>new CameraRoutePoint(Marker(ms),$"{ms/1000d:0.###} s",c.Start.Map,c.Sample(ms),Path:CameraRoutePath.Straight)).ToArray();
        Preview.Update(new(samples),Marker(t),false,new());
    }
    private void DrawMarks()
    {
        Marks.Children.Clear();if(board==null)return;
        var clip=board.Current;
        double startX=0;
        foreach(var k in clip.Keys.Where(k=>k.Track==Track.SelectedIndex)){
            var mark=new TextBlock {Text=k==selected?"◆":"◇",FontSize=19,Cursor=Cursors.Hand,ToolTip=$"{k.Milliseconds/1000d:0.###} s · {k.Value:G6}"};
            Canvas.SetLeft(mark,Marks.ActualWidth*k.Milliseconds/clip.Length-8);
            mark.MouseLeftButtonDown+=(_,e)=>{startX=e.GetPosition(Marks).X;mark.CaptureMouse();e.Handled=true;};
            mark.MouseMove+=(_,e)=>{if(mark.IsMouseCaptured)Canvas.SetLeft(mark,Math.Clamp(e.GetPosition(Marks).X,0,Marks.ActualWidth)-8);};
            mark.MouseLeftButtonUp+=(_,e)=>{
                if(!mark.IsMouseCaptured)return;mark.ReleaseMouseCapture();
                if(board?.Current!=clip||Marks.ActualWidth<1)return;
                int ms=(int)Math.Round(Math.Clamp(e.GetPosition(Marks).X/Marks.ActualWidth,0,1)*clip.Length/100)*100;
                ms=Math.Min(ms,clip.Length);
                if(Math.Abs(e.GetPosition(Marks).X-startX)>SystemParameters.MinimumHorizontalDragDistance&&Math.Abs(ms-k.Milliseconds)>=100&&session!.CanEditStory&&!clip.Keys.Any(x=>x.Track==k.Track&&x.Milliseconds==ms))
                    Change(clip with{Keys=clip.Keys.Select(x=>x==k?k with{Milliseconds=ms}:x).ToArray()});
                else ms=k.Milliseconds;
                CursorTime.Value=ms;DrawMarks();
            };
            Marks.Children.Add(mark);
        }
    }
    private void Change(StoryClip clip)=>session!.ChangeStory(board!,board!.Replace(clip));
    private void ResizeTimeline(object s,SizeChangedEventArgs e)=>DrawMarks();
    private void SelectClip(object s,SelectionChangedEventArgs e){if(!updating&&board!=null&&ClipList.SelectedIndex>=0)session!.ChangeStory(board,board with{Index=ClipList.SelectedIndex},true);}
    private void ArrangeClip(object s,RoutedEventArgs e){if(board!=null)session!.ChangeStory(board,board.Arrange((string)((Button)s).Tag));}
    private void History(object s,RoutedEventArgs e)=>session!.StoryHistory(s==Redo);
    private void SelectTrack(object s,SelectionChangedEventArgs e){if(!updating&&board!=null){ShowTime();Refresh();}}
    private void Seek(object s,RoutedPropertyChangedEventArgs<double> e){if(!updating&&board!=null)ShowTime();}
    private void Step(object s,RoutedEventArgs e)=>CursorTime.Value=Math.Clamp(TimeMs+int.Parse((string)((Button)s).Tag),0,CursorTime.Maximum);
    private void ToggleAuto(object s,RoutedEventArgs e){if(board!=null)Change(board.Current with{AutoMask=board.Current.AutoMask^(1<<Track.SelectedIndex)});}
    private static int ReadTime(TextBox box)=>double.TryParse(box.Text,out double d)&&d is >=0 and <=600?(int)Math.Round(d*1000):-1;
    private void ApplyClip(object s,RoutedEventArgs e){if(board!=null)Change(board.Current with{Name=ClipName.Text.Trim(),Length=ReadTime(LengthBox)});}
    private void SetKey(object s,RoutedEventArgs e)
    {
        if(board==null)return;error=null;
        var keys=board.Current.Keys.Where(k=>k!=selected).ToList();int ms=ReadTime(KeyTime);
        if(s!=RemoveKey){
            if(!float.TryParse(KeyValue.Text,out float value)){Notice.Text=error="请输入有效的数值。";return;}
            keys.Add(new(Track.SelectedIndex,ms,value,(StoryEase)Ease.SelectedIndex));
        }
        var before=board; Change(board.Current with{Keys=keys.ToArray()});
        if(before!=board&&s!=RemoveKey)CursorTime.Value=ms;
    }
    private void FileCommand(object s,RoutedEventArgs e)
    {
        if(board==null||session==null||!session.CanEditStory)return;
        var expected=board;
        bool open=((Button)s).Tag as string=="open";
        Microsoft.Win32.FileDialog picker=open?new Microsoft.Win32.OpenFileDialog {CheckFileExists=true}:new Microsoft.Win32.SaveFileDialog {OverwritePrompt=true};
        picker.Filter="SkyCamera 分镜工程 (*.skystory)|*.skystory";picker.DefaultExt=".skystory";
        try {
            if(picker.ShowDialog(Window.GetWindow(this))!=true||!ReferenceEquals(session.Story,expected))return;
            var file=new StoryStore(picker.FileName);
            if(open)session.ChangeStory(expected,file.Load(false));
            else {file.Save(expected);Notice.Text=error="已另存工程："+picker.FileName;}
        } catch(Exception ex){Notice.Text=error="分镜文件操作失败："+ex.Message;}
    }
    private void Run(object s,RoutedEventArgs e)
    {
        error=null;
        if(s==Stop)session!.QueueRoute(6);
        else if(board!=null){
            playingBoard=s==Capture?null:board.Current.Id;playingAll=s==AllClips;
            session!.RunStory(board,TimeMs,s==Capture?null:playingAll);
        }
    }
}

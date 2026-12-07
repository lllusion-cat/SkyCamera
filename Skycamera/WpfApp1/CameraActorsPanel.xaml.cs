#nullable enable
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraActorsPanel : UserControl
{
    // 保持行对象稳定；坐标刷新不重建列表，也不打断昵称输入或勾选。
    internal sealed class ActorRow : INotifyPropertyChanged
    {
        private CameraActorItem _item;
        private bool _editable;
        private int _index;
        internal ActorRow(CameraActorItem item){_item=item;}
        public string Uid=>_item.Uid;
        public string Name=>_item.Name;
        public bool Present=>_item.Present;
        public string Position=>_item.Position;
        public string Presence=>Present?"在场":"不在场";
        public int Index=>_index;
        public bool Starred=>_item.Starred;
        public bool RouteVisible=>_item.RouteVisible;
        public bool ManualVisible=>_item.ManualVisible;
        public bool Editable=>_editable;
        public event PropertyChangedEventHandler? PropertyChanged;
        internal void SetIndex(int index)
        {if(_index!=index){_index=index;PropertyChanged?.Invoke(this,new(nameof(Index)));}}
        internal void Update(CameraActorItem item,bool editable)
        {
            var old=_item;bool oldEdit=_editable;_item=item;_editable=editable;
            void Changed(string name)=>PropertyChanged?.Invoke(this,new(name));
            if(old.Name!=Name)Changed(nameof(Name));
            if(old.Position!=Position)Changed(nameof(Position));
            if(old.Present!=Present){Changed(nameof(Present));Changed(nameof(Presence));}
            if(old.Starred!=Starred)Changed(nameof(Starred));
            if(old.RouteVisible!=RouteVisible)Changed(nameof(RouteVisible));
            if(old.ManualVisible!=ManualVisible)Changed(nameof(ManualVisible));
            if(oldEdit!=editable)Changed(nameof(Editable));
        }
    }
    private readonly ObservableCollection<ActorRow> _rows=[];
    private CameraPage? _session;
    private GameProcessIdentity? _target;
    private bool _updating;
    internal CameraActorsPanel(CameraPage session):this()=>Connect(session);
    public CameraActorsPanel()
    {
        InitializeComponent();ActorList.ItemsSource=_rows;
        ActorPreview.IsSpatialPreview=true;ActorPreview.CanPickPlayers=true;
        ActorPreview.PlayerSelected+=SelectActor;
    }
    internal void Connect(CameraPage session){_session=session;Refresh();}
    internal void CancelInteraction()=>ActorPreview.CancelInteraction();
    internal void Refresh()
    {
        if(_session==null)return;
        _updating=true;
        try{
            if(_target!=_session.CurrentTarget){_rows.Clear();_target=_session.CurrentTarget;ActorPreview.SelectPlayer(null);}
            var state=_session.ActorState;
            var ids=state.Items.Select(a=>a.Uid).ToHashSet(StringComparer.Ordinal);
            foreach(var old in _rows.Where(r=>!ids.Contains(r.Uid)).ToArray())_rows.Remove(old);
            foreach(var actor in state.Items){
                var row=_rows.FirstOrDefault(r=>r.Uid==actor.Uid);
                if(row==null){row=new(actor);_rows.Add(row);}
                row.Update(actor,state.Ready);
            }
            for(int i=0;i<_rows.Count;i++)_rows[i].SetIndex(i+1);
            ActorCount.Text=$"在场 {state.Items.Count(r=>r.Present)} · 星标 {state.Items.Count(r=>r.Starred)}";
            ActorNotice.Text=state.Notice;
            var spatial=_session.SpatialPreview;
            ActorPreview.UpdateSpatial(spatial.Scope,_session.ScenePlayerRows,spatial.Pose);
            ActorPreview.SelectPlayer((ActorList.SelectedItem as ActorRow)?.Uid);
        }finally{_updating=false;}
    }
    internal void SelectActor(string uid)
    {
        if(_rows.FirstOrDefault(r=>r.Uid==uid&&r.Present) is not {} row)return;
        ActorList.SelectedItem=row;ActorList.ScrollIntoView(row);
        ActorPreview.SelectPlayer(uid);
    }
    private void ActorSelectionChanged(object sender,SelectionChangedEventArgs e)
    {if(!_updating)ActorPreview.SelectPlayer((ActorList.SelectedItem as ActorRow)?.Uid);}
    private void FlagChanged(object sender,RoutedEventArgs e)
    {
        if(_updating||_session==null||sender is not ToggleButton {DataContext:ActorRow row} box)return;
        bool value=box.IsChecked==true;
        bool current=(box.Tag as string) switch{"Star"=>row.Starred,"Route"=>row.RouteVisible,_=>row.ManualVisible};
        if(value==current)return;
        bool saved=(box.Tag as string) switch{
            "Star"=>_session.EditActor(row.Uid,starred:value),
            "Route"=>_session.EditActor(row.Uid,routeVisible:value),
            "Manual"=>_session.EditActor(row.Uid,manualVisible:value),_=>false};
        if(!saved){_updating=true;box.IsChecked=(box.Tag as string) switch{"Star"=>row.Starred,"Route"=>row.RouteVisible,_=>row.ManualVisible};_updating=false;}
    }
    private void SaveName(TextBox box)
    {
        if(_updating||_session==null||box.DataContext is not ActorRow row||box.Text==row.Name)return;
        _session.EditActor(row.Uid,name:box.Text);box.Text=row.Name;
    }
    private void NameLostFocus(object sender,KeyboardFocusChangedEventArgs e)=>SaveName((TextBox)sender);
    private void NameKeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key==Key.Enter){SaveName((TextBox)sender);e.Handled=true;}
        else if(e.Key==Key.Escape&&sender is TextBox{DataContext:ActorRow row} box){box.Text=row.Name;e.Handled=true;}
    }
    private void ViewChanged(object sender,SelectionChangedEventArgs e)=>ActorPreview?.SetView(ActorViewPicker.SelectedIndex);
    private void FitClicked(object sender,RoutedEventArgs e)=>ActorPreview.Fit();
}

#nullable enable
using System.Windows;
using System.Windows.Controls;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class CameraMotionPage
{
    private CameraRoute _manualTargetRoute=CameraRoute.Empty;
    private string? _manualTargetScope;
    private void MotionPageChanged(object sender,RoutedEventArgs e)
    {
        if(RouteWorkspace==null||ManualWorkspace==null||ActorsWorkspace==null||VideoWorkspace==null)return;
        bool manual=ManualPageButton.IsChecked==true;
        bool actors=ActorsPageButton.IsChecked==true;
        bool story=StoryPageButton.IsChecked==true;
        bool video=VideoPageButton.IsChecked==true;
        MotionOptionsPopup.IsOpen=false;
        RoutePreview.CancelInteraction();ManualPreview.CancelInteraction();ActorsPanel.CancelInteraction();
        StoryPanel.Visibility=story?Visibility.Visible:Visibility.Collapsed;
        StoryPanel.Refresh();
        RouteWorkspace.Visibility=manual||actors||video||story?Visibility.Collapsed:Visibility.Visible;
        ManualWorkspace.Visibility=manual?Visibility.Visible:Visibility.Collapsed;
        ActorsWorkspace.Visibility=actors?Visibility.Visible:Visibility.Collapsed;
        VideoWorkspace.Visibility=video?Visibility.Visible:Visibility.Collapsed;
        _session.SetManualPreviewVisible(IsVisible&&(manual||story));
        _session.SetActorsPreviewVisible(IsVisible&&actors);
        UpdateMotionLayout();
    }
    private void RefreshPreviews()
    {
        var state=_session.SpatialPreview;
        ActorsPanel.Refresh(); StoryPanel.Refresh();
        RouteShowPlayers.IsChecked=state.Route;ManualShowPlayers.IsChecked=state.Manual;
        var visuals=_session.RouteVisualSettings;
        ShowWorldRoute.IsChecked=visuals.Path;ShowWorldCameras.IsChecked=visuals.Cameras;
        ShowWorldRoute.IsEnabled=ShowWorldCameras.IsEnabled=_session.CurrentTarget!=null;
        // Keep the choice available before injection so it can start sampling
        // automatically when this account connects.
        RouteShowPlayers.IsEnabled=ManualShowPlayers.IsEnabled=_session.CurrentTarget!=null;
        RoutePreview.UpdateSpatial(state.Scope,state.Route?state.Rows:[],null,_session.ScenePlayerRows);
        ManualPreview.UpdateSpatial(state.Scope,state.Manual?state.ManualRows:[],state.Pose);
        var manualVisuals=_session.ManualVisualSettings;
        ManualShowWorldRoute.IsChecked=manualVisuals.Path;ManualShowWorldCameras.IsChecked=manualVisuals.Cameras;
        ManualShowWorldRoute.IsEnabled=ManualShowWorldCameras.IsEnabled=_session.CurrentTarget!=null;
        var target=_session.ManualFocusPoint;
        var orbit=_session.ManualOrbitPreview;
        if(_manualTargetScope!=state.Scope||!ReferenceEquals(_manualTargetRoute.Target,target)){
            _manualTargetScope=state.Scope;_manualTargetRoute=new CameraRoute([],target);
        }
        ManualPreview.UpdateOrbit(orbit);
        ManualPreview.Update(_manualTargetRoute,null,_session.CanEditManualFocus&&!_session.OrbitControls.CanStop,new());
        ManualPreviewNotice.Text=state.Notice+(target==null?"":" · 橙点：固定目标，左键拖动；Esc 取消");
        _session.SetManualPreviewVisible(IsVisible&&(ManualPageButton.IsChecked==true||StoryPageButton.IsChecked==true));
        _session.SetActorsPreviewVisible(IsVisible&&ActorsPageButton.IsChecked==true);
    }
    private void PreviewPlayersChanged(object sender,RoutedEventArgs e)
    {
        if(_updating)return;
        var toggle=(CheckBox)sender;
        _session.SetPreviewPlayers(ReferenceEquals(toggle,RouteShowPlayers),toggle.IsChecked==true);
    }
    private void ManualVisualsChanged(object sender,RoutedEventArgs e)
    {if(!_updating)_session.SetManualVisuals(ManualShowWorldRoute.IsChecked==true,ManualShowWorldCameras.IsChecked==true);}
    private void RouteVisualsChanged(object sender,RoutedEventArgs e)
    {if(!_updating)_session.SetRouteVisuals(ShowWorldRoute.IsChecked==true,ShowWorldCameras.IsChecked==true);}
    private void ManualViewChanged(object sender,SelectionChangedEventArgs e)
    {if(!_updating&&ManualPreview!=null)ManualPreview.SetView(ManualViewPicker.SelectedIndex);}
    private void ManualFitClicked(object sender,RoutedEventArgs e)=>ManualPreview.Fit();
    private void ManualMoveChanged(object sender,SelectionChangedEventArgs e)
    {
        if(_updating||ManualPreview==null)return;
        if(ManualMovePicker.SelectedIndex==1&&ManualViewPicker.SelectedIndex==1)ManualViewPicker.SelectedIndex=0;
        ManualPreview.SetMoveMode(ManualMovePicker.SelectedIndex);
    }
}

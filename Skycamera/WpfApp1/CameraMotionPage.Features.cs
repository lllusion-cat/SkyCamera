#nullable enable
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;

namespace WpfApp1;

public partial class CameraMotionPage
{
    private string _selectedOptions = "Focus";
    private GameProcessIdentity? _optionsTarget;

    private (string Key, string Title, FrameworkElement Tile, Button Button, FrameworkElement Options)[] FeatureMenus =>
    [
        ("Orbit", "定距环绕", OrbitTile, OrbitOptionsButton, OrbitOptions),
        ("Players", "人物追踪", PlayersTile, PlayersOptionsButton, PlayersOptions),
        ("Focus", "固定点注视", FocusTile, FocusOptionsButton, FocusOptions),
        ("Follow", "跟随拍摄", FollowTile, FollowOptionsButton, FollowOptions),
        ("Movement", "平滑移动", MovementTile, MovementOptionsButton, MovementOptions),
        ("Cinematic", "电影转向模式", CinematicTile, CinematicOptionsButton, CinematicOptions),
        ("Breathing", "呼吸感晃动", BreathingTile, BreathingOptionsButton, BreathingOptions),
        ("SmoothZoom", "鼠标平滑变焦", SmoothZoomTile, SmoothZoomOptionsButton, SmoothZoomOptions)
    ];

    private void UpdateMotionLayout()
    {
        // Keep both editors usable when the application window is narrow.
        ManualWorkspace.ColumnDefinitions[2].Width = new GridLength(MotionBoard.ActualWidth < 780 ? 156 : 264);
        if (MotionOptionsPopup.IsOpen)
        {
            MotionOptionsCard.Width = Math.Min(380, Math.Max(240, ActualWidth - 56));
            MotionOptionsScroll.MaxHeight = Math.Clamp(ActualHeight - 80, 180, 480);
        }
    }
    private void RouteLibraryLayoutChanged(object sender,SizeChangedEventArgs e)=>SizeRouteList();
    private void RouteLibraryScrollChanged(object sender,ScrollChangedEventArgs e)
    {if(e.ViewportHeightChange!=0)SizeRouteList();}
    private void SizeRouteList()
    {
        if(RouteList==null||RouteLibraryHeader==null||RouteLibraryFooter==null||RouteLibraryScroll==null)return;
        // Give the list a finite viewport inside the outer small-window scroll
        // region. Long routes scroll within the list instead of pushing away
        // playback controls; expanded footer content remains reachable.
        double height=Math.Max(112,RouteLibraryScroll.ViewportHeight-RouteLibraryHeader.ActualHeight-RouteLibraryFooter.ActualHeight);
        if(double.IsNaN(RouteList.Height)||Math.Abs(RouteList.Height-height)>.5)RouteList.Height=height;
    }

    private void RoutePreviewHostSizeChanged(object sender,SizeChangedEventArgs e)
    {
        if(RoutePreviewFrame==null)return;
        double side=Math.Max(0,Math.Min(e.NewSize.Width,e.NewSize.Height));
        RoutePreviewFrame.Width=RoutePreviewFrame.Height=side;
    }

    private void MotionOptionsClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string key }) return;
        var menu = FeatureMenus.FirstOrDefault(item => item.Key == key);
        if (menu.Tile == null) return;
        if (MotionOptionsPopup.IsOpen && _selectedOptions == key)
        {
            MotionOptionsPopup.IsOpen = false;
            return;
        }
        MotionOptionsPopup.IsOpen = false;
        _selectedOptions = key;
        _optionsTarget = _session.CurrentTarget;
        MotionOptionsPopup.PlacementTarget = menu.Tile;
        MotionOptionsTitle.Text = menu.Title;
        foreach (var item in FeatureMenus)
            item.Options.Visibility = item.Key == key ? Visibility.Visible : Visibility.Collapsed;
        MotionOptionsCard.Width = Math.Min(380, Math.Max(240, ActualWidth - 56));
        MotionOptionsScroll.MaxHeight = Math.Clamp(ActualHeight - 80, 180, 480);
        MotionOptionsScroll.ScrollToTop();
        MotionOptionsPopup.IsOpen = true;
        AutomationProperties.SetHelpText(menu.Button, "配置菜单已展开；点击外部收起");
    }

    private void MotionOptionsClosed(object? sender, EventArgs e)
    {
        foreach (var item in FeatureMenus)
            AutomationProperties.SetHelpText(item.Button, "配置菜单已收起");
    }

    private void MotionOptionsKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        MotionOptionsPopup.IsOpen = false;
        FeatureMenus.First(item => item.Key == _selectedOptions).Button.Focus();
        e.Handled = true;
    }

    private void MotionVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!IsVisible && MotionOptionsPopup != null) MotionOptionsPopup.IsOpen = false;
        if(ManualPageButton!=null)_session.SetManualPreviewVisible(IsVisible&&(ManualPageButton.IsChecked==true||StoryPageButton?.IsChecked==true));
        if(ActorsPageButton!=null)_session.SetActorsPreviewVisible(IsVisible&&ActorsPageButton.IsChecked==true);
    }
}

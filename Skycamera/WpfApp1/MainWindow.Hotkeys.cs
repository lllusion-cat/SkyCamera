#nullable enable
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using InfiniteEnergy.Camera;

namespace WpfApp1;

public partial class MainWindow
{
    internal CameraHotkeyManager Hotkeys { get; private set; } = null!;
    private readonly DispatcherTimer _hotkeyTimer=new(DispatcherPriority.Input) { Interval=TimeSpan.FromMilliseconds(20) };
    private readonly HashSet<int> _hotkeyHeld=new();
    private string? _hotkeyContext;
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    private void InitializeHotkeys(CameraHotkeyStore? store,bool preview)
    {
        Hotkeys=new(store??new(),CreateHotkeyActions());
        _settings.ConnectHotkeys(Hotkeys);
        void RefreshRotationKeys()
        {
            _hotkeyContext=null;_hotkeyHeld.Clear();
            var keys=new CameraRotationKeys(Hotkeys.Effective("Rotation.Left")!,Hotkeys.Effective("Rotation.Right")!,Hotkeys.Effective("Rotation.Level")!);
            _camera.SetRotationKeys(keys);
        }
        Hotkeys.Changed+=RefreshRotationKeys;RefreshRotationKeys();
        PreviewKeyDown+=ToolHotkeyDown;
        _hotkeyTimer.Tick+=(_,_)=>{
            GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);
            PollGameHotkeys((int)pid,key=>(GetAsyncKeyState(key)&0x8000)!=0);
        };
        Loaded+=(_,_)=>{if(!preview)_hotkeyTimer.Start();};
        Closed+=(_,_)=>{_hotkeyTimer.Stop();_hotkeyHeld.Clear();};
    }
    internal void PollGameHotkeys(int foregroundPid,Func<int,bool> down)
    {
        var target=_camera.CurrentTarget;
        if(_closing||!IsEnabled||target==null||foregroundPid!=target.ProcessId||Hotkeys.Bindings.Count==0)
        { _hotkeyContext=null;_hotkeyHeld.Clear();return; }
        string context=$"{target.ProcessId}:{target.CreatedFileTime}:{target.ImagePath}";
        var keys=Hotkeys.Bindings.Values.Select(c=>c.Key).Distinct().ToArray();
        var pressed=keys.Where(down).ToHashSet();
        // Entering the game, changing account or editing bindings never treats
        // an already-held key as a fresh command for the new context.
        if(_hotkeyContext!=context){_hotkeyContext=context;_hotkeyHeld.UnionWith(pressed);return;}
        int modifiers=(down(17)?1:0)|(down(18)?2:0)|(down(16)?4:0);
        var fresh=pressed.Where(key=>!_hotkeyHeld.Contains(key)).ToArray();
        _hotkeyHeld.Clear();_hotkeyHeld.UnionWith(pressed);
        if(down(91)||down(92))return;
        foreach(int key in fresh){ExecuteHotkey(new(key,modifiers));if(_closing)break;}
    }
    private void ToolHotkeyDown(object sender,KeyEventArgs e)
    {
        if(_closing||!IsEnabled||e.IsRepeat||!IsActive||_settings.IsCapturingHotkey||Keyboard.Modifiers.HasFlag(ModifierKeys.Windows))return;
        // Text entry, list/slider navigation and modal dialogs retain native keys.
        if(Keyboard.FocusedElement is DependencyObject focus)
            for(DependencyObject? item=focus;item!=null;item=LogicalTreeHelper.GetParent(item)??(item is System.Windows.Media.Visual?System.Windows.Media.VisualTreeHelper.GetParent(item):null))
                if(item is TextBoxBase or ComboBox or Slider or ListBox)return;
        Key key=e.Key==Key.System?e.SystemKey:e.Key;
        if(ExecuteHotkey(CameraHotkeyManager.FromKey(key,Keyboard.Modifiers)))e.Handled=true;
    }
    private bool ExecuteHotkey(CameraKeyChord chord)
    {
        try{return Hotkeys.Execute(chord);}
        catch(Exception ex){SkyCameraDebug.Exception("hotkey.failed",ex);FooterText.Text="快捷键操作失败："+ex.Message;return false;}
    }
    private CameraHotkeyAction[] CreateHotkeyActions()
    {
        var actions=new List<CameraHotkeyAction>();
        void Button(Page page,string control,string group,string label)
        {
            var button=(Button)page.FindName(control);
            actions.Add(new(control,group,label,()=>{
                if(!IsEnabled||!button.IsEnabled)return false;
                button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));return true;
            }));
        }
        void Toggle(Page page,string control,string group,string label)
        {
            var toggle=(ToggleButton)page.FindName(control);
            actions.Add(new(control,group,label,()=>{
                if(!IsEnabled||!toggle.IsEnabled)return false;
                toggle.SetCurrentValue(ToggleButton.IsCheckedProperty,toggle.IsChecked!=true);return true;
            }));
        }
        void Slider(Page page,string control,string group,string label,double step)
        {
            var slider=(Slider)page.FindName(control);
            foreach(int sign in new[]{-1,1}){
                int direction=sign;
                actions.Add(new(control+(sign>0?".Increase":".Decrease"),group,label+(sign>0?" · 增加":" · 减少"),()=>{
                    if(!IsEnabled||!slider.IsEnabled)return false;
                    slider.SetCurrentValue(RangeBase.ValueProperty,Math.Clamp(slider.Value+direction*step,slider.Minimum,slider.Maximum));return true;
                }));
            }
        }
        void Choice(FrameworkElement page,string control,string group,string label)
        {
            var picker=(ComboBox)page.FindName(control);
            foreach(int sign in new[]{-1,1}){
                int direction=sign;
                actions.Add(new(control+(sign>0?".Next":".Previous"),group,label+(sign>0?" · 下一项":" · 上一项"),()=>{
                    if(!IsEnabled||!picker.IsEnabled||picker.Items.Count==0)return false;
                    picker.SetCurrentValue(Selector.SelectedIndexProperty,Math.Clamp(picker.SelectedIndex+direction,0,picker.Items.Count-1));return true;
                }));
            }
        }
        const string route="轨迹与关键帧",camera="相机增强",motion="手动运镜",detail="手动运镜子项";
        foreach(var pair in new[]{("RouteEnterButton","进入该机位"),("RouteUpButton","上移"),("RouteDownButton","下移"),
            ("RouteDuplicateButton","复制关键帧"),("RouteDeleteButton","删除关键帧"),("RoutePlayButton","从第一帧试播"),
            ("RoutePauseButton","暂停 / 继续"),("RouteStopButton","停止并恢复操控"),
            ("RouteRecordButton","记录当前关键帧")})Button(_motion,pair.Item1,route,pair.Item2);
        foreach(var pair in new[]{("InjectionSwitch","注入相机"),("WideAngleSwitch","超广角"),("DroneDetachSwitch","锁定无人机"),("DronePoseSwitch","无人机姿势修复"),
            ("RotationSwitch","镜头旋转"),("RotationSmoothSwitch","平滑旋转")})Toggle(_camera,pair.Item1,camera,pair.Item2);
        Slider(_camera,"RotationStrengthSlider",camera,"平滑旋转强度",1);
        actions.Add(new("Rotation.Left",camera,"向左旋转（按住）",()=>false,new(33,0),true));
        actions.Add(new("Rotation.Right",camera,"向右旋转（按住）",()=>false,new(34,0),true));
        actions.Add(new("Rotation.Level",camera,"镜头回正",()=>false,new(36,0),true));
        foreach(var pair in new[]{("PlayersSwitch","人物追踪"),("FocusSwitch","固定点注视"),("MovementSwitch","平滑移动"),
            ("CinematicSwitch","电影转向模式"),("BreathingSwitch","呼吸感晃动"),("SmoothZoomSwitch","鼠标平滑变焦")})Toggle(_motion,pair.Item1,motion,pair.Item2);
        Toggle(_motion,"FocusHighlightSwitch",detail,"目标点高亮");Toggle(_motion,"FocusSeeThroughSwitch",detail,"标记透视");
        Button(_motion,"FocusRetargetButton",detail,"重新定点");
        foreach(var pair in new[]{("FocusDistanceSlider","定点距离",.1),("MovementStrengthSlider","移动平滑强度",1.0),
            ("MovementRateSlider","移动跟随速率",1.0),("CinematicStrengthSlider","转向平滑强度",1.0),
            ("CinematicRateSlider","转向跟随速率",1.0),("BreathStrengthSlider","呼吸晃动强度",1.0),
            ("BreathRateSlider","呼吸节奏",1.0),("SmoothZoomStrengthSlider","变焦平滑强度",1.0),
            ("SmoothZoomRateSlider","变焦跟随速率",1.0)})Slider(_motion,pair.Item1,detail,pair.Item2,pair.Item3);
        Choice(_motion,"FocusModePicker",detail,"固定点注视模式");Choice(_display,"RecordingFpsPicker","画面表现","录像输出帧率");
        Toggle(_display,"RecordingSwitch","画面表现","内录优化");
        var players=(CameraPlayerTrackingPanel)_motion.FindName("MotionPlayersPanel");
        Choice(players,"PlayerPicker",detail,"追踪人物");Choice(players,"FollowPicker",detail,"人物追踪模式");
        var fetch=(Button)players.FindName("FetchButton");
        actions.Add(new("MotionPlayers.Fetch",detail,"获取场景人物",()=>{if(!IsEnabled||!fetch.IsEnabled)return false;fetch.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));return true;}));
        var height=(Slider)players.FindName("HeightSlider");
        foreach(int sign in new[]{-1,1}){int direction=sign;actions.Add(new("MotionPlayers.Height"+(sign>0?".Increase":".Decrease"),detail,"人物注视高度"+(sign>0?" · 增加":" · 减少"),()=>{
            if(!IsEnabled||!height.IsEnabled)return false;height.Value=Math.Clamp(Math.Round(height.Value+direction*.05,2),height.Minimum,height.Maximum);return true;}));}
        return actions.ToArray();
    }
}

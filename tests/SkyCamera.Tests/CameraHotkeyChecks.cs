using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

internal static partial class Program
{
    private static async Task HotkeysUi()
    {
        string root=Path.Combine(Output,"hotkeys-"+Guid.NewGuid().ToString("N"));
        string file=Path.Combine(root,"keys.json");var store=new CameraHotkeyStore(file);
        Check(store.Load().Count==0&&!File.Exists(file),"shortcut defaults are empty without creating a settings file");
        int calls=0;
        var unit=new CameraHotkeyManager(store,[new("one","test","第一个功能",()=>{calls++;return true;}),new("two","test","第二个功能",()=>true)]);
        var chord=new CameraKeyChord(75,5);unit.Set("one",chord);
        Check(new CameraHotkeyStore(file).Load()["one"]==chord&&unit.Execute(chord)&&calls==1,"shortcut preference round-trips to disk and dispatches the exact combination");
        try{unit.Set("two",chord);throw new Exception("duplicate accepted");}catch(InvalidOperationException ex){Check(ex.Message.Contains("第一个功能")&&unit.Bindings.Count==1,"duplicate shortcut reports the owning action and preserves existing preferences");}
        foreach(var reserved in new[]{new CameraKeyChord(27,0),new(16,1),new(91,0),new(115,2),new(9,2),new(46,3),new(65,8)})
            Reject(()=>unit.Set("one",reserved),"reserved camera, modifier and operating-system chords are rejected");
        unit.Set("one",null);Check(unit.Bindings.Count==0&&store.Load().Count==0,"clearing one shortcut also removes the persisted binding");
        var previous=new CameraHotkeyStore(Path.Combine(root,"previous.json"));
        previous.Save(new Dictionary<string,CameraKeyChord>{{"ShotPicker.Next",chord},{"one",new(80,1)}});
        var migrated=new CameraHotkeyManager(previous,unit.Actions);
        Check(migrated.Bindings.Count==1 && migrated.Bindings.ContainsKey("one") && previous.Load().Count==2,
            "old monitor shortcuts release keys without modifying the saved configuration on load");
        migrated.Set("two",chord);
        Check(migrated.Execute(chord),"a retired camera shortcut can be assigned to an existing action");
        string malformed=Path.Combine(root,"bad.json");File.WriteAllText(malformed,"not-json");var bad=new CameraHotkeyStore(malformed);
        Check(bad.Load().Count==0&&bad.Error.Length>0,"corrupt shortcut settings fail closed with no active bindings");
        Reject(()=>bad.Save(new Dictionary<string,CameraKeyChord>()),"unreadable shortcut settings cannot be silently overwritten");
        Check(File.ReadAllText(malformed)=="not-json","failed preference save preserves the original file");
        foreach(string invalid in new[]{"null","{}","{\"Version\":2,\"Bindings\":{}}",
            "{\"Version\":1,\"Bindings\":{\"one\":null}}",
            "{\"Version\":1,\"Bindings\":{\"one\":{\"Key\":27,\"Modifiers\":0}}}",
            "{\"Version\":1,\"Bindings\":{\"one\":{\"Key\":75,\"Modifiers\":0},\"two\":{\"Key\":75,\"Modifiers\":0}}}",
            new string(' ',131073)})
        {
            File.WriteAllText(malformed,invalid);var invalidStore=new CameraHotkeyStore(malformed);
            Check(invalidStore.Load().Count==0&&invalidStore.Error.Length>0,"invalid shortcut schema, reserved or duplicate chords and oversized files load safely without activation");
            Reject(()=>invalidStore.Save(new Dictionary<string,CameraKeyChord>()),"invalid shortcut preference files remain protected from overwrite");
            Check(File.ReadAllText(malformed)==invalid,"invalid saved preference remains intact after a failed save");
        }
        string unwritable=Path.Combine(root,"directory.json");Directory.CreateDirectory(unwritable);
        var failed=new CameraHotkeyManager(new(unwritable),[new("a","t","a",()=>true)]);
        try{failed.Set("a",chord);}catch(IOException){}catch(UnauthorizedAccessException){}
        Check(failed.Bindings.Count==0,"failed persistence never activates an unsaved shortcut");
        var window=new MainWindow(preview:true,hotkeyStore:store);window.Show();await Task.Delay(100);
        var camera=All<CameraPage>(window).Single();var native=new FakeCamera {InCamera=true,InDrone=true};
        camera.CreateController=_=>native;camera.AcquireLease=_=>new FakeLease();
        var account=new GameProcessIdentity(45331,3456,"Sky","C:/shortcut/Sky.exe","");
        camera.CreateRouteStore=t=>new(t,root);camera.Select(account);
        var navigation=(Wpf.Ui.Controls.NavigationView)window.FindName("Navigation");navigation.Navigate(typeof(CameraSettingsPage));await Task.Delay(80);
        var settings=All<CameraSettingsPage>(window).Single();
        var groups=(StackPanel)settings.FindName("HotkeyGroups");
        Check(groups.Children.Count==8&&window.Hotkeys.Actions.Select(a=>a.Id).Distinct().Count()==window.Hotkeys.Actions.Length
            &&window.Hotkeys.Bindings.Count==0,"settings groups every shortcut once with all bindings initially empty");
        Check(window.Hotkeys.Actions.Any(a=>a.Id=="RotationSmoothSwitch")&&window.Hotkeys.Actions.Any(a=>a.Id=="RotationStrengthSlider.Increase")
            &&window.Hotkeys.Actions.Any(a=>a.Id=="FocusHighlightSwitch")&&window.Hotkeys.Actions.Any(a=>a.Id=="FocusDistanceSlider.Decrease")
            &&window.Hotkeys.Actions.Any(a=>a.Id=="PlayersSwitch")&&window.Hotkeys.Actions.Any(a=>a.Id=="DronePoseSwitch"),"catalog covers camera child controls and manual-motion switches and parameters");
        var injection=new CameraKeyChord(119,1);var wide=new CameraKeyChord(120,1);var record=new CameraKeyChord(121,1);
        Check(settings.ApplyHotkey("InjectionSwitch",injection)&&settings.ApplyHotkey("WideAngleSwitch",wide)&&settings.ApplyHotkey("RouteRecordButton",record),"settings saves configured actions without enabling any camera features");
        Check(!settings.ApplyHotkey("MovementSwitch",wide)&&((TextBlock)settings.FindName("HotkeyNotice")).Text.Contains("超广角"),"UI prevents duplicate assignment with a readable conflict message");
        Check(!window.Hotkeys.Execute(wide)&&!window.Hotkeys.Execute(record)&&!native.WideAngleEnabled,"shortcut commands retain injection and drone prerequisites");
        Check(window.Hotkeys.Execute(injection),"injection shortcut uses the existing feature activation path");await Wait(()=>camera.InjectionActive);
        Check(window.Hotkeys.Execute(wide),"camera shortcut can operate while its page is not visible");await Wait(()=>native.WideAngleEnabled);
        var rotateChord=new CameraKeyChord(75,1);
        Check(settings.ApplyHotkey("Rotation.Left",rotateChord)&&settings.ApplyHotkey("Rotation.Level",new(77,4)),"rotation direction and level accept independent custom chords");
        await Wait(()=>native.Rotation.Keys.Left==rotateChord&&native.Rotation.Keys.Level==new CameraKeyChord(77,4));
        Check(native.Rotation.Keys.Right==CameraRotationKeys.Default.Right&&!native.Rotation.Enabled
            &&((TextBlock)camera.FindName("RotationKeysText")).Text.Contains("Ctrl + K"),"worker receives custom keys without enabling rotation and the popup shows effective controls");
        Check(settings.ApplyHotkey("RouteDeleteButton",new(33,0)),"remapping rotation frees its old key for another action");
        Check(!settings.ApplyHotkey("Rotation.Left",null)&&window.Hotkeys.Effective("Rotation.Left")==rotateChord,"restoring a default refuses a collision without losing the current override");
        settings.ApplyHotkey("RouteDeleteButton",null);settings.ApplyHotkey("Rotation.Left",null);settings.ApplyHotkey("Rotation.Level",null);
        await Wait(()=>native.Rotation.Keys==CameraRotationKeys.Default);
        Check(window.Hotkeys.Effective("Rotation.Left")==new CameraKeyChord(33,0)&&window.Hotkeys.Bindings.Count==3,"clearing rotation overrides restores defaults while leaving other shortcuts intact");
        var smooth=(FeatureStateButton)camera.FindName("RotationSmoothSwitch");
        var smoothChord=new CameraKeyChord(122,1);settings.ApplyHotkey("RotationSmoothSwitch",smoothChord);
        Check(!window.Hotkeys.Execute(smoothChord)&&smooth.IsChecked!=true,"camera child shortcut cannot bypass a disabled parent");
        window.Hotkeys.Execute(record);await Wait(()=>!camera.Routes.Busy&&camera.Routes.Route.Points.Length==1);
        Check(camera.Routes.Route.Points[0].Pose==native.Pose,"record shortcut captures through the current account worker from another tab");
        var movement=new CameraKeyChord(123,1);settings.ApplyHotkey("MovementSwitch",movement);
        var held=new HashSet<int>();bool Down(int key)=>held.Contains(key);
        window.PollGameHotkeys(account.ProcessId,Down);held.UnionWith([17,123]);
        window.PollGameHotkeys(account.ProcessId+20,Down);Check(!camera.MotionControls.Settings.SmoothMovement,"shortcuts ignore unrelated foreground applications");
        window.PollGameHotkeys(account.ProcessId,Down);Check(!camera.MotionControls.Settings.SmoothMovement,"returning to the game with held keys does not fire a shortcut");
        held.Remove(123);window.PollGameHotkeys(account.ProcessId,Down);held.Add(123);window.PollGameHotkeys(account.ProcessId,Down);
        Check(camera.MotionControls.Settings.SmoothMovement,"fresh game key press toggles the selected account feature");
        window.PollGameHotkeys(account.ProcessId,Down);Check(camera.MotionControls.Settings.SmoothMovement,"holding a key never repeats a toggle");
        held.Remove(123);window.PollGameHotkeys(account.ProcessId,Down);held.UnionWith([91,123]);window.PollGameHotkeys(account.ProcessId,Down);
        Check(camera.MotionControls.Settings.SmoothMovement,"Windows-modified input never matches a Ctrl shortcut");
        camera.Select(account with{ProcessId=45332});window.PollGameHotkeys(45332,Down);
        Check(!camera.MotionControls.Settings.SmoothMovement,"account switch never replays held shortcuts into another workspace");
        camera.Select(account);held.Clear();window.PollGameHotkeys(account.ProcessId,Down);
        Check(camera.MotionControls.Settings.SmoothMovement,"returning to an account preserves its controls without inheriting another account state");
        settings.ApplyHotkey("WideAngleSwitch",new(118,0));
        var clearAll=(Button)settings.FindName("ClearHotkeysButton");
        var theme=settings.ThemeSelector;
        window.Activate();theme.Focus();await Task.Delay(40);
        KeyEventArgs PressF7(FrameworkElement target){var e=new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(target),0,Key.F7){RoutedEvent=Keyboard.PreviewKeyDownEvent};target.RaiseEvent(e);return e;}
        PressF7(theme);Check(native.WideAngleEnabled,"tool shortcut leaves dropdown navigation and editing alone");
        window.Activate();clearAll.Focus();await Wait(()=>window.IsActive&&clearAll.IsKeyboardFocused);var toolKey=PressF7(clearAll);
        await Wait(()=>!native.WideAngleEnabled);
        Check(toolKey.Handled,"tool foreground input dispatches a configured shortcut once through the existing control");
        held.Clear();window.PollGameHotkeys(account.ProcessId,Down);held.UnionWith([16,118]);window.PollGameHotkeys(account.ProcessId,Down);
        Check(((FeatureStateButton)camera.FindName("WideAngleSwitch")).IsChecked!=true,"extra modifiers do not match a plain-key shortcut");
        var first=(Expander)groups.Children[0];first.IsExpanded=true;await Task.Delay(80);
        var field=All<TextBox>(first).First(t=>Equals(t.Tag,"RouteEnterButton"));field.Focus();await Task.Delay(40);
        Check(settings.IsCapturingHotkey,"shortcut input enters capture mode when focused");
        field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(field),0,Key.F6){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Check(window.Hotkeys.Bindings["RouteEnterButton"].Key==117,"actual key capture saves the pressed key without invoking a feature");
        field.Focus();field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(field),0,Key.Escape){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Check(window.Hotkeys.Bindings["RouteEnterButton"].Key==117,"Escape cancels capture and retains the prior shortcut");
        field.Focus();field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,PresentationSource.FromVisual(field),0,Key.Back){RoutedEvent=Keyboard.PreviewKeyDownEvent});
        Check(!window.Hotkeys.Bindings.ContainsKey("RouteEnterButton"),"Backspace clears only the captured action binding");
        ((FrameworkElement)settings.FindName("HotkeySettingsCard")).BringIntoView();await Task.Delay(70);Render(window,"hotkeys-settings-light");
        ThemeSettings.Set(ThemeChoice.Dark);window.Width=window.MinWidth;window.Height=window.MinHeight;
        first.BringIntoView();await Task.Delay(90);Render(window,"hotkeys-settings-small-dark");
        Check(field.ActualWidth>=160&&All<Button>(first).Where(b=>b.Tag!=null).All(b=>b.ActualWidth>=35),"capture fields and clear buttons remain usable at minimum window width");
        Check(window.Hotkeys.Actions.Single(a=>a.Id=="GameFpsSwitch").Group=="画面表现"
            && window.Hotkeys.Actions.Single(a=>a.Id=="GameFpsSwitch").Name=="帧率优化"
            && window.Hotkeys.Actions.Single(a=>a.Id=="GameFpsPicker.Next").Group=="画面表现",
            "migrated recording actions keep their stable IDs in the display settings group");
        settings.ApplyHotkey("GameFpsSwitch",new(79,1));
        settings.ApplyHotkey("GameFpsPicker.Next",new(80,1));
        Check(window.Hotkeys.Execute(new(79,1)),"recording hotkey activates the cached display control from settings");
        await Wait(()=>native.RecordingEnabled);
        Check(window.Hotkeys.Execute(new(80,1)),"recording rate hotkey selects the next encoder rate on display");
        await Wait(()=>native.RecordingFps==144);
        Check(store.Load()["GameFpsSwitch"]==new CameraKeyChord(79,1)
            &&store.Load()["GameFpsPicker.Next"]==new CameraKeyChord(80,1),
            "existing recording shortcut IDs survive page and label changes on disk");
        string[] addedIds={"RouteUndoButton","RouteRedoButton","OrbitSwitch","OrbitRadiusInput.Increase",
            "SkatingSwitch","HeadingSwitch","UprightSwitch","PhotoQualitySwitch","RepairStrengthSlider.Increase",
            "ProfessionalSwitch","HueWheel.Increase","ReShadeSaturation.Decrease","SubjectLock"};
        Check(addedIds.All(id=>window.Hotkeys.Actions.Any(a=>a.Id==id)),
            "shortcut catalog includes history, skating children, orbit, filters, professional color, ReShade, and backdrop");
        Check(!window.Hotkeys.Actions.Any(a=>a.Id.StartsWith("Dlss5")||a.Id is "ReShadeInstallButton" or "ReShadeDeployButton"),
            "keyboard catalog leaves deployment and installation behind their explicit UI confirmations");
        var search=(TextBox)settings.FindName("HotkeySearch");
        search.Text="滑冰背手";await Task.Delay(40);
        var found=groups.Children.OfType<Expander>().Where(g=>g.Visibility==Visibility.Visible).ToArray();
        Check(found.Length==1&&Equals(found[0].Header,"动作优化")&&found[0].IsExpanded
            &&((StackPanel)found[0].Content).Children.OfType<Grid>().Count(r=>r.Visibility==Visibility.Visible)==3,
            "shortcut search finds skating and its two options without changing bindings");
        Render(window,"hotkeys-skating-search");
        search.Text="不存在的功能";
        Check(groups.Children.OfType<Expander>().All(g=>g.Visibility==Visibility.Collapsed)
            &&((TextBlock)settings.FindName("HotkeySearchStatus")).Text.Contains("0 /"),"empty search results have a readable count");
        search.Text="";
        Check(groups.Children.OfType<Expander>().All(g=>g.Visibility==Visibility.Visible),"clearing search restores all shortcut groups");
        Check(!window.Hotkeys.Actions.Any(a=>a.Id.StartsWith("Shot",StringComparison.Ordinal)),
            "retired single-camera actions cannot be assigned or invoked");
        var skatingKey=new CameraKeyChord(81,1);var headingKey=new CameraKeyChord(82,1);
        settings.ApplyHotkey("SkatingSwitch",skatingKey);settings.ApplyHotkey("HeadingSwitch",headingKey);
        Check(!window.Hotkeys.Execute(headingKey),"collapsed skating options still enforce their parent prerequisite");
        Check(window.Hotkeys.Execute(skatingKey),"skating hotkey reaches the cached action page from settings");await Wait(()=>native.SkatingRequested);
        Check(window.Hotkeys.Execute(headingKey),"skating direction hotkey works with its popup closed");await Wait(()=>native.SkatingHeadingRequested);
        window.Hotkeys.Execute(skatingKey);await Wait(()=>!native.SkatingRequested&&!native.SkatingHeadingRequested);
        var professionalKey=new CameraKeyChord(83,1);var hueKey=new CameraKeyChord(84,1);
        settings.ApplyHotkey("ProfessionalSwitch",professionalKey);settings.ApplyHotkey("HueWheel.Increase",hueKey);
        Check(!window.Hotkeys.Execute(hueKey),"professional color hotkey cannot bypass the disabled professional parent");
        Check(window.Hotkeys.Execute(professionalKey),"professional toggle dispatches through the normal control");
        Check(window.Hotkeys.Execute(hueKey)&&camera.Professional.HueDegrees==1,"HSL range control shortcuts commit the same professional settings as the wheel");
        window.Hotkeys.Execute(professionalKey);
        settings.ApplyHotkey("RouteUndoButton",new(85,1));settings.ApplyHotkey("RouteRedoButton",new(86,1));
        Check(window.Hotkeys.Execute(new(85,1)),"custom undo shortcut operates the selected account route history");
        await Wait(()=>camera.Routes.Route.Points.Length==0);
        Check(window.Hotkeys.Execute(new(86,1)),"custom redo shortcut operates the selected account route history");
        await Wait(()=>camera.Routes.Route.Points.Length==1);
        Render(window,"hotkeys-expanded-catalog");
        ((Button)settings.FindName("ClearHotkeysButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Check(window.Hotkeys.Bindings.Count==0&&store.Load().Count==0,"clear-all restores empty shortcuts on disk and in the active dispatcher");
        window.Close();await Wait(()=>!window.IsVisible);Check(native.Disposed,"shortcut lifetime closes with the account worker and controller");ThemeSettings.Set(ThemeChoice.Light);
    }
}


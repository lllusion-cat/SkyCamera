using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace WpfApp1;

internal enum ThemeChoice { System, Light, Dark }

internal sealed class ThemeSettingsStore
{
    private readonly string _path;
    internal ThemeSettingsStore(string path) { _path=path; }
    internal ThemeChoice Load()
    {
        try
        {
            var settings=JsonSerializer.Deserialize<Settings>(File.ReadAllText(_path));
            return Enum.TryParse(settings?.Theme,out ThemeChoice mode) && Enum.IsDefined(mode) ? mode : ThemeChoice.System;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){return ThemeChoice.System;}
    }
    internal void Save(ThemeChoice mode)
    {
        if(!Enum.IsDefined(mode))throw new ArgumentOutOfRangeException(nameof(mode));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(_path)));
        string temporary=_path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temporary,JsonSerializer.Serialize(new Settings{Theme=mode.ToString()},new JsonSerializerOptions{WriteIndented=true}));
            File.Move(temporary,_path,true);
        }
        finally {if(File.Exists(temporary))File.Delete(temporary);}
    }
    private sealed class Settings {public string Theme{get;set;}}
}

internal static class ThemeSettings
{
    private static ThemeSettingsStore _store;
    private static readonly HashSet<Window> Windows=new();
    private static readonly HashSet<Window> Watching=new();
    internal static ThemeChoice Current {get;private set;}=ThemeChoice.System;
    private static event Action Changed;
    internal static void Initialize(string settingsPath=null)
    {
        _store=new(settingsPath??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SkySaki","SkyTool","appearance.json"));
        Current=_store.Load();Apply();
    }
    internal static void Attach(Window window,ComboBox picker)
    {
        picker.SelectedIndex=(int)Current;
        void Refresh()=>picker.SelectedIndex=(int)Current;
        Changed+=Refresh;
        picker.SelectionChanged+=(_,_)=>
        {
            if(picker.SelectedIndex<0 || picker.SelectedIndex==(int)Current)return;
            try {Set((ThemeChoice)picker.SelectedIndex);}
            catch(Exception ex){picker.SelectedIndex=(int)Current;System.Windows.MessageBox.Show(window,"主题设置未保存："+ex.Message,"SkyTool");}
        };
        window.Loaded+=(_,_)=>{Windows.Add(window);UpdateWatcher(window);Apply();};
        bool closed=false;
        window.Closing+=(_,_)=>
        {
            // UnWatch needs a live HWND; Closed runs after WPF has destroyed it.
            if(Watching.Remove(window))SystemThemeWatcher.UnWatch(window);
            window.Dispatcher.BeginInvoke(() =>
            {
                // Account restoration can cancel Closing and keep the window open.
                if(!closed && window.IsLoaded)UpdateWatcher(window);
            });
        };
        window.Closed+=(_,_)=>
        {
            closed=true;Watching.Remove(window);
            Windows.Remove(window);Changed-=Refresh;
        };
    }
    internal static void Set(ThemeChoice mode)
    {
        if(!Enum.IsDefined(mode))throw new ArgumentOutOfRangeException(nameof(mode));
        _store?.Save(mode);Current=mode;
        foreach(var window in Windows)UpdateWatcher(window);
        Apply();Changed?.Invoke();
    }
    private static void UpdateWatcher(Window window)
    {
        if(Current==ThemeChoice.System)
        {if(Watching.Add(window))SystemThemeWatcher.Watch(window,WindowBackdropType.Mica);}
        else if(Watching.Remove(window))SystemThemeWatcher.UnWatch(window);
    }
    private static void Apply()
    {
        if(Current==ThemeChoice.System)ApplicationThemeManager.ApplySystemTheme();
        else ApplicationThemeManager.Apply(Current==ThemeChoice.Dark?ApplicationTheme.Dark:ApplicationTheme.Light,WindowBackdropType.Mica);
    }
}

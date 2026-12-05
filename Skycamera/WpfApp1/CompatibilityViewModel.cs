using System.ComponentModel;
using InfiniteEnergy.Camera;

namespace WpfApp1;

internal enum CompatibilityState { Idle, Checking, Passed, Failed }

// One instance per captured process identity. Updated on the UI dispatcher;
// navigation and controller cleanup never erase the last completed report.
internal sealed class CompatibilityViewModel : INotifyPropertyChanged
{
    public CompatibilityState State { get; private set; }
    public string Title { get; private set; } = "尚未检测关键接口";
    public string VersionHint { get; private set; } = "版本号仅供参考，不作为启用条件。";
    public InterfaceCheckResult[] Interfaces { get; private set; } = [];
    public event PropertyChangedEventHandler PropertyChanged;

    internal void Begin()
    {
        State = CompatibilityState.Checking; Title = "正在检测关键接口…";
        VersionHint = "只读校验定位、内存权限与接口锚点。"; Interfaces = []; Notify();
    }
    internal void Apply(CompatibilityReport report)
    {
        State = report.Passed ? CompatibilityState.Passed : CompatibilityState.Failed;
        Title = report.Summary; Interfaces = report.Interfaces;
        VersionHint = "游戏版本（仅参考）：" + report.VersionHint; Notify();
    }
    internal void Incomplete(string message)
    {
        if (State != CompatibilityState.Checking) return;
        State = CompatibilityState.Idle; Title = message;
        VersionHint = "版本号仅供参考，不作为启用条件。"; Notify();
    }
    private void Notify() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

using System;
using System.IO;
using System.Runtime.InteropServices;
namespace InfiniteEnergy.Camera;

internal sealed record CameraRotationKeys(CameraKeyChord Left, CameraKeyChord Right, CameraKeyChord Level)
{
    internal static readonly CameraRotationKeys Default = new(new(33,0),new(34,0),new(36,0));
    internal void Validate()
    {
        if(Left==null||Right==null||Level==null)throw new InvalidDataException("镜头旋转快捷键不能为空");
        Left.Validate();Right.Validate();Level.Validate();
        if(Left==Right||Left==Level||Right==Level)throw new InvalidDataException("镜头旋转快捷键不能重复");
    }
}
internal sealed record CameraRotation
{
    internal static readonly CameraRotation Default = new();
    public bool Enabled { get; init; }
    public bool Smooth { get; init; }
    public bool FpvFlight { get; init; }
    public bool ManualInput { get; init; } = true;
    public int Strength { get; init; } = 50;
    public CameraRotationKeys Keys { get; init; } = CameraRotationKeys.Default;
    internal static CameraRotation Validate(CameraRotation value)
    {
        value ??= Default;
        if (value.Strength is < 0 or > 100) throw new InvalidDataException("平滑旋转强度必须在 0～100% 之间");
        if(value.Keys==null)throw new InvalidDataException("镜头旋转快捷键无效");
        value.Keys.Validate();
        return value;
    }
}
// 只在本账号游戏位于前台时读取三个已配置的快捷键。只传动作，不传键值。
internal static class CameraRotationInput
{
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    internal static int Read(int pid,CameraRotationKeys keys)
    {
        if(GetWindowThreadProcessId(GetForegroundWindow(),out uint foreground)==0 || foreground!=pid)return 0;
        return Resolve(keys,static key=>GetAsyncKeyState(key)<0);
    }
    internal static int Resolve(CameraRotationKeys keys,Func<int,bool> down)
    {
        if(down(91)||down(92))return 0;
        int modifiers=(down(17)?1:0)|(down(18)?2:0)|(down(16)?4:0);
        bool Held(CameraKeyChord key)=>key.Modifiers==modifiers && down(key.Key);
        if(Held(keys.Level))return 3;
        bool left=Held(keys.Left),right=Held(keys.Right);
        return left==right?0:left?1:2;
    }
    internal static long Command(long tick,int action)=>action is >=1 and <=3 ? (tick & ~3L) | (uint)action : 0;
}
internal interface ICameraRotationController
{
    void SetRotation(CameraRotation settings);
    void PollRotationInput() { }
}

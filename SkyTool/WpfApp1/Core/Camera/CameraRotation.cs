using System;
using System.IO;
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
internal interface ICameraRotationController
{
    void SetRotation(CameraRotation settings);
}

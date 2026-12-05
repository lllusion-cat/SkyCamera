using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace InfiniteEnergy.Camera;

internal sealed record CameraRigPose(float X, float Y, float Z, float ForwardX, float ForwardY, float ForwardZ,
    float Roll, float Zoom, float Blur, float Brightness, float FieldOfView)
{
    internal void Validate()
    {
        float[] coordinates = { X, Y, Z };
        float len = ForwardX*ForwardX + ForwardY*ForwardY + ForwardZ*ForwardZ;
        if (coordinates.Any(x => !float.IsFinite(x) || MathF.Abs(x)>1000000) || !(len>0.99f && len<1.01f)
            || !float.IsFinite(Roll) || MathF.Abs(Roll)>MathF.PI
            || !(Zoom>=0 && Zoom<=1) || !(Blur>=0 && Blur<=1) || !(Brightness>=0 && Brightness<=1)
            || !(FieldOfView>=0.0625f && FieldOfView<=MathF.PI))
            throw new InvalidDataException("机位的位置或镜头参数无效");
    }
}
internal sealed record CameraShotLook(bool WideAngle, CameraAspect Aspect, CameraFilter Filter, int FilterStrength,
    CameraProfessional Professional, CameraPhotoQuality Quality)
{
    internal void Validate()
    {
        if (!Enum.IsDefined(Aspect) || !Enum.IsDefined(Filter) || FilterStrength is <0 or >100
            || Professional == null || Quality == null) throw new InvalidDataException("机位画面设置无效");
        CameraProfessional.Validate(Professional); CameraPhotoQuality.Validate(Quality);
    }
}
internal sealed record CameraShot(Guid Id, string Name, string Map, CameraRigPose Pose, CameraShotLook Look)
{
    public override string ToString() => Name;
    internal static string ValidName(string name)
    {
        name = name?.Trim();
        if (string.IsNullOrWhiteSpace(name) || name.Length>40 || name.Any(char.IsControl))
            throw new InvalidDataException("请输入 1～40 个字符的机位名称");
        return name;
    }
    internal static string UniqueName(string name, IEnumerable<CameraShot> shots, Guid? except = null)
    {
        name = ValidName(name);
        var names = shots.Where(s => s.Id != except).Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!names.Contains(name)) return name;
        int suffixAt = name.LastIndexOf('（');
        if (suffixAt > 0 && name.EndsWith('）') && int.TryParse(name.AsSpan(suffixAt + 1, name.Length - suffixAt - 2), out int number) && number >= 2)
            name = name[..suffixAt];
        for (int i = 2; ; i++)
        {
            string suffix = $"（{i}）";
            string candidate = name[..Math.Min(name.Length, 40 - suffix.Length)] + suffix;
            if (!names.Contains(candidate)) return candidate;
        }
    }
    internal void Validate()
    {
        ValidName(Name);
        if (Id==Guid.Empty || string.IsNullOrWhiteSpace(Map) || Map.Length>100 || Map.Any(char.IsControl)
            || Pose==null || Look==null) throw new InvalidDataException("机位记录无效");
        Pose.Validate(); Look.Validate();
    }
}
internal sealed record CameraRigCapture(string Map, CameraRigPose Pose);

// The game session is part of the key: another account sharing one installation
// must never load or overwrite this account's named positions. No heap pointers
// are persisted. Reopening the tool against the same game restores the library.
internal sealed class CameraShotStore
{
    private readonly string _path;
    private static readonly JsonSerializerOptions Json = Options();
    private sealed record Document(int Version, string ImageVersion, CameraShot[] Shots);
    internal CameraShotStore(GameProcessIdentity target, string root = null)
    {
        string identity = target.ImagePath.ToUpperInvariant()+"|"+target.ProcessId+"|"+target.CreatedFileTime;
        string key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        _path = Path.Combine(root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SkySaki", "SkyCamera", "shots"), key+".json");
    }
    private static JsonSerializerOptions Options()
    {
        var resolver = new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info =>
        {
            if (info.Type!=typeof(CameraProfessional) && info.Type!=typeof(CameraPhotoQuality)) return;
            info.CreateObject = info.Type==typeof(CameraProfessional) ? () => new CameraProfessional() : () => new CameraPhotoQuality();
            foreach (var property in info.Type.GetProperties(BindingFlags.Instance|BindingFlags.NonPublic)
                .Where(p => p.GetMethod!=null && p.SetMethod!=null))
            {
                var member = info.CreateJsonPropertyInfo(property.PropertyType, property.Name);
                member.Get = property.GetValue; member.Set = property.SetValue; info.Properties.Add(member);
            }
        });
        return new() { TypeInfoResolver=resolver, WriteIndented=true, MaxDepth=24 };
    }
    internal CameraShot[] Load()
    {
        if (!File.Exists(_path)) return Array.Empty<CameraShot>();
        if (new FileInfo(_path).Length>2*1024*1024) throw new InvalidDataException("机位文件过大");
        var document = JsonSerializer.Deserialize<Document>(File.ReadAllText(_path), Json);
        if (document==null || document.Version!=1 || document.ImageVersion!=CameraGameLayout.Create().ImageSha256
            || document.Shots==null || document.Shots.Length>256) throw new InvalidDataException("机位文件版本或内容无效");
        Validate(document.Shots); return document.Shots;
    }
    private static void Validate(IReadOnlyCollection<CameraShot> shots)
    {
        if (shots.Count>256 || shots.Any(s=>s==null) || shots.Select(s=>s.Id).Distinct().Count()!=shots.Count)
            throw new InvalidDataException("机位数量或标识无效");
        foreach (var shot in shots) shot.Validate();
    }
    internal void Save(IReadOnlyCollection<CameraShot> shots)
    {
        Validate(shots); Directory.CreateDirectory(Path.GetDirectoryName(_path));
        string temp = _path+"."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(new Document(1,CameraGameLayout.Create().ImageSha256,shots.ToArray()),Json),new UTF8Encoding(false));
            File.Move(temp,_path,true);
        }
        finally { if(File.Exists(temp)) File.Delete(temp); }
    }

}

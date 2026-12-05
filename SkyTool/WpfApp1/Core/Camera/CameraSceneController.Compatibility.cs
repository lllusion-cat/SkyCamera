using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed partial class CameraSceneController
{
    // Shader ABI is a resource interface, independent of the executable's
    // version/hash. Validate before admitting the session, and again on use.
    internal static void ValidateResources(string imagePath, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var pak = ZipFile.OpenRead(Path.Combine(Path.GetDirectoryName(imagePath), "pak", "initial.pak"));
        foreach (string name in Sources.Keys)
        {
            token.ThrowIfCancellationRequested();
            ReadVerifiedSource(pak, name, token);
        }
    }
    private static byte[] ReadVerifiedSource(ZipArchive pak, string name, CancellationToken token = default)
    {
        byte[] Entry(string suffix)
        {
            string path = "Data/Shaders/Bin/" + name + suffix;
            var entries = pak.Entries.Where(e => e.FullName == path).ToArray();
            if (entries.Length != 1) throw new InvalidDataException(name + "：资源缺失或名称不唯一。");
            var file = entries[0];
            if (file.Length is < 1 or > 1024 * 1024) throw new InvalidDataException(name + "：资源大小无效。");
            using var input = file.Open();
            var bytes = new byte[checked((int)file.Length)];
            input.ReadExactly(bytes); token.ThrowIfCancellationRequested();
            if (input.ReadByte() != -1) throw new InvalidDataException(name + "：资源读取长度不一致。");
            return bytes;
        }
        byte[] source = Entry("-12f.win.fs.spv");
        if (Convert.ToHexString(SHA256.HashData(source)) != Sources[name]
            || !Entry("-12f.win.ref").SequenceEqual(Entry("-13f.win.ref")))
            throw new InvalidDataException(name + "：着色器内容或接口布局不匹配。");
        return source;
    }
}

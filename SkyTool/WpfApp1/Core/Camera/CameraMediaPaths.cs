using System;
using System.IO;

namespace InfiniteEnergy.Camera;

internal sealed record CameraMediaPaths(string Photos = "", string Videos = "")
{
    // Resolve only within the selected installation. Never borrow another account's directory.
    internal static CameraMediaPaths Detect(string executable)
    {
        if (string.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable))
            throw new ArgumentException("请先选择游戏进程，再自动识别媒体路径。");
        string root = Path.GetDirectoryName(Path.GetFullPath(executable));
        string data = Path.Combine(root, "data", "ThatGameCompany", "com.netease.sky");
        string photos = Path.Combine(data, "images");
        string videos = Path.Combine(data, "Record");
        if (Directory.Exists(Path.Combine(videos, "Record"))) videos = Path.Combine(videos, "Record");
        return new(Directory.Exists(photos) ? photos : "", Directory.Exists(videos) ? videos : "");
    }
}

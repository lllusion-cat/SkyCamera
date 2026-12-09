namespace Sky.Camera.Video;

/// <summary>仅检查随包的 RIFE；开始处理时才加载，不下载或加载其他视频模型。</summary>
public sealed class ModelManager
{
    public static string DefaultRoot
    {
        get
        {
            string bundled = Path.Combine(AppContext.BaseDirectory, "Assets", "Models");
            return File.Exists(Path.Combine(bundled, "RIFE", "rife49.onnx")) ? bundled
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SkyCamera", "Models");
        }
    }
    public string Root { get; }
    public string RifePath => Path.Combine(Root, "RIFE", "rife49.onnx");
    public ModelManager(string? root = null) => Root = Path.GetFullPath(root ?? DefaultRoot);
    public IReadOnlyList<string> MissingFiles() => !File.Exists(RifePath) || new FileInfo(RifePath).Length < 1024
        ? new[] { "RIFE/rife49.onnx" } : Array.Empty<string>();
}

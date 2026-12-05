namespace SkyCamera.Update;
public static class InstallationPaths
{
    public static string WritableRoot(string applicationDirectory)
    {
        string app = Path.GetFullPath(applicationDirectory).TrimEnd(Path.DirectorySeparatorChar);
        var parent = Directory.GetParent(app);
        if (parent?.Name.Equals("releases", StringComparison.OrdinalIgnoreCase) == true && parent.Parent is { } root && File.Exists(Path.Combine(root.FullName, "active.json")))
            return root.FullName;
        return app;
    }
}

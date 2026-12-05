namespace InfiniteEnergy.Camera;

// Reference layout identity for saved data and diagnostic fixtures. Runtime
// camera admission uses CameraCompatibilityChecker, never this image hash.
internal static class CameraGameLayout
{
    internal const string ImageSha256 = "FA21A17D71C489F167F17D6077880AE720824EDBD4C4403969FC696744765C0C";
    internal static ActivityLayout Create() => new()
    {
        ImageSha256 = ImageSha256,
        ContextGlobal = 0x4728460,
        PositionRelative = 0x436C4A8,
        ContextVtable = 0x2437900,
        PlayerVtable = 0x2495CC0,
        LocalPlayerFlag = 0xB930
    };
}

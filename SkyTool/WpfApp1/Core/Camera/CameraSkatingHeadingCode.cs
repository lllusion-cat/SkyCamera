namespace InfiniteEnergy.Camera;

// Rotate only the evaluated model's three basis columns around world Y.
// Capture a unit horizontal heading in the first valid backhand frame; keep
// native tilt, scale, translation, skeleton and collision steering untouched.
internal static class CameraSkatingHeadingCode
{
    internal static void Emit(CandleHookCode.Builder c)
    {
        c.Hex("4183BB"); c.Bytes(System.BitConverter.GetBytes(CameraSkatingController.HeadingEnabled)); c.Hex("01"); c.Jcc(0x85, "heading-done");
        foreach (int column in new[] { 0x80, 0x90, 0xA0 })
            foreach (int axis in new[] { 0, 4, 8 }) {
                c.Hex("8B86"); c.Bytes(System.BitConverter.GetBytes(column + axis));
                c.Hex("25FFFFFF7F3D0000807F"); c.Jcc(0x83, "heading-done");
            }
        // Save every SSE register used here, including upper scalar lanes.
        c.Hex("4883EC60");
        for (int i = 0; i < 6; i++) c.Hex("0F11" + (0x44 + i * 8).ToString("X2") + "24" + (i * 16).ToString("X2"));
        c.Hex("F30F1086A0000000F30F108EA80000000F28D0F30F59D00F28D9F30F59D9F30F58D3");
        c.Hex("B877CC2B32660F6ED80F2ED3"); c.Jcc(0x86, "heading-pop"); // > 1e-8, ordered
        c.Hex("B820BCBE4C660F6ED80F2ED3"); c.Jcc(0x87, "heading-pop"); // <= 1e8
        c.Hex("F30F51D2F30F5EC2F30F5ECA");
        c.Hex("4183BB"); c.Bytes(System.BitConverter.GetBytes(CameraSkatingController.HeadingReady)); c.Hex("01"); c.Jcc(0x84, "heading-rotate");
        c.Hex("F3410F1183"); c.Bytes(System.BitConverter.GetBytes(CameraSkatingController.HeadingX));
        c.Hex("F3410F118B"); c.Bytes(System.BitConverter.GetBytes(CameraSkatingController.HeadingZ));
        c.Hex("41C783"); c.Bytes(System.BitConverter.GetBytes(CameraSkatingController.HeadingReady)); c.Bytes(System.BitConverter.GetBytes(1));
        c.Jump("heading-frame");
        c.Label("heading-rotate");
        c.Hex("F3410F1093"); c.Bytes(System.BitConverter.GetBytes(CameraSkatingController.HeadingX));
        c.Hex("F3410F109B"); c.Bytes(System.BitConverter.GetBytes(CameraSkatingController.HeadingZ));
        // cos(delta) = dot(current,target); sin(delta) = cross(current,target).
        c.Hex("0F28E0F30F59E20F28E9F30F59EBF30F58E50F28E9F30F59EAF30F59C3F30F5CE8");
        foreach (int column in new[] { 0x80, 0x90, 0xA0 }) {
            c.Hex("F30F1086"); c.Bytes(System.BitConverter.GetBytes(column));
            c.Hex("F30F108E"); c.Bytes(System.BitConverter.GetBytes(column + 8));
            c.Hex("0F28D0F30F59D40F28D9F30F59DDF30F58D3F30F59CCF30F59C5F30F5CC8");
            c.Hex("F30F1196"); c.Bytes(System.BitConverter.GetBytes(column));
            c.Hex("F30F118E"); c.Bytes(System.BitConverter.GetBytes(column + 8));
        }
        c.Label("heading-frame");
        c.Hex("498B43188B80C0170000418983"); c.Bytes(System.BitConverter.GetBytes(CameraSkatingController.HeadingFrame));
        c.Label("heading-pop");
        for (int i = 0; i < 6; i++) c.Hex("0F10" + (0x44 + i * 8).ToString("X2") + "24" + (i * 16).ToString("X2"));
        c.Hex("4883C460");
        c.Label("heading-done");
    }
}

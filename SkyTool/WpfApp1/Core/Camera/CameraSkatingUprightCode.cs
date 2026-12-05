using System;

namespace InfiniteEnergy.Camera;

// Remove pitch/roll from the final evaluated model basis around world up.
// Preserve its current horizontal facing, each column's magnitude, handedness,
// homogeneous components and translation. Native bones and physics stay intact.
internal static class CameraSkatingUprightCode
{
    internal static void Emit(CandleHookCode.Builder c)
    {
        void Data(string op, int offset) { c.Hex(op); c.Bytes(BitConverter.GetBytes(offset)); }
        void Scalar(string op, int register, int offset) {
            c.Hex("F30F" + op + (0x86 + register * 8).ToString("X2")); c.Bytes(BitConverter.GetBytes(offset));
        }
        void Reg(string op, int target, int source) => c.Hex("F30F" + op + (0xC0 + target * 8 + source).ToString("X2"));
        void Bound(int register) {
            c.Hex("660F7E" + (0xC0 + register * 8).ToString("X2")); // movd eax,xmmN
            c.Hex("3D77CC2B32"); c.Jcc(0x86, "upright-pop"); // norm squared > 1e-8
            c.Hex("3D20BCBE4C"); c.Jcc(0x87, "upright-pop"); // <= 1e8, rejects overflow
        }
        Data("41C783", CameraSkatingController.UprightApplied); c.Hex("00000000");
        Data("4183BB", CameraSkatingController.UprightEnabled); c.Hex("01"); c.Jcc(0x85, "upright-done");
        foreach (int column in new[] { 0x80, 0x90, 0xA0 })
            foreach (int axis in new[] { 0, 4, 8 }) {
                c.Hex("8B86"); c.Bytes(BitConverter.GetBytes(column + axis));
                c.Hex("25FFFFFF7F3D0000807F"); c.Jcc(0x83, "upright-done");
            }
        // Preserve full SSE lanes, including Windows nonvolatile xmm6/xmm7.
        c.Hex("4881EC80000000");
        for (int i = 0; i < 8; i++) c.Hex("0F11" + (0x44 + i * 8).ToString("X2") + "24" + (i * 16).ToString("X2"));
        Scalar("10", 0, 0xA0); Scalar("10", 1, 0xA8);
        c.Hex("0F28D0"); Reg("59", 2, 0); c.Hex("0F28D9"); Reg("59", 3, 1); Reg("58", 2, 3);
        Bound(2); Reg("51", 2, 2); Reg("5E", 0, 2); Reg("5E", 1, 2);
        // Validate and retain all three native column lengths before writing.
        for (int i = 0; i < 3; i++) {
            int column = 0x80 + i * 16;
            Scalar("10", 5, column); Scalar("59", 5, column);
            Scalar("10", 6, column + 4); Scalar("59", 6, column + 4); Reg("58", 5, 6);
            Scalar("10", 6, column + 8); Scalar("59", 6, column + 8); Reg("58", 5, 6);
            Bound(5); Reg("51", i + 2, 5);
        }
        // dot(cross(right,up),forward) determines mirrored orientation.
        // Only XYZ take part in the dot product; native W lanes are preserved.
        c.Hex("0F10AE800000000F10B6900000000FC6EDC90FC6F6D20F59EE");
        c.Hex("0F10BE800000000FC6FFD20F10B6900000000FC6F6C90F59FE0F5CEF0F59AEA0000000");
        c.Hex("0F28F50FC6F655"); Reg("58", 5, 6);
        c.Hex("0F28F50FC6F6AA"); Reg("58", 5, 6);
        c.Hex("660F7EE84189C225FFFFFF7F3D77CC2B32"); c.Jcc(0x86, "upright-pop");
        c.Hex("3D"); c.Bytes(BitConverter.GetBytes(1e12f)); c.Jcc(0x87, "upright-pop"); // determinant <= 1e12
        c.Hex("4585D2"); c.Jcc(0x89, "upright-positive"); // jns
        c.Hex("B800000080660F6EF00F57D6"); // sign on right length preserves determinant
        c.Label("upright-positive");
        c.Hex("0F28E9"); Reg("59", 5, 2); // right.x = forward.z * signed right length
        c.Hex("0F28F0"); Reg("59", 6, 2);
        c.Hex("B800000080660F6EF80F57F7"); // right.z = -forward.x * signed right length
        Reg("59", 0, 4); Reg("59", 1, 4);
        Scalar("11", 5, 0x80); Scalar("11", 6, 0x88);
        Scalar("11", 3, 0x94); Scalar("11", 0, 0xA0); Scalar("11", 1, 0xA8);
        foreach (int offset in new[] { 0x84, 0x90, 0x98, 0xA4 }) {
            c.Hex("C786"); c.Bytes(BitConverter.GetBytes(offset)); c.Hex("00000000");
        }
        c.Hex("498B43188B80C0170000"); Data("418983", CameraSkatingController.UprightFrame);
        Data("41C783", CameraSkatingController.UprightApplied); c.Hex("01000000");
        c.Label("upright-pop");
        for (int i = 0; i < 8; i++) c.Hex("0F10" + (0x44 + i * 8).ToString("X2") + "24" + (i * 16).ToString("X2"));
        c.Hex("4881C480000000");
        c.Label("upright-done");
    }
}

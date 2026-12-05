using System;
namespace InfiniteEnergy.Camera;
internal static class CameraRotationHookCode
{
    // Immediately before native projection/view construction, after the final
    // current basis is freshly copied from the composed camera. Covers every
    // native camera mode and recorder, without changing scene/UI pixel sampling.
    internal const int Site=0x1929EBC;
    internal static readonly byte[] Original=Convert.FromHexString("488D4C2440C5F877");
    internal static byte[] Build(long data,long global,long contextType,long playerType,long helper,long continuation)
    {
        var c=new CandleHookCode.Builder();
        c.Hex("9C5051524150415141524153");
        c.Hex("49BB");c.Int64(data);
        // A secondary pass supplies an absolute saved roll. Do not advance or
        // apply the main camera's keyboard rotation while rendering that pass.
        c.Hex("498B83900000004885C0");c.Jcc(0x84,"scope-ok");
        c.Hex("833801");c.Jcc(0x84,"done");
        c.Label("scope-ok");
        c.Hex("41FF43784989BB8000000049899388000000"); // entries, observed renderer/camera
        // RDI is the renderer supplied to 18BC970, not the game context.
        // Resolve the published context and verify its renderer and final camera.
        c.Hex("498B43104885C0");c.Jcc(0x84,"done");
        c.Hex("49BA");c.Int64(global);c.Hex("493B02");c.Jcc(0x85,"done");
        c.Hex("49BA");c.Int64(contextType);c.Hex("4C3910");c.Jcc(0x85,"done");
        c.Hex("483BB8C0010000");c.Jcc(0x85,"done");
        c.Hex("483B90A0000000");c.Jcc(0x85,"done");
        c.Hex("483B9660010000");c.Jcc(0x85,"done");
        c.Hex("488B80300300004885C0");c.Jcc(0x84,"done");
        c.Hex("4883C030493B4318");c.Jcc(0x85,"done");
        c.Hex("49BA");c.Int64(playerType);c.Hex("4C3910");c.Jcc(0x85,"done");
        c.Hex("80B830B9000001");c.Jcc(0x85,"done");
        c.Hex("41FF437C"); // verified native entries
        c.Hex("4889E04883E4F04881EC400200004889842428020000");
        for(int r=0;r<16;r++)Ymm(c,r,false);
        c.Hex("4C89D94D8B43104989F948B8");c.Int64(helper);c.Hex("FFD0");
        for(int r=0;r<16;r++)Ymm(c,r,true);
        c.Hex("488BA42428020000");
        c.Label("done");c.Hex("415B415A415941585A59589D");
        c.Hex(Convert.ToHexString(Original));c.Hex("FF2500000000");c.Int64(continuation);
        return c.Finish();
    }
    private static void Ymm(CandleHookCode.Builder c,int r,bool load) => c.Hex("C4"+(r<8?"E1":"61")+"7E"+(load?"6F":"7F")
        +(0x84|((r&7)<<3)).ToString("X2")+"24"+Convert.ToHexString(BitConverter.GetBytes(32+r*32)));
}

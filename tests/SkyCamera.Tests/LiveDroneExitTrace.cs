using InfiniteEnergy;
using InfiniteEnergy.Camera;
using System.IO;

// Explicit live diagnostic only: records native exit callers without changing
// any decision or register. Enabled only by the smoke test's trace-drone file.
internal sealed class LiveDroneExitTrace : IDisposable
{
    private readonly ActivityMemory _memory;
    private readonly long _site, _cave;
    private readonly byte[] _jump;
    private static readonly byte[] Original = Convert.FromHexString("554156565753");
    private bool _installed;
    internal LiveDroneExitTrace(GameProcessIdentity target)
    {
        _memory = new ActivityMemory(target.ProcessId, target);
        _site = _memory.ModuleBase + 0x18C3B40;
        if (!_memory.Read(_site, Original.Length).SequenceEqual(Original))
            throw new InvalidDataException("Drone exit diagnostic prologue mismatch");
        _cave = _memory.AllocateNear(_site, 20480);
        long data = _cave + 4096;
        _memory.Write(data, new byte[20480]);
        var c = new CandleHookCode.Builder();
        c.Hex("9C504152415349BB"); c.Int64(data);
        c.Hex("B801000000F0490FC10383E07F4989C249C1E2074D01DA4983C208");
        c.Hex("49890A498952084D894210");
        c.Hex("488B442420498942184889E849894220");
        c.Hex("0FB64138418942280FB641644189422C");
        for (int i = 0; i < 8; i++)
            c.Hex($"488B4424{32+i*8:X2}498942{48+i*8:X2}");
        c.Hex("415B415A589D"); c.Hex(Convert.ToHexString(Original));
        c.Hex("FF2500000000"); c.Int64(_site + Original.Length);
        _memory.Write(_cave, c.Finish()); _memory.MakeExecutable(_cave, 4096);
        _jump = CameraAspectHookCode.Jump(_site, _cave, Original.Length);
        _installed = true; _memory.Patch(_site, Original, _jump);
    }
    internal object Snapshot()
    {
        byte[] b = _memory.Read(_cave + 4096, 8 + 128 * 128);
        long count = BitConverter.ToInt64(b);
        var entries = Enumerable.Range(0, (int)Math.Min(count,128)).Select(i => {
            int offset=8+i*128;
            return new { Slot=i, Camera=Convert.ToHexString(b.AsSpan(offset,8)),
                Caller=$"{BitConverter.ToInt64(b,offset+24)-_memory.ModuleBase:X}",
                Mode=BitConverter.ToInt32(b,offset+40),Active=BitConverter.ToInt32(b,offset+44),
                Stack=Enumerable.Range(0,8).Select(j=>$"{BitConverter.ToInt64(b,offset+48+j*8):X}").ToArray() };
        }).ToArray();
        return new { Count=count,Entries=entries };
    }
    public void Dispose()
    {
        if (_installed && !_memory.HasExited)
            _memory.Patch(_site, _jump, Original);
        _installed=false; _memory.Dispose();
        // An entered trampoline may still return. Leave its inert allocation.
    }
}

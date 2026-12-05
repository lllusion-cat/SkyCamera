using System;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;

// Explicit diagnostic only: always executes the original cancellation. It does
// not change movement, animation channels, action permissions or remote avatars.
internal sealed class CameraActionCancellationObservation : IDisposable
{
    internal const int Site = 0x1AD54B0, Entries = 32, HeaderBytes = 128, EntryBytes = 128;
    internal const int CompletionModeReset = 0x1AF1043;
    internal static readonly byte[] Original = Convert.FromHexString("555657534881EC58090000");
    internal sealed record Sample(uint Ticket, long Caller, ulong Hash, int Mode, uint Sequence,
        ulong Flags, float NativeMotion, int Lower, int Upper, int Node, uint Frame, int AnimationState,
        int Kind, long Argument, ulong IncomingHash, int TaskPrecondition, int TaskNodeValid,
        int TaskPlayerState, float TaskIdleDelay, int TaskStarted, int TaskMoving, int TaskFlags, float TaskParameter);
    internal static readonly (int Rva, byte[] Original)[] Sites = {
        (Site, Original),
        (CameraDronePoseController.CommandSite, CameraDronePoseController.CommandOriginal),
        (0x1AD19E0, Convert.FromHexString("554889E583FA04")),
        (CompletionModeReset, Convert.FromHexString("C7816834000000000000"))
    };
    internal static readonly (int Rva, byte[] Original)[] TaskSites = {
        (0xCB16AE, Convert.FromHexString("34014420E84108C6")),
        (0xCB16C5, new byte[] { 0xE8 }.Concat(BitConverter.GetBytes(0x15FF190-0xCB16CA)).ToArray()),
        (0xCB1FFE, new byte[] { 0xE8 }.Concat(BitConverter.GetBytes(0x15FF190-0xCB2003)).ToArray())
    };
    private const int CodeBytes = 8192;
    private readonly ActivityMemory _memory;
    private long _cave, _context, _player, _renderer;
    private readonly System.Collections.Generic.List<(int Rva, byte[] Original, byte[] Jump)> _patches = new();
    private bool _installed, _published, _disposed;
    private uint _last;
    private long Data => _cave + CodeBytes;

    internal CameraActionCancellationObservation(GameProcessIdentity target)
    {
        CameraCompatibilityChecker.Check(target, CancellationToken.None).RequirePassed();
        _memory = new ActivityMemory(target.ProcessId, target);
    }

    internal static byte[] Build(long data, long module, long continuation, int kind = 0, byte[] original = null)
    {
        var c = new CandleHookCode.Builder();
        bool task = kind >= 4;
        // Flags and every scratch register are restored before native dispatch.
        c.Hex("9C5052415041524153"); if (task) c.Hex("51"); c.Hex("49BB"); c.Int64(data);
        c.Hex("41833B01"); c.Jcc(0x85, "native");
        c.Hex("49BA"); c.Int64(module + 0x4728460); c.Hex("4D8B124D85D2"); c.Jcc(0x84, "native");
        c.Hex("4D3B5308"); c.Jcc(0x85, "native");
        c.Hex("48B8"); c.Int64(module + 0x2437900); c.Hex("493902"); c.Jcc(0x85, "native");
        c.Hex("498B82300300004885C0"); c.Jcc(0x84, "native");
        c.Hex("4883C03049394310"); c.Jcc(0x85, "native");
        c.Hex("49BA"); c.Int64(module + 0x2495CC0); c.Hex("4C3910"); c.Jcc(0x85, "native");
        c.Hex("80B830B9000001"); c.Jcc(0x85, "native");
        c.Hex("4D8B53084D8B92C00100004D85D2"); c.Jcc(0x84, "native");
        c.Hex("4D3B5318"); c.Jcc(0x85, "native");
        c.Hex("458B92C0170000452B53044183FA78"); c.Jcc(0x87, "native");
        c.Hex("4C8D504041C1EA094183E2184E8B5410404D85D2"); c.Jcc(0x84, "native");
        c.Hex("493982F8530000"); c.Jcc(0x85, "native");
        if (task) {
            // RSI is the native action task at these three local call sites.
            // Validate its owner before reading task fields; RCX is restored
            // before the native decision or task-termination call executes.
            c.Hex("483986F0050000"); c.Jcc(0x85, "native"); c.Hex("4C89D1");
        } else { c.Hex("4939CA"); c.Jcc(0x85, "native"); }
        c.Hex("41B801000000F0450FC1432041FFC04589C24183E21F49C1E2074F8D941380000000");
        c.Hex("41C7020000000045894204488B44243049894208");
        if (kind == 3) {
            // This is a store inside the completion callback, not a function
            // entry. Identify the actual writer instead of its saved RBP.
            c.Hex("48B8"); c.Int64(module + CompletionModeReset); c.Hex("49894208");
        }
        c.Hex("488B4108498942108B8168340000418942188B41044189421C");
        c.Hex("488B4144498942208B812853000041894228");
        c.Hex("8B81CC5200004189422C8B81D452000041894230");
        c.Hex("8B81041B000041894234418B4304418942388B81981700004189423C");
        c.Hex("41C74240"); c.Bytes(BitConverter.GetBytes(kind));
        c.Hex("488B4424184989424849C7425800000000");
        if (kind == 3) c.Hex("49C7424800000000");
        if (kind == 1) {
            // Hash the incoming native command while its string is still alive.
            // Reading is bounded and never changes the command or its arguments.
            c.Hex("488B5424184885D2"); c.Jcc(0x84, "publish");
            c.Hex("48B8"); c.Int64(unchecked((long)14695981039346656037UL));
            c.Hex("41B860000000"); c.Label("hash");
            c.Hex("803A00"); c.Jcc(0x84, "hashed");
            c.Hex("3202490FAF436848FFC241FFC8"); c.Jcc(0x85, "hash");
            c.Label("hashed"); c.Hex("49894258");
        }
        if (task) {
            c.Hex("48B8"); c.Int64(module + TaskSites[kind-4].Rva); c.Hex("4989420849897248");
            c.Hex("8B86F805000049894258450FB6C645894260");
            c.Hex("488B4424280FB6C04189426445897A68");
            c.Hex("8B860C0600004189426C0FB686FC05000041894270");
            c.Hex("0FB68608060000418942740FB6462441894278");
            c.Hex("8B86040600004189427C");
        }
        c.Label("publish"); c.Hex("458B4204458902");
        c.Label("native"); if(task)c.Hex("59"); c.Hex("415B415A41585A589D");
        if (kind is 5 or 6) { c.Hex("FF2500000000"); c.Int64(module+0x15FF190); }
        else { c.Bytes(original ?? Original); c.Hex("FF2500000000"); c.Int64(continuation); }
        return c.Finish();
    }

    internal void Install(bool transitionsOnly = false, bool observeCompletion = true, bool observeTask = false)
    {
        if (_cave != 0 || _disposed) throw new InvalidOperationException("动作观察已经启动或尚未恢复。");
        var actor = LocalActorResolver.Resolve(_memory, CameraGameLayout.Create());
        _context = actor.Context; _player = actor.Player; _renderer = _memory.Pointer(_context + 0x1C0);
        long animation = _memory.Pointer(_player + 0x40 + (((uint)(_player + 0x40) >> 9) & 0x18));
        if (_memory.Pointer(animation + 0x53F8) != _player) throw new InvalidDataException("动作组件所属角色不匹配。");
        var selected = Sites.Select((site,index)=>(site.Rva,site.Original,Kind:index))
            .Where(s=>(!transitionsOnly||s.Kind!=0)&&(observeCompletion||s.Kind!=3))
            .Concat(observeTask ? TaskSites.Select((site,index)=>(site.Rva,site.Original,Kind:index+4)) : Array.Empty<(int Rva,byte[] Original,int Kind)>()).ToArray();
        foreach (var site in selected)
            if (!_memory.Read(_memory.ModuleBase + site.Rva, site.Original.Length).SequenceEqual(site.Original))
                throw new InvalidDataException($"动作观察入口已占用或版本不匹配：0x{site.Rva:X}。");
        _cave = _memory.AllocateNear(_memory.ModuleBase + Site, CodeBytes+4096);
        _memory.Write(Data, new byte[8192]);
        _memory.Write(Data + 8, BitConverter.GetBytes(_context).Concat(BitConverter.GetBytes(_player)).Concat(BitConverter.GetBytes(_renderer)).ToArray());
        _memory.Write(Data + 104, BitConverter.GetBytes(1099511628211UL));
        foreach (var site in selected) {
            long at = _cave + site.Kind * 1024;
            byte[] code = Build(Data, _memory.ModuleBase, _memory.ModuleBase + site.Rva + site.Original.Length, site.Kind, site.Original);
            if (code.Length > 1024) throw new InvalidDataException("动作观察代码超过预留页。");
            _memory.Write(at, code);
        }
        _memory.MakeExecutable(_cave, CodeBytes);
        foreach (var site in selected) {
            byte[] jump = CameraAspectHookCode.Jump(_memory.ModuleBase + site.Rva, _cave + site.Kind * 1024, site.Original.Length);
            if(site.Kind is 5 or 6)jump[0]=0xE8;
            _patches.Add((site.Rva, site.Original, jump)); _installed = _published = true;
            _memory.Patch(_memory.ModuleBase + site.Rva, site.Original, jump);
        }
        Renew();
    }

    private void Renew()
    {
        var actor = LocalActorResolver.Resolve(_memory, CameraGameLayout.Create());
        if (actor.Context != _context || actor.Player != _player || _memory.Pointer(_context + 0x1C0) != _renderer)
            throw new InvalidDataException("场景或本地角色已切换，结束动作观察。");
        foreach (var patch in _patches)
            if (!_memory.Read(_memory.ModuleBase + patch.Rva, patch.Jump.Length).SequenceEqual(patch.Jump))
                throw new InvalidDataException("动作观察入口发生冲突。");
        _memory.Write(Data + 4, _memory.Read(_renderer + 0x17C0, 4));
        _memory.Write(Data, BitConverter.GetBytes(1));
    }

    internal Sample[] Read()
    {
        if (!_installed || _disposed) throw new InvalidOperationException("动作观察未运行。");
        Renew();
        byte[] bytes = _memory.Read(Data + HeaderBytes, Entries * EntryBytes);
        var result = new System.Collections.Generic.List<Sample>();
        for (int n = 0; n < Entries; n++)
        {
            int p = n * EntryBytes;
            uint ticket = BitConverter.ToUInt32(bytes, p);
            if (ticket == 0 || ticket <= _last || (ticket & (Entries - 1)) != n
                || BitConverter.ToUInt32(_memory.Read(Data + HeaderBytes + p, 4)) != ticket) continue;
            result.Add(new(ticket, BitConverter.ToInt64(bytes,p+8)-_memory.ModuleBase, BitConverter.ToUInt64(bytes,p+16),
                BitConverter.ToInt32(bytes,p+24), BitConverter.ToUInt32(bytes,p+28), BitConverter.ToUInt64(bytes,p+32),
                BitConverter.ToSingle(bytes,p+40), BitConverter.ToInt32(bytes,p+44), BitConverter.ToInt32(bytes,p+48),
                BitConverter.ToInt32(bytes,p+52), BitConverter.ToUInt32(bytes,p+56), BitConverter.ToInt32(bytes,p+60),
                BitConverter.ToInt32(bytes,p+64), BitConverter.ToInt64(bytes,p+72), BitConverter.ToUInt64(bytes,p+88),
                BitConverter.ToInt32(bytes,p+96), BitConverter.ToInt32(bytes,p+100), BitConverter.ToInt32(bytes,p+104),
                BitConverter.ToSingle(bytes,p+108), BitConverter.ToInt32(bytes,p+112), BitConverter.ToInt32(bytes,p+116),
                BitConverter.ToInt32(bytes,p+120), BitConverter.ToSingle(bytes,p+124)));
        }
        var ordered = result.OrderBy(s => s.Ticket).ToArray();
        if (ordered.Length > 0) _last = ordered[^1].Ticket;
        return ordered;
    }

    public void Dispose()
    {
        if (_disposed) return;
        if (_cave != 0 && !_memory.HasExited)
        {
            _memory.Write(Data, BitConverter.GetBytes(0));
            if (_installed)
            {
                for (int n = _patches.Count - 1; n >= 0; n--) {
                    var patch = _patches[n];
                    if (!_memory.Read(_memory.ModuleBase + patch.Rva, patch.Original.Length).SequenceEqual(patch.Original))
                        _memory.Patch(_memory.ModuleBase + patch.Rva, patch.Jump, patch.Original);
                    _patches.RemoveAt(n);
                }
                _installed = false;
            }
            if (!_published) _memory.FreeUninstalled(_cave);
        }
        _memory.Dispose(); _disposed = true;
    }
}

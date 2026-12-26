using System;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

internal interface ICameraIconHideController
{
    void SetIconHideRepair(bool enabled);
}

// 只补齐原生录像图标的隐藏判断，不改变录像可用性、输入、计时或拍摄状态。
internal sealed class CameraIconHideController(ActivityMemory memory)
{
    internal const int Site = 0x7CF610, UiHideOffset = 0xBC686;
    internal static readonly byte[] Original = Convert.FromHexString("555657534881ECA8010000");
    internal static readonly (long Rva, string Hex)[] Anchors = {
        (0x14C23E9, "0FB68186C60B0084C07413228221010000750B"),
        (0x14C2C10, "554889E5C68184C60B0002889185C60B005DC3"),
        (0xC33C2B, "498B4D68488B9424B0000000E8B4B5B9FF")
    };
    private long _cave, _context, _player, _renderer, _ui;
    private byte[] _jump;
    private bool _attempted, _installed, _published;
    private ulong _lastTick;
    internal bool Enabled { get; private set; }
    private long Data => _cave + 4096;

    internal static byte[] Build(long data, long module, long continuation)
    {
        var c = new CandleHookCode.Builder();
        c.Hex("9C504152415349BB"); c.Int64(data);
        c.Hex("41833B01"); c.Jcc(0x85, "native");
        c.Hex("49BA"); c.Int64(module + 0x4728460);
        c.Hex("4D8B124D85D2"); c.Jcc(0x84, "native");
        c.Hex("4D3B5308"); c.Jcc(0x85, "native");
        c.Hex("4C39D2"); c.Jcc(0x85, "native"); // 原生调用的 context 必须一致
        c.Hex("48B8"); c.Int64(module + 0x2437900);
        c.Hex("493902"); c.Jcc(0x85, "native");
        c.Hex("498B82300300004885C0"); c.Jcc(0x84, "native");
        c.Hex("4883C030493B4310"); c.Jcc(0x85, "native");
        c.Hex("49BA"); c.Int64(module + 0x2495CC0);
        c.Hex("4C3910"); c.Jcc(0x85, "native");
        c.Hex("80B830B9000001"); c.Jcc(0x85, "native");
        c.Hex("4D8B53084D8B92C00100004D85D2"); c.Jcc(0x84, "native");
        c.Hex("4D3B5318"); c.Jcc(0x85, "native");
        c.Hex("458B92C0170000452B53044183FA78"); c.Jcc(0x87, "native");
        c.Hex("4D8B53084D8B92400700004D85D2"); c.Jcc(0x84, "native");
        c.Hex("4D3B5320"); c.Jcc(0x85, "native");
        c.Hex("49FF43304180BA86C60B0003"); c.Jcc(0x87, "native");
        c.Hex("4180BA86C60B0000"); c.Jcc(0x84, "native");
        c.Hex("49FF4338415B415A589DC3"); // 仅跳过录像按钮绘制；恢复所有寄存器和标志
        c.Label("native"); c.Hex("415B415A589D"); c.Hex(Convert.ToHexString(Original));
        c.Hex("FF2500000000"); c.Int64(continuation);
        return c.Finish();
    }
    private void Require(byte[] bytes)
    {
        if (!memory.Read(memory.ModuleBase + Site, bytes.Length).SequenceEqual(bytes))
            throw new InvalidDataException("图标隐藏修复入口校验失败");
    }
    private void Install()
    {
        if (_attempted) throw new InvalidOperationException("图标隐藏修复尚未恢复，请关闭注入后重试");
        _attempted = true;
        Require(Original);
        foreach (var (rva, hex) in Anchors)
            if (!memory.Read(memory.ModuleBase + rva, hex.Length / 2).SequenceEqual(Convert.FromHexString(hex)))
                throw new InvalidDataException("图标隐藏修复依赖指令校验失败");
        _cave = memory.AllocateNear(memory.ModuleBase + Site);
        memory.Write(Data, new byte[64]);
        byte[] code = Build(Data, memory.ModuleBase, memory.ModuleBase + Site + Original.Length);
        if (code.Length > 4096) throw new InvalidDataException("图标隐藏修复代码超出预留空间");
        memory.Write(_cave, code); memory.MakeExecutable(_cave, 4096);
        _jump = CameraAspectHookCode.Jump(memory.ModuleBase + Site, _cave, Original.Length);
        _installed = _published = true;
        memory.Patch(memory.ModuleBase + Site, Original, _jump);
    }
    internal void Update(bool enabled, long context, long player)
    {
        if (!enabled) { Disarm(); return; }
        if (!_installed) Install();
        Require(_jump);
        long renderer = memory.Pointer(context + 0x1C0), ui = memory.Pointer(context + 0x740);
        if (memory.Byte(ui + UiHideOffset) > 3) throw new InvalidDataException("原生图标隐藏状态无效");
        if (context != _context || player != _player || renderer != _renderer || ui != _ui)
        {
            Disarm();
            memory.Write(Data + 8, BitConverter.GetBytes(context).Concat(BitConverter.GetBytes(player))
                .Concat(BitConverter.GetBytes(renderer)).Concat(BitConverter.GetBytes(ui)).ToArray());
            _context = context; _player = player; _renderer = renderer; _ui = ui;
        }
        ulong tick = BitConverter.ToUInt64(memory.Read(Data + 48, 8));
        Enabled = tick != _lastTick; _lastTick = tick;
        memory.Write(Data + 4, BitConverter.GetBytes(memory.Int32(renderer + 0x17C0)));
        memory.Write(Data, BitConverter.GetBytes(1));
    }
    internal object ReadDiagnostics() => _cave == 0 ? null : new { Enabled, State = Convert.ToHexString(memory.Read(Data, 64)) };
    internal void Disarm()
    {
        Enabled = false;
        if (_cave != 0 && !memory.HasExited) memory.Write(Data, BitConverter.GetBytes(0));
    }
    internal void Restore()
    {
        Disarm();
        if (memory.HasExited) return;
        if (_installed)
        {
            if (!memory.Read(memory.ModuleBase + Site, Original.Length).SequenceEqual(Original))
                memory.Patch(memory.ModuleBase + Site, _jump, Original);
            _installed = false;
        }
        // 已发布的跳板可能仍有在途返回，保留失效页直至游戏进程退出。
        if (_cave != 0 && !_published) { memory.FreeUninstalled(_cave); _cave = 0; }
    }
}

using System;
using System.IO;
using System.Linq;

namespace InfiniteEnergy.Camera;

internal interface ICameraDronePoseController
{
    void SetDronePoseRepair(bool enabled);
}

// Separate from camera hover: only the local avatar's controller animation and
// forced body-facing update are suppressed. Flight/input and camera pose are native.
internal sealed class CameraDronePoseController(ActivityMemory memory)
{
    internal const int TickSite = 0x1937830, CommandSite = 0x1AD1710;
    internal const int TakeOut = 0x37B07EB, PutBack = 0x380DECF, TurnLeft = 0x385B268, TurnRight = 0x3856FC0;
    internal static readonly byte[] TickOriginal = Convert.FromHexString("5556574881ECD0000000");
    internal static readonly byte[] CommandOriginal = Convert.FromHexString("5541574156");
    private long _cave, _context, _player, _renderer;
    private byte[] _tickJump, _commandJump;
    private bool _attempted, _installed, _published;
    private ulong _lastApplied;
    internal bool Enabled { get; private set; }
    private long Data => _cave + 4096;
    internal static ulong Hash(string value)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in value) hash = unchecked((hash ^ (byte)c) * 1099511628211UL);
        return hash;
    }
    private static CandleHookCode.Builder Start(long data, int counter)
    {
        var c = new CandleHookCode.Builder();
        c.Hex("9C504152415349BB"); c.Int64(data);
        c.Hex("49FF43" + counter.ToString("X2") + "41833B01"); c.Jcc(0x85, "native");
        return c;
    }
    private static void Pop(CandleHookCode.Builder c) => c.Hex("415B415A589D");
    private static void Jump(CandleHookCode.Builder c, long target) { c.Hex("FF2500000000"); c.Int64(target); }
    // RAX = exact local player, R10 = active drone, R11 = immutable owner data.
    private static void Owner(CandleHookCode.Builder c, long module)
    {
        c.Hex("49BA"); c.Int64(module + 0x4728460); c.Hex("4D8B124D85D2"); c.Jcc(0x84,"native");
        c.Hex("4D3B5308"); c.Jcc(0x85,"native");
        c.Hex("48B8"); c.Int64(module + 0x2437900); c.Hex("493902"); c.Jcc(0x85,"native");
        c.Hex("498B82300300004885C0"); c.Jcc(0x84,"native");
        c.Hex("4883C03049394310"); c.Jcc(0x85,"native");
        c.Hex("49BA"); c.Int64(module + 0x2495CC0); c.Hex("4C3910"); c.Jcc(0x85,"native");
        c.Hex("80B830B9000001"); c.Jcc(0x85,"native");
        c.Hex("4D8B53084D8B92C00100004D85D2"); c.Jcc(0x84,"native");
        c.Hex("4D3B5318"); c.Jcc(0x85,"native");
        c.Hex("458B92C0170000452B53044183FA78"); c.Jcc(0x87,"native");
        c.Hex("4D8B53084D8B92780800004D85D2"); c.Jcc(0x84,"native");
        c.Hex("4D8B52704D85D2"); c.Jcc(0x84,"native");
        c.Hex("41807A3804"); c.Jcc(0x85,"native");
        c.Hex("41807A6401"); c.Jcc(0x85,"native");
        c.Hex("49394248"); c.Jcc(0x85,"native");
    }
    private static void Animation(CandleHookCode.Builder c)
    {
        // Reproduce the engine's three-slot avatar component lookup.
        c.Hex("4C8D504041C1EA094183E2184E8B5410404D85D2"); c.Jcc(0x84,"native");
        c.Hex("493982F8530000"); c.Jcc(0x85,"native");
    }
    internal static byte[] BuildCommand(long data, long module, long continuation)
    {
        var c = Start(data,48); Owner(c,module); Animation(c);
        c.Hex("4939CA"); c.Jcc(0x85,"native");
        foreach(var pair in new[]{(TakeOut,"take"),(TurnLeft,"left"),(TurnRight,"right")})
        {
            c.Hex("48B8"); c.Int64(module+pair.Item1); c.Hex("4839C2"); c.Jcc(0x84,"suppress");
        }
        c.Jump("native");
        c.Label("suppress"); c.Hex("49FF4338"); Pop(c); c.Hex("31C0C3");
        c.Label("native"); Pop(c); c.Hex(Convert.ToHexString(CommandOriginal)); Jump(c,continuation);
        return c.Finish();
    }
    internal static byte[] BuildTick(long data, long module, long continuation, long command)
    {
        var c = Start(data,32); Owner(c,module);
        c.Hex("4939CA"); c.Jcc(0x85,"native");
        c.Hex("493B5308"); c.Jcc(0x85,"native");
        Animation(c);
        c.Hex("49FF432849394B48"); c.Jcc(0x84,"skip");
        c.Hex("49894B48"); // once per actual camera entry / enable
        // Do not replace an emote that the player has already started.
        foreach(string name in new[]{"RemoteControlTakeOut","Remote180TurnL","Remote180TurnR"})
        {
            c.Hex("48B8"); c.Int64(unchecked((long)Hash(name))); c.Hex("493B4208"); c.Jcc(0x84,"release");
        }
        c.Jump("skip");
        c.Label("release");
        c.Hex("5152415041514881EC98000000");
        for(int i=0;i<6;i++) { c.Hex("F30F7F" + (0x84+i*8).ToString("X2") + "24"); c.Bytes(BitConverter.GetBytes(48+i*16)); }
        c.Hex("48C74424200000010048B80000803F0000803F4889442424C744242C00000000");
        c.Hex("4C89D148BA"); c.Int64(module+PutBack); c.Hex("4C8D44242048B8"); c.Int64(command); c.Hex("FFD0");
        for(int i=0;i<6;i++) { c.Hex("F30F6F" + (0x84+i*8).ToString("X2") + "24"); c.Bytes(BitConverter.GetBytes(48+i*16)); }
        c.Hex("4881C498000000415941585A5949BB"); c.Int64(data); c.Hex("49FF4350");
        c.Label("skip"); Pop(c); c.Hex("C3");
        c.Label("native"); Pop(c); c.Hex(Convert.ToHexString(TickOriginal)); Jump(c,continuation);
        return c.Finish();
    }
    private void Require(int site, byte[] bytes)
    {
        if(!memory.Read(memory.ModuleBase+site,bytes.Length).SequenceEqual(bytes))
            throw new InvalidDataException("无人机姿势修复指令校验失败");
    }
    private void Install()
    {
        if(_attempted) throw new InvalidOperationException("无人机姿势修复尚未恢复，请关闭注入后重试");
        _attempted=true;
        Require(TickSite,TickOriginal); Require(CommandSite,CommandOriginal);
        foreach(var item in new[]{(TakeOut,"RemoteControlTakeOut"),(PutBack,"RemotePutBack"),(TurnLeft,"Remote180TurnL"),(TurnRight,"Remote180TurnR")})
            Require(item.Item1,System.Text.Encoding.ASCII.GetBytes(item.Item2+"\0"));
        Require(CommandSite,Convert.FromHexString("5541574156415541545657534881EC58090000"));
        _cave=memory.AllocateNear(memory.ModuleBase+TickSite);
        memory.Write(Data,new byte[96]);
        byte[] command=BuildCommand(Data,memory.ModuleBase,memory.ModuleBase+CommandSite+CommandOriginal.Length);
        byte[] tick=BuildTick(Data,memory.ModuleBase,memory.ModuleBase+TickSite+TickOriginal.Length,memory.ModuleBase+CommandSite);
        if(command.Length>2048||tick.Length>2048)throw new InvalidDataException("无人机姿势代码超过预留大小");
        memory.Write(_cave,command); memory.Write(_cave+2048,tick); memory.MakeExecutable(_cave,4096);
        _commandJump=CameraAspectHookCode.Jump(memory.ModuleBase+CommandSite,_cave,CommandOriginal.Length);
        _tickJump=CameraAspectHookCode.Jump(memory.ModuleBase+TickSite,_cave+2048,TickOriginal.Length);
        _installed=_published=true;
        memory.Patch(memory.ModuleBase+CommandSite,CommandOriginal,_commandJump);
        memory.Patch(memory.ModuleBase+TickSite,TickOriginal,_tickJump);
    }
    internal void Update(bool enabled,long context,long player)
    {
        if(!enabled){Disarm();return;}
        if(!_installed)Install();
        Require(TickSite,_tickJump); Require(CommandSite,_commandJump);
        long renderer=memory.Pointer(context+0x1C0);
        if(context!=_context||player!=_player||renderer!=_renderer)
        {
            Disarm();
            memory.Write(Data+8,BitConverter.GetBytes(context).Concat(BitConverter.GetBytes(player)).Concat(BitConverter.GetBytes(renderer)).ToArray());
            _context=context;_player=player;_renderer=renderer;
        }
        ulong applied=BitConverter.ToUInt64(memory.Read(Data+40,8));
        Enabled=applied!=_lastApplied; _lastApplied=applied;
        memory.Write(Data+4,BitConverter.GetBytes(memory.Int32(renderer+0x17C0)));
        memory.Write(Data,BitConverter.GetBytes(1));
    }
    internal object ReadDiagnostics()=>_cave==0?null:new { Enabled, State=Convert.ToHexString(memory.Read(Data,96)) };
    internal void Disarm()
    {
        Enabled=false;
        if(_cave!=0&&!memory.HasExited){memory.Write(Data,BitConverter.GetBytes(0));memory.Write(Data+72,BitConverter.GetBytes(0L));}
    }
    internal void Restore()
    {
        Disarm(); if(memory.HasExited)return;
        if(_installed)
        {
            foreach(var item in new[]{(TickSite,_tickJump,TickOriginal),(CommandSite,_commandJump,CommandOriginal)})
                if(!memory.Read(memory.ModuleBase+item.Item1,item.Item3.Length).SequenceEqual(item.Item3))
                    memory.Patch(memory.ModuleBase+item.Item1,item.Item2,item.Item3);
            _installed=false;
        }
        if(_cave!=0&&!_published){memory.FreeUninstalled(_cave);_cave=0;}
    }
}

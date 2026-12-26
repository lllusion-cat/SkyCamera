using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
namespace InfiniteEnergy.Camera;

internal sealed class CameraRotationController(ActivityMemory memory, int pid)
{
    private long _cave, _context, _player;
    private bool _attempted, _installed, _everInstalled;
    private byte[] _jump;
    private ushort _generation;
    private bool _enabled, _fpv;
    private CameraRotationKeys _keys;
    private bool _inputActive;
    private string _installFailure;
    internal void PollInput()
    {
        if(!_installed || !_enabled || _keys==null)return;
        int action=CameraRotationInput.Read(pid,_keys);
        if(action==0 && !_inputActive)return;
        memory.Write(Data+64,BitConverter.GetBytes(CameraRotationInput.Command(Stopwatch.GetTimestamp(),action)));
        _inputActive=action!=0;
    }
    private long _secondaryScope;
    internal void SetSecondaryScope(long scope)
    {
        _secondaryScope=scope;
        if(_cave!=0 && !memory.HasExited)memory.Write(Data+144,BitConverter.GetBytes(scope));
    }
    private long Data => _cave+4096;
    private void Require(long rva,byte[] expected)
    {
        if(!memory.Read(memory.ModuleBase+rva,expected.Length).SequenceEqual(expected))
            throw new InvalidDataException("原生全局镜头旋转指令校验失败");
    }
    private void Install()
    {
        if(_installed)return;
        if(_attempted)throw new InvalidOperationException(_installFailure??"旋转初始化未完成，请重新连接相机");
        _attempted=true;
        Require(CameraRotationHookCode.Site,CameraRotationHookCode.Original);
        Require(0x1929CF9,Convert.FromHexString("C5FC108680010000C5FC1180F0000000"));
        Require(0x1929EC4,Convert.FromHexString("E8D73671FE")); // native view
        Require(0x1929EFB,Convert.FromHexString("E8603771FE")); // native projection
        if(CameraRotationNativeCode.Bytes.Length>8192)throw new InvalidDataException("旋转辅助代码超出执行页");
        _cave=memory.AllocateNear(memory.ModuleBase+CameraRotationHookCode.Site,12288);
        memory.Write(Data,new byte[184]);
        memory.Write(Data+144,BitConverter.GetBytes(_secondaryScope));
        void Q(int at,long v)=>memory.Write(Data+at,BitConverter.GetBytes(v));
        Q(32,Stopwatch.Frequency);Q(40,memory.ResolvePerformanceCounter());
        Q(48,memory.ResolveWindowFunction("GetForegroundWindow"));
        Q(56,memory.ResolveWindowFunction("GetWindowThreadProcessId"));
        memory.Write(Data+72,BitConverter.GetBytes(pid));
        var layout=CameraGameLayout.Create();
        byte[] hook=CameraRotationHookCode.Build(Data,memory.ModuleBase+layout.ContextGlobal,memory.ModuleBase+layout.ContextVtable,
            memory.ModuleBase+layout.PlayerVtable,_cave+8192+CameraRotationNativeCode.Frame,memory.ModuleBase+CameraRotationHookCode.Site+8);
        memory.Write(_cave,hook);memory.Write(_cave+8192,CameraRotationNativeCode.Bytes);
        memory.MakeExecutable(_cave,4096);memory.MakeExecutable(_cave+8192,8192);
        _jump=CameraAspectHookCode.Jump(memory.ModuleBase+CameraRotationHookCode.Site,_cave,8);
        _installed=_everInstalled=true;
        memory.Patch(memory.ModuleBase+CameraRotationHookCode.Site,CameraRotationHookCode.Original,_jump);
    }
    internal void Update(CameraRotation settings,long context,long player)
    {
        CameraRotation.Validate(settings);
        if(settings.Enabled && !_installed)
        {
            try { Install(); }
            catch(Exception ex) { _installFailure ??= ex.Message; throw; }
        }
        if(!_installed)return;
        Require(CameraRotationHookCode.Site,_jump);
        var keys=settings.Enabled && settings.ManualInput ? settings.Keys : null;
        if(_keys!=keys || _context!=context || _player!=player)
        {
            memory.Write(Data+64,BitConverter.GetBytes(0L));
            _inputActive=false;
        }
        if(_context!=context || _player!=player)
        {
            Disarm();memory.Write(Data+16,BitConverter.GetBytes(context).Concat(BitConverter.GetBytes(player)).ToArray());
            _context=context;_player=player;
            _generation++;
        }
        _keys=keys;
        if(_enabled!=settings.Enabled || _fpv!=settings.FpvFlight) {_generation++;_enabled=settings.Enabled;_fpv=settings.FpvFlight;}
        long config=((long)settings.Strength<<32)|((long)_generation<<16)|(settings.Enabled?1L:0)|(settings.Smooth?2L:0)|(settings.FpvFlight?4L:0)|(!settings.ManualInput?8L:0);
        PollInput();
        memory.Write(Data+8,BitConverter.GetBytes(Stopwatch.GetTimestamp()));
        memory.Write(Data,BitConverter.GetBytes(config));
        if(BitConverter.ToInt64(memory.Read(Data,8))!=config)throw new InvalidDataException("旋转参数读回不一致");
    }
    internal object ReadDiagnostics() => _cave==0 ? null : new { Cave=_cave,Installed=_installed,InstallFailure=_installFailure,State=Convert.ToHexString(memory.Read(Data,184)) };
    internal float ReadAppliedRoll(long context,long player)=>_cave==0||!_enabled
        ?throw new InvalidDataException("镜头旋转尚未启用，请保持取景后重试"):
        CameraRotationCapture.Read(memory.Read,Data,context,player,Stopwatch.GetTimestamp);
    internal string Status() => Status(out _);
    internal string Status(out bool applied)
    {
        applied = false;
        if(_cave==0)return "镜头旋转等待安装";
        byte[] state=memory.Read(Data,184);
        // 非主视角的回调可能紧接着被拒绝；只认当前角色、当前启用周期真正完成的画面。
        if(_enabled && RecentFrame(state,_context,_player,_generation,Stopwatch.GetTimestamp(),Stopwatch.Frequency)){
            applied=true;return "全局镜头旋转已生效";
        }
        if(BitConverter.ToUInt32(state,120)==0)return "镜头旋转等待原生画面更新";
        if(BitConverter.ToUInt32(state,124)==0)return "镜头旋转等待相机归属校验";
        return "镜头旋转等待有效画面";
    }
    internal static bool RecentFrame(byte[] state,long context,long player,ushort generation,long now,long frequency)
    {
        long tick=BitConverter.ToInt64(state,176);
        return (state[0]&1)!=0 && BitConverter.ToUInt16(state,2)==generation
            && BitConverter.ToInt64(state,16)==context && BitConverter.ToInt64(state,24)==player
            && BitConverter.ToUInt32(state,172)==generation && BitConverter.ToUInt32(state,108)!=0
            && tick>0 && now>=tick && now-tick<=frequency/2;
    }
    internal void Disarm() {if(_cave!=0 && !memory.HasExited) {memory.Write(Data,BitConverter.GetBytes(0L));_enabled=false;_keys=null;_inputActive=false;}}
    internal void Restore()
    {
        Disarm();if(memory.HasExited)return;
        if(_installed)
        {
            if(!memory.Read(memory.ModuleBase+CameraRotationHookCode.Site,8).SequenceEqual(CameraRotationHookCode.Original))
                memory.Patch(memory.ModuleBase+CameraRotationHookCode.Site,_jump,CameraRotationHookCode.Original);
            _installed=false;
        }
        if(_cave!=0 && !_everInstalled) {memory.FreeUninstalled(_cave);_cave=0;}
    }
}

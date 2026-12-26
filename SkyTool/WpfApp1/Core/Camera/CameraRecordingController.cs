using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;

namespace InfiniteEnergy.Camera;

internal sealed class CameraRecordingController(ActivityMemory memory)
{
    private long _cave;
    private bool _attempted, _everInstalled;
    private long _sampleRenderer, _sampleTime;
    private uint _sampleFrame;
    private int? _measuredFps;
    private readonly bool[] _installed = new bool[10];
    private readonly byte[][] _jumps = new byte[10][];
    // Install consumers before the producer. Remove the producer first.
    private static readonly long[] Sites = { CameraRecordingHookCode.StopSite, CameraRecordingHookCode.LimitSite,
        CameraRecordingHookCode.ExitSite, CameraRecordingHookCode.RenderSite, CameraRecordingHookCode.BitrateSite,
        CameraRecordingHookCode.ResultSite, CameraRecordingHookCode.DurationSite,
        CameraRecordingHookCode.ProgressSite, CameraRecordingHookCode.SavingSite, CameraRecordingHookCode.FpsSite };
    private static readonly byte[][] Originals = { CameraRecordingHookCode.StopOriginal, CameraRecordingHookCode.LimitOriginal,
        CameraRecordingHookCode.ExitOriginal, CameraRecordingHookCode.RenderOriginal, CameraRecordingHookCode.BitrateOriginal,
        CameraRecordingHookCode.ResultOriginal, CameraRecordingHookCode.DurationOriginal,
        CameraRecordingHookCode.ProgressOriginal, CameraRecordingHookCode.SavingOriginal, CameraRecordingHookCode.FpsOriginal };
    private static readonly int[] Offsets = { CameraRecordingNativeCode.Stop, CameraRecordingNativeCode.Limit,
        CameraRecordingNativeCode.Exit, CameraRecordingNativeCode.Render, CameraRecordingNativeCode.Bitrate,
        CameraRecordingNativeCode.Result, CameraRecordingNativeCode.Duration,
        CameraRecordingNativeCode.Progress, CameraRecordingNativeCode.Saving, CameraRecordingNativeCode.Fps };
    internal bool Installed => _installed.All(x => x);
    internal int ActiveFps => _cave == 0 ? 0 : memory.Int32(_cave + 4096 + 40);
    internal object ReadDiagnostics()
    {
        if (_cave == 0) return null;
        try
        {
            long data = _cave + 4096;
            long context = BitConverter.ToInt64(memory.Read(data + 8, 8));
            long platform = memory.Pointer(context + 0x78);
            long owner = BitConverter.ToInt64(memory.Read(data + 32, 8));
            return new { State = Convert.ToHexString(memory.Read(data, 128)),
                NativeRecording = memory.Byte(platform + 0x2F18),
                NativeStartPending = memory.Float(platform + 0x2F1C),
                RecorderAvailable = owner != 0 ? memory.Byte(owner + 0x79) : (byte?)null,
                NativeCap = memory.Int32(memory.Pointer(memory.Pointer(context + 0x88) + 0x190) + 0x4B4) };
        }
        catch (Exception ex) { return new { ReadError = ex.Message }; }
    }
    internal void Install()
    {
        if (Installed) return;
        if (_attempted) throw new InvalidOperationException("录像注入尚未完成，请关闭注入后重试");
        _attempted = true;
        for (int i = 0; i < Sites.Length; i++) Require(Sites[i], Originals[i]);
        // Pin the chain: native rate query -> capture argument -> SDK JSON and
        // native window limiter. Interface checks precede CameraController.Inject.
        Require(0xF62470, Convert.FromHexString("554889E58B81B00000005DC3"));
        Require(0x7CEC75, Convert.FromHexString("4489642420C644245000C7442430000000004C89F14889DA41FF9228020000"));
        Require(0x1FE5693, Convert.FromHexString("0FB610C600068895A0000000488B48084C897808"));
        Require(0x1F80BD0, Convert.FromHexString("554889E58991B40400005DC3"));
        Require(0x1F797A3, Convert.FromHexString("8B86B40400008D488883F988772C"));
        Require(0x1FDFB3C, Convert.FromHexString("C5F9EF057CB54F00C5F1EF0D84B54F00C5F9EBC1C4E27917C00F94C0"));
        Require(0x7CECB3, Convert.FromHexString("7310488B8E88000000488B01FF90A8050000"));
        Require(0x7CEDD3, Convert.FromHexString("7310488B8E88000000488B01FF90A8050000"));
        _cave = memory.AllocateNear(memory.ModuleBase + CameraRecordingHookCode.FpsSite);
        memory.Write(_cave + 4096, new byte[128]);
        memory.Write(_cave, CameraRecordingHookCode.Build(_cave + 4096, memory.ModuleBase,
            memory.ModuleBase + 0x2437900, memory.ModuleBase + 0x2495CC0));
        memory.MakeExecutable(_cave, 4096);
        for (int i = 0; i < Sites.Length; i++)
        {
            _jumps[i] = CameraAspectHookCode.Jump(memory.ModuleBase + Sites[i], _cave + Offsets[i], Originals[i].Length);
            _installed[i] = _everInstalled = true;
            memory.Patch(memory.ModuleBase + Sites[i], Originals[i], _jumps[i]);
        }
    }
    private void Require(long rva, byte[] expected)
    {
        if (!memory.Read(memory.ModuleBase + rva, expected.Length).SequenceEqual(expected))
            throw new InvalidDataException("原生录像指令校验失败，未覆盖现有修改");
    }
    internal string Update(bool enabled, int fps, long context, long player, bool gameEnabled = false, int gameFps = CameraRecordingRates.Default,
        bool extendDuration = false, int durationHours = CameraRecordingDurations.DefaultHours)
    {
        CameraRecordingRates.Require(fps);
        CameraRecordingRates.Require(gameFps);
        int durationSeconds = CameraRecordingDurations.Seconds(durationHours);
        if (enabled || gameEnabled) Install();
        if (_cave == 0) return null;
        for (int i = 0; i < Sites.Length; i++) if (_installed[i]) Require(Sites[i], _jumps[i]);
        long renderer = memory.Pointer(context + 0x1C0), platform = memory.Pointer(context + 0x78);
        long type = memory.Pointer(platform);
        if (memory.Pointer(type + 0x228) != memory.ModuleBase + 0x1FE4F00
            || memory.Pointer(type + 0x2D0) != memory.ModuleBase + 0x1FE5AA0)
            throw new InvalidDataException("原生录像对象身份已变化");
        long data = _cave + 4096;
        long window = memory.Pointer(memory.Pointer(context + 0x88) + 0x190);
        if (BitConverter.ToInt64(memory.Read(data + 8, 8)) != context
            || BitConverter.ToInt64(memory.Read(data + 16, 8)) != player)
        {
            Disarm();
            if (BitConverter.ToInt64(memory.Read(data + 32, 8)) != 0)
                throw new InvalidOperationException("上一段原生录像尚未结束");
            memory.Write(data + 8, BitConverter.GetBytes(context).Concat(BitConverter.GetBytes(player))
                .Concat(BitConverter.GetBytes(renderer)).ToArray());
        }
        // Atomic FPS + native-frame lease publication. No per-frame camera write.
        uint frame = (uint)memory.Int32(renderer + 0x17C0);
        long now = Environment.TickCount64;
        if (_sampleRenderer != renderer || now - _sampleTime > 5000)
        { _sampleRenderer = renderer; _sampleTime = now; _sampleFrame = frame; _measuredFps = null; }
        else if (now - _sampleTime >= 1000)
        {
            uint frames = unchecked(frame - _sampleFrame);
            _measuredFps = frames <= 5000 ? (int)Math.Round(frames * 1000.0 / (now - _sampleTime)) : null;
            _sampleTime = now; _sampleFrame = frame;
        }
        if (BitConverter.ToInt64(memory.Read(data + 104, 8)) != window)
        {
            memory.Write(data + 96, BitConverter.GetBytes(0L));
            memory.Write(data + 104, BitConverter.GetBytes(window));
        }
        long gameConfiguration = ((long)frame << 32) | (uint)(gameEnabled ? gameFps : 0);
        memory.Write(data + 96, BitConverter.GetBytes(gameConfiguration));
        if (BitConverter.ToInt64(memory.Read(data + 96, 8)) != gameConfiguration)
            throw new InvalidDataException("游戏帧率参数读回不一致");
        long configuration = ((long)frame << 32) | (uint)(enabled ? fps : 0);
        int seconds = enabled && extendDuration ? durationSeconds : 0;
        memory.Write(data + 116, BitConverter.GetBytes(seconds));
        if (memory.Int32(data + 116) != seconds) throw new InvalidDataException("录制时长参数读回不一致");
        memory.Write(data, BitConverter.GetBytes(configuration));
        if (BitConverter.ToInt64(memory.Read(data, 8)) != configuration)
            throw new InvalidDataException("录像参数读回不一致");
        int active = ActiveFps;
        int activeSeconds = memory.Int32(data + 120);
        string recording = active == 0 && memory.Int32(data + 68) != 0
            ? "原生编码器启动失败，游戏帧率保持原设置；请降低目标帧率后重试"
            : active != 0 ? $"原生录像：采集 {active} FPS" + (enabled && active != fps ? $"，下次 {fps} FPS" : !enabled ? "，结束后关闭增强" : "")
            : enabled ? $"原生录像：输出目标 {fps} FPS，使用游戏内录像按钮" : null;
        string game = gameEnabled ? $"游戏目标 {gameFps} FPS" + (_measuredFps is int measured ? $"，渲染约 {measured} FPS" : "，正在读取实际帧率") : null;
        if (recording != null && (active != 0 ? activeSeconds > 0 : seconds > 0))
            recording += $"，单段上限 {(active != 0 ? activeSeconds : seconds) / 3600} 小时";
        return game != null && recording != null ? game + " · " + recording : game ?? recording;
    }
    internal void Disarm()
    {
        if (_cave != 0 && !memory.HasExited)
        {
            memory.Write(_cave + 4096, BitConverter.GetBytes(0L));
            memory.Write(_cave + 4096 + 96, BitConverter.GetBytes(0L));
            memory.Write(_cave + 4096 + 116, BitConverter.GetBytes(0));
        }
    }
    internal void Restore()
    {
        Disarm();
        if (memory.HasExited) return;
        // Detach configuration production before checking in-flight work. An
        // already entered trampoline is kept until it has published its owner.
        RestoreSite(Sites.Length - 1);
        if (_cave != 0)
        {
            var timer = Stopwatch.StartNew();
            while (memory.IsExecuting(_cave, 4096)
                || BitConverter.ToInt64(memory.Read(_cave + 4096 + 32, 8)) != 0)
            {
                if (timer.ElapsedMilliseconds >= 500)
                    throw new InvalidOperationException("请先在游戏内停止录像，再次关闭注入；录像帧率和恢复资源已保留");
                Thread.Sleep(10);
                if (memory.HasExited) return;
            }
        }
        for (int i = Sites.Length - 2; i >= 0; i--) RestoreSite(i);
        if (_cave != 0 && !_everInstalled) { memory.FreeUninstalled(_cave); _cave = 0; }
    }
    private void RestoreSite(int i)
    {
        if (!_installed[i]) return;
        if (!memory.Read(memory.ModuleBase + Sites[i], Originals[i].Length).SequenceEqual(Originals[i]))
            memory.Patch(memory.ModuleBase + Sites[i], _jumps[i], Originals[i]);
        _installed[i] = false;
    }
}

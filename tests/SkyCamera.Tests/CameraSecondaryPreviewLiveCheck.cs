using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using InfiniteEnergy;
using InfiniteEnergy.Camera;
using WpfApp1;

// Explicit only: the default regression never opens or writes a game process.
internal static class CameraSecondaryPreviewLiveCheck
{
    private static void Save(string folder, string name, object value) => File.WriteAllText(Path.Combine(folder, name),
        JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
    private static (GameProcessIdentity Identity, string Map, CameraRigPose Pose, byte[] Native, long Renderer) ReadPose(int pid)
    {
        using var process = Process.GetProcessById(pid);
        var identity = CameraWindowMonitor.CaptureIdentity(pid);
        using var memory = new ActivityMemory(pid, identity);
        var actor = LocalActorResolver.Resolve(memory, CameraGameLayout.Create());
        long camera = memory.Pointer(memory.Pointer(actor.Context + 0x878) + 0x70);
        if (memory.Byte(camera + 0x38) != 4 || memory.Byte(camera + 0x64) != 1 || memory.Pointer(camera + 0x48) != actor.Player)
            throw new InvalidDataException("请进入无人机取景后再进行副机位实机验证");
        long node = memory.Pointer(memory.Pointer(camera + 0x88) + 0x10);
        float F(long at) => memory.Float(at);
        long manager = memory.Pointer(actor.Context + 0x350);
        var pose = new CameraRigPose(F(node + 0x130), F(node + 0x134), F(node + 0x138),
            F(node + 0x140), F(node + 0x144), F(node + 0x148), F(camera + 0x108), F(camera + 0x134),
            F(camera + 0x154), F(camera + 0x164), F(manager + 0x174));
        pose.Validate();
        return (identity, CameraShotProtocol.Map(memory.Read, memory.ModuleBase), pose, memory.Read(manager + 0x170, 80), memory.Pointer(actor.Context + 0x1C0));
    }
    internal static int PoseCheck(int pid, string folder)
    {
        Directory.CreateDirectory(folder);
        try
        {
            var state = ReadPose(pid);
            byte[] converted = CameraSecondaryPose.FromShot(state.Native, state.Pose);
            float error = Enumerable.Range(0, 16).Max(i => MathF.Abs(BitConverter.ToSingle(converted, 16 + i * 4) - BitConverter.ToSingle(state.Native, 16 + i * 4)));
            File.WriteAllBytes(Path.Combine(folder, "native-pose.raw"), state.Native);
            File.WriteAllBytes(Path.Combine(folder, "converted-pose.raw"), converted);
            Save(folder, "pose.json", new { state.Identity, state.Map, state.Pose, MaximumMatrixError = error, Passed = error < .02f, ReadOnly = true });
            return error < .02f ? 0 : 1;
        }
        catch (Exception ex) { Save(folder, "error.json", new { Error = ex.ToString() }); return 1; }
    }
}

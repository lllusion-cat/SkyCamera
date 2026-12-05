using System.Diagnostics;
using InfiniteEnergy;
using InfiniteEnergy.Camera;

internal static class CameraAllocationChecks
{
    internal static void Run(Action<bool, string> check)
    {
        // Exercise the real production allocator against this test process only.
        // Native helper fixtures bypass AllocateNear and missed the 4/32 MiB mismatch.
        using var self = Process.GetCurrentProcess();
        using var memory = new ActivityMemory(self.Id, GameProcessIdentity.Capture(self));
        long arena = 0;
        try
        {
            arena = memory.AllocateNear(memory.ModuleBase, CameraSceneController.Capacity);
            byte[] marker = { 0x53, 0x4B, 0x59, 0x32 };
            long last = arena + 4096L + CameraSceneController.Capacity - marker.Length;
            memory.Write(arena, marker); memory.Write(last, marker);
            check(memory.Read(arena, marker.Length).SequenceEqual(marker)
                && memory.Read(last, marker.Length).SequenceEqual(marker),
                "production scene arena allocates and reads back its first and last bytes");
            check(Math.Abs(arena - memory.ModuleBase) < 0x70000000,
                "expanded scene arena stays within the native relative jump range");
        }
        finally { if (arena != 0) memory.FreeUninstalled(arena); }
        foreach (int size in new[] { 0, 4095, 4097, ActivityMemory.MaxNearDataBytes + 4096, int.MaxValue })
        {
            bool rejected = false;
            try { memory.AllocateNear(memory.ModuleBase, size); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            check(rejected, "allocator rejects unaligned or out-of-budget scene storage " + size);
        }
    }
}

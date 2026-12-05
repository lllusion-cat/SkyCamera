using System.IO;
using InfiniteEnergy.Camera;

internal static class CameraDroneChecks
{
    internal static void Run(Action<bool, string> check)
    {
        const long module = 0x180000000;
        var instructions = new Dictionary<long, byte[]>
        {
            [module + 0x192EAA6] = Convert.FromHexString("440FB62D6454E502"),
            [module + 0x19358DD] = Convert.FromHexString("440FB63D2DE6E402"),
            [module + 0x19359F4] = Convert.FromHexString("440FB63D16E5E402"),
            [module + 0x1937EB7] = Convert.FromHexString("0FB63D54C0E402"),
            [module + 0x193B0E7] = Convert.FromHexString("0FB61D248EE402")
        };
        byte flag = 0; int writes = 0; bool failAfterWrite = false, ignoreWrite = false;
        byte[] Read(long address, int count) => address == module + CameraDroneGate.Flag
            ? new[] { flag } : instructions[address].Take(count).ToArray();
        void Write(long address, byte[] bytes)
        {
            check(address == module + 0x4783F12 && bytes.Length == 1, "drone writes only the native availability byte");
            writes++;
            if (!ignoreWrite) flag = bytes[0];
            if (failAfterWrite) throw new IOException("write succeeded before failure");
        }
        var gate = new CameraDroneGate(Read, Write, module);
        check(gate.Restore(false) && writes == 0, "default-off drone never writes game memory");
        instructions[module + 0x19359F4][0] = 0x90;
        bool rejected = false;
        try { gate.Enable(); } catch (InvalidDataException) { rejected = true; }
        check(rejected && writes == 0 && !gate.Enabled, "modified native flight input rejects enable before any write");
        instructions[module + 0x19359F4][0] = 0x44;
        flag = 2; rejected = false;
        try { gate.Enable(); } catch (InvalidDataException) { rejected = true; }
        check(rejected && writes == 0, "unknown native flag is never overwritten");
        flag = 0; gate.Enable(); int enabledWrites = writes;
        for (int i = 0; i < 1000; i++) gate.Enable();
        check(flag == 1 && gate.Enabled && writes == enabledWrites, "drone renewals verify availability without repeatedly forcing game state");
        check(!gate.Restore(true) && flag == 1 && gate.Enabled && writes == enabledWrites,
            "disable during flight preserves the native exit control until flight ends");
        gate.Enable();
        check(writes == enabledWrites, "reenabling a pending drone close retains its original baseline");
        check(gate.Restore(false) && flag == 0 && !gate.Enabled, "leaving native drone restores the captured flag");
        flag = 1; int beforeExisting = writes; gate.Enable();
        check(gate.Restore(true) && flag == 1 && writes == beforeExisting, "a preexisting native flag survives tool disable and close");
        flag = 0; failAfterWrite = true; rejected = false;
        try { gate.Enable(); } catch (IOException) { rejected = true; }
        check(rejected && flag == 1 && gate.Enabled, "partial enable retains restoration ownership");
        failAfterWrite = false; ignoreWrite = true; rejected = false;
        try { gate.Restore(false); } catch (InvalidDataException) { rejected = true; }
        check(rejected && gate.Enabled && flag == 1, "failed restore readback retains the original baseline for retry");
        ignoreWrite = false;
        check(gate.Restore(false) && flag == 0, "retry after restore failure completes the original restoration");
        gate.Enable(); flag = 2; int beforeConflict = writes; rejected = false;
        try { gate.Restore(false); } catch (InvalidDataException) { rejected = true; }
        check(rejected && writes == beforeConflict && gate.Enabled, "restore refuses an unexpected third-party flag while retaining resources");
        flag = 1; gate.Restore(false);
        check(flag == 0 && !gate.Enabled, "restore can be retried after resolving a conflicting flag");
    }
}

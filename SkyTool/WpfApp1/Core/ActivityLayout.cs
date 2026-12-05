using System;
using System.Collections.Generic;
using System.IO;

namespace InfiniteEnergy
{
    // Offsets are valid only for the image identified below. Never persist heap addresses.
    internal sealed class ActivityLayout
    {
        public string ImageSha256 { get; init; } = "FA21A17D71C489F167F17D6077880AE720824EDBD4C4403969FC696744765C0C";
        public int LocalPlayerFlag { get; init; } = 0xB930;
        public long ContextGlobal { get; init; } = 0x4728460;
        public long PositionRelative { get; init; } = 0x436C4A8;
        public long ContextVtable { get; init; } = 0x2437900;
        public long PlayerVtable { get; init; } = 0x2495CC0;
        public long CandleVtable { get; init; } = 0x242EA10;
        public long CandleUpdateSite { get; init; } = 0x13DB651;
        public long CandleSpawn { get; init; } = 0x13DC350;
        public static readonly byte[] UpdateBytes = Convert.FromHexString("488B8F50010000807F1401");
        public static readonly byte[] SpawnBytes = Convert.FromHexString("555657534881ECF8010000488DAC2480000000");
    }

    internal static class CandleHookCode
    {
        public static byte[] Build(long lease, long contextGlobal, long playerVtable,
            long candleVtable, long spawn, long continuation)
        {
            var code = new Builder();
            // This site is inside the game's update function: RSP is 16-byte aligned,
            // RDI is this candle controller, RSI is the current game context.
            code.Hex("9C50515241504151415241534881EC80000000");
            for (int i = 0; i < 6; i++)
                code.Bytes(0xF3, 0x0F, 0x7F, (byte)(0x44 + i * 8), 0x24, (byte)(0x20 + i * 16));
            code.Hex("49BB"); code.Int64(lease);
            code.Hex("41FF430849897B2049897328"); // Entry count and last controller/context.
            code.MovRax(lease);
            code.Hex("833800"); code.Jcc(0x8E, "normal");
            // An expired UI heartbeat releases the effect even if the helper crashes.
            code.MovRax(contextGlobal);
            code.Hex("483B30"); code.Jcc(0x85, "normal");
            code.Hex("488B8FC00000004885C9"); code.Jcc(0x84, "normal");
            code.MovRax(playerVtable);
            code.Hex("483901"); code.Jcc(0x85, "normal");
            code.Hex("80B930B9000001"); code.Jcc(0x85, "normal");
            code.MovRax(candleVtable);
            code.Hex("483907"); code.Jcc(0x85, "normal");
            code.Hex("41FF430C"); // Count actual local-avatar updates separately.
            code.MovRax(lease); code.Hex("FF08");
            code.Hex("4883BF1801000000"); code.Jcc(0x84, "normal");
            code.Hex("488B87500100004885C0"); code.Jcc(0x84, "normal");
            code.Hex("488B90000200004885D2"); code.Jcc(0x84, "normal");
            // Keep a naturally initialized white candle; initialize through the original
            // engine routine when necessary, rather than manufacturing render flags.
            code.Hex("80B81402000003"); code.Jcc(0x85, "spawn");
            code.Hex("80BAC300000001"); code.Jcc(0x85, "spawn");
            code.Hex("807F1401"); code.Jcc(0x85, "spawn");
            code.Hex("80BF6001000001"); code.Jcc(0x85, "spawn");
            code.Hex("41FF4314"); // Already initialized.
            code.Jump("restore");
            code.Label("spawn");
            code.Hex("41FF4310");
            code.Hex("4889F94889F241B801000000");
            code.MovRax(spawn); code.Hex("FFD0");
            code.Jump("restore");
            code.Label("normal");
            code.Label("restore");
            for (int i = 0; i < 6; i++)
                code.Bytes(0xF3, 0x0F, 0x6F, (byte)(0x44 + i * 8), 0x24, (byte)(0x20 + i * 16));
            code.Hex("4881C480000000415B415A415941585A59589D");
            // Replay both original instructions. The existing JNE after the site
            // consumes CMP's flags and chooses the game's show/hide branch.
            code.Hex("488B8F50010000807F1401");
            code.Hex("FF2500000000"); code.Int64(continuation);
            return code.Finish();
        }

        public static byte[] Jump(long from, long to)
        {
            long displacement = checked(to - from - 5);
            if (displacement < int.MinValue || displacement > int.MaxValue)
                throw new InvalidDataException("蜡烛更新跳转超出范围");
            byte[] bytes = new byte[ActivityLayout.UpdateBytes.Length];
            Array.Fill(bytes, (byte)0x90); bytes[0] = 0xE9;
            BitConverter.GetBytes((int)displacement).CopyTo(bytes, 1);
            return bytes;
        }

        internal sealed class Builder
        {
            private readonly List<byte> _bytes = new List<byte>();
            private readonly Dictionary<string, int> _labels = new Dictionary<string, int>();
            private readonly List<(int Offset, string Label)> _fixups = new List<(int, string)>();
            public void Bytes(params byte[] bytes) => _bytes.AddRange(bytes);
            public void Hex(string bytes) => _bytes.AddRange(Convert.FromHexString(bytes));
            public void Int64(long value) => _bytes.AddRange(BitConverter.GetBytes(value));
            public void MovRax(long value) { Hex("48B8"); Int64(value); }
            public void Label(string name) => _labels.Add(name, _bytes.Count);
            public void Jcc(byte condition, string label) { Bytes(0x0F, condition); Fixup(label); }
            public void Jump(string label) { Bytes(0xE9); Fixup(label); }
            private void Fixup(string label) { _fixups.Add((_bytes.Count, label)); Bytes(0, 0, 0, 0); }
            public byte[] Finish()
            {
                byte[] bytes = _bytes.ToArray();
                foreach (var fixup in _fixups)
                    BitConverter.GetBytes(checked(_labels[fixup.Label] - fixup.Offset - 4)).CopyTo(bytes, fixup.Offset);
                return bytes;
            }
        }
    }
}

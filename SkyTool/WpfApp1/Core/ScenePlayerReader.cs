using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

namespace InfiniteEnergy
{
    internal sealed record ScenePlayerEntry(int Slot, bool IsLocal, float X, float Y, float Z, double Distance)
    {
        public string DisplayName => IsLocal ? "自己" : "玩家 " + Slot.ToString("D2");
        // Used only in memory to reject an old row after a player/scene handover.
        // Internal properties are not included in diagnostic JSON serialization.
        internal ScenePlayerTarget Target { get; init; }
        // 游戏原始 16 字节 UID，保持原生字节顺序；不进入常规诊断 JSON。
        internal string Uid { get; init; }
        private string _legacyIdentity;
        // 所有共享列表使用同一 UID 键。旧测试／会话输入仍可读取，但不能持久化为 UID。
        internal string SessionIdentity { get => Uid ?? _legacyIdentity; init => _legacyIdentity = value; }
    }

    internal sealed record ScenePlayerTarget(int ProcessId, string MapKey, long Context, long Manager,
        int Slot, bool IsLocal, string Fingerprint);

    internal sealed class ScenePlayerSnapshot
    {
        public bool Available { get; init; }
        public string MapKey { get; init; }
        public string MapName { get; init; }
        public int ProcessId { get; init; }
        public DateTime ScannedAt { get; init; }
        public ScenePlayerEntry[] Players { get; init; } = Array.Empty<ScenePlayerEntry>();
        public string Status { get; init; }
        public static ScenePlayerSnapshot Unavailable(string status) => new ScenePlayerSnapshot { Status = status };
    }

    // Enumerates the current avatar manager's bounded pool, never scans the heap
    // for stale objects and never writes to the game or invokes game functions.
    internal static class ScenePlayerDataReader
    {
        internal static string Fingerprint(byte[] identity) => Convert.ToHexString(
            SHA256.HashData(new[] { identity[0] }.Concat(identity.Skip(4)).ToArray()));
        internal const int SlotCount = 63;
        internal const long SlotStride = 0x10D60;
        internal const long UidDecodeSite = 0x1AD88AA;
        internal const string UidDecodeCode = "488D8834B90000C5F96EC1C4E27958C0C5F9EF8034B90000";
        internal const string ImageSha256 = "FA21A17D71C489F167F17D6077880AE720824EDBD4C4403969FC696744765C0C";

        internal static ScenePlayerSnapshot Read(Func<long, int, byte[]> read, long module, string version,
            string mapKey, string mapName, int processId, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (!string.Equals(version, ImageSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("当前游戏版本尚未验证玩家列表定位");

            return ReadValidatedInterfaces(read, module, mapKey, mapName, processId, cancellation);
        }

        // Camera admission verifies code permissions and interface anchors before
        // reaching this path. Keep every pool/identity/scene guard below; other
        // SkyTool callers retain the version-gated entry above.
        internal static ScenePlayerSnapshot ReadValidatedInterfaces(Func<long, int, byte[]> read, long module,
            string mapKey, string mapName, int processId, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();

            byte[] Bytes(long address, int count)
            {
                cancellation.ThrowIfCancellationRequested();
                if (address < 0x10000 || address > 0x00007FFFFFFFFFFF - count)
                    throw new InvalidDataException("玩家数据指针无效");
                byte[] result = read(address, count);
                if (result == null || result.Length != count) throw new InvalidDataException("玩家数据读取不完整");
                return result;
            }
            long Pointer(long address)
            {
                long value = BitConverter.ToInt64(Bytes(address, 8), 0);
                if (value < 0x10000 || value > 0x00007FFFFFFFEFFF)
                    throw new InvalidDataException("玩家对象尚未就绪");
                return value;
            }
            void Match(long rva, string hex)
            {
                byte[] expected = Convert.FromHexString(hex);
                if (!Bytes(checked(module + rva), expected.Length).SequenceEqual(expected))
                    throw new InvalidDataException("玩家列表接口锚点不匹配");
            }
            Match(0x1BB71F0, "554889E50FB781E00A010083E0186683F8080F94C05DC3");
            Match(0x1BAC6B4, "4981C4600D01004981FCA04A4200");
            Match(UidDecodeSite, UidDecodeCode);

            long context = Pointer(checked(module + 0x4728460));
            if (Pointer(context) != checked(module + 0x2437900))
                throw new InvalidDataException("当前场景对象校验失败");
            long manager = Pointer(context + 0x330);
            long local = checked(manager + 0x30);
            long relative = checked(module + 0x436C4A8);
            long localPosition = checked(relative + BitConverter.ToInt64(Bytes(relative, 8), 0));
            var localEntry = ReadEntry(local, 0, true);
            if (Position(local) != localPosition)
                throw new InvalidDataException("当前控制角色与位置引用不一致");

            var rows = new List<ScenePlayerEntry>();
            var identities = new HashSet<string>(StringComparer.Ordinal);
            var states = new List<(long Player, ushort Active, ushort Index, byte[] Identity)>();
            int skipped = 0;
            for (int slot = 0; slot < SlotCount; slot++)
            {
                long player = checked(local + slot * SlotStride);
                byte[] state = Bytes(player + 0x10AE0, 4);
                ushort active = (ushort)(BitConverter.ToUInt16(state, 0) & 0x18);
                ushort index = BitConverter.ToUInt16(state, 2);
                byte[] identity = Bytes(player + 0xB930, 20);
                states.Add((player, active, index, identity));
                if (active != 8) continue;
                if (index != slot) throw new InvalidDataException("玩家槽位发生变化，请重新扫描");
                // The game's identity lookup XORs four words by the field's low
                // address. NPC/unused identities decode to zero. Do not use the
                // address-dependent encoded bytes or slot as a persistent UID.
                string uid = ScenePlayerUid.Decode(player, identity);
                if (uid == null)
                {
                    if (slot == 0) throw new InvalidDataException("本地玩家身份尚未就绪");
                    continue;
                }
                if (identity[0] != (slot == 0 ? 1 : 0))
                    throw new InvalidDataException("玩家本地／远端归属校验失败");
                if (!identities.Add(uid))
                    throw new InvalidDataException("玩家正在交接槽位，请稍后重新扫描");
                try
                {
                    var row = slot == 0 ? localEntry : ReadEntry(player, slot, false);
                    double dx = (double)row.X - localEntry.X, dy = (double)row.Y - localEntry.Y,
                        dz = (double)row.Z - localEntry.Z;
                    rows.Add(row with
                    {
                        Distance = Math.Sqrt(dx * dx + dy * dy + dz * dz),
                        Uid = uid,
                        Target = new ScenePlayerTarget(processId, mapKey, context, manager,
                            slot, slot == 0, Fingerprint(identity))
                    });
                }
                catch (InvalidDataException) when (slot != 0) { skipped++; }
                catch (IOException) when (slot != 0) { skipped++; }
                catch (System.ComponentModel.Win32Exception) when (slot != 0) { skipped++; }
            }

            // Movement during a scan is expected. Membership, identity and scene
            // ownership must remain consistent; otherwise discard the whole list.
            foreach (var state in states)
            {
                byte[] now = Bytes(state.Player + 0x10AE0, 4);
                if ((BitConverter.ToUInt16(now, 0) & 0x18) != state.Active
                    || BitConverter.ToUInt16(now, 2) != state.Index)
                    throw new InvalidDataException("扫描期间玩家进出场景，请重新扫描");
                if (state.Active == 8)
                {
                    byte[] identity = Bytes(state.Player + 0xB930, 20);
                    if (identity[0] != state.Identity[0] || !identity.Skip(4).SequenceEqual(state.Identity.Skip(4)))
                        throw new InvalidDataException("扫描期间玩家身份发生变化，请重新扫描");
                }
            }
            if (Pointer(module + 0x4728460) != context || Pointer(context + 0x330) != manager)
                throw new InvalidDataException("场景正在切换，本次玩家列表已丢弃");
            cancellation.ThrowIfCancellationRequested();
            if (!rows.Any(row => row.IsLocal)) throw new InvalidDataException("未能确认当前控制角色");
            return new ScenePlayerSnapshot
            {
                Available = true, MapKey = mapKey, MapName = mapName, ProcessId = processId,
                ScannedAt = DateTime.Now,
                Players = rows.OrderByDescending(row => row.IsLocal).ThenBy(row => row.Distance).ThenBy(row => row.Slot).ToArray(),
                Status = skipped == 0 ? "扫描完成；列表与距离保持至下次点击扫描。"
                    : "扫描完成；有 " + skipped + " 个正在加载或坐标无效的玩家未列出，请稍后重扫。"
            };

            long Position(long player)
            {
                long field = checked(player + 0x38);
                long position = checked(field + BitConverter.ToInt64(Bytes(field, 8), 0));
                if (position < 0x10000 || position > 0x00007FFFFFFFEFFF)
                    throw new InvalidDataException("角色坐标尚未就绪");
                return position;
            }
            ScenePlayerEntry ReadEntry(long player, int slot, bool isLocal)
            {
                if (Pointer(player) != module + 0x2495CC0)
                    throw new InvalidDataException("玩家类型校验失败");
                if (Bytes(player + 0xB930, 1)[0] != (isLocal ? 1 : 0))
                    throw new InvalidDataException("玩家归属正在变化");
                long node = Pointer(player + 0x78);
                if (Pointer(node) != player || Pointer(node + 0x658) != player)
                    throw new InvalidDataException("玩家场景节点归属不一致");
                byte[] xyz = Bytes(Position(player), 12);
                float x = BitConverter.ToSingle(xyz, 0), y = BitConverter.ToSingle(xyz, 4), z = BitConverter.ToSingle(xyz, 8);
                if (!float.IsFinite(x) || !float.IsFinite(y) || !float.IsFinite(z))
                    throw new InvalidDataException("玩家坐标无效");
                return new ScenePlayerEntry(slot, isLocal, x, y, z, 0);
            }
        }
    }

    internal static class ScenePlayerUid
    {
        internal static string Normalize(string value)
        {
            if (value == null || value.Length != 32 || value.All(c => c == '0')
                || value.Any(c => !Uri.IsHexDigit(c))) return null;
            return value.ToUpperInvariant();
        }
        internal static string Decode(long player, byte[] identity)
        {
            if (identity == null || identity.Length != 20) throw new InvalidDataException("玩家身份长度无效");
            uint key = unchecked((uint)(player + 0xB934));
            byte[] decoded = new byte[16];
            for (int word = 0; word < 4; word++)
                BitConverter.GetBytes(BitConverter.ToUInt32(identity, 4 + word * 4) ^ key).CopyTo(decoded, word * 4);
            return Normalize(Convert.ToHexString(decoded));
        }
    }
}

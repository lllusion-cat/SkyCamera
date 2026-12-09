using System;
using System.IO;

namespace InfiniteEnergy
{
    internal static class LocalActorResolver
    {
        internal static LocalActorTarget Resolve(ActivityMemory memory, ActivityLayout layout)
            => Resolve(memory.Read, memory.ModuleBase, layout);

        internal static LocalActorTarget Resolve(Func<long,int,byte[]> read, long module, ActivityLayout layout)
        {
            var memory = new ActorMemory(read);
            long context = memory.Pointer(checked(module + layout.ContextGlobal), "游戏全局对象");
            if (memory.Pointer(context, "游戏全局对象类型") != checked(module + layout.ContextVtable))
                throw new InvalidDataException("游戏全局对象校验失败");

            // The context owns the current avatar. The player starts 0x30 bytes
            // into it; the engine also obtains it from context+0x330 this way.
            // Do NOT read position+0xEC0: position's allocation is only 0xEB0,
            // so that former 'backpointer' was unrelated adjacent allocation data.
            long avatar = memory.Pointer(context + 0x330, "当前场景角色");
            long player = checked(avatar + 0x30);
            if (memory.Pointer(player, "本地角色类型") != checked(module + layout.PlayerVtable)
                || memory.Byte(player + layout.LocalPlayerFlag) != 1)
                throw new InvalidDataException("当前本地角色校验失败");
            long relative = checked(player + 0x38);
            long position = checked(relative + BitConverter.ToInt64(memory.Read(relative, 8), 0));
            long globalRelative = checked(module + layout.PositionRelative);
            long globalPosition = checked(globalRelative + BitConverter.ToInt64(memory.Read(globalRelative, 8), 0));
            if (position != globalPosition)
                throw new InvalidDataException("当前本地角色与位置引用不一致，等待重新定位");
            // Validate the resolved allocation, without inventing a reverse member.
            byte[] xyz = memory.Read(position, 12);
            for (int offset = 0; offset < 12; offset += 4)
                if (!float.IsFinite(BitConverter.ToSingle(xyz, offset)))
                    throw new InvalidDataException("本地角色位置数据无效，等待加载");

            // Optional +0x48/+0x50 links are not part of actor identity. The
            // scene-node ownership links below are validated in all three sessions.
            long node = memory.Pointer(player + 0x78, "本地角色场景节点");
            if (memory.Pointer(node, "场景节点所属角色") != player
                || memory.Pointer(node + 0x658, "场景节点第二所属角色") != player)
                throw new InvalidDataException("角色与当前场景节点不一致");
            // A scene handover during resolution invalidates the whole result.
            if (memory.Pointer(context + 0x330, "当前场景角色") != avatar
                || memory.Pointer(checked(module + layout.ContextGlobal), "游戏全局对象") != context)
                throw new InvalidDataException("场景角色正在切换，等待稳定");
            return new LocalActorTarget(context, player, avatar, position);
        }
        private sealed class ActorMemory(Func<long,int,byte[]> read)
        {
            internal byte[] Read(long address,int count)
            {
                if(address<0x10000 || count<1 || address>0x00007FFFFFFFFFFF-count)
                    throw new InvalidDataException("角色数据地址无效");
                byte[] bytes=read(address,count);
                if(bytes==null || bytes.Length!=count) throw new InvalidDataException("角色数据读取不完整");
                return bytes;
            }
            internal byte Byte(long address)=>Read(address,1)[0];
            internal long Pointer(long address,string field)
            {
                long pointer=BitConverter.ToInt64(Read(address,8),0);
                if(pointer<0x10000 || pointer>0x00007FFFFFFFEFFF)
                    throw new InvalidDataException($"{field}指针无效（字段 0x{address:X}，值 0x{pointer:X}），等待角色加载");
                return pointer;
            }
        }
    }
    internal sealed record LocalActorTarget(long Context, long Player, long Avatar, long Position);
}

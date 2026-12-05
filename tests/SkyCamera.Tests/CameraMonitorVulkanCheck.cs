using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Opt-in transport diagnostic. All devices, images and commands belong to this
// process. Passing this check does NOT prove a second game camera can render.
internal static class CameraMonitorVulkanCheck
{
    private sealed class PendingGpuException() : TimeoutException("Private GPU work did not finish within 3 seconds; resources retained until diagnostic process exits");
    [DllImport("vulkan-1.dll")] private static extern int vkCreateInstance(nint info, nint allocator, out nint instance);
    [DllImport("vulkan-1.dll", CharSet = CharSet.Ansi)] private static extern nint vkGetInstanceProcAddr(nint instance, string name);
    [DllImport("vulkan-1.dll", CharSet = CharSet.Ansi)] private static extern nint vkGetDeviceProcAddr(nint device, string name);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool CloseHandle(nint handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Enumerate(nint instance, ref uint count, nint values);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Extensions(nint physical, nint layer, ref uint count, nint values);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Properties(nint physical, nint properties);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Queues(nint physical, ref uint count, nint properties);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int CreateDevice(nint physical, nint info, nint allocator, out nint device);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Create(nint device, nint info, nint allocator, out ulong handle);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Destroy(nint device, ulong handle, nint allocator);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void DestroyRoot(nint root, nint allocator);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Requirements(nint device, ulong resource, out MemoryRequirements requirements);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Bind(nint device, ulong resource, ulong memory, ulong offset);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void GetQueue(nint device, uint family, uint index, out nint queue);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int AllocateCommands(nint device, nint info, out nint command);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Begin(nint command, nint info);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int End(nint command);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Barrier(nint command, uint source, uint destination, uint flags, uint memoryCount, nint memory, uint bufferCount, nint buffers, uint imageCount, nint images);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Clear(nint command, ulong image, uint layout, nint color, uint count, nint ranges);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Copy(nint command, ulong image, uint layout, ulong buffer, uint count, nint regions);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Submit(nint queue, uint count, nint submits, ulong fence);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Wait(nint device, uint count, nint fences, uint all, ulong timeout);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Map(nint device, ulong memory, ulong offset, ulong size, uint flags, out nint data);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void Unmap(nint device, ulong memory);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int Invalidate(nint device, uint count, nint ranges);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int ImageProperties(nint physical, nint info, nint properties);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate int ExportMemory(nint device, nint info, out nint handle);

    [StructLayout(LayoutKind.Sequential)] private struct AppInfo { public uint Type; public nint Next, Name; public uint Version; public nint Engine; public uint EngineVersion, ApiVersion; }
    [StructLayout(LayoutKind.Sequential)] private struct InstanceInfo { public uint Type; public nint Next; public uint Flags; public nint App; public uint LayerCount; public nint Layers; public uint ExtensionCount; public nint Extensions; }
    [StructLayout(LayoutKind.Sequential)] private struct QueueInfo { public uint Type; public nint Next; public uint Flags, Family, Count; public nint Priorities; }
    [StructLayout(LayoutKind.Sequential)] private struct DeviceInfo { public uint Type; public nint Next; public uint Flags, QueueCount; public nint Queues; public uint LayerCount; public nint Layers; public uint ExtensionCount; public nint Extensions, Features; }
    [StructLayout(LayoutKind.Sequential)] private struct ImageInfo { public uint Type; public nint Next; public uint Flags, ImageType, Format, Width, Height, Depth, MipLevels, ArrayLayers, Samples, Tiling, Usage, Sharing, FamilyCount; public nint Families; public uint InitialLayout; }
    [StructLayout(LayoutKind.Sequential)] private struct BufferInfo { public uint Type; public nint Next; public uint Flags; public ulong Size; public uint Usage, Sharing, FamilyCount; public nint Families; }
    [StructLayout(LayoutKind.Sequential)] private struct MemoryRequirements { public ulong Size, Alignment; public uint Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct Allocation { public uint Type; public nint Next; public ulong Size; public uint MemoryType; }
    [StructLayout(LayoutKind.Sequential)] private struct HeaderFlags { public uint Type; public nint Next; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct Dedicated { public uint Type; public nint Next; public ulong Image, Buffer; }
    [StructLayout(LayoutKind.Sequential)] private struct PoolInfo { public uint Type; public nint Next; public uint Flags, Family; }
    [StructLayout(LayoutKind.Sequential)] private struct CommandsInfo { public uint Type; public nint Next; public ulong Pool; public uint Level, Count; }
    [StructLayout(LayoutKind.Sequential)] private struct BeginInfo { public uint Type; public nint Next; public uint Flags; public nint Inheritance; }
    [StructLayout(LayoutKind.Sequential)] private struct Range { public uint Aspect, BaseMip, MipCount, BaseLayer, LayerCount; }
    [StructLayout(LayoutKind.Sequential)] private struct ImageBarrier { public uint Type; public nint Next; public uint SourceAccess, DestinationAccess, OldLayout, NewLayout, SourceQueue, DestinationQueue; public ulong Image; public Range Range; }
    [StructLayout(LayoutKind.Sequential)] private struct CopyRegion { public ulong BufferOffset; public uint RowLength, ImageHeight, Aspect, Mip, BaseLayer, LayerCount; public int X, Y, Z; public uint Width, Height, Depth; }
    [StructLayout(LayoutKind.Sequential)] private struct SubmitInfo { public uint Type; public nint Next; public uint WaitCount; public nint Waits, WaitStages; public uint CommandCount; public nint Commands; public uint SignalCount; public nint Signals; }
    [StructLayout(LayoutKind.Sequential)] private struct MappedRange { public uint Type; public nint Next; public ulong Memory, Offset, Size; }
    [StructLayout(LayoutKind.Sequential)] private struct ExternalImageQuery { public uint Type; public nint Next; public uint HandleType; }
    [StructLayout(LayoutKind.Sequential)] private struct ImageFormatQuery { public uint Type; public nint Next; public uint Format, ImageType, Tiling, Usage, Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct GetMemoryHandle { public uint Type; public nint Next; public ulong Memory; public uint HandleType; }

    private sealed class Arena : IDisposable
    {
        private readonly List<nint> blocks = new();
        public nint Bytes(int length) { var p = Marshal.AllocHGlobal(length); blocks.Add(p); Marshal.Copy(new byte[length], 0, p, length); return p; }
        public nint Value<T>(T value) where T : struct { var p = Bytes(Marshal.SizeOf<T>()); Marshal.StructureToPtr(value, p, false); return p; }
        public nint Text(string value) { var p = Marshal.StringToHGlobalAnsi(value); blocks.Add(p); return p; }
        public void Dispose() { foreach (var block in blocks) Marshal.FreeHGlobal(block); }
    }

    private static void Ok(int result, string action) { if (result != 0) throw new InvalidOperationException($"{action}: VkResult {result}"); }
    private static void Size<T>(int expected) where T : struct { if (Marshal.SizeOf<T>() != expected) throw new InvalidDataException($"Vulkan ABI {typeof(T).Name}"); }

    internal static int Run(string folder)
    {
        folder = Path.GetFullPath(folder); Directory.CreateDirectory(folder);
        using var arena = new Arena(); nint instance = 0; bool teardownSafe = true;
        T Fn<T>(string name) where T : Delegate
        {
            var address = vkGetInstanceProcAddr(instance, name);
            if (address == 0) throw new NotSupportedException(name);
            return Marshal.GetDelegateForFunctionPointer<T>(address);
        }
        var results = new List<object>();
        try
        {
            if (IntPtr.Size != 8) throw new NotSupportedException("Requires x64");
            Size<AppInfo>(48); Size<InstanceInfo>(64); Size<QueueInfo>(40); Size<DeviceInfo>(72);
            Size<ImageInfo>(88); Size<BufferInfo>(56); Size<ImageBarrier>(72); Size<CopyRegion>(56); Size<SubmitInfo>(72);
            var app = arena.Value(new AppInfo { ApiVersion = (1u << 22) | (1u << 12), Name = arena.Text("SkyCamera transport check") });
            Ok(vkCreateInstance(arena.Value(new InstanceInfo { Type = 1, App = app }), 0, out instance), "create private instance");
            uint count = 0; var enumerate = Fn<Enumerate>("vkEnumeratePhysicalDevices");
            Ok(enumerate(instance, ref count, 0), "enumerate GPU count");
            if (count == 0 || count > 32) throw new NotSupportedException("No valid Vulkan GPU list");
            var devices = arena.Bytes(checked((int)count * 8)); Ok(enumerate(instance, ref count, devices), "enumerate GPUs");
            for (int index = 0; index < count; index++)
            {
                var physical = Marshal.ReadIntPtr(devices, index * 8);
                var props = arena.Bytes(4096); Fn<Properties>("vkGetPhysicalDeviceProperties")(physical, props);
                string name = Marshal.PtrToStringAnsi(props + 20) ?? "Unknown";
                var id = arena.Bytes(64); Marshal.WriteInt32(id, 1000071004);
                var props2 = arena.Bytes(4096); Marshal.WriteInt32(props2, 1000059001); Marshal.WriteIntPtr(props2, 8, id);
                Fn<Properties>("vkGetPhysicalDeviceProperties2")(physical, props2);
                var luid = new byte[8]; Marshal.Copy(id + 48, luid, 0, 8);
                var extensions = Fn<Extensions>("vkEnumerateDeviceExtensionProperties"); uint extCount = 0;
                Ok(extensions(physical, 0, ref extCount, 0), "extension count");
                if (extCount > 4096) throw new InvalidDataException("GPU extension count");
                var extData = arena.Bytes(checked((int)extCount * 260)); Ok(extensions(physical, 0, ref extCount, extData), "extensions");
                var names = new HashSet<string>(StringComparer.Ordinal);
                for (int i = 0; i < extCount; i++) names.Add(Marshal.PtrToStringAnsi(extData + i * 260));
                string[] enabled = new[] { "VK_KHR_external_memory_win32", "VK_KHR_external_semaphore_win32" }.Where(names.Contains).ToArray();
                var capabilities = new List<object>();
                foreach (uint handleType in new uint[] { 2, 8 }) // OPAQUE_WIN32, D3D11_TEXTURE
                {
                    var external = arena.Value(new ExternalImageQuery { Type = 1000071000, HandleType = handleType });
                    var outputExternal = arena.Bytes(32); Marshal.WriteInt32(outputExternal, 1000071001);
                    var outputFormat = arena.Bytes(48); Marshal.WriteInt32(outputFormat, 1000059003); Marshal.WriteIntPtr(outputFormat, 8, outputExternal);
                    int status = Fn<ImageProperties>("vkGetPhysicalDeviceImageFormatProperties2")(physical,
                        arena.Value(new ImageFormatQuery { Type = 1000059004, Next = external, Format = 37, ImageType = 1, Usage = 0x13 }), outputFormat);
                    capabilities.Add(new { HandleType = handleType == 2 ? "OPAQUE_WIN32" : "D3D11_TEXTURE", VkResult = status,
                        Features = Marshal.ReadInt32(outputExternal, 16), ExportFromImported = Marshal.ReadInt32(outputExternal, 20), Compatible = Marshal.ReadInt32(outputExternal, 24) });
                }
                uint queueCount = 0; var queues = Fn<Queues>("vkGetPhysicalDeviceQueueFamilyProperties"); queues(physical, ref queueCount, 0);
                if (queueCount == 0 || queueCount > 1024) throw new InvalidDataException("GPU queue count");
                var queueData = arena.Bytes(checked((int)queueCount * 24)); queues(physical, ref queueCount, queueData);
                int family = -1; for (int i = 0; i < queueCount; i++) if ((Marshal.ReadInt32(queueData, i * 24) & 1) != 0) { family = i; break; }
                if (family < 0) { results.Add(new { Name = name, Tested = false, Reason = "No graphics queue" }); continue; }
                var enabledNames = arena.Bytes(Math.Max(8, enabled.Length * 8));
                for (int i = 0; i < enabled.Length; i++) Marshal.WriteIntPtr(enabledNames, i * 8, arena.Text(enabled[i]));
                var queueInfo = arena.Value(new QueueInfo { Type = 2, Family = (uint)family, Count = 1, Priorities = arena.Value(1f) });
                nint device = 0;
                try
                {
                    Ok(Fn<CreateDevice>("vkCreateDevice")(physical, arena.Value(new DeviceInfo { Type = 3, QueueCount = 1, Queues = queueInfo,
                        ExtensionCount = (uint)enabled.Length, Extensions = enabledNames }), 0, out device), "create private device");
                    var smoke = Transfer(arena, device, physical, (uint)family, Path.Combine(folder, "gpu-" + index), names.Contains("VK_KHR_external_memory_win32"), Fn<Properties>("vkGetPhysicalDeviceMemoryProperties"));
                    results.Add(new { Name = name, ApiVersion = Marshal.ReadInt32(props), Vendor = Marshal.ReadInt32(props, 8), Device = Marshal.ReadInt32(props, 12),
                        Luid = Convert.ToHexString(luid), LuidValid = Marshal.ReadInt32(id, 60) != 0, EnabledPrivateDeviceExtensions = enabled,
                        ExternalImageCapabilities = capabilities, Transport = smoke });
                    Console.WriteLine($"PASS {name}: two isolated 640x360 Vulkan images, fenced CPU readback; game rendering not tested");
                }
                catch (PendingGpuException) { teardownSafe = false; throw; }
                finally { if (device != 0 && teardownSafe) Fn<DestroyRoot>("vkDestroyDevice")(device, 0); }
            }
            File.WriteAllText(Path.Combine(folder, "result.json"), JsonSerializer.Serialize(new { Kind = "PrivateVulkanTransportOnly", IndependentGameView = false, Gpus = results }, new JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        catch (Exception ex) { File.WriteAllText(Path.Combine(folder, "error.txt"), ex.ToString()); Console.Error.WriteLine(ex); return 1; }
        finally { if (instance != 0 && teardownSafe) Fn<DestroyRoot>("vkDestroyInstance")(instance, 0); }
    }

    private static object Transfer(Arena arena, nint device, nint physical, uint family, string folder, bool canExport, Properties memoryProperties)
    {
        Directory.CreateDirectory(folder);
        T Fn<T>(string name) where T : Delegate
        {
            var pointer = vkGetDeviceProcAddr(device, name); if (pointer == 0) throw new NotSupportedException(name);
            return Marshal.GetDelegateForFunctionPointer<T>(pointer);
        }
        var memoryProps = arena.Bytes(1024); memoryProperties(physical, memoryProps);
        int memoryCount = Marshal.ReadInt32(memoryProps); if (memoryCount is < 1 or > 32) throw new InvalidDataException("GPU memory types");
        uint MemoryType(uint bits, uint wanted)
        {
            for (uint i = 0; i < memoryCount; i++) if ((bits & (1u << (int)i)) != 0 && ((uint)Marshal.ReadInt32(memoryProps, 4 + (int)i * 8) & wanted) == wanted) return i;
            throw new NotSupportedException($"GPU memory flags {wanted}");
        }
        const uint width = 640, height = 360; const int bytes = (int)(width * height * 4);
        var images = new ulong[2]; var memories = new ulong[2]; ulong buffer = 0, bufferMemory = 0, pool = 0, fence = 0;
        bool submitted = false, completed = false, mapped = false; var exported = new List<bool>();
        try
        {
            for (int i = 0; i < 2; i++)
            {
                var external = canExport ? arena.Value(new HeaderFlags { Type = 1000072000, Flags = 2 }) : 0;
                Ok(Fn<Create>("vkCreateImage")(device, arena.Value(new ImageInfo { Type = 14, Next = external, ImageType = 1, Format = 37, Width = width, Height = height, Depth = 1,
                    MipLevels = 1, ArrayLayers = 1, Samples = 1, Usage = 3 }), 0, out images[i]), "create private image");
                Fn<Requirements>("vkGetImageMemoryRequirements")(device, images[i], out var requirements);
                var exportInfo = canExport ? arena.Value(new HeaderFlags { Type = 1000072002, Flags = 2 }) : 0;
                var dedicated = arena.Value(new Dedicated { Type = 1000127001, Next = exportInfo, Image = images[i] });
                Ok(Fn<Create>("vkAllocateMemory")(device, arena.Value(new Allocation { Type = 5, Next = dedicated, Size = requirements.Size, MemoryType = MemoryType(requirements.Bits, 0) }), 0, out memories[i]), "allocate private image memory");
                Ok(Fn<Bind>("vkBindImageMemory")(device, images[i], memories[i], 0), "bind private image");
                if (canExport)
                {
                    Ok(Fn<ExportMemory>("vkGetMemoryWin32HandleKHR")(device, arena.Value(new GetMemoryHandle { Type = 1000073003, Memory = memories[i], HandleType = 2 }), out var handle), "export private image Win32 memory");
                    if (handle == 0 || handle == -1) throw new InvalidDataException("Invalid exported handle");
                    if (!CloseHandle(handle)) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                }
                exported.Add(canExport);
            }
            Ok(Fn<Create>("vkCreateBuffer")(device, arena.Value(new BufferInfo { Type = 12, Size = bytes * 2, Usage = 2 }), 0, out buffer), "create readback buffer");
            Fn<Requirements>("vkGetBufferMemoryRequirements")(device, buffer, out var bufferRequirements);
            uint hostType = MemoryType(bufferRequirements.Bits, 2);
            Ok(Fn<Create>("vkAllocateMemory")(device, arena.Value(new Allocation { Type = 5, Size = bufferRequirements.Size, MemoryType = hostType }), 0, out bufferMemory), "allocate readback memory");
            Ok(Fn<Bind>("vkBindBufferMemory")(device, buffer, bufferMemory, 0), "bind readback buffer");
            Ok(Fn<Create>("vkCreateCommandPool")(device, arena.Value(new PoolInfo { Type = 39, Family = family }), 0, out pool), "create command pool");
            Ok(Fn<AllocateCommands>("vkAllocateCommandBuffers")(device, arena.Value(new CommandsInfo { Type = 40, Pool = pool, Count = 1 }), out var command), "allocate commands");
            Ok(Fn<Begin>("vkBeginCommandBuffer")(command, arena.Value(new BeginInfo { Type = 42, Flags = 1 })), "begin commands");
            var range = new Range { Aspect = 1, MipCount = 1, LayerCount = 1 };
            void Transition(ulong image, uint before, uint after, uint sourceAccess, uint destinationAccess, uint sourceStage, uint destinationStage)
            {
                var barrier = arena.Value(new ImageBarrier { Type = 45, Image = image, OldLayout = before, NewLayout = after, SourceAccess = sourceAccess, DestinationAccess = destinationAccess,
                    SourceQueue = uint.MaxValue, DestinationQueue = uint.MaxValue, Range = range });
                Fn<Barrier>("vkCmdPipelineBarrier")(command, sourceStage, destinationStage, 0, 0, 0, 0, 0, 1, barrier);
            }
            byte[][] expected = { new byte[] { 32, 64, 128, 255 }, new byte[] { 191, 128, 64, 255 } };
            float[][] colors = { new float[] { .125f, .25f, .5f, 1 }, new float[] { .75f, .5f, .25f, 1 } };
            for (int i = 0; i < 2; i++)
            {
                Transition(images[i], 0, 7, 0, 0x1000, 1, 0x1000);
                var color = arena.Bytes(16); Marshal.Copy(colors[i], 0, color, 4);
                Fn<Clear>("vkCmdClearColorImage")(command, images[i], 7, color, 1, arena.Value(range));
                Transition(images[i], 7, 6, 0x1000, 0x800, 0x1000, 0x1000);
                Fn<Copy>("vkCmdCopyImageToBuffer")(command, images[i], 6, buffer, 1, arena.Value(new CopyRegion { BufferOffset = (ulong)(i * bytes), Aspect = 1, LayerCount = 1, Width = width, Height = height, Depth = 1 }));
            }
            // Transfer writes must be made available to host reads before the fence.
            var hostBarrier = arena.Bytes(24); Marshal.WriteInt32(hostBarrier, 0, 46); Marshal.WriteInt32(hostBarrier, 16, 0x1000); Marshal.WriteInt32(hostBarrier, 20, 0x2000);
            Fn<Barrier>("vkCmdPipelineBarrier")(command, 0x1000, 0x4000, 0, 1, hostBarrier, 0, 0, 0, 0);
            Ok(Fn<End>("vkEndCommandBuffer")(command), "end commands");
            Ok(Fn<Create>("vkCreateFence")(device, arena.Value(new HeaderFlags { Type = 8 }), 0, out fence), "create fence");
            Fn<GetQueue>("vkGetDeviceQueue")(device, family, 0, out var queue);
            Ok(Fn<Submit>("vkQueueSubmit")(queue, 1, arena.Value(new SubmitInfo { Type = 4, CommandCount = 1, Commands = arena.Value(command) }), fence), "submit private commands"); submitted = true;
            int waited = Fn<Wait>("vkWaitForFences")(device, 1, arena.Value(fence), 1, 3_000_000_000);
            if (waited == 2) throw new PendingGpuException();
            Ok(waited, "private GPU fence (3 second bound)"); completed = true;
            Ok(Fn<Map>("vkMapMemory")(device, bufferMemory, 0, ulong.MaxValue, 0, out var pixels), "map readback"); mapped = true;
            if (((uint)Marshal.ReadInt32(memoryProps, 4 + (int)hostType * 8) & 4) == 0)
                Ok(Fn<Invalidate>("vkInvalidateMappedMemoryRanges")(device, 1, arena.Value(new MappedRange { Type = 6, Memory = bufferMemory, Size = ulong.MaxValue })), "invalidate noncoherent readback");
            for (int i = 0; i < 2; i++)
            {
                var data = new byte[bytes]; Marshal.Copy(pixels + i * bytes, data, 0, bytes);
                for (int at = 0; at < data.Length; at++) if (Math.Abs(data[at] - expected[i][at % 4]) > 1) throw new InvalidDataException($"Private image {i} readback mismatch at {at}");
                for (int at = 0; at < data.Length; at += 4) (data[at], data[at + 2]) = (data[at + 2], data[at]);
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create((int)width, (int)height, 96, 96, PixelFormats.Bgra32, null, data, (int)width * 4)));
                using var file = File.Create(Path.Combine(folder, $"transport-test-pattern-{i}.png")); encoder.Save(file);
            }
            return new { Width = width, Height = height, Images = 2, AllPixelsChecked = true, CpuReadbackPassed = true, Win32MemoryExported = exported,
                CrossApiImportTested = false, IndependentGameView = false };
        }
        finally
        {
            if (mapped) Fn<Unmap>("vkUnmapMemory")(device, bufferMemory);
            // On a GPU timeout these resources must survive until process teardown;
            // destroying objects referenced by an in-flight command is invalid.
            if (!submitted || completed)
            {
                if (fence != 0) Fn<Destroy>("vkDestroyFence")(device, fence, 0);
                if (pool != 0) Fn<Destroy>("vkDestroyCommandPool")(device, pool, 0);
                if (buffer != 0) Fn<Destroy>("vkDestroyBuffer")(device, buffer, 0);
                if (bufferMemory != 0) Fn<Destroy>("vkFreeMemory")(device, bufferMemory, 0);
                for (int i = 0; i < 2; i++) { if (images[i] != 0) Fn<Destroy>("vkDestroyImage")(device, images[i], 0); if (memories[i] != 0) Fn<Destroy>("vkFreeMemory")(device, memories[i], 0); }
            }
        }
    }
}

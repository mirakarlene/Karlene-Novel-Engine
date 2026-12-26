// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using KNE.Graphics.Abstractions;
using Silk.NET.Vulkan;
using SkiaSharp;

namespace KNE.Graphics.Vulkan;

internal unsafe sealed partial class VulkanOutput
{
    // One Ganesh context per device, one borrowed render target per slot.
    // The pinned binding exposes GRVkImageInfo on import only. Restrict
    // this pass to color attachments and verify the layout contract in
    // Skia's own Vulkan 1.0 dispatch table, never in the process loader.
    private sealed class VulkanSkia : IDisposable
    {
        private readonly VulkanOutput host;
        private VulkanTransfers? transfers;
        private readonly Stack<IDisposable> resources = new();
        private readonly SKSurface[] surfaces;
        private readonly Dictionary<Asset,SKImage> imported = [];

        private SKImage Import(Asset asset)
        {
            if (imported.TryGetValue(asset,out var image)) return image;
            var texture = host.textures[asset];
            using var native = new GRBackendTexture(texture.Width,texture.Height,texture.Info);
            return imported[asset] = SKImage.FromTexture(context,native,GRSurfaceOrigin.TopLeft,
                SKColorType.Rgba8888,SKAlphaType.Premul) ?? throw new OutputFault("texture","Skia Vulkan import");
        }

        public void ClearImports()
        {
            foreach (var image in imported.Values) image.Dispose();
            imported.Clear();
        }
        private readonly GRContext context;
        private readonly int deviceResources;
        private readonly GRVkGetProcedureAddressDelegate resolve;
        private readonly PipelineBarrier barrier;
        private bool invalidTransition;
        private int observed;

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate void PipelineBarrier(CommandBuffer cmd, PipelineStageFlags src, PipelineStageFlags dst,
            DependencyFlags dependencies, uint memoryCount, MemoryBarrier* memory, uint bufferCount,
            BufferMemoryBarrier* buffers, uint imageCount, ImageMemoryBarrier* images);

        private void Observe(CommandBuffer cmd, PipelineStageFlags src, PipelineStageFlags dst,
            DependencyFlags dependencies, uint memoryCount, MemoryBarrier* memory, uint bufferCount,
            BufferMemoryBarrier* buffers, uint imageCount, ImageMemoryBarrier* images)
        {
            // Never throw through a native frame. Fail the hand-off after
            // submission if Skia changed the layout or queue ownership.
            observed++;
            if (host.active != null) host.active.SkiaBarriers++;
            for (int i = 0; i < imageCount; i++)
            {
                ref var change = ref images[i];
                foreach (var slot in host.slots)
                    if ((change.Image.Handle == slot.Intermediate.Handle || change.Image.Handle == slot.Filtered?.Intermediate.Handle) &&
                        (change.NewLayout != ImageLayout.ColorAttachmentOptimal ||
                         (change.DstQueueFamilyIndex != Vk.QueueFamilyIgnored && change.DstQueueFamilyIndex != host.family)))
                        invalidTransition = true;
            }
            host.vk.CmdPipelineBarrier(cmd, src, dst, dependencies, memoryCount, memory, bufferCount, buffers, imageCount, images);
        }

        private T Own<T>(T? value) where T : class, IDisposable
        {
            if (value == null) throw new NotSupportedException($"Skia Vulkan {typeof(T).Name}");
            resources.Push(value);
            return value;
        }

        internal VulkanSkia(VulkanOutput host)
        {
            this.host = host;
            surfaces = new SKSurface[2*host.slots.Length];
            barrier = Observe;
            var wrapper = Marshal.GetFunctionPointerForDelegate(barrier);
            bool registered = false;
            resolve = (name, inst, dev) =>
            {
                if (name == "vkCmdPipelineBarrier") { registered = true; return wrapper; }
                var address = dev != 0
                    ? (nint)host.vk.GetDeviceProcAddr(new Device(dev), name).Handle
                    : (nint)host.vk.GetInstanceProcAddr(new Instance(inst), name).Handle;
                if (host.Timing == null) return address;
                if (host.Timing.ProfilePasses) address = host.ProfileSkia(name, address);
                return (transfers ??= new(host.Timing.Trace)).Vulkan(name, address);
            };
            try
            {
                PhysicalDeviceFeatures enabled = default;
                string[] extensions = host.LinearOutput
                    ? ["VK_KHR_surface", "VK_KHR_win32_surface", "VK_EXT_swapchain_colorspace"]
                    : ["VK_KHR_surface", "VK_KHR_win32_surface"];
                var ext = Own(GRVkExtensions.Create(resolve, host.instance.Handle, host.physical.Handle, extensions, ["VK_KHR_swapchain"]));
                using var backend = new GRVkBackendContext
                {
                    VkInstance = host.instance.Handle, VkPhysicalDevice = host.physical.Handle, VkDevice = host.device.Handle,
                    VkQueue = host.queue.Handle, GraphicsQueueIndex = host.family, MaxAPIVersion = Vk.Version10,
                    Extensions = ext, VkPhysicalDeviceFeatures = (nint)(&enabled), GetProcedureAddress = resolve
                };
                context = Own(GRContext.CreateVulkan(backend));
                deviceResources = resources.Count;
                if (!registered) throw new NotSupportedException("Skia did not request Vulkan 1.0 barriers");
            }
            catch { Dispose(); throw; }
        }

        private SKSurface Borrow(Slot slot)
        {
            var info = new GRVkImageInfo
            {
                Image = slot.Intermediate.Handle, Alloc = slot.Allocation, ImageTiling = (uint)ImageTiling.Optimal,
                ImageLayout = (uint)ImageLayout.ColorAttachmentOptimal, Format = (uint)Sdr,
                ImageUsageFlags = (uint)slot.Usage, SampleCount = 1, LevelCount = 1,
                CurrentQueueFamily = host.family, SharingMode = (uint)SharingMode.Exclusive
            };
            var target = Own(new GRBackendRenderTarget((int)host.extent.Width, (int)host.extent.Height, info));
            return Own(SKSurface.Create(context, target, GRSurfaceOrigin.TopLeft, SKColorType.Bgra8888));
        }

        public void Draw(int index, Slot target, DrawingFrame frame, int start, int end)
        {
            var surface = surfaces[index] ??= Borrow(target);
            if (host.active != null) host.Layer!.TraceFilter = host.active.Filter;
            // Only the first filtered CPU call, including Ganesh flush.
            // GPU timestamps cover a different interval and may overlap it.
            var sample = host.Timing is { FirstFilterTicks: 0 } timing &&
                Backends.SkiaLayer.ProjectPass(frame) ? timing : null;
            long begin = sample == null ? 0 : System.Diagnostics.Stopwatch.GetTimestamp();
            try { host.Layer!.Draw(context, surface, frame, start, end, Import, host.Resources); }
            finally { if (host.active != null) host.Layer!.TraceFilter = null; }
            if (sample != null) sample.FirstFilterTicks = System.Diagnostics.Stopwatch.GetTimestamp() - begin;
            if (invalidTransition) throw new InvalidOperationException("Vulkan attachment state changed in Skia");
        }

        // Called only after the device is idle. Retire borrowed wrappers
        // before their VkImages, while keeping the device's glyph atlas.
        public void ReleaseTargets()
        {
            context.Submit(true);
            while (resources.Count > deviceResources) resources.Pop().Dispose();
            Array.Clear(surfaces);
        }

        public void Abandon() => context.AbandonContext(false);

        public void Dispose()
        {
            ClearImports();
            host.Resources.ReleaseScratch();
            while (resources.TryPop(out var item)) item.Dispose();
            GC.KeepAlive(resolve);
            GC.KeepAlive(barrier);
            KNE.Graphics.Backends.OutputLog.Write?.Invoke($"Skia Vulkan targets={surfaces.Count(s => s != null)} layout=ColorAttachmentOptimal changed={invalidTransition} barriers={observed}");
        }
    }
}

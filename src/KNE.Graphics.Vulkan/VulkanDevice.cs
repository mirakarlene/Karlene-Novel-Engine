// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace KNE.Graphics.Vulkan;

// Instance, presentation compatibility and queues outlive each chain.
// WSI needs a temporary surface before the presentation queue can be selected.
internal unsafe sealed class VulkanDevice : IDisposable
{
    private OutputDiagnostics? plan;
    private readonly AllocationLog? deviceLog;
    private KNE.Graphics.Abstractions.IExplicitWindow? window;
    internal string Adapter { get; private set; } = "unselected";
    internal bool flexible;
    internal bool timing;
    internal uint timestampBits;
    internal double timestampPeriod;
    internal readonly Vk vk = Vk.GetApi();
    internal Instance instance;
    internal PhysicalDevice physical;
    internal Device device;
    internal VulkanOutput.DevicePrograms? Programs;
    internal Queue queue;
    internal uint family, presentFamily;
    internal Queue presentation;
    internal KhrSurface? wsi;
    internal SurfaceKHR surface;
    internal KhrSwapchain? swap;

    internal VulkanDevice(KNE.Graphics.Abstractions.IExplicitWindow window, SurfaceRequest request, OutputDiagnostics? plan)
    {
        this.window = window;
        deviceLog = plan?.Log;
        float white = request.White;
        bool validation = request.Validation;
        try
        {
            this.plan = plan;
            plan?.Step("instance");
            byte** names = (byte**)window.Extensions(out uint count);
            for (int i = 0; i < count; i++)
                KNE.Graphics.Backends.OutputLog.Write?.Invoke($"WSI={Marshal.PtrToStringUTF8((nint)names[i])}");
            // Only the Windows embedding probe imports foreign device memory.
            // Vulkan 1.1 supplies the core dependencies of the Win32 extension.
            var application = new ApplicationInfo { SType = StructureType.ApplicationInfo,
                ApiVersion = plan is IVulkanTarget ? Vk.Version11 : Vk.Version10 };
            var create = new InstanceCreateInfo
            {
                SType = StructureType.InstanceCreateInfo, PApplicationInfo = &application,
                EnabledExtensionCount = count, PpEnabledExtensionNames = names
            };
            uint available;
            Check(vk.EnumerateInstanceExtensionProperties((byte*)null, &available, null), "loader extensions");
            var extensions = new ExtensionProperties[available];
            fixed (ExtensionProperties* ptr = extensions)
                Check(vk.EnumerateInstanceExtensionProperties((byte*)null, &available, ptr), "loader extensions");
            var supported = extensions.Select(e => Marshal.PtrToStringUTF8((nint)e.ExtensionName)).ToHashSet();
            for (int i = 0; i < count; ++i)
                if (!supported.Contains(Marshal.PtrToStringUTF8((nint)names[i]))) throw new NotSupportedException("SDL WSI extension");
            bool useColorSpace = white > 1 || request.EnableColorSpace;
            if (useColorSpace && !supported.Contains("VK_EXT_swapchain_colorspace"))
                throw new NotSupportedException("VK_EXT_swapchain_colorspace required for scRGB");

            var enabled = stackalloc byte*[(int)count + 4];
            for (int i = 0; i < count; ++i) enabled[i] = names[i];
            fixed (byte* color = "VK_EXT_swapchain_colorspace\0"u8)
            fixed (byte* properties = "VK_KHR_get_physical_device_properties2"u8)
            fixed (byte* capabilities = "VK_KHR_get_surface_capabilities2"u8)
            fixed (byte* maintenance = "VK_KHR_surface_maintenance1"u8)
            fixed (byte* layer = "VK_LAYER_KHRONOS_validation\0"u8)
            {
                if (useColorSpace)
                {
                    enabled[create.EnabledExtensionCount++] = color;
                }
                // Resize reuse is a device capability. Normal windows have no
                // fault injector and must still be able to opt into it.
                flexible = request.Scene && !request.ExactSize && plan?.ExactSize != true && supported.Contains("VK_KHR_get_physical_device_properties2") &&
                    supported.Contains("VK_KHR_get_surface_capabilities2") && supported.Contains("VK_KHR_surface_maintenance1");
                timing = request.Scene && PresentTiming.Requested && supported.Contains("VK_KHR_get_physical_device_properties2") &&
                    supported.Contains("VK_KHR_get_surface_capabilities2");
                if (flexible || timing)
                {
                    enabled[create.EnabledExtensionCount++] = properties;
                    enabled[create.EnabledExtensionCount++] = capabilities;
                    if (flexible) enabled[create.EnabledExtensionCount++] = maintenance;
                }
                create.PpEnabledExtensionNames = enabled;
                var name = layer;
                if (validation)
                {
                    create.PpEnabledLayerNames = &name;
                    create.EnabledLayerCount = 1;
                }
                Check(vk.CreateInstance(&create, null, out instance), "instance (loader, WSI, requested layers)");
            }
            if (!vk.TryGetInstanceExtension(instance, out wsi)) throw new NotSupportedException("VK_KHR_surface");
            plan?.Step("surface");
            ReplaceSurface();
            plan?.Step("adapter");
            SelectQueue(request.Scene, white > 1);
            plan?.Step("device");
            CreateDevice();
        }
        catch { Dispose(); throw; }
    }

    private void DestroySurface()
    {
        if (surface.Handle != 0)
        {
            window!.DestroySurface(instance.Handle, surface.Handle);
            plan?.Log.Remove("surface");
            surface = default;
        }
    }

    internal void Detach()
    {
        DestroySurface();
        window = null;
        plan = null;
    }

    internal bool Attach(KNE.Graphics.Abstractions.IExplicitWindow target, OutputDiagnostics? next)
    {
        window = target;
        plan = next;
        plan?.Step("surface");
        ReplaceSurface();
        // Presentation support belongs to a surface/queue pair, even on
        // the same adapter. A different monitor may need a new selection.
        Check(wsi!.GetPhysicalDeviceSurfaceSupport(physical, presentFamily, surface, out var supported), "present family");
        if (plan != null) plan.Adapter = Adapter;
        return supported;
    }

    internal void ReplaceSurface()
    {
        DestroySurface();
        surface = new(window!.CreateSurface(instance.Handle));
        plan?.Log.Add("surface");
    }

    private static void Check(Result result, string operation) => VulkanOutput.CheckResult(result, operation);

    private void SelectQueue(bool scene, bool linearOutput)
    {
        uint count;
        Check(vk.EnumeratePhysicalDevices(instance, &count, null), "adapter count");
        var adapters = new PhysicalDevice[count];
        fixed (PhysicalDevice* p = adapters)
            Check(vk.EnumeratePhysicalDevices(instance, &count, p), "adapters");
        for (int index=0;index<adapters.Length;index++)
        {
            // A diagnostic run must not silently select a different adapter.
            if (plan?.AdapterIndex is int selected && selected != index) continue;
#if KNE_CHURN_PROBE
            if (Environment.GetEnvironmentVariable("KNE_ACCEPTANCE_FAULT") is "memory" or "memory-reuse" &&
                int.TryParse(Environment.GetEnvironmentVariable("KNE_CHURN_ADAPTER"), out int requested) &&
                index != requested) continue;
#endif
            var adapter = adapters[index];
            vk.GetPhysicalDeviceProperties(adapter, out var props);
            if (props.DeviceType == PhysicalDeviceType.Cpu) continue;
            uint n;
            vk.GetPhysicalDeviceQueueFamilyProperties(adapter, &n, null);
            var queues = new QueueFamilyProperties[n];
            fixed (QueueFamilyProperties* q = queues) vk.GetPhysicalDeviceQueueFamilyProperties(adapter, &n, q);
            uint extensions;
            Check(vk.EnumerateDeviceExtensionProperties(adapter, (byte*)null, &extensions, null), "device extensions");
            var list = new ExtensionProperties[extensions];
            fixed (ExtensionProperties* ptr = list)
                Check(vk.EnumerateDeviceExtensionProperties(adapter, (byte*)null, &extensions, ptr), "device extensions");
            if (!list.Any(e => Marshal.PtrToStringUTF8((nint)e.ExtensionName) == "VK_KHR_swapchain")) continue;

            uint graphics = uint.MaxValue, display = uint.MaxValue;
            for (uint i = 0; i < n; i++)
            {
                bool draws = (queues[i].QueueFlags & QueueFlags.GraphicsBit) != 0;
                Check(wsi!.GetPhysicalDeviceSurfaceSupport(adapter, i, surface, out var present), "present family");
                if (draws && present) { graphics = display = i; break; }
                if (draws) graphics = i;
                if (present) display = i;
            }
            if (graphics != uint.MaxValue && display != uint.MaxValue && (scene || graphics == display))
            {
                if (scene)
                {
                    vk.GetPhysicalDeviceFormatProperties(adapter, Format.R8G8B8A8Unorm, out var texture);
                    const FormatFeatureFlags sampling = FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.SampledImageFilterLinearBit;
                    if ((texture.OptimalTilingFeatures & sampling) != sampling) continue;
                    vk.GetPhysicalDeviceFormatProperties(adapter, Format.B8G8R8A8Unorm, out var sdr);
                    var required = FormatFeatureFlags.ColorAttachmentBlendBit | sampling;
                    if ((sdr.OptimalTilingFeatures & required) != required) continue;
                    vk.GetPhysicalDeviceFormatProperties(adapter, Format.R16G16B16A16Sfloat, out var linear);
                    if (linearOutput && (linear.OptimalTilingFeatures & FormatFeatureFlags.ColorAttachmentBlendBit) == 0) continue;
                }
                Adapter = Marshal.PtrToStringUTF8((nint)props.DeviceName) ?? "unknown";
                if (plan != null) plan.Adapter = Adapter;
                plan?.Step("queue");
                physical = adapter;
                timing = timing && PresentTiming.SupportsFeatures(this, list);
                flexible = flexible && list.Any(e => Marshal.PtrToStringUTF8((nint)e.ExtensionName) ==
                    "VK_KHR_swapchain_maintenance1") && SupportsMaintenance();
                family = graphics;
                timestampBits = queues[graphics].TimestampValidBits;
                timestampPeriod = props.Limits.TimestampPeriod;
                presentFamily = display;
                KNE.Graphics.Backends.OutputLog.Write?.Invoke($"Vulkan {Marshal.PtrToStringUTF8((nint)props.DeviceName)} id={props.VendorID:X4}:{props.DeviceID:X4} api={props.ApiVersion >> 22}.{(props.ApiVersion >> 12) & 1023}.{props.ApiVersion & 4095} driver={props.DriverVersion} queue={family} present={presentFamily}");
                return;
            }
        }
        throw new NotSupportedException("No hardware adapter with swapchain, graphics, presentation and required formats");
    }

    private void CreateDevice()
    {
        float priority = 1;
        var q = new DeviceQueueCreateInfo
        {
            SType = StructureType.DeviceQueueCreateInfo, QueueFamilyIndex = family, QueueCount = 1, PQueuePriorities = &priority
        };
        var queues = stackalloc DeviceQueueCreateInfo[2];
        queues[0] = queues[1] = q;
        queues[1].QueueFamilyIndex = presentFamily;
        fixed (byte* name = "VK_KHR_swapchain\0"u8)
        {
            var extension = stackalloc byte*[6];
            extension[0] = name;
            var create = new DeviceCreateInfo
            {
                SType = StructureType.DeviceCreateInfo, PQueueCreateInfos = queues, QueueCreateInfoCount = family == presentFamily ? 1u : 2u,
                PpEnabledExtensionNames = extension, EnabledExtensionCount = 1
            };
            fixed (byte* maintenance = "VK_KHR_swapchain_maintenance1"u8)
            fixed (byte* external = "VK_KHR_external_memory_win32\0"u8)
            fixed (byte* identifier = "VK_KHR_present_id2"u8)
            fixed (byte* calibration = "VK_KHR_calibrated_timestamps"u8)
            fixed (byte* feedback = "VK_EXT_present_timing"u8)
            {
                var feature = new PhysicalDeviceSwapchainMaintenance1FeaturesKHR(
                    StructureType.PhysicalDeviceSwapchainMaintenance1FeaturesKhr, swapchainMaintenance1: true);
                if (flexible)
                {
                    extension[create.EnabledExtensionCount++] = maintenance;
                    create.PNext = &feature;
                }
                if (plan is IVulkanTarget) extension[create.EnabledExtensionCount++] = external;
                var ids = new PresentTiming.Feature { Type = 1000479002, Enabled = 1, Next = create.PNext };
                var times = new PresentTiming.Feature { Type = 1000208000, Enabled = 1, Next = &ids };
                if (timing)
                {
                    extension[create.EnabledExtensionCount++] = identifier;
                    extension[create.EnabledExtensionCount++] = calibration;
                    extension[create.EnabledExtensionCount++] = feedback;
                    create.PNext = &times;
                }
                var result = vk.CreateDevice(physical, &create, null, out device);
                if (timing && result is Result.ErrorFeatureNotPresent or Result.ErrorExtensionNotPresent)
                {
                    timing = false;
                    create.EnabledExtensionCount -= 3;
                    create.PNext = ids.Next;
                    result = vk.CreateDevice(physical, &create, null, out device);
                }
                Check(result, "device with VK_KHR_swapchain");
            }
            plan?.Log.Add("device");
            plan?.Log.Add("queues", family == presentFamily ? 1 : 2);
        }
        vk.GetDeviceQueue(device, family, 0, out queue);
        vk.GetDeviceQueue(device, presentFamily, 0, out presentation);
        if (!vk.TryGetDeviceExtension(instance, device, out swap)) throw new NotSupportedException("swapchain functions");
    }

    private bool SupportsMaintenance()
    {
        if (!vk.TryGetInstanceExtension(instance, out KhrGetPhysicalDeviceProperties2? query)) return false;
        using (query)
        {
            var maintenance = new PhysicalDeviceSwapchainMaintenance1FeaturesKHR(
                StructureType.PhysicalDeviceSwapchainMaintenance1FeaturesKhr);
            var features = new PhysicalDeviceFeatures2(StructureType.PhysicalDeviceFeatures2, &maintenance);
            query!.GetPhysicalDeviceFeatures2(physical, &features);
            return maintenance.SwapchainMaintenance1;
        }
    }

    private bool disposed;
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (device.Handle != 0)
        {
            Programs?.Dispose();
            Programs = null;
            swap?.Dispose();
            vk.DestroyDevice(device, null);
            deviceLog?.Remove("queues", family == presentFamily ? 1 : 2);
            deviceLog?.Remove("device");
        }
        DestroySurface();
        wsi?.Dispose();
        if (instance.Handle != 0) vk.DestroyInstance(instance, null);
        vk.Dispose();
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace KNE.Graphics.Vulkan;

// VK_EXT_present_timing rev. 3 and VK_KHR_present_id2 rev. 1. Silk's
// pinned bindings predate these declarations. Use the existing device's
// dispatch table, never another Vulkan loader. All calls are on the owner STA.
internal unsafe sealed class PresentTiming
{
    internal static bool Requested => OperatingSystem.IsWindows() && Environment.Is64BitProcess &&
        AppContext.TryGetSwitch("KNE.TracePresentTiming", out bool enabled) && enabled &&
        PresentationEvents.Log.IsEnabled();

    // Sequential native layout (vulkan_core.h 1.4.372). VkBool32 and
    // VkFlags are 32-bit. Feature also holds the shorter presentId2
    // feature/capability prefix; the driver never sees managed references.
#pragma warning disable CS0649 // Output and reserved fields written via native pointers.
    internal struct Feature { public int Type; public void* Next; public uint Enabled, Absolute, Relative, Stages; }
    internal struct ListInfo { public int Type; public void* Next; public uint Count; public void* Values; }
    internal struct Query { public int Type; public void* Next; public uint Flags; public ulong Target, DomainId; public uint Stages, TargetStage; }
    internal struct Packet { public ListInfo Identifiers, Queries; public Query Timing; public ulong Id; }
    private struct Properties { public int Type; public void* Next; public ulong Duration, Interval; }
    private struct Domains { public int Type; public void* Next; public uint Count; public int* Types; public ulong* Ids; }
    private struct Past { public int Type; public void* Next; public uint Flags; public SwapchainKHR Chain; }
    private struct Stage { public uint Flag; public ulong Time; }
    private struct Report
    {
        public int Type; public void* Next; public ulong Id, Target; public uint Count;
        public Stage* Stages; public int Domain; public ulong DomainId; public uint Complete;
    }
    private struct Results
    {
        public int Type; public void* Next; public ulong Version, DomainsVersion;
        public uint Count; public Report* Reports;
    }

    private struct Calibration { public int Type; public void* Next; public int Domain; }
    private struct Local { public int Type; public void* Next; public SwapchainKHR Chain; public uint Stage; public ulong DomainId; }
#pragma warning restore CS0649

    private const int Qpc = 3, StageLocal = 1000208000, ChainLocal = 1000208001;
    private const uint QueueEnd = 1, FirstPixel = 4;
    private const int Capacity = 64;
    private static long serial;
    private readonly long generation = Interlocked.Increment(ref serial);
    private readonly Device device;
    private readonly delegate* unmanaged<Device, uint, Calibration*, ulong*, ulong*, Result> calibrate;
    private readonly HashSet<int> clocks = [];
    private readonly delegate* unmanaged<Device, SwapchainKHR, uint, Result> resize;
    private readonly delegate* unmanaged<Device, SwapchainKHR, Domains*, ulong*, Result> domains;
    private readonly delegate* unmanaged<Device, SwapchainKHR, Properties*, ulong*, Result> properties;
    private readonly delegate* unmanaged<Device, Past*, Results*, Result> past;
    private SwapchainKHR chain;
    private ulong id, domainId, domainsVersion, propertiesVersion;
    private int domain = -1, pending;
    private uint stages;
    private bool active;

    internal static bool SupportsFeatures(VulkanDevice driver, ExtensionProperties[] extensions)
    {
        bool Has(string name, uint revision = 1) => extensions.Any(e =>
            e.SpecVersion >= revision && Marshal.PtrToStringUTF8((nint)e.ExtensionName) == name);
        if (!Has("VK_EXT_present_timing", 3) || !Has("VK_KHR_present_id2") || !Has("VK_KHR_calibrated_timestamps") ||
            !driver.vk.TryGetInstanceExtension(driver.instance, out KhrGetPhysicalDeviceProperties2? query)) return false;
        using (query)
        {
            Feature ids = new() { Type = 1000479002 };
            Feature timing = new() { Type = 1000208000, Next = &ids };
            var features = new PhysicalDeviceFeatures2(StructureType.PhysicalDeviceFeatures2, &timing);
            query!.GetPhysicalDeviceFeatures2(driver.physical, &features);
            return ids.Enabled != 0 && timing.Enabled != 0;
        }
    }

    private PresentTiming(VulkanDevice driver)
    {
        device = driver.device;
        if (!driver.timing) return;
        void* Proc(string name) => (void*)driver.vk.GetDeviceProcAddr(driver.device, name).Handle;
        resize = (delegate* unmanaged<Device, SwapchainKHR, uint, Result>)Proc("vkSetSwapchainPresentTimingQueueSizeEXT");
        domains = (delegate* unmanaged<Device, SwapchainKHR, Domains*, ulong*, Result>)Proc("vkGetSwapchainTimeDomainPropertiesEXT");
        properties = (delegate* unmanaged<Device, SwapchainKHR, Properties*, ulong*, Result>)Proc("vkGetSwapchainTimingPropertiesEXT");
        past = (delegate* unmanaged<Device, Past*, Results*, Result>)Proc("vkGetPastPresentationTimingEXT");
        calibrate = (delegate* unmanaged<Device, uint, Calibration*, ulong*, ulong*, Result>)Proc("vkGetCalibratedTimestampsKHR");
        var supported = (delegate* unmanaged<PhysicalDevice, uint*, int*, Result>)
            driver.vk.GetInstanceProcAddr(driver.instance, "vkGetPhysicalDeviceCalibrateableTimeDomainsKHR").Handle;
        uint count = 16;
        int* list = stackalloc int[16];
        if (supported != null && supported(driver.physical, &count, list) == Result.Success && count <= 16)
            for (int i = 0; i < count; ++i) clocks.Add(list[i]);
    }

    internal static PresentTiming? TryCreate(VulkanDevice driver)
    {
        var trace = new PresentTiming(driver);
        if (trace.resize == null || trace.domains == null || trace.properties == null || trace.past == null)
            return trace.Disable(-1);
        if (!driver.vk.TryGetInstanceExtension(driver.instance, out KhrGetSurfaceCapabilities2? query))
            return trace.Disable(-2);
        using (query)
        {
            Feature ids = new() { Type = 1000479000 };
            Feature timing = new() { Type = 1000208008, Next = &ids };
            var source = new PhysicalDeviceSurfaceInfo2KHR(StructureType.PhysicalDeviceSurfaceInfo2Khr, null, driver.surface);
            var target = new SurfaceCapabilities2KHR(StructureType.SurfaceCapabilities2Khr, &timing);
            if (query!.GetPhysicalDeviceSurfaceCapabilities2(driver.physical, &source, &target) != Result.Success)
                return trace.Disable(-2);
            trace.stages = timing.Stages & (QueueEnd | FirstPixel);
            return ids.Enabled != 0 && timing.Enabled != 0 && trace.stages != 0 ? trace : trace.Disable(-3);
        }
    }

    internal PresentTiming? Disable(int code)
    {
        active = false;
        PresentationEvents.Log.Surface(generation, code, stages, domain, (long)domainId, 0, 0, 0, Stopwatch.GetTimestamp());
        return null;
    }

    internal void Start(SwapchainKHR swapchain)
    {
        chain = swapchain;
        if (resize(device, chain, Capacity) != Result.Success) { Disable(-5); return; }
        active = true;
        Refresh();
    }

    private void Refresh()
    {
        // Prefer QPC. Otherwise calibrate each stage independently and
        // retain the domain counter to break ties across display changes.
        int* types = stackalloc int[16];
        ulong* ids = stackalloc ulong[16];
        Domains available = new() { Type = 1000208002, Count = 16, Types = types, Ids = ids };
        ulong version;
        if (domains(device, chain, &available, &version) != Result.Success || available.Count is 0 or > 16)
        { Disable(-6); return; }
        domainsVersion = version;
        int choice = 0;
        for (int i = 0; i < available.Count; ++i)
            if (types[i] == Qpc) { choice = i; break; }
        domain = types[choice];
        domainId = ids[choice];
        Properties timing = new() { Type = 1000208001 };
        if (properties(device, chain, &timing, &version) != Result.Success) { Disable(-7); return; }
        propertiesVersion = version;
        PresentationEvents.Log.Surface(generation, 0, stages, domain, (long)domainId, (long)timing.Duration,
            (long)timing.Interval, (long)version, Stopwatch.GetTimestamp());
        Calibrate();
    }

    private void Calibrate()
    {
        if (domain is not (StageLocal or ChainLocal)) return;
        if (domain == StageLocal && stages != (QueueEnd | FirstPixel)) return;
        if (calibrate == null || !clocks.Contains(Qpc) || !clocks.Contains(domain))
        {
            PresentationEvents.Log.Clock(generation, (long)domainsVersion, (long)domainId, 0, 0, 0, -1, 0);
            return;
        }
        Local first = new() { Type = 1000208009, Chain = chain, Stage = QueueEnd, DomainId = domainId };
        Local second = new() { Type = 1000208009, Chain = chain, Stage = FirstPixel, DomainId = domainId };
        Calibration* inputs = stackalloc Calibration[3];
        inputs[0] = new() { Type = 1000184000, Domain = Qpc };
        inputs[1] = new() { Type = 1000184000, Domain = domain, Next = &first };
        inputs[2] = new() { Type = 1000184000, Domain = domain, Next = &second };
        ulong* values = stackalloc ulong[3];
        ulong deviation;
        // A chain-local clock is shared. Stage-local clocks may have
        // completely different epochs even within the same presentation.
        uint count = domain == StageLocal ? 3u : 2u;
        var before = Stopwatch.GetTimestamp();
        if (calibrate(device, count, inputs, values, &deviation) != Result.Success) return;
        PresentationEvents.Log.Clock(generation, (long)domainsVersion, (long)domainId, (long)values[0],
            (long)values[1], (long)values[count-1], (long)deviation, Stopwatch.GetTimestamp()-before);
    }

    internal void Prepare(Packet* packet, PresentInfoKHR* present)
    {
        // All pNext pointers live in the caller's stack packet until Present
        // returns. No target time is set. Skip sampling under back pressure.
        if (!active || pending >= Capacity - 1) return;
        packet->Id = ++id;
        packet->Timing = new() { Type = 1000208004, DomainId = domainId, Stages = stages };
        packet->Queries = new() { Type = 1000208003, Count = 1, Values = &packet->Timing, Next = present->PNext };
        packet->Identifiers = new() { Type = 1000479001, Count = 1, Values = &packet->Id, Next = &packet->Queries };
        present->PNext = &packet->Identifiers;
    }

    internal void Observe(ulong issued, long frame, long enter)
    {
        if (!active) return;
        if (issued != 0)
        {
            ++pending;
            PresentationEvents.Log.Request(generation, (long)issued, frame, enter);
        }
        // One bounded poll, in order, no partial reports and no waiting.
        // In-flight tail records are intentionally left unpaired at teardown.
        Past input = new() { Type = 1000208005, Chain = chain };
        Report* reports = stackalloc Report[8];
        Stage* times = stackalloc Stage[16];
        for (int i = 0; i < 8; ++i)
            reports[i] = new() { Type = 1000208007, Count = 2, Stages = times + 2*i };
        Results output = new() { Type = 1000208006, Count = 8, Reports = reports };
        var result = past(device, &input, &output);
        if (result is not (Result.Success or Result.Incomplete) || output.Count > 8 || output.Count > pending)
        { Disable(-8); return; }
        long now = Stopwatch.GetTimestamp();
        for (int i = 0; i < output.Count; ++i)
        {
            var report = reports[i];
            if (report.Complete == 0 || report.Count > 2) { Disable(-9); return; }
            long queue = 0, pixel = 0;
            for (int j = 0; j < report.Count; ++j)
            {
                var stage = report.Stages[j];
                if (stage.Flag == QueueEnd) queue = (long)stage.Time;
                if (stage.Flag == FirstPixel) pixel = (long)stage.Time;
            }
            --pending;
            PresentationEvents.Log.Feedback(generation, (long)report.Id, report.Domain, (long)report.DomainId,
                queue, pixel, (long)output.Version, (long)output.DomainsVersion, now);
        }
        if (id == 1 || output.Version != propertiesVersion || output.DomainsVersion != domainsVersion) Refresh();
        else if (issued != 0 && issued % 30 == 0) Calibrate();
    }
}

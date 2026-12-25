// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;
using Silk.NET.Vulkan;
using static KNE.Graphics.Vulkan.VulkanOutput;

namespace Kne.GraphicsPrototype.WindowProbe;

// Negative control for the windowed stress run. Keep one instance, avoid
// SDL, Skia, command buffers and presentation. No handle is closed by name.
internal static unsafe class DeviceProbe
{
    internal static int Run(string[] args)
    {
        if (args is not [_, _, "bare" or "swap"] || !int.TryParse(args[1], out int index) || index < 0)
            throw new ArgumentException("devices adapter-index bare|swap");
        bool swap = args[2] == "swap";
        using var vk = Vk.GetApi();
        var app = new ApplicationInfo(StructureType.ApplicationInfo, apiVersion: Vk.Version10);
        var create = new InstanceCreateInfo(StructureType.InstanceCreateInfo, pApplicationInfo: &app);
        Instance instance;
        fixed (byte* extension = "VK_KHR_surface"u8)
        {
            var name = extension;
            if (swap)
            {
                create.EnabledExtensionCount = 1;
                create.PpEnabledExtensionNames = &name;
            }
            CheckResult(vk.CreateInstance(&create, null, out instance), "instance");
        }
        try
        {
            uint count = 0;
            CheckResult(vk.EnumeratePhysicalDevices(instance, &count, null), "adapter count");
            if (index >= count) throw new ArgumentOutOfRangeException(nameof(index));
            var list = new PhysicalDevice[count];
            fixed (PhysicalDevice* p = list) CheckResult(vk.EnumeratePhysicalDevices(instance, &count, p), "adapters");
            Measure(vk, list[index], swap);
        }
        finally { vk.DestroyInstance(instance, null); }
        return 0;
    }

    private static void Measure(Vk vk, PhysicalDevice adapter, bool swap)
    {
        vk.GetPhysicalDeviceProperties(adapter, out var info);
        Console.WriteLine($"{Marshal.PtrToStringUTF8((nint)info.DeviceName)} id={info.VendorID:X4}:{info.DeviceID:X4} driver={info.DriverVersion} swap={swap}");
        uint count;
        vk.GetPhysicalDeviceQueueFamilyProperties(adapter, &count, null);
        var families = new QueueFamilyProperties[count];
        fixed (QueueFamilyProperties* q = families) vk.GetPhysicalDeviceQueueFamilyProperties(adapter, &count, q);
        int graphics = Array.FindIndex(families, q => (q.QueueFlags & QueueFlags.GraphicsBit) != 0);
        if (graphics < 0) throw new NotSupportedException("Graphics queue required");
        float priority = 1;
        var queue = new DeviceQueueCreateInfo(StructureType.DeviceQueueCreateInfo, queueFamilyIndex: (uint)graphics,
            queueCount: 1, pQueuePriorities: &priority);
        var create = new DeviceCreateInfo(StructureType.DeviceCreateInfo, queueCreateInfoCount: 1, pQueueCreateInfos: &queue);
        using var process = Process.GetCurrentProcess();
        bool types = OperatingSystem.IsWindows() && Environment.GetEnvironmentVariable("KNE_DEVICE_TYPES") == "1";
        fixed (byte* extension = "VK_KHR_swapchain"u8)
        {
            var name = extension;
            if (swap)
            {
                create.EnabledExtensionCount = 1;
                create.PpEnabledExtensionNames = &name;
            }
            for (int i = 1; i <= 35; i++)
            {
                CheckResult(vk.CreateDevice(adapter, &create, null, out var device), "device");
                vk.DestroyDevice(device, null);
                // Discard the first five creations when calculating growth.
                if (i == 1 || i % 5 == 0)
                {
                    process.Refresh();
                    Console.WriteLine($"cycle={i} handles={process.HandleCount} private={process.PrivateMemorySize64}" +
                        (types ? HandleSample.Read() : ""));
                }
            }
        }
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE.Graphics.Abstractions;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // One HWND and one logical device. Isolate swapchain creation from
    // presentation, without a scene, Skia, textures or pixel readback.
    internal static int ChainMemory(string[] args)
    {
        if (args is not [_, var index, "create" or "show" or "two" or "small", var folder] ||
            !int.TryParse(index, out int adapter) || adapter < 0)
            throw new ArgumentException("chain-memory adapter-index create|show|two|small new-folder");
        if (Directory.Exists(folder)) throw new IOException("Use a new folder");
        Directory.CreateDirectory(folder);
        string scenario = args[2];
        var log = new AllocationLog();
        const int cycles = 20;
        var request = new SurfaceRequest(scenario == "small" ? 640 : 1280, scenario == "small" ? 360 : 720,
            Scene:false, PreferredImages:scenario == "two" ? 2u : 3u);
        SurfaceInfo? info = null;
        AdapterMemory.Record(folder, "before", 0, 0);
        using (var video = new SdlVideo())
        using (var window = new SdlWindow("KNE Vulkan WSI", true, request.Width, request.Height))
        using (var device = new VulkanDeviceSlot())
        {
            for (int i = 1; i <= cycles; i++)
            {
                Pump();
                var plan = new FaultPlan(default, new(), OutputMode.Vulkan, log, new(), false) { AdapterIndex = adapter };
                using (var output = new VulkanOutput(window, request, plan, slot:device))
                {
                    info ??= output.Info;
                    if (info != output.Info || info.Width != request.Width || info.Height != request.Height)
                        throw new InvalidDataException("Adapter, image count or extent changed");
                    if (scenario != "create") output.Show(true);
                    if (i is 1 or 5 or cycles) AdapterMemory.Record(folder, "playing", i, i);
                    output.ReuseOnClose = true;
                }
                if (i is 1 or 5 or cycles) AdapterMemory.Record(folder, "retained", i, i);
            }
        }
        if (!log.Balanced || log.Created["device"] != 1 || log.Created["chain"] != cycles)
            throw new InvalidDataException("Control failed to keep exactly one device");
        AdapterMemory.AfterClose(folder, cycles, cycles);
        File.WriteAllText(Path.Combine(folder, "report.json"), JsonSerializer.Serialize(new
        {
            scenario, cycles, info, log.Created, log.Released, log.Balanced
        }));
        return 0;
    }
}

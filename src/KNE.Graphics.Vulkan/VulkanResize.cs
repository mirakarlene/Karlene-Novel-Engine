// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Silk.NET.Vulkan;
using Silk.NET.Vulkan.Extensions.KHR;

namespace KNE.Graphics.Vulkan;

internal sealed unsafe partial class VulkanOutput
{
    private bool reusable;
    private Extent2D capacity;

    // A one-to-one crop can be SUBOPTIMAL on every frame. It still owns a
    // valid image. Never swallow OUT_OF_DATE or a real change of client size.
    private bool ExpectedCrop()
    {
        if (!reusable || capacity.Width == extent.Width && capacity.Height == extent.Height) return false;
        return wsi!.GetPhysicalDeviceSurfaceCapabilities(physical, surface, out var caps) == Result.Success &&
            caps.CurrentExtent.Width == extent.Width && caps.CurrentExtent.Height == extent.Height;
    }

    // Only the presentation images may have spare pixels. Framebuffers,
    // projections, text, scissors and diagnostic copies keep the client size.
    private static bool Fits(Extent2D image, Extent2D client) =>
        image.Width >= client.Width && image.Height >= client.Height &&
        (ulong)image.Width * image.Height * 8 <= (ulong)client.Width * client.Height * 9;

    private bool TryReserve(Extent2D previous, out Extent2D candidate)
    {
        // Leave room for a few more resize events during a drag. A large
        // change drops the previous size rather than retaining a giant target.
        static uint Round(uint pixels) => (pixels + 63) & ~63u;
        candidate = new(Math.Max(previous.Width, Round(extent.Width)), Math.Max(previous.Height, Round(extent.Height)));
        if (!Fits(candidate, extent)) candidate = new(Round(extent.Width), Round(extent.Height));
        if (previous.Width == 0 || !Fits(candidate, extent) ||
            !vk.TryGetInstanceExtension(instance, out KhrGetSurfaceCapabilities2? query)) return false;
        using (query)
        {
            // Scaling and gravity support are per surface and present mode.
            // A centered or stretched crop would move the UI relative to input.
            var fifo = new SurfacePresentModeKHR(StructureType.SurfacePresentModeKhr, presentMode: PresentModeKHR.FifoKhr);
            var source = new PhysicalDeviceSurfaceInfo2KHR(StructureType.PhysicalDeviceSurfaceInfo2Khr, &fifo, surface);
            var limits = new SurfacePresentScalingCapabilitiesKHR(StructureType.SurfacePresentScalingCapabilitiesKhr);
            var target = new SurfaceCapabilities2KHR(StructureType.SurfaceCapabilities2Khr, &limits);
            if (query!.GetPhysicalDeviceSurfaceCapabilities2(physical, &source, &target) != Result.Success) return false;
            reusable = (limits.SupportedPresentScaling & PresentScalingFlagsKHR.OneToOneBitKhr) != 0 &&
                (limits.SupportedPresentGravityX & limits.SupportedPresentGravityY & PresentGravityFlagsKHR.MinBitKhr) != 0 &&
                candidate.Width >= limits.MinScaledImageExtent.Width && candidate.Width <= limits.MaxScaledImageExtent.Width &&
                candidate.Height >= limits.MinScaledImageExtent.Height && candidate.Height <= limits.MaxScaledImageExtent.Height;
            return reusable;
        }
    }
}

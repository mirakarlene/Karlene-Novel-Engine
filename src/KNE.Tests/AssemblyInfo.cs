// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.CompilerServices;
using System.Windows.Interop;
using System.Windows.Media;
using Xunit;

// WPF pack resources and the system clipboard are shared across STA dispatchers.
// Separate test threads must not load BAML or change clipboard state concurrently.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace KNE.Tests;

internal static class TestProfile
{
    [ModuleInitializer]
    internal static void Apply()
    {
        string? profile = Environment.GetEnvironmentVariable("KNE_TEST_PROFILE");
        if (profile is null) return;
        if (PluginPrivileges.IsElevated)
            throw new InvalidOperationException("Run the KNE test profile without administrator privileges.");

        if (profile == "CI")
        {
            // WPF composition and KNE graphics layers use independent renderers.
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
            GraphicsEnvironment.SoftwareOnly = true;
        }
    }
}

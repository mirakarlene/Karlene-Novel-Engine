// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Reflection;
using Lidara.UI.Core;

namespace KNE.Plugins.Sdk.Lidara;

/// <summary>Optional typed view contract. The host owns the root and detaches it before disposing the provider.</summary>
public interface ILidaraViewProvider : IExtension
{
    UiElement CreateView(ExtensionEvent request);
}

public static class LidaraViews
{
    public static Version CoreVersion { get; } = typeof(UiElement).Assembly.GetName().Version!;

    // Run before activating the extension. Never silently substitute a stock
    // view or a different UI ABI for a custom component.
    public static void CheckCompatibility(ExtensionManifest manifest)
    {
        manifest.Validate();
        if (manifest.LidaraCoreVersion != CoreVersion.ToString())
            throw new NotSupportedException($"Expected Lidara.UI.Core {CoreVersion}.");
    }

    // Inspect the actual assembly references before instantiating the provider.
    // The CLR may otherwise bind an older reference to a newer host assembly.
    public static void CheckReferences(IEnumerable<AssemblyName> references)
    {
        var core = references.Where(a => a.Name == "Lidara.UI.Core").ToArray();
        if (core.Length != 1 || core[0].Version != CoreVersion)
            throw new NotSupportedException($"Component must reference Lidara.UI.Core {CoreVersion}.");
    }

    public static UiElement Create(ExtensionManifest manifest, ExtensionKind surface,
        ILidaraViewProvider provider, ExtensionEvent request)
    {
        CheckCompatibility(manifest);
        if (!manifest.Contributions.Any(item => item.Id == request.ContributionId &&
                item.Kind == surface && item.View == ViewMode.Lidara))
            throw new InvalidOperationException("The requested component is not declared for this surface.");

        CheckReferences(provider.GetType().Assembly.GetReferencedAssemblies());
        return provider.CreateView(request) ?? throw new InvalidOperationException("Missing component.");
    }
}

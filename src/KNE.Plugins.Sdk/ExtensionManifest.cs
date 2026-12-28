// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KNE.Plugins.Sdk;

public enum ExtensionKind { EditorCommand = 1, EditorTab, GameScreen, Block }
public enum ViewMode { None, Declarative, Lidara }

public sealed record Contribution(string Id, ExtensionKind Kind, ViewMode View = ViewMode.None);

/// <summary>Portable v2 declarations. A manifest grants no permissions and never loads code.</summary>
public sealed record ExtensionManifest(int ApiVersion, string Id, string Source,
    ImmutableArray<Contribution> Contributions, string? LidaraCoreVersion = null)
{
    public const int CurrentApi = 2;

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        NumberHandling = JsonNumberHandling.Strict,
        Converters =
        {
            new JsonStringEnumConverter<ExtensionKind>(allowIntegerValues: false),
            new JsonStringEnumConverter<ViewMode>(allowIntegerValues: false)
        }
    };

    public byte[] ToUtf8()
    {
        Validate();
        var utf8 = JsonSerializer.SerializeToUtf8Bytes(this, Options);
        CheckLength(utf8.Length);
        return utf8;
    }

    private static void CheckLength(int length)
    {
        if (length > 65536) throw new InvalidDataException("Manifest exceeds 64 KiB.");
    }

    // The host still checks source paths, capabilities and grants for its role.
    // Do not infer the SDK generation from the filename or installed engine.
    public static ExtensionManifest Parse(ReadOnlySpan<byte> utf8)
    {
        CheckLength(utf8.Length);
        var manifest = JsonSerializer.Deserialize<ExtensionManifest>(utf8, Options)
            ?? throw new InvalidDataException("Empty manifest.");
        manifest.Validate();
        return manifest;
    }

    public void Validate()
    {
        if (ApiVersion != CurrentApi) throw new InvalidDataException($"Unsupported plugin API {ApiVersion}.");
        if (string.IsNullOrWhiteSpace(Id) || string.IsNullOrWhiteSpace(Source) || Contributions.IsDefault)
            throw new InvalidDataException("Missing plugin identity, source or contributions.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        bool hasComponent = false;
        foreach (var item in Contributions)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id))
                throw new InvalidDataException("Missing or duplicate contribution ID.");
            bool surface = item.Kind is ExtensionKind.EditorTab or ExtensionKind.GameScreen;
            if (!Enum.IsDefined(item.Kind) || !Enum.IsDefined(item.View) || surface != (item.View != ViewMode.None))
                throw new InvalidDataException($"Invalid view mode for {item.Id}.");
            hasComponent |= item.View == ViewMode.Lidara;
        }

        // Custom components use the exact four-part CLR assembly version.
        // Data-only extensions must remain independent of UI releases.
        if (!hasComponent)
        {
            if (LidaraCoreVersion != null) throw new InvalidDataException("Unexpected Lidara.UI.Core dependency.");
            return;
        }

        if (!Version.TryParse(LidaraCoreVersion, out var version) || version.Revision < 0 ||
            version.ToString() != LidaraCoreVersion || !Source.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid Lidara.UI.Core dependency.");
    }
}

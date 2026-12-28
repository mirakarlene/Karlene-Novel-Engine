// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KNE.Plugins.Sdk;

public enum ExtensionKind { EditorCommand = 1, EditorTab, GameScreen, Block, Validator, Translation, Theme }
public enum ViewMode { None, Declarative, Lidara }

public enum ExtensionRole { Editor = 1, Player, Worker }
public enum ExtensionPermission { Blocks = 1, UserInterface, FileSystem, Network, ExecuteCode, ReadGraph, EditGraph }

public sealed record Contribution(string Id, ExtensionKind Kind, ViewMode View = ViewMode.None)
{
    public string? Title { get; init; }

    public bool AppliesTo(ExtensionRole role) => Kind switch
    {
        ExtensionKind.EditorCommand or ExtensionKind.EditorTab or ExtensionKind.Validator or
            ExtensionKind.Translation or ExtensionKind.Theme => role == ExtensionRole.Editor,
        ExtensionKind.GameScreen => role == ExtensionRole.Player,
        ExtensionKind.Block => role is ExtensionRole.Editor or ExtensionRole.Worker,
        _ => false
    };
}

/// <summary>Portable v2 declarations. A manifest grants no permissions and never loads code.</summary>
public sealed record ExtensionManifest(int ApiVersion, string Id, string Source,
    ImmutableArray<Contribution> Contributions, string? LidaraCoreVersion = null)
{
    public const int CurrentApi = 2;
    public const int MaximumBytes = 65536;
    public ImmutableArray<ExtensionRole> Roles { get; init; } = [];
    public ImmutableArray<ExtensionPermission> Permissions { get; init; } = [];
    public bool LoadOnDemand { get; init; }
    public string? Name { get; init; }
    public string? Author { get; init; }
    public DateOnly? CreatedAt { get; init; }
    public string? Readme { get; init; }
    public string? ReadmeFile { get; init; }
    public string? License { get; init; }
    public string? LicenseFile { get; init; }
    public string? Version { get; init; }
    public string? CreatedWithKne { get; init; }
    public string? MinimumKneVersion { get; init; }
    public string? MaximumKneVersion { get; init; }

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        NumberHandling = JsonNumberHandling.Strict,
        Converters =
        {
            new NameConverter<ExtensionKind>(), new NameConverter<ViewMode>(),
            new NameConverter<ExtensionRole>(), new NameConverter<ExtensionPermission>()
        }
    };

    // Each array element is one named value. Numeric values and comma-joined
    // names must not be reinterpreted as a different role or permission.
    private sealed class NameConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } name &&
                Enum.TryParse<T>(name, out var item) && Enum.GetName(item) == name) return item;
            throw new JsonException($"Invalid {typeof(T).Name}.");
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToString());
    }

    public byte[] ToUtf8()
    {
        Validate();
        var utf8 = JsonSerializer.SerializeToUtf8Bytes(this, Options);
        CheckLength(utf8.Length);
        return utf8;
    }

    private static void CheckLength(int length)
    {
        if (length > MaximumBytes) throw new InvalidDataException("Manifest exceeds 64 KiB.");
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

        CheckNames(Roles);
        CheckNames(Permissions);
        if (Roles.IsEmpty) throw new InvalidDataException("Missing plugin roles.");
        if (LoadOnDemand && !Roles.Contains(ExtensionRole.Worker) && !Roles.Contains(ExtensionRole.Player))
            throw new InvalidDataException("Deferred loading requires a runtime role.");
        if (Version is { Length: > 80 } || CreatedWithKne is { Length: > 80 } ||
            (ParseBound(MinimumKneVersion), ParseBound(MaximumKneVersion)) is ({ } min, { } max) && min > max)
            throw new InvalidDataException("Invalid extension version range.");

        CheckId(Id);
        if (Source.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            Require(ExtensionPermission.ExecuteCode);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        bool hasComponent = false;
        foreach (var item in Contributions)
        {
            if (item == null || string.IsNullOrWhiteSpace(item.Id) || !ids.Add(item.Id))
                throw new InvalidDataException("Missing or duplicate contribution ID.");
            bool surface = item.Kind is ExtensionKind.EditorTab or ExtensionKind.GameScreen;
            if (!Enum.IsDefined(item.Kind) || !Enum.IsDefined(item.View) || surface != (item.View != ViewMode.None))
                throw new InvalidDataException($"Invalid view mode for {item.Id}.");
            CheckId(item.Id);
            // Blocks need a definition in the editor and an executor in the worker.
            if (Enum.GetValues<ExtensionRole>().Any(role => item.AppliesTo(role) && !Roles.Contains(role)))
                throw new InvalidDataException($"Missing role for {item.Id}.");
            if (item.Title is { } title && (string.IsNullOrWhiteSpace(title) || title.Length > 160 || title.Any(char.IsControl)))
                throw new InvalidDataException($"Invalid title for {item.Id}.");
            // A UI grant alone must never expose an open document to a module.
            if (item.Kind is ExtensionKind.EditorCommand or ExtensionKind.Translation or ExtensionKind.Validator)
                Require(ExtensionPermission.ReadGraph);
            if (item.Kind is ExtensionKind.EditorCommand or ExtensionKind.Translation)
                Require(ExtensionPermission.EditGraph);
            if (item.Kind == ExtensionKind.Block) Require(ExtensionPermission.Blocks);
            if (item.Kind is ExtensionKind.EditorCommand or ExtensionKind.EditorTab or ExtensionKind.GameScreen or ExtensionKind.Theme)
                Require(ExtensionPermission.UserInterface);
            hasComponent |= item.View == ViewMode.Lidara;
        }

        // Custom components use the exact four-part CLR assembly version.
        // Data-only extensions must remain independent of UI releases.
        if (!hasComponent)
        {
            if (LidaraCoreVersion != null) throw new InvalidDataException("Unexpected Lidara.UI.Core dependency.");
            return;
        }

        if (!System.Version.TryParse(LidaraCoreVersion, out var version) || version.Revision < 0 ||
            version.ToString() != LidaraCoreVersion || !Source.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Invalid Lidara.UI.Core dependency.");
    }

    private void Require(ExtensionPermission permission)
    {
        if (!Permissions.Contains(permission)) throw new InvalidDataException($"Missing permission {permission}.");
    }

    private static void CheckNames<T>(ImmutableArray<T> items) where T : struct, Enum
    {
        if (items.IsDefault || items.Any(value => !Enum.IsDefined(value)) || items.Distinct().Count() != items.Length)
            throw new InvalidDataException($"Invalid or duplicate {typeof(T).Name}.");
    }

    private static void CheckId(string id)
    {
        if (id.Length > 160 || !(char.IsAsciiLetter(id[0]) || id[0] == '_') ||
            id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or ':' or '-')))
            throw new InvalidDataException("Invalid extension or contribution ID.");
    }

    private static System.Version? ParseBound(string? text)
    {
        if (text == null) return null;
        if (!System.Version.TryParse(text, out var version) || version.ToString() != text)
            throw new InvalidDataException("Invalid KNE version.");
        return Normalize(version);
    }

    private static System.Version Normalize(System.Version value) =>
        new(value.Major, value.Minor, Math.Max(0, value.Build), Math.Max(0, value.Revision));

    public bool SupportsEngine(System.Version engine)
    {
        var current = Normalize(engine);
        return (ParseBound(MinimumKneVersion) is not { } min || min <= current) &&
            (ParseBound(MaximumKneVersion) is not { } max || max >= current);
    }
}

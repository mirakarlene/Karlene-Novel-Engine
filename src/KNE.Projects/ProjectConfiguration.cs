// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using System.Text.Json.Serialization;

namespace KNE;

/// <summary>Shared project.json contract. Unknown fields survive configuration updates.</summary>
public sealed class ProjectConfiguration
{
    [JsonPropertyName("authoring_mode")] public ProjectAuthoringMode AuthoringMode { get; set; } = ProjectAuthoringMode.Code;
    [JsonPropertyName("metadata")] public ProjectMetadata? Metadata { get; set; }
    [JsonPropertyName("game_info")] public GameInfo? GameInfo { get; set; }
    [JsonPropertyName("entry_points")] public EntryPoints? EntryPoints { get; set; }
    [JsonPropertyName("kne_format_version")] public int? EngineFormatVersion { get; set; }
    [JsonPropertyName("name")] public string? LegacyName { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalData { get; set; }

    public string DisplayName(string fallback) =>
        !string.IsNullOrWhiteSpace(Metadata?.Name) ? Metadata.Name :
        !string.IsNullOrWhiteSpace(LegacyName) ? LegacyName : fallback;

    public static JsonSerializerOptions JsonOptions { get; } = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}

/// <summary>The initial source format chosen when creating a project; both formats remain available.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProjectAuthoringMode>))]
public enum ProjectAuthoringMode { Code, Visual }

public sealed class ProjectMetadata
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("creation_name")] public string? CreationName { get; set; }
    [JsonPropertyName("version")] public string Version { get; set; } = "1.0.0";
    [JsonPropertyName("author")] public string? Author { get; set; }
    [JsonPropertyName("team")] public string? Team { get; set; }
    [JsonPropertyName("icon")] public string? Icon { get; set; }
    [JsonPropertyName("default_language")] public string? DefaultLanguage { get; set; }
    [JsonPropertyName("created_date")] public string? CreatedDate { get; set; }
    [JsonPropertyName("kne_version")] public string KneVersion { get; set; } = "1.0.0";
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

public sealed class GameInfo
{
    [JsonPropertyName("title")] public string Title { get; set; } = "";
    [JsonPropertyName("description")] public string Description { get; set; } = "";
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

public sealed class EntryPoints
{
    [JsonPropertyName("main_scene")] public string? MainScene { get; set; }
    [JsonPropertyName("init_script")] public string? InitScript { get; set; }
    [JsonPropertyName("pre_menu_scene")] public string? PreMenuScene { get; set; }
    [JsonPropertyName("splash_image")] public string? SplashImage { get; set; }
    [JsonPropertyName("splash_seconds")] public double? SplashSeconds { get; set; }
    [JsonPropertyName("idle_script")] public string? IdleScript { get; set; }
    [JsonPropertyName("idle_seconds")] public double? IdleSeconds { get; set; }
    [JsonPropertyName("save_script")] public string? SaveScript { get; set; }
    [JsonPropertyName("exit_script")] public string? ExitScript { get; set; }
    [JsonPropertyName("menu_script")] public string? MenuScript { get; set; }
    [JsonPropertyName("error_script")] public string? ErrorScript { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? AdditionalData { get; set; }
}

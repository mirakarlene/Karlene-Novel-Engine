// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KNE;

// All inputs are detached from their visual owners. Validate the entire set
// before touching disk. If the engine transaction fails, roll back only the
// metadata and build files still matching this operation's own write.
internal sealed class ProjectParameterSession
{
    private readonly ProjectInfo project;
    private readonly Dictionary<string,byte[]?> originalEngine = [];
    internal ProjectParameterSession(ProjectInfo project)
    {
        this.project = project;
        foreach (string name in new[] { "performance.json","window.json","game.json","theme.json","screens.json","security.json" })
        {
            string path = PathSafety.ResolveRelative(project.Path,"engine/"+name);
            originalEngine[path] = ProjectSettingsTransaction.Read(path);
        }
    }

    private static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value,EngineSettings.JsonOptions),EngineSettings.JsonOptions)!;
    internal GameDefaults GameDraft() => Copy(project.Engine.Game);

    internal async Task<ProjectBuildWrite> SaveAsync(ProjectPerformanceSettings value,GameDefaults game,
        string? resolution,string customWidth,string customHeight,string palette,ProjectSecuritySettings security,
        ProjectBuildSettings build,ProjectExeMetadata initial,JsonObject draft,Func<JsonObject,JsonObject,JsonObject> merge)
    {
        value.Validate(project.Path);
        game.Validate(project.Path);
        if (!string.IsNullOrEmpty(game.MenuMusic)) _ = ResourcePaths.Resolve(project.Path, game.MenuMusic, audio: true);
        var window = Copy(project.Engine.Window);
        var size = ProjectCreationOptions.Resolutions.FirstOrDefault(r => r.Id == resolution);
        if (size != null) { window.Width = size.Width; window.Height = size.Height; }
        if (resolution == "custom")
        {
            if (!int.TryParse(customWidth,out int width) || !int.TryParse(customHeight,out int height) ||
                width is < 640 or > 7680 || height is < 480 or > 4320)
                throw new InvalidDataException("Разрешение: ширина 640…7680, высота 480…4320.");
            window.Width = width;
            window.Height = height;
        }
        var theme = Copy(project.Engine.Theme);
        var screens = project.Engine.Screens.Clone();
        if (palette != theme.Palette && palette != "custom") GamePalette.Apply(theme, screens, palette);
        EngineSettings.ValidateAppearance(project.Path, theme); screens.Validate();
        security.Validate();
        build.Validate();
        var updates = new Dictionary<string, byte[]>();
        foreach (var (name, data) in new (string, object)[] { ("performance.json", value), ("window.json", window), ("game.json", game), ("theme.json", theme), ("screens.json", screens), ("security.json", security) }) updates[PathSafety.ResolveRelative(project.Path, "engine/" + name)] = JsonSerializer.SerializeToUtf8Bytes(data, EngineSettings.JsonOptions);
        foreach (var file in originalEngine) ProjectBuildMetadata.CheckCurrent(file.Key, file.Value);
        string configPath = PathSafety.ResolveRelative(project.Path, "project.json"), buildPath = PathSafety.ResolveRelative(project.Path, "engine/build.json");
        ProjectBuildWrite? written = null;
        try
        {
            var previous = PerformanceSettingsStore.LoadProject(project.Path);
            var locations = GameSystemServices.PersistentDirectories(project.Path, previous.ResolveSavesPath(project.Path));
            await PersistentGameStore.CopyIfMissingAsync(locations.For(previous.PersistentLocation), locations.For(value.PersistentLocation));
            written = await ProjectBuildSettingsStore.SaveCheckedAsync(project.Path, build, initial, update: current => merge(current,draft));
            await ProjectSettingsTransaction.CommitAsync(updates, originalEngine);
        }
        catch (Exception error)
        {
            if (written != null)
            {
                var failures = new List<Exception>();
                try { ProjectBuildMetadata.CheckCurrent(configPath, written.ProjectJson); await ProjectBuildMetadata.ReplaceAsync(configPath, written.OriginalProject); } catch (Exception rollbackError) { failures.Add(rollbackError); }
                try { ProjectBuildMetadata.CheckCurrent(buildPath, written.BuildJson); await ProjectBuildMetadata.ReplaceAsync(buildPath, written.OriginalBuild); } catch (Exception rollbackError) { failures.Add(rollbackError); }
                if (failures.Count > 0) throw new AggregateException("Не удалось отменить сохранение параметров.", new[] { error }.Concat(failures));
            }
            throw;
        }
        var configuration = JsonSerializer.Deserialize<ProjectConfiguration>(written.ProjectJson, ProjectConfiguration.JsonOptions)!;
        project.Configuration.Metadata = configuration.Metadata; project.Configuration.GameInfo = configuration.GameInfo; project.Configuration.EntryPoints = configuration.EntryPoints; project.Configuration.AuthoringMode = configuration.AuthoringMode; project.Configuration.LegacyName = configuration.LegacyName; project.Configuration.AdditionalData = configuration.AdditionalData;
        foreach (var item in updates) originalEngine[item.Key] = item.Value;
        return written;
    }
}

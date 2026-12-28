// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace KNE;

// Build a read-only description from a saved profile and a snapshot of the
// last registration. Browsing a draft must never load or execute its code.
internal record PluginDescription(string Name,string Path,string Status,int Rgb,
    string Summary,string Detail,PluginMetadata? Metadata)
{
    private const int pluginGreen = 0x4EBB78;
    private const int pluginYellow = 0xDFAE43;
    private const int pluginRed = 0xE15E68;
    private const int pluginGray = 0x91919B;

    internal static PluginDescription Read(string path,bool disabled,UserSettings settings,
        IReadOnlyDictionary<string,ApplicationPluginLoad> lastApplicationPluginLoads,bool registered,string? applicationPluginLoadError)
    {
        string name = System.IO.Path.GetFileName(path);
        if (!File.Exists(path))
            return new(name, path, disabled ? "Отключён" : "Ошибка загрузки", disabled ? pluginGray : pluginRed,
                "Добавляет: не указано", "Файл не найден: " + path, null);
        PluginMetadata? metadata = null;
        string? metadataError = null;
        try
        {
            metadata = PluginMetadata.Read(path);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { metadataError = "Не удалось прочитать сведения о плагине: " + error.Message; }
        PluginDescription Entry(string status, int brush, string? detail = null) =>
            new(metadata?.Name ?? name, path, status, brush, metadata?.Declarations.Summary ?? "Добавляет: не указано",
                detail ?? path, metadata);
        if (disabled) return Entry("Отключён", pluginGray, metadataError);
        if (!EngineLaunch.PluginsEnabled) return Entry("Безопасный режим", pluginYellow, "Перезапустите KNE с разрешёнными плагинами.");
        if (!settings.ActiveApplicationPlugins.Contains(path, StringComparer.OrdinalIgnoreCase))
            return Entry("Ожидает сохранения", pluginYellow, metadataError);
        if (lastApplicationPluginLoads.TryGetValue(path, out var loaded))
        {
            if (loaded.Error != null) return Entry("Ошибка загрузки", pluginRed, loaded.Error);
            if (loaded.Blocked) return Entry("Загрузка запрещена", pluginYellow, loaded.Warning);
            if (registered && loaded.Loaded)
            {
                string? warning = loaded.Warning ?? metadataError;
                return warning == null ? Entry("Активен", pluginGreen) : Entry("С предупреждением", pluginYellow, warning);
            }
        }
        return Entry("Не загружен", pluginYellow, metadataError ?? applicationPluginLoadError);
    }
}

internal sealed class PluginDraft(UserSettings profile)
{
    internal IReadOnlyList<string> Paths => paths;
    internal IEnumerable<string> Disabled => paths.Where(disabled.Contains);
    internal int Index { get; private set; }=profile.ApplicationPlugins.Count==0?-1:0;
    internal string? Selected => paths.ElementAtOrDefault(Index);
    private readonly List<string> paths=[..profile.ApplicationPlugins];
    private readonly HashSet<string> disabled=new(profile.DisabledApplicationPlugins,StringComparer.OrdinalIgnoreCase);
    internal bool IsDisabled(string path)=>disabled.Contains(path);

    internal void Select(int index)
    {
        if((uint)index<paths.Count) Index=index;
    }

    internal void Add(IEnumerable<string> files)
    {
        // Materialize the whole selection before changing a single row.
        var valid=files.Select(ApplicationPluginFiles.Validate).ToList();
        if(valid.Count==0) return;
        var next=paths.Concat(valid).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if(next.Length>ApplicationPluginFiles.MaximumCount)
            throw new ArgumentException("Можно подключить не более 64 плагинов KNE.");
        paths.Clear();
        paths.AddRange(next);
        Index=paths.FindIndex(p=>p.Equals(valid[^1],StringComparison.OrdinalIgnoreCase));
    }

    internal void Toggle()
    {
        if(Selected is {} path && !disabled.Remove(path)) disabled.Add(path);
    }

    internal void Remove()
    {
        if(Selected is not {} path) return;
        disabled.Remove(path);
        paths.RemoveAt(Index);
        Index=Math.Min(Index,paths.Count-1);
    }
}

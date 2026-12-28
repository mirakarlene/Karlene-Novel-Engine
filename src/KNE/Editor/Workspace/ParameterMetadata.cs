// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace KNE;

// Both shells mask the same known keys from the free-form JSON. Merge against
// the opening snapshot so unrelated external changes survive a successful save.
internal static class ParameterMetadata
{
    internal static readonly string[] Paths = ["metadata.name", "metadata.author", "metadata.team", "metadata.version", "game_info.description", "metadata.icon", "metadata.default_language", "metadata.created_date", "metadata.kne_version", "entry_points.main_scene", "entry_points.init_script"];
    internal static readonly string[] LifecycleKeys = ["pre_menu_scene", "splash_image", "idle_script", "save_script", "exit_script", "menu_script", "error_script", "splash_seconds", "idle_seconds"];

    private static void WriteLifecycle(JsonObject entries,string root,IReadOnlyDictionary<string,string> values)
    {
        foreach (var key in LifecycleKeys[..^2])
        {
            string path = values[key].Trim();
            if (path.Length == 0) { entries.Remove(key); continue; }
            string full = PathSafety.ResolveRelative(root, path);
            if (!File.Exists(full)) throw new InvalidDataException("Файл не найден: " + path);
            bool valid = key switch
            {
                "splash_image" => ProjectLifecycle.SupportsImage(full),
                "pre_menu_scene" => ScriptDocument.IsExecutablePath(full),
                _ => ScriptDocument.IsCodePath(full) || ScriptDocument.IsVisualLuaPath(full)
            };
            if (!valid) throw new InvalidDataException("Недопустимый формат файла: " + path);
            entries[key] = path.Replace('\\', '/');
        }
        WriteDuration("splash_seconds", "splash_image", ProjectLifecycle.DefaultSplashSeconds, 60);
        WriteDuration("idle_seconds", "idle_script", ProjectLifecycle.DefaultIdleSeconds, 86400);

        void WriteDuration(string key, string required, double fallback, double maximum)
        {
            if (entries[required] == null) { entries.Remove(key); return; }
            string text = values[key].Trim().Replace(',', '.');
            double? value = text.Length == 0 ? null : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
                ? parsed : throw new InvalidDataException("Укажите время в секундах.");
            entries[key] = ProjectLifecycle.Duration(value, fallback, maximum);
        }
    }

    internal static JsonObject Draft(string root,string additional,IReadOnlyDictionary<string,string> values)
    {
        JsonObject draft;
        try { draft = JsonNode.Parse(additional) as JsonObject ?? throw new InvalidDataException("Дополнительные параметры должны быть JSON-объектом."); }
        catch (JsonException error) { throw new InvalidDataException("Ошибка JSON дополнительных параметров: " + error.Message, error); }
        foreach (string path in Paths)
        {
            var parts = path.Split('.'); if (draft[parts[0]] is not JsonObject) draft[parts[0]] = new JsonObject();
            ((JsonObject)draft[parts[0]]!)[parts[1]] = values[path].Trim();
        }
        draft["metadata"]!["name"] = ProjectMaintenance.ValidateName(values["metadata.name"]);
        WriteLifecycle((JsonObject)draft["entry_points"]!,root,values);
        if (draft["game_info"] is not JsonObject) draft["game_info"] = new JsonObject();
        draft["game_info"]!["title"] = values["metadata.name"].Trim();
        if (draft["name"] != null) draft["name"] = values["metadata.name"].Trim();
        string icon = values["metadata.icon"].Trim();
        if (icon != "" && (!File.Exists(PathSafety.ResolveRelative(root, icon)) || Path.GetExtension(icon).ToLowerInvariant() is not (".ico" or ".png"))) throw new InvalidDataException("Иконка — существующий .ico или .png внутри проекта.");
        string language = values["metadata.default_language"].Trim();
        try { if (language == "") throw new ArgumentException(); _ = System.Globalization.CultureInfo.GetCultureInfo(language); } catch (ArgumentException) { throw new InvalidDataException("Укажите код языка, например ru или en-US."); }
        foreach (string path in new[] { "entry_points.main_scene", "entry_points.init_script" })
            if (values[path].Trim() is { Length: > 0 } entry && !File.Exists(PathSafety.ResolveRelative(root, entry))) throw new InvalidDataException("Файл точки входа не найден: " + entry);
        _ = JsonSerializer.Deserialize<ProjectConfiguration>(draft, ProjectConfiguration.JsonOptions) ?? throw new InvalidDataException("Пустая конфигурация проекта.");
        return draft;
    }
    internal static JsonObject Merge(JsonObject original,JsonObject current, JsonObject draft) => (JsonObject)MergeNode(original, draft, current, "project.json")!;
    private static JsonNode? MergeNode(JsonNode? before, JsonNode? draft, JsonNode? current, string path)
    {
        if (JsonNode.DeepEquals(before, draft)) return current?.DeepClone();
        if (before is JsonObject a && draft is JsonObject b && current is JsonObject c)
        {
            var result = (JsonObject)c.DeepClone();
            foreach (string key in a.Select(p => p.Key).Union(b.Select(p => p.Key)))
            {
                if (a.ContainsKey(key) == b.ContainsKey(key) && JsonNode.DeepEquals(a[key], b[key])) continue;
                if (!b.ContainsKey(key)) { if (!JsonNode.DeepEquals(a[key], c[key])) throw new IOException("Поле изменено вне окна: " + path + "." + key); result.Remove(key); }
                else result[key] = MergeNode(a[key], b[key], c[key], path + "." + key);
            }
            return result;
        }
        if (!JsonNode.DeepEquals(before, current)) throw new IOException("Поле изменено вне окна параметров: " + path);
        return draft?.DeepClone();
    }
}

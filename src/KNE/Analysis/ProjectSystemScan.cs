// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace KNE;

internal static class ProjectSystemScan
{
    internal static async Task<string> RunAsync(ProjectInfo project, string statistics, CancellationToken token)
    {
        var errors = new List<string>();
        int scenes = 0, links = 0, dynamic = 0, assets = 0;
        var snapshot = ProjectLoader.EnumerateFiles(project.Path, token);
        errors.AddRange(snapshot.Warnings.Take(50));
        try { _ = await ProjectLoader.LoadProjectAsync(project.Path, token).ConfigureAwait(false); }
        catch (Exception error) when (Reportable(error)) { errors.Add("Конфигурация: " + error.Message); }

        try
        {
            var navigation = await SceneNavigationIndex.BuildCoreAsync(project, snapshot.Files, null, token).ConfigureAwait(false);
            scenes = navigation.Nodes.Count;
            links = navigation.Links.Count;
            dynamic = navigation.DynamicReferences;
            errors.AddRange(navigation.Nodes.SelectMany(node => node.Errors.Select(error => node.File + ": " + error)).Distinct().Take(60));
        }
        catch (Exception error) when (Reportable(error)) { errors.Add("Сцены: " + error.Message); }

        void CheckAsset(string name, bool audio = false)
        {
            if (string.IsNullOrWhiteSpace(name)) return;
            token.ThrowIfCancellationRequested();
            assets++;
            try
            {
                string path = ResourcePaths.Resolve(project.Path, name, audio: audio);
                using var _ = File.OpenRead(path);
            }
            catch (Exception error) when (Reportable(error))
            {
                if (errors.Count < 150) errors.Add(name + ": " + error.Message);
            }
        }

        CheckConfiguredAssets(project, CheckAsset);
        await using var syntax = new SyntaxCheckSession();
        foreach (string path in snapshot.Files)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                if (ScriptPaths.IsVisualPath(path))
                {
                    var graph = VisualScript.Parse(ScriptProtection.ReadText(path));
                    foreach (var block in graph.Nodes)
                    {
                        if (block.Kind is ScriptNodeKind.Background or ScriptNodeKind.Character)
                            CheckAsset(block.Path);
                        if (block.Kind is ScriptNodeKind.Music or ScriptNodeKind.Sound or ScriptNodeKind.Voice)
                            CheckAsset(block.Path, audio: true);
                        if (block.Kind == ScriptNodeKind.ShaderContainer)
                            CheckAsset(block.Path);
                        if (block.Kind == ScriptNodeKind.ShowVideo && (block.SystemArguments?.GetValueOrDefault("video_path") ?? SystemCommands.DefaultOperand("video_path")) is { Kind:"string", Value: {} video })
                            CheckAsset(video);
                    }
                }
                else if (ScriptPaths.IsCodePath(path) || ScriptPaths.IsVisualLuaPath(path))
                {
                    string text = VisualLua.ReadProjectSource(path);
                    if (ScriptPaths.IsLuaPath(path))
                    {
                        var result = await syntax.CheckAsync(LuaSource.Prepare(StartupScripts.Declaration(text).Source), token).ConfigureAwait(false);
                        if (result.Error != null && errors.Count < 150) errors.Add(Path.GetRelativePath(project.Path, path) + ": " + result.Error);
                    }
                    CheckLiteralAssets(text, CheckAsset);
                }
            }
            catch (Exception error) when (Reportable(error))
            {
                if (errors.Count < 150) errors.Add(Path.GetRelativePath(project.Path, path) + ": " + error.Message);
            }
        }
        string summary = $"Проверка проекта\nФайлов: {snapshot.Files.Count} · Функций сцен: {scenes} · Связей: {links}\nСтатических ссылок на ресурсы: {assets} · Динамических переходов: {dynamic}\n{statistics}";
        if (errors.Count == 0) return summary + "\nЗамечаний по проверенным данным нет.";
        return summary + "\n\nЗамечания:\n" + string.Join("\n", errors.Distinct().Take(50).Select(error => error.Length <= 500 ? error : error[..500] + "…"));
    }

    internal static void CheckConfiguredAssets(ProjectInfo project, Action<string, bool> check)
    {
        var engine = project.Engine;
        check(engine.Theme.BackgroundImage ?? "", false);
        check(engine.Game.MenuMusic ?? "", true);
        check(project.Configuration.Metadata?.Icon ?? "", false);
        foreach (var image in engine.Screens.Screens.SelectMany(screen => screen.Elements).Where(element => element.Type == "image"))
            check(image.Image ?? "", false);
        foreach (var scene in engine.ScenePerformance.Scenes.Values.Concat(engine.ScenePerformance.Functions.Values.SelectMany(value => value.Values)))
            check(scene.Music ?? "", true);
    }

    internal static void CheckLiteralAssets(string source, Action<string, bool> check)
    {
        var tokens = LuaSyntax.Parse(source).Where(token => token.Kind != LuaTokenKind.Comment).ToArray();
        for (int i = 0; i + 3 < tokens.Length; i++)
        {
            string name = source[tokens[i].Start..tokens[i].End];
            if (name is not ("background" or "show_character" or "play_music" or "play_sound" or "play_voice" or "show_video") ||
                source[tokens[i + 1].Start..tokens[i + 1].End] != "(") continue;
            if (i > 0 && source[tokens[i - 1].Start..tokens[i - 1].End] is "." or ":" or "function") continue;
            var literal = tokens[i + 2];
            string next = source[tokens[i + 3].Start..tokens[i + 3].End];
            if (literal.Kind != LuaTokenKind.String || next is not ("," or ")")) continue;
            string raw = source[literal.Start..literal.End];
            if (raw.Length >= 2 && raw[0] is '\'' or '"' && !raw.Contains('\\'))
                check(raw[1..^1], name is "play_music" or "play_sound" or "play_voice");
        }
    }

    internal static bool Reportable(Exception error) =>
        error is IOException or UnauthorizedAccessException or ArgumentException or InvalidDataException or System.Text.Json.JsonException;
}

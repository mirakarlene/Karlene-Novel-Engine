// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Text.Json;

namespace KNE;

/// <summary>Creates complete projects in a staging folder before publishing them.</summary>
public static class ProjectCreator
{
    public static Task<string> CreateProjectAsync(string projectName, string basePath, CancellationToken cancellationToken = default) =>
        CreateProjectAsync(projectName, basePath, ProjectAuthoringMode.Code, cancellationToken);

    public static Task<string> CreateProjectAsync(string projectName, string basePath, ProjectAuthoringMode authoringMode, CancellationToken cancellationToken = default) =>
        Task.Run(() => CreateProject(projectName, basePath, authoringMode, cancellationToken), cancellationToken);

    /// <summary>Creates a project asynchronously with explicit window, rendering and palette choices.</summary>
    public static Task<string> CreateProjectAsync(string projectName, string basePath, ProjectAuthoringMode authoringMode, ProjectCreationOptions options, CancellationToken cancellationToken = default) =>
        Task.Run(() => CreateProject(projectName, basePath, authoringMode, options, cancellationToken), cancellationToken);

    public static string CreateProject(string projectName, string basePath, CancellationToken cancellationToken = default) =>
        CreateProject(projectName, basePath, ProjectAuthoringMode.Code, cancellationToken);

    public static string CreateProject(string projectName, string basePath, ProjectAuthoringMode authoringMode, CancellationToken cancellationToken = default) =>
        CreateProject(projectName, basePath, authoringMode, new ProjectCreationOptions(), cancellationToken);

    /// <summary>Atomically creates a project using validated creation choices.</summary>
    public static string CreateProject(string projectName, string basePath, ProjectAuthoringMode authoringMode, ProjectCreationOptions options, CancellationToken cancellationToken = default)
        => CreateProjectCore(projectName, basePath, authoringMode, options, empty: false, cancellationToken);

    internal static Task<string> CreateEmptyProjectAsync(string projectName, string basePath, ProjectAuthoringMode authoringMode,
        ProjectCreationOptions options, CancellationToken cancellationToken = default)
        => Task.Run(() => CreateProjectCore(projectName, basePath, authoringMode, options, empty: true, cancellationToken), cancellationToken);

    // Both editors choose a free scene entry point before creating the file.
    // The destination is still opened with CreateNew to protect against races.
    internal static async Task<string> NewGraphAsync(string root, string path, CancellationToken cancellationToken)
    {
        if (ScriptPaths.IsVisualLuaPath(path)) return VisualLua.ParseSource("").Serialize();
        if (ScriptPaths.IsShaderPath(path)) return ShaderCompiler.Create().Serialize();
        var graph = CreateIntro();
        graph.Nodes.Single(node => node.Kind == ScriptNodeKind.End).EndAction = ScriptEndAction.Menu;
        string stem = Path.GetFileNameWithoutExtension(path);
        string name = "scene_" + new string(stem.Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_').ToArray());
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (string file in ProjectLoader.EnumerateFiles(root, cancellationToken).Files)
        {
            if (!ScriptPaths.IsCodePath(file) && !ScriptPaths.IsVisualPath(file)) continue;
            PathSafety.EnsureInside(root, file);
            if (new FileInfo(file).Length > 8 * 1024 * 1024) continue;
            string source = await File.ReadAllTextAsync(file, cancellationToken);
            if (ScriptPaths.IsCodePath(file)) used.UnionWith(LuaSource.Functions(source).Select(f => f.Name));
            else used.Add(VisualScript.Parse(source).FunctionName);
        }
        string unique = name;
        for (int suffix = 2; used.Contains(unique); suffix++) unique = name + "_" + suffix;
        graph.FunctionName = unique;
        return graph.Serialize();
    }

    private static VisualScript CreateIntro() => new()
    {
        Nodes =
        [
            new() { Id = "start", Kind = ScriptNodeKind.Start, X = 40, Y = 60, Next = "dialogue" },
            new()
            {
                Id = "dialogue", Kind = ScriptNodeKind.Dialogue, X = 330, Y = 60, Text = "Добро пожаловать!",
                Next = "end"
            },
            new() { Id = "end", Kind = ScriptNodeKind.End, X = 620, Y = 60 }
        ]
    };

    private static string CreateProjectCore(string projectName, string basePath, ProjectAuthoringMode authoringMode,
        ProjectCreationOptions options, bool empty, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(options); options.Validate();
        if (!Enum.IsDefined(authoringMode)) throw new ArgumentOutOfRangeException(nameof(authoringMode));
        PathSafety.ValidateFileName(projectName);
        string root = PathSafety.NormalizeDirectory(basePath);
        if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Выбранная папка не существует.");
        string destination = PathSafety.EnsureInside(root, Path.Combine(root, projectName));
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("Проект с таким именем уже существует.");

        string staging = PathSafety.EnsureInside(root, Path.Combine(root, ".kne-" + Guid.NewGuid().ToString("N")));
        Directory.CreateDirectory(staging);
        try
        {
            foreach (string directory in new[] { "scenes", "characters", "backgrounds", "resources", "scripts", "audio", "gui" })
                Directory.CreateDirectory(Path.Combine(staging, "game", directory));
            Directory.CreateDirectory(Path.Combine(staging, "game", "shaders"));
            Directory.CreateDirectory(Path.Combine(staging, "engine"));
            Directory.CreateDirectory(Path.Combine(staging, "plugins"));
            Directory.CreateDirectory(Path.Combine(staging, "saves"));
            EngineSettings.WriteTemplate(staging, options);
            Directory.CreateDirectory(Path.Combine(staging, "metadata"));
            cancellationToken.ThrowIfCancellationRequested();
            string mainScene = authoringMode == ProjectAuthoringMode.Visual ? "game/scenes/main.knegraph" : "game/scenes/main.krl";
            if (empty && authoringMode == ProjectAuthoringMode.Visual)
            {
                var graph = new VisualScript
                {
                    Nodes =
                    [
                        new() { Id = "start", Kind = ScriptNodeKind.Start, X = 40, Y = 60, Next = "end" },
                        new() { Id = "end", Kind = ScriptNodeKind.End, X = 330, Y = 60 }
                    ]
                };
                File.WriteAllText(Path.Combine(staging, "game", "scenes", "main.knegraph"), graph.Serialize());
            }
            else if (empty)
                File.WriteAllText(Path.Combine(staging, "game", "scenes", "main.krl"), "function main()\nend\n");
            else if (authoringMode == ProjectAuthoringMode.Visual)
            {
                var graph = CreateIntro();
                graph.Nodes.Single(node => node.Kind == ScriptNodeKind.End).EndAction = ScriptEndAction.Menu;
                var introduction = graph.Nodes.Single(n => n.Kind == ScriptNodeKind.Dialogue);
                introduction.Text = "Добро пожаловать! Это базовая сцена.";
                introduction.Next = "continue";
                graph.Nodes.Single(n => n.Kind == ScriptNodeKind.End).X = 910;
                graph.Nodes.Insert(2, new ScriptNode
                {
                    Id = "continue", Kind = ScriptNodeKind.Dialogue, X = 620, Y = 60,
                    Speaker = "Игрок", Text = "Нажмите ЛКМ, пробел или Enter, чтобы продолжить.", Next = "end"
                });
                File.WriteAllText(Path.Combine(staging, "game", "scenes", "main.knegraph"), graph.Serialize());
            }
            else File.WriteAllText(Path.Combine(staging, "game", "scenes", "main.krl"),
#if !KNE_NATIVE_EDITOR
                "-- Главная сцена. KRL использует синтаксис Lua.\n" +
#endif
                """
                function main()
                    d(nil, "Добро пожаловать! Это базовая сцена.")
                    d("Игрок", "Нажмите ЛКМ, пробел или Enter, чтобы продолжить.")
                end
                """);
#if KNE_NATIVE_EDITOR
            // The native player accepts a declarative initializer only. Do not
            // grant an exception for arbitrary Lua by trusting its filename.
            File.WriteAllText(PathSafety.ResolveRelative(staging, "engine/build.json"),
                JsonSerializer.Serialize(new ProjectBuildSettings { BuildShell = "lidara" }, EngineSettings.JsonOptions));
            const string initScript = "game/scripts/gamelogic.lua";
            File.WriteAllText(PathSafety.ResolveRelative(staging,initScript),"init(0)\n");
#else
            string initScript = ProjectDiagnosticsTemplate.Create(empty ? ProjectAuthoringMode.Code : authoringMode, staging);
#endif
            DateTime created = DateTime.UtcNow;
            string projectLicense = options.License == ProjectLicense.None ? """
                Заполните этот раздел перед публикацией проекта.
                Правообладатель — [имя или название команды]
                Лицензия — [название, версия и ссылка на текст лицензии]
                Контакт правообладателя — [при необходимости]

                Условия использования

                [Укажите, при каких условиях разрешены использование, копирование,
                изменение и распространение проекта и его материалов.]
                [Укажите лицензии материалов третьих лиц, если они используются.]
                """ : ProjectLicenses.ReadmeText(options.License, options.CopyrightHolder, created.Year);
            File.WriteAllText(Path.Combine(staging, "README.txt"), $$"""
                {{projectName}}

                Лицензия проекта

                {{projectLicense}}

                Лицензия движка

                Karlene Novel Engine распространяется по GNU General Public License
                версии 3 или любой более поздней версии (GPL-3.0-or-later).
                https://www.gnu.org/licenses/gpl-3.0.html
                """);
            var configuration = new ProjectConfiguration
            {
                AuthoringMode = authoringMode,
                EngineFormatVersion = ProjectCompatibility.CurrentFormatVersion,
                Metadata = new ProjectMetadata { Name = projectName, CreationName = projectName, CreatedDate = created.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) },
                GameInfo = new GameInfo { Title = projectName, Description = "Новая визуальная новелла" },
                EntryPoints = new EntryPoints { MainScene = mainScene, InitScript = initScript }
            };
            File.WriteAllText(Path.Combine(staging, "project.json"), JsonSerializer.Serialize(configuration, ProjectConfiguration.JsonOptions));
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(staging, destination);
            return destination;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                // Only our unique staging directory is eligible for cleanup.
                PathSafety.EnsureInside(root, staging);
                Directory.Delete(staging, true);
            }
        }
    }
}

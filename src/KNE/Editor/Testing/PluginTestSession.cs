// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace KNE;

internal static class PluginTestSession
{
    internal static async Task RunAsync(string source, string mode, CancellationToken token)
    {
        if (!EngineLaunch.PluginsEnabled) throw new InvalidOperationException("Перезапустите KNE с разрешёнными плагинами.");
        source = ApplicationPluginFiles.Validate(source);
        if (PluginSandbox.IsRestricted(mode) && Path.GetExtension(source).Equals(".cs", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Для тестирования C# нужен доверенный режим.");
        string temp = PathSafety.NormalizeDirectory(Path.GetTempPath());
        string root = PathSafety.ResolveRelative(temp, "kne-plugin-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string projectPath = await ProjectCreator.CreateProjectAsync("PluginTest", root, token).ConfigureAwait(false);
            await File.WriteAllTextAsync(PathSafety.ResolveRelative(projectPath, "game/scenes/main.krl"),
                "function main() d(nil, 'Плагин загружен') end", token).ConfigureAwait(false);
            var project = await ProjectLoader.LoadProjectAsync(projectPath, token).ConfigureAwait(false);
            project.ApplicationPlugins = [source];
            project.PluginSandboxMode = mode;
            await using var session = new SessionRequest(project, _ => { }, Preview: true,
                ExecutionLimit: TimeSpan.FromSeconds(15), ReportPluginFailuresToEditor: false).CreateWorker();
            await session.StartAsync(token).ConfigureAwait(false);
        }
        finally
        {
            string owned = PathSafety.EnsureInside(temp, root);
            if (Directory.Exists(owned)) Directory.Delete(owned, recursive: true);
        }
    }
}

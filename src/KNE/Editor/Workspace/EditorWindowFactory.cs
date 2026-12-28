// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal sealed class EditorWindowFactory
{
    internal Func<MainWindow, string, string?>? ScriptSource { get; init; }
    internal Func<MainWindow, string, string?>? ScriptTarget { get; init; }
    internal Action<System.Diagnostics.ProcessStartInfo> StartTestBuild { get; init; } = start =>
    {
        using var process = System.Diagnostics.Process.Start(start)
            ?? throw new InvalidOperationException("Не удалось запустить тестовый билд.");
    };
    internal UserSettingsStore Settings { get; init; } = new();
    internal EditorPreviewFactory Previews { get; init; } = new();
    internal Func<EditorComposition> CreateWorkspace { get; init; } = () => new();
    internal Func<ScriptEditor> CreateEditor { get; init; } = () => new();
    internal Func<string, MainWindow, UserSettings, PluginHost> Plugins { get; init; } =
        (directory, window, settings) => new(directory, true, window, settings.PluginSandboxMode, settings.DisabledApplicationPlugins);

    internal Action<System.Diagnostics.ProcessStartInfo>? OpenScript { get; init; }
    internal MainWindow Create() => new(null, null, null, OpenScript, this);
}

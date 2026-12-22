// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text;

namespace KNE;

// Snapshot the launch options at creation. Creating a session does not start
// the worker, inspect files or ask the player for permissions.
internal sealed record SessionRequest(ProjectInfo Project, Action<string> Output, bool Preview = false,
    Func<SystemCall, CancellationToken, Task<SystemReply>>? SystemHost = null, Func<double>? PlayClock = null,
    int? DialogueSpeed = null, string? Language = null, RuntimeStartupLog? Log = null, bool ErrorHandler = false,
    TimeSpan? ExecutionLimit = null, EditorPreviewSource? EditorSource = null, bool? PluginsEnabled = null,
    bool ReportPluginFailuresToEditor = true)
{
    internal ProcessGameSession CreateWorker() => ErrorHandler
        ? new ProcessGameSession(Project, Output, executionLimit: TimeSpan.FromSeconds(4), pluginsEnabled: false)
        : new ProcessGameSession(Project, Output, ExecutionLimit, Preview, EditorSource, PluginsEnabled)
        {
            SystemHost = SystemHost, PlayClock = PlayClock, InitialDialogueSpeed = DialogueSpeed,
            PresentationLanguage = Language, StartupLog = Log, ReportPluginFailuresToEditor = ReportPluginFailuresToEditor
        };
}

// The worker runs without WPF or the player DI container. One connection owns
// one executor, including during inspection and warm-up before the first turn.
internal static class WorkerComposition
{
    internal static async Task<int> RunAsync(string projectPath, string? scenePath = null, bool preview = false)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        var server = new WorkerServer(input, output,
            message => RuntimeProfile.Enabled ? RuntimeProfile.Measure("worker.serialize", message.Type, requestId: message.Id) : null,
            (message, payload) => RuntimeProfile.Enabled ? RuntimeProfile.MeasureMessage(message.Type, message.Id, payload) : null,
            request => RuntimeProfile.Enabled ? RuntimeProfile.Measure("worker.request", request.Command, requestId: request.Id) : null);
        try
        {
            if (await server.ReadRequestAsync().ConfigureAwait(false) is not { } first) return 0;
            StartupTrace? CreateTrace(bool enabled) => enabled ? new StartupTrace(server.RecordTiming) : null;
            ProjectInfo project;
            using (var read = CreateTrace(first.TraceStartup)?.Stage("Загрузка настроек и файлов проекта"))
                project = await ProjectLoader.LoadProjectAsync(projectPath, CancellationToken.None, read?.Children).ConfigureAwait(false);
            if (scenePath != null)
            {
                // The UI may preview a scene without changing the project's persisted entry point.
                _ = PathSafety.ResolveRelative(project.Path, scenePath);
                project.Configuration.EntryPoints ??= new EntryPoints();
                project.Configuration.EntryPoints.MainScene = scenePath;
            }
            await using var debug = WorkerDebugConnection.Connect(paused => server.Send(new(paused ? "debug_paused" : "debug_running")));
            await using var session = new LuaWorker(project, server, preview, debug, LuaRuntime.CreateWorkerPlugins);
            await server.RunAsync(first, session.ExecuteAsync, session.Failure, Environment.Exit).ConfigureAwait(false);
            return 0;
        }
        catch (Exception ex)
        {
            server.Send(new("fatal", Error: ex.Message));
            return 1;
        }
    }
}

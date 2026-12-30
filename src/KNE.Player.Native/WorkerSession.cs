// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.Text;
using System.Text.Json;
using KNE.Plugins.Sdk;
using Protocol = KNE.WorkerProtocol<KNE.SessionCheckpoint, KNE.Player.Native.PreviewDraft, KNE.RuntimeSnapshot, KNE.StorySnapshot, object>;

namespace KNE.Player.Native;

internal sealed class ScenarioFailure(string message) : Exception(message);

// Parent and child use separate processes of the same apphost. Only the
// parent owns a window. Standard streams are private redirected IPC pipes.
internal sealed class WorkerSession : IRuntimeSession
{
    private readonly Process child;
    private readonly Protocol.WorkerClient client;
    private readonly Task<string> errors;
    private long next;
    private readonly string revision;
    private readonly PreviewDraft? draft;
    internal string? Status { get; private set; }
    private bool disposed;
    private bool reportedFailure;
    internal Func<SystemCall, CancellationToken, Task<SystemReply>> SystemRequest { get; init; } =
        (_, _) => Task.FromResult(SystemReply.Failure("System services unavailable"));

    internal WorkerSession(GameProject project, string? consolePipe = null)
    {
        revision = project.RevisionId;
        draft = project.Draft;
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = AppContext.BaseDirectory
        };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(WorkerSession).Assembly.Location);
        if (consolePipe != null) info.Environment[RemoteDebugConnection.EnvironmentName] = consolePipe;
        info.ArgumentList.Add("--worker");
        info.ArgumentList.Add(project.Root);
        info.Environment.Remove("KNE_EDITOR_EXTENSIONS");
        child = Process.Start(info) ?? throw new IOException("Lua-worker was not started.");
        Exit = child.WaitForExitAsync();
        errors = child.StandardError.ReadToEndAsync();
        client = new(child.StandardOutput, child.StandardInput);
        Console.WriteLine($"worker-start {child.Id}");
    }

    public RuntimeSnapshot Snapshot { get; private set; } = null!;
    internal SessionCheckpoint? Previous { get; private set; }
    internal Task Exit { get; }
    internal string? Language { get; set; }
    internal RuntimeSnapshot Display { get; private set; } = null!;
    internal int? PlayerSpeed { get; set; }
    internal Task ChangeSpeedAsync(int speed, CancellationToken token) => Exchange("text_speed", speed, token);

    private sealed record Opening(string Revision, Dictionary<string,string> Grants);
    internal Task PrepareAsync(CancellationToken token, ExtensionCatalog? extensions=null) =>
        Exchange("prepare_opening", 0, token, extensions==null ? revision :
            JsonSerializer.Serialize(new Opening(revision,new(extensions.Ticket()))));

    public Task ExecuteAsync(SessionCommand command, CancellationToken token = default) => command switch
    {
        SessionCommand.Start => Exchange("start", 0, token),
        SessionCommand.Advance => Exchange("advance", 0, token),
        SessionCommand.Trigger input => Exchange("trigger", 0, token, StorySession.Encode(input)),
        SessionCommand.Choose choice => Exchange("choose", choice.Option, token),
        SessionCommand.Submit input => Exchange("input", 0, token, input.Text, cancel: input.Cancel),
        SessionCommand.Tick tick => Exchange("tick", 0, token, seconds: tick.Seconds),
        _ => throw new NotSupportedException()
    };

    private async Task<Protocol.WorkerMessage> Exchange(string command, int option, CancellationToken token, string? text = null, double seconds = 0, SessionCheckpoint? point = null, bool cancel = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var reply = await client.ExchangeAsync(new(++next, command, Option: option, Text: text, EditorSource: command == "prepare_opening" ? draft : null, Seconds: seconds, Checkpoint: point, Cancel: cancel, DialogueSpeed: PlayerSpeed, Language: command == "prepare_opening" ? Language : null),
            message =>
            {
                // A breakpoint can outlast the watchdog. User cancellation
                // remains connected while a debugger inspects the worker.
                if (message.Type == "debug_paused") limit.CancelAfter(Timeout.InfiniteTimeSpan);
                else if (message.Type == "debug_running") limit.CancelAfter(TimeSpan.FromSeconds(15));
                else Console.WriteLine(message.Text);
            }, async (call, ct) =>
            {
                // A user may leave the permission panel open longer than the
                // worker timeout. Closing the window must still cancel IPC.
                limit.CancelAfter(Timeout.InfiniteTimeSpan);
                try
                {
                    var request = SystemRequest(call, ct);
                    if (await Task.WhenAny(request, Exit).ConfigureAwait(false) == Exit)
                        throw new IOException("Lua-worker disconnected during a system request.");
                    return await request.ConfigureAwait(false);
                }
                finally { limit.CancelAfter(TimeSpan.FromSeconds(15)); }
            }, limit.Token).ConfigureAwait(false);
        if (reply.Type == "error" && command is not ("restore" or "checkpoint" or "prepare_opening"))
        {
            // The caller can display the failure now. The server still returns
            // a nonzero exit code on EOF for standalone protocol clients.
            reportedFailure = true;
            throw new ScenarioFailure(reply.Error ?? "Ошибка сценария");
        }
        Snapshot = reply.Snapshot ?? throw new InvalidDataException(reply.Error ?? "Missing Lua snapshot");
        Display = reply.Report is { } localized
            ? Snapshot with { Story = localized, DialogueJournal = reply.DialogueJournal ?? Snapshot.DialogueJournal }
            : Snapshot;
        Status = reply.Text;
        Previous = reply.Checkpoint;
        return reply;
    }

    public async Task<SessionCheckpoint> GetCheckpointAsync(CancellationToken token = default) =>
        (await Exchange("checkpoint", 0, token)).Checkpoint ?? throw new InvalidDataException("Пустое сохранение.");
    public Task RestoreAsync(SessionCheckpoint checkpoint, CancellationToken token = default) =>
        Exchange("restore", 0, token, point: checkpoint);

    internal void CompleteRequests() => child.StandardInput.Close();

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        using (child)
        {
            // EOF lets the VM release its coroutine on normal close. Never
            // leave a stuck worker behind if shutdown overlaps an IPC read.
            try { CompleteRequests(); } catch (IOException) { }
            try { await Exit.WaitAsync(TimeSpan.FromSeconds(4)); }
            catch (TimeoutException)
            {
                if (!child.HasExited) child.Kill();
                await Exit;
                throw;
            }
            Console.WriteLine($"worker-exit {child.Id} {child.ExitCode}");
            if (child.ExitCode != 0 && !reportedFailure) throw new IOException(await errors);
        }
    }

    internal static async Task RunWorker(string root)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        var server = new Protocol.WorkerServer(input, output);
        if (await server.ReadRequestAsync() is not { } first) return;
        var project = new GameProject(root, first.EditorSource);
        // Each process inventories the project independently. A rebuild
        // between the two reads must not mix a new script with stale assets.
        var catalog=project.Modules(ExtensionRole.Worker);
        var opening=catalog==null ? null : JsonSerializer.Deserialize<Opening>(first.Text??"")
            ?? throw new InvalidDataException("Нет допуска расширений.");
        if (first.Command!="prepare_opening" || (opening?.Revision ?? first.Text) != project.RevisionId)
            throw new InvalidDataException("Состав проекта изменился при запуске.");
        // Only the role-specific revision map travels through the private
        // parent pipe. No path, profile settings or stored consent is accepted.
        catalog?.Accept(opening!.Grants);
        await using var extensions=catalog==null ? null : await catalog.StartAsync();
        // EOF during a nested request means that the window closed. Lua may
        // catch that failure with pcall, so remember the channel loss outside
        // the VM and never start another operation on the closed connection.
        await using var debug = WorkerDebugConnection.Connect(paused =>
            server.Send(new(paused ? "debug_paused" : "debug_running")));
        bool abandoned = false;
        StorySession Create() => new(project, async call =>
        {
            if (abandoned) throw new OperationCanceledException();
            try { return await server.CallHostAsync(call, default); }
            catch (System.Threading.Channels.ChannelClosedException)
            {
                abandoned = true;
                throw;
            }
        }, debug?.Debugger, first.Language) { Extensions=extensions };
        var story = Create();
        RuntimeSnapshot? current = null;
        long expected = 0;
        Exception? failure = null;
        try
        {
            await server.RunAsync(first, request =>
            {
                if (failure != null || request.Id != ++expected) throw new InvalidDataException("Invalid Lua command sequence.");
                SessionCheckpoint? point = null;
                if (request.Command == "checkpoint") point = story.Capture();
                else if (request.Command == "restore" && current != null)
                {
                    // A failed replay must leave the current coroutine resumable.
                    var candidate = Create();
                    try { current = candidate.Restore(request.Checkpoint ?? throw new InvalidDataException()); }
                    catch (Exception ex)
                    {
                        candidate.Dispose();
                        return Task.FromResult(new Protocol.WorkerMessage("error", request.Id, Error: ex.Message));
                    }
                    story.Dispose();
                    story = candidate;
                }
                else
                {
                    // Return the previous rollback position with the new turn.
                    // A second round trip for every click would stall presentation.
                    if (project.Full && project.Depth > 0 && current?.Story.Kind is "dialogue" or "choice" &&
                        request.Command is "advance" or "choose" or "tick" or "trigger")
                        point = story.Capture() with { DialogueJournal = null };
                    current = story.Execute(request.Command, request.Option, request.Text, request.Seconds, request.Cancel, request.DialogueSpeed);
                }
                server.Send(new("log", Text: Program.CheckHost("worker")));
                return Task.FromResult(new Protocol.WorkerMessage("result", request.Id, Snapshot: current, Checkpoint: point,
                    Text: story.PreviewStatus, Report: story.Display, DialogueJournal: story.DisplayJournal()));
            }, (request, ex) =>
            {
                if (!abandoned) failure ??= ex;
                return new("error", request.Id, Error: ex.Message);
            }, status =>
            {
                // Parent EOF must release a breakpoint even if the IDE remains open.
                debug?.Debugger.Control("detach");
                if (status != 0) failure ??= new IOException("Invalid IPC stream");
            });
        }
        finally { story.Dispose(); }
        if (failure != null) throw failure;
        Program.CheckHost("worker");
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.Text;
using Protocol = KNE.WorkerProtocol<KNE.SessionCheckpoint, object, KNE.RuntimeSnapshot, object, object>;

namespace KNE.Player.Native;

// Parent and child use separate processes of the same apphost. Only the
// parent owns a window. Standard streams are private redirected IPC pipes.
internal sealed class WorkerSession : IRuntimeSession
{
    private readonly Process child;
    private readonly Protocol.WorkerClient client;
    private readonly Task<string> errors;
    private long next;
    private bool disposed;

    internal WorkerSession(GameProject project)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = AppContext.BaseDirectory
        };
        if (Path.GetFileNameWithoutExtension(info.FileName).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            info.ArgumentList.Add(typeof(WorkerSession).Assembly.Location);
        info.ArgumentList.Add("--worker");
        info.ArgumentList.Add(project.Root);
        child = Process.Start(info) ?? throw new IOException("Lua-worker was not started.");
        Exit = child.WaitForExitAsync();
        errors = child.StandardError.ReadToEndAsync();
        client = new(child.StandardOutput, child.StandardInput);
        Console.WriteLine($"worker-start {child.Id}");
    }

    public RuntimeSnapshot Snapshot { get; private set; } = null!;
    internal Task Exit { get; }

    internal Task PrepareAsync(CancellationToken token) => Exchange("prepare_opening", 0, token);

    public Task ExecuteAsync(SessionCommand command, CancellationToken token = default) => command switch
    {
        SessionCommand.Start => Exchange("start", 0, token),
        SessionCommand.Advance => Exchange("advance", 0, token),
        SessionCommand.Choose choice => Exchange("choose", choice.Option, token),
        _ => throw new NotSupportedException()
    };

    private async Task Exchange(string command, int option, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(TimeSpan.FromSeconds(15));
        var reply = await client.ExchangeAsync(new(++next, command, Option: option),
            message => Console.WriteLine(message.Text),
            (_, _) => Task.FromResult(SystemReply.Failure("No external services in A-min")), limit.Token)
            .ConfigureAwait(false);
        Snapshot = reply.Snapshot ?? throw new InvalidDataException(reply.Error ?? "Missing Lua snapshot");
    }

    public Task<SessionCheckpoint> GetCheckpointAsync(CancellationToken token = default) => throw new NotSupportedException();
    public Task RestoreAsync(SessionCheckpoint checkpoint, CancellationToken token = default) => throw new NotSupportedException();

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
            if (child.ExitCode != 0) throw new IOException(await errors);
        }
    }

    internal static async Task RunWorker(string root)
    {
        using var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false));
        var server = new Protocol.WorkerServer(input, output);
        using var story = new StorySession(new GameProject(root));
        long expected = 0;
        while (await server.ReadRequestAsync() is { } request)
        {
            if (request.Id != ++expected) throw new InvalidDataException("Invalid Lua command sequence.");
            try
            {
                var snapshot = story.Execute(request.Command, request.Option);
                server.Send(new("log", Text: Program.CheckHost("worker")));
                server.Send(new("result", request.Id, Snapshot: snapshot));
            }
            catch (Exception e)
            {
                server.Send(new("error", request.Id, Error: e.Message));
                throw;
            }
        }
        Program.CheckHost("worker");
    }
}

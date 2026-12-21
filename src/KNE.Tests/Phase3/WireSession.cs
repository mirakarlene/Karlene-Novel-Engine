// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xunit;

namespace KNE.Tests.Phase3;

// Observe actual lines before binding them to DTOs. Deserializing and reserializing alone
// would hide changes such as an omitted default field or a new unknown member.
internal sealed class WireSession : IAsyncDisposable
{
    private readonly Process worker;
    private readonly Task<string> errors;
    private long id;
    private readonly bool capture;
    internal Process Worker => worker;

    internal WireSession(ProjectInfo project, bool plugins, bool preview, bool capture = true)
    {
        this.capture = capture;
        var info = EngineLaunch.CreateStartInfo("--lua-worker", project.Path,
            Path.GetRelativePath(project.Path, project.MainScenePath));
        if (preview) info.ArgumentList.Add("--preview");
        info.Environment[EngineLaunch.PluginsEnvironment] = plugins ? "0" : "1";
        info.Environment.Remove(RemoteDebugConnection.EnvironmentName);
        info.RedirectStandardInput = info.RedirectStandardOutput = info.RedirectStandardError = true;
        info.StandardInputEncoding = info.StandardOutputEncoding = new UTF8Encoding(false);
        worker = Process.Start(info) ?? throw new IOException("Lua worker");
        errors = worker.StandardError.ReadToEndAsync();
    }

    internal sealed record Exchange(WorkerMessage Result, JsonArray Lines, long Sent, long Received, double Milliseconds);

    internal async Task<Exchange> Send(WorkerRequest request, GameSystemServices services)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var lines = new JsonArray();
        long sent = 0, received = 0;
        async Task Write(WorkerRequest value)
        {
            string json = JsonSerializer.Serialize(value);
            if (capture) lines.Add(JsonNode.Parse(json));
            sent += Encoding.UTF8.GetByteCount(json);
            await worker.StandardInput.WriteLineAsync(json.AsMemory(), limit.Token);
        }

        long start = Stopwatch.GetTimestamp();
        await Write(request with { Id = ++id });
        while (true)
        {
            var json = await worker.StandardOutput.ReadLineAsync(limit.Token)
                ?? throw new EndOfStreamException(await errors.WaitAsync(limit.Token));
            received += Encoding.UTF8.GetByteCount(json);
            if (capture) lines.Add(JsonNode.Parse(json));
            var response = JsonSerializer.Deserialize<WorkerMessage>(json)!;
            if (response.Type == "log") continue;
            Assert.Equal(id, response.Id);
            if (response.Type == "variables") continue;
            if (response.Type == "system")
            {
                // A restore must consume the recorded reply without repeating the disk write.
                Assert.Equal("input", request.Command);
                Assert.Equal("persistent_set", response.SystemCall!.Operation);
                var reply = await services.InvokeAsync(response.SystemCall, limit.Token);
                await Write(new(id, "system_result", SystemReply: reply));
                continue;
            }
            Assert.True(response.Type == "result", $"{request.Command}: {response.Error}");
            return new(response, lines, sent, received, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
        }
    }

    public async ValueTask DisposeAsync()
    {
        using (worker)
        {
            try
            {
                worker.StandardInput.Close();
                await worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
                Assert.True(worker.ExitCode == 0, await errors);
            }
            finally
            {
                if (!worker.HasExited)
                {
                    worker.Kill(entireProcessTree: true);
                    await worker.WaitForExitAsync();
                }
            }
        }
    }
}

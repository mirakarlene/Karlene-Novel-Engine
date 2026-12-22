// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase4;

// Only this Windows harness can start a child. The portable consumer cannot
// load the application, reach project files or launch a worker on its own.
internal static partial class PresentationTransport
{
    // Match the exact request before dispatching it. Replay and GPU recovery
    // have no protocol verb for restarting a game, writing state or reconnecting.
    private static async Task Expect(Process client, string expected, Task<string> errors, CancellationToken token)
    {
        string? command = await client.StandardOutput.ReadLineAsync(token);
        Assert.True(command == expected, command == null ? await errors.WaitAsync(token) : $"Expected {expected}, received {command}");
    }

    internal static async Task RunAsync(string dotnet, string directory, CancellationToken token)
    {
        using var copy = new CompatibilityProject("A");
        var project = await copy.LoadAsync();
        var info = new ProcessStartInfo(dotnet)
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "bin/Release/net11.0/Consumer.dll", "live" }
        };
        using var client = Process.Start(info)!;
        var errors = client.StandardError.ReadToEndAsync(token);
        Process? child = null;
        try
        {
            await using var workers = PlayerComposition.CreateSessions();
            await using var owner = workers.Create(new(project, _ => { }), token);
            var worker = Assert.IsType<ProcessGameSession>(owner.Session);
            var session = worker.AsRuntimeSession();
            // The protocol intentionally has no reconnect or retry. A second
            // Start (including on surface replacement) fails before dispatch.
            foreach (string expected in new[] { "start", "advance", "done" })
            {
                await Expect(client, expected, errors, token);
                if (expected == "done") break;
                await session.ExecuteAsync(expected == "start" ? new SessionCommand.Start() : new SessionCommand.Advance(), token);
                child ??= Process.GetProcessById(Assert.IsType<int>(worker.WorkerProcessId));
                Assert.Equal(child.Id, worker.WorkerProcessId);
                await client.StandardInput.WriteLineAsync(JsonSerializer.Serialize(session.Snapshot).AsMemory(), token);
            }
            client.StandardInput.Close();
            await client.WaitForExitAsync(token);
            Assert.True(client.ExitCode == 0, await errors);
            Assert.Null(await client.StandardOutput.ReadLineAsync(token));
        }
        finally
        {
            if (!client.HasExited) client.Kill(entireProcessTree: true);
            await client.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            if (child != null)
            {
                using (child) await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
    }
}

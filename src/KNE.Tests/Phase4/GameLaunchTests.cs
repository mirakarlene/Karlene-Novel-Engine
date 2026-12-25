// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase4;

public sealed class GameLaunchTests
{
    [ExportSmokeTheory]
    [InlineData("framework_dependent")]
    public async Task GameExecutable(string mode)
    {
        using var copy = new CompatibilityProject("E");
        // The shipping loader accepts source. Keep the binary shim inside this
        // disposable project and let the actual Game worker resolve its references.
        var payload = Convert.ToBase64String(ShellPluginTests.Binary("Game"));
        await File.WriteAllTextAsync(Path.Combine(copy.Root, "game/plugins/Contract.cs"), $$"""
            using KNE;
            public sealed class Contract : IKnePlugin
            {
                public void Execute(IPluginContext context)
                {
                    var assembly = System.Reflection.Assembly.Load(System.Convert.FromBase64String("{{payload}}"));
                    ((IKnePlugin)assembly.CreateInstance("LegacyShell")).Execute(context);
                }
            }
            """);
        await File.WriteAllTextAsync(Path.Combine(copy.Root, "game/scenes/main.krl"), """
            function phase_probe(parameters) return parameters == '{}' and 2 or 1 end
            function main() include_cs('game/plugins/Contract.cs') d(nil, state.contract) end
            """);
        var output = Directory.CreateTempSubdirectory("kne-shell-export-");
        try
        {
            var settings = new ProjectBuildSettings
            {
                GameId = "60393ca4bfb6472ca8514d839ef96922", ReleaseMode = mode,
                ReleasePath = output.FullName, SaveLocation = "local"
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var built = await new GameBuildExporter().BuildAsync(await copy.LoadAsync(), settings, output.FullName, token: timeout.Token);
            Assert.Empty(Directory.GetFiles(output.FullName, "KNE.Tests*", SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(output.FullName, "LaunchHook*", SearchOption.AllDirectories));
            await LaunchTests.RunRoles(built.Executable);
            await Phase8.ShellSelectionTests.VerifyExportSourcesAsync(built.Executable);
            await VerifyManagedEntryPoint(Path.GetDirectoryName(built.Executable)!, settings.GameId, timeout.Token);
        }
        finally { output.Delete(recursive: true); }
    }

    private static async Task VerifyManagedEntryPoint(string directory, string gameId, CancellationToken token)
    {
        // Force dotnet Game.dll to launch its worker through the muxer too.
        // The native host is named after the project, not the assembly.
        Assert.False(File.Exists(Path.Combine(directory, "Game.exe")));
        var start = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = directory, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { Path.Combine(directory, "Game.dll"), "--verify-player" }
        };
        // Verification owns this process even when a strict experiment is
        // requested by the caller. It must not probe a window or fail admission.
        start.Environment[ShellOptions.ShellVariable] = "lidara";
        start.Environment[ShellOptions.ApiVariable] = "vulkan";
        start.Environment.Remove(RemoteDebugConnection.EnvironmentName);
        using var child = Process.Start(start)!;
        var stdout = child.StandardOutput.ReadToEndAsync(token);
        var stderr = child.StandardError.ReadToEndAsync(token);
        try
        {
            await child.WaitForExitAsync(token);
            Assert.True(child.ExitCode == 0, await stderr);
            using var json = JsonDocument.Parse(await stdout);
            Assert.Equal("kne-game:" + gameId, json.RootElement.GetProperty("SaveIdentity").GetString());
            Assert.Equal("LuaRuntime:2", json.RootElement.GetProperty("Story").GetProperty("Text").GetString());
        }
        finally
        {
            if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
        }
    }
}

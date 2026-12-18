// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Xunit;

namespace KNE.Tests.Compatibility;

public sealed class ExportTests
{
    [ExportSmokeTheory]
    [InlineData("framework_dependent")]
    public async Task E_StandaloneLoadsSourcePlugin(string mode)
    {
        using var copy = new CompatibilityProject("E");
        var output = Directory.CreateTempSubdirectory("kne-compat-export-");
        try
        {
            var settings = new ProjectBuildSettings
            {
                GameId = "8acdb2197ebd4056b7dff9d55faec041", ReleaseMode = mode,
                ReleasePath = output.FullName, SaveLocation = "local"
            };
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var built = await new GameBuildExporter().BuildAsync(await copy.LoadAsync(), settings, output.FullName, token: timeout.Token);
            var info = new ProcessStartInfo(built.Executable)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(built.Executable)!,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            info.ArgumentList.Add("--verify-player");
            info.Environment.Remove(RemoteDebugConnection.EnvironmentName);
            using var process = Process.Start(info)!;
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                throw;
            }
            Assert.True(process.ExitCode == 0, await stderr);
            using var result = JsonDocument.Parse(await stdout);
            Assert.Equal("player-v1", result.RootElement.GetProperty("Story").GetProperty("Text").GetString());
            Assert.Equal("kne-game:" + settings.GameId, result.RootElement.GetProperty("SaveIdentity").GetString());
            Assert.Equal(Path.Combine(info.WorkingDirectory, "saves"), result.RootElement.GetProperty("Saves").GetString());
        }
        finally { output.Delete(recursive: true); }
    }
}

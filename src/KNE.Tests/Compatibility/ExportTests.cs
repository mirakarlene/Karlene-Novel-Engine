// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Xunit;

namespace KNE.Tests.Compatibility;

public sealed class ExportTests
{
    [ExportSmokeTheory]
    [InlineData("framework_dependent", false)]
    [InlineData("framework_dependent", true)]
    public async Task E_StandaloneLoadsSourcePlugin(string mode, bool legacySession)
    {
        using var copy = new CompatibilityProject("E");
        if (legacySession)
        {
            // Game plugins enter via include_cs. Keep that route, but have the
            // test shim invoke the unchanged pre-migration binary in the actual
            // exported worker, not a load context in the test process.
            var bytes = Convert.FromBase64String(PluginTests.ReadContract("SessionContract", "LegacyGame.dll.b64"));
            await File.WriteAllTextAsync(Path.Combine(copy.Root, "game/plugins/Contract.cs"), $$"""
                using KNE;
                public sealed class Contract : IKnePlugin
                {
                    public void Execute(IPluginContext context)
                    {
                        var assembly = System.Reflection.Assembly.Load(System.Convert.FromBase64String("{{Convert.ToBase64String(bytes)}}"));
                        ((IKnePlugin)assembly.CreateInstance("LegacySession")).Execute(context);
                    }
                }
                """);
            await File.WriteAllTextAsync(Path.Combine(copy.Root, "game/scenes/main.krl"),
                "function main() include_cs('game/plugins/Contract.cs') d(nil, state.session) end");
        }
        var output = Directory.CreateTempSubdirectory("kne-compat-export-");
        try
        {
            var settings = new ProjectBuildSettings
            {
                GameId = "8acdb2197ebd4056b7dff9d55faec041", ReleaseMode = mode,
                ReleasePath = output.FullName, SaveLocation = "local", Version = "37.42.9"
            };
            // project.json overrides the build profile, so set the canonical
            // version in the isolated copy of E before invoking the exporter.
            var metadata = ProjectBuildMetadata.Read(copy.Root);
            await File.WriteAllBytesAsync(metadata.Path, metadata.Updated(settings, null));
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var built = await new GameBuildExporter().BuildAsync(await copy.LoadAsync(), settings, output.FullName, token: timeout.Token);
            // The same admission code must compile in the standalone player
            // without shipping SDK tests or the optional UI provider.
            string game = Path.GetDirectoryName(built.Executable)!;
            Assert.Empty(Directory.GetFiles(game, "*AvalonEdit*.dll", SearchOption.AllDirectories));
            Assert.DoesNotContain("AvalonEdit", File.ReadAllText(Path.Combine(game, "Game.deps.json")), StringComparison.OrdinalIgnoreCase);
            Assert.True(File.Exists(Path.Combine(game, "KNE.Plugins.Sdk.dll")));
            Assert.False(File.Exists(Path.Combine(game, "KNE.Plugins.Sdk.Lidara.dll")));
            Assert.False(File.Exists(Path.Combine(game, "KNE.Plugins.Sample.dll")));
            var loader = new AssemblyLoadContext("verify-sdk-version", isCollectible: true);
            try
            {
                using var input = File.OpenRead(Path.Combine(game, "Game.dll"));
                var assembly = loader.LoadFromStream(input);
                Assert.Equal(new Version(37, 42, 9, 0), assembly.GetName().Version);
                // Call the KNE_PLAYER implementation rather than reading the
                // equivalent property on the test process's editor assembly.
                var property = assembly.GetType(typeof(ExtensionAdmission).FullName!, true)!
                    .GetProperty(nameof(ExtensionAdmission.EngineVersion), BindingFlags.Static | BindingFlags.NonPublic);
                Assert.Equal(typeof(PluginHost).Assembly.GetName().Version, property!.GetValue(null));
            }
            finally { loader.Unload(); }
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
            Assert.Equal(legacySession ? "choose:2:answer:5" : "player-v1", result.RootElement.GetProperty("Story").GetProperty("Text").GetString());
            Assert.Equal("kne-game:" + settings.GameId, result.RootElement.GetProperty("SaveIdentity").GetString());
            Assert.Equal(Path.Combine(info.WorkingDirectory, "saves"), result.RootElement.GetProperty("Saves").GetString());
        }
        finally { output.Delete(recursive: true); }
    }
}

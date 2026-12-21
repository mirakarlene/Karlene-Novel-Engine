// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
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
        }
        finally { output.Delete(recursive: true); }
    }
}

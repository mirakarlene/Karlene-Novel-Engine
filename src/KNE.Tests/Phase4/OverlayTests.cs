// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.Compatibility.PlayerTests;
using static KNE.Tests.PluginSdkPresentationTests;

namespace KNE.Tests.Phase4;

public sealed class OverlayTests
{
    [Fact]
    public Task E_ScreenOrder() => CheckOrder(false);

    [Fact]
    public Task E_ScreenOrderThroughAdapter() => CheckOrder(true);

    private static Task CheckOrder(bool throughAdapter) => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("E");
        var project = await copy.LoadAsync();
        var trace = new ShellTrace("overlay");
        var window = CreateWindow(project);
        await using var session = new ScreenSession(project.Engine.RuntimeDefaults(project.Title));
        await PresentationTests.Session(window).DisposeAsync();
        SetField(window, "runtime", session);
        var timings = new List<StartupTiming>();
        int factories = 0;
        var samples = new List<string> { "stage\tmicroseconds\tallocated" };
        try
        {
            Invoke(window, "InitializePlayerPlugins", new StartupTrace(timings.Add));
            foreach (var t in timings.OrderBy(t => t.Start))
                samples.Add(FormattableString.Invariant($"{t.Name}\t{Stopwatch.GetElapsedTime(t.Start, t.End).TotalMicroseconds:F3}\t"));
            var api = Field<PluginHost>(window, "playerPlugins").Api;
            api.RegisterScreen(new("live", _ => { factories++; return new Live(); }));
            var overlay = Field<Grid>(window, "pluginOverlay");
            var render = typeof(GameWindow).GetMethod(throughAdapter ? "RenderOutput" : "RenderPluginScreens",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.CreateDelegate<Action>(window);
            Show(1, ["screen", "unknown", "live"], "activate");
            var first = overlay.Children.OfType<Live>().Single();
            Show(2, ["screen", "live"], "update");
            Assert.Same(first, overlay.Children.OfType<Live>().Single());
            Show(2, ["screen", "live"], "repeat");
            Show(3, ["unknown"], "missing");
            Assert.Empty(overlay.Children);
            Show(4, ["live", "screen"], "recreate");
            Assert.NotSame(first, overlay.Children.OfType<Live>().Single());
            Show(5, [], "clear");
            Assert.Equal(2, factories);
            Assert.Null(window.PresentationMismatch);
            trace.Verify();

            void Show(int hp, string[] ids, string action)
            {
                session.SetState(hp, ids);
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                render();
                double us = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
                long allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
                samples.Add(FormattableString.Invariant($"{action}\t{us:F3}\t{allocated}"));
                trace.Record(action, new { session.PluginScreens, factories,
                    Visibility = overlay.Visibility.ToString(),
                    Views = overlay.Children.Cast<TextBlock>().Select(v => new { v.Text, Updates = (v as Live)?.Updates }) }, hp);
            }
        }
        finally
        {
            long start = Stopwatch.GetTimestamp();
            Invoke(window, "DisposePlayerPlugins");
            samples.Add(FormattableString.Invariant($"dispose\t{Stopwatch.GetElapsedTime(start).TotalMicroseconds:F3}\t"));
            await window.CloseForProjectDeletionAsync();
        }
        if (!throughAdapter && Environment.GetEnvironmentVariable("KNE_PHASE4_TIMINGS") is { Length: > 0 } path)
        {
            using var stream = new StreamWriter(new FileStream(Path.Combine(path, "overlay.tsv"), FileMode.CreateNew));
            foreach (var row in samples) stream.WriteLine(row);
        }
    });

    private sealed class Live : TextBlock, IPluginScreenView
    {
        public int Updates { get; private set; }
        public void UpdateState(JsonElement variables)
        {
            Dispatcher.VerifyAccess();
            Updates++;
            Text = variables.GetProperty("Globals").GetProperty("state").GetProperty("hp").GetRawText();
        }
    }
}

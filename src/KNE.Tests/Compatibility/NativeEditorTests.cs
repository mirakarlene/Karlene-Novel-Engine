// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using Xunit;

namespace KNE.Tests.Compatibility;

public sealed class NativeEditorTests
{
    private sealed class DesktopTheoryAttribute : TheoryAttribute
    {
        public DesktopTheoryAttribute()
        {
            if (Environment.GetEnvironmentVariable("KNE_NATIVE_DESKTOP") != "1")
                Skip = "Run on an isolated Windows desktop with KNE_NATIVE_DESKTOP=1.";
        }
    }

    [DesktopTheory]
    [InlineData("Vulkan")]
    [InlineData("OpenGL")]
    public async Task EditorOwnsThreeProcessesAndCanCancelOnlyOne(string backend)
    {
        using var copy = new CompatibilityProject("C");
        var api = Enum.Parse<PlayerApi>(backend);
        var project = await copy.LoadAsync();
        string file = project.MainScenePath;
        string original = await File.ReadAllTextAsync(file);
        EditorSelection selection = new(file, original.Replace("Инверсия", "Черновик"), 7, null, false, "main");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
        var game = await ProjectPlaytest.OpenNativeAsync(copy.Root, api, null, timeout.Token);
        var frame = new NativePreview(copy.Root, selection, false, api);
        var scene = new NativePreview(copy.Root, selection, true, api);
        int frames = 0, scenes = 0;
        frame.Closed += () => frames++;
        scene.Closed += () => scenes++;
        try
        {
            await Task.WhenAll(frame.OpenAsync(), scene.OpenAsync()).WaitAsync(timeout.Token);
            await frame.CloseAsync().WaitAsync(timeout.Token);
            Assert.Equal(1, frames);
            Assert.Equal(0, scenes);
            Assert.False(game.HasExited);
            await scene.CloseAsync().WaitAsync(timeout.Token);
            Assert.Equal(1, scenes);
            Assert.Equal(original, await File.ReadAllTextAsync(file));
        }
        finally
        {
            await Task.WhenAll(frame.CloseAsync(), scene.CloseAsync(), game.CloseAsync(timeout.Token));
            game.Dispose();
        }
    }

    [Fact]
    public async Task UnsupportedDraftCannotRunAsEditorLua()
    {
        using var copy = new CompatibilityProject("C");
        var project = await copy.LoadAsync();
        var draft = new EditorSelection(project.MainScenePath, "function main() local x = 1 end", 1, null, false, "main");
        var frame = new NativePreview(copy.Root, draft, false, PlayerApi.Auto);
        int closed = 0;
        frame.Closed += () => closed++;
        var denial = await Assert.ThrowsAsync<InvalidDataException>(() => frame.OpenAsync());
        Assert.Contains("вне поддерживаемого набора", denial.Message);
        await frame.CloseAsync();
        Assert.Equal(1, closed);
        Assert.False(Directory.Exists(Path.Combine(copy.Root, "saves")));
    }
}

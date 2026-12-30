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

    [Theory]
    // SDK v2 supports extensions. This manifest is rejected for its location.
    [InlineData("game/plugins/custom.kneplugin.json", "{}", "поместите манифест SDK v2 непосредственно в plugins")]
    [InlineData("plugins/sub/custom.kneplugin.json", "{}", "поместите манифест SDK v2 непосредственно в plugins")]
    [InlineData("game/scripts/extra.lua", "return 42", "произвольный Lua")]
    [InlineData("engine/game.json", "{\"main_menu\":false}", "главное меню")]
    [InlineData("game/scenes/chapter.knegraph", "{\"Version\":1,\"FunctionName\":\"chapter\",\"Nodes\":[{\"Id\":\"start\",\"Kind\":\"Start\",\"Next\":\"clear\"},{\"Id\":\"clear\",\"Kind\":\"ClearText\",\"Next\":\"end\"},{\"Id\":\"end\",\"Kind\":\"End\"}]}", "блок «clear»")]
    public async Task EditorRejectionIdentifiesTheUnsupportedFeature(string file, string source, string reason)
    {
        using var copy = new CompatibilityProject("C");
        var target = Path.Combine(copy.Root, file);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        await File.WriteAllTextAsync(target, source);
        var denial = await Assert.ThrowsAsync<InvalidDataException>(() =>
            ProjectPlaytest.OpenNativeAsync(copy.Root, PlayerApi.Auto, null, default));
        Assert.Contains(file, denial.Message);
        Assert.Contains(reason, denial.Message);
        Assert.Contains("WPF", denial.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Оболочка сборки", denial.Message);
        Assert.False(Directory.Exists(Path.Combine(copy.Root, "saves")));
    }

    [Fact]
    public async Task BrokenConfigurationDoesNotSuggestSwitchingShells()
    {
        using var copy = new CompatibilityProject("C");
        File.Delete(Path.Combine(copy.Root, "engine/window.json"));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            ProjectPlaytest.OpenNativeAsync(copy.Root, PlayerApi.Auto, null, default));
        Assert.Contains("engine/window.json", error.Message);
        Assert.DoesNotContain("WPF", error.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task UnsupportedDraftCannotRunAsEditorLua(bool scene)
    {
        using var copy = new CompatibilityProject("C");
        var project = await copy.LoadAsync();
        var original = await File.ReadAllTextAsync(project.MainScenePath);
        var draft = new EditorSelection(project.MainScenePath, "function main()\n local x = 1\nend", 1, null, false, "main");
        var frame = new NativePreview(copy.Root, draft, scene, PlayerApi.Auto);
        int closed = 0;
        frame.Closed += () => closed++;
        var denial = await Assert.ThrowsAsync<InvalidDataException>(() => frame.OpenAsync());
        Assert.Contains("game/scenes/main.krl:2", denial.Message);
        Assert.Contains("WPF", denial.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Оболочка сборки", denial.Message);
        Assert.Equal(original, await File.ReadAllTextAsync(project.MainScenePath));
        await frame.CloseAsync();
        Assert.Equal(1, closed);
        Assert.False(Directory.Exists(Path.Combine(copy.Root, "saves")));
    }
}

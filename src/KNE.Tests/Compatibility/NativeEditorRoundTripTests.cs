// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows.Controls;
using Xunit;
using static KNE.Tests.WorkspaceTabsTests;

namespace KNE.Tests.Compatibility;

public sealed class NativeEditorRoundTripTests
{
    // Tests without a desktop exercise the same reader on the original fixtures.
    // Acceptance passes the actual output of the SDL editor, for both window sizes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task OpenSavedDocumentsInControlEditor(bool small) => Sta(async () =>
    {
        string? run = Environment.GetEnvironmentVariable("KNE_EDITOR_ACCEPTANCE");
        await CheckProject(run == null ? null : Path.Combine(run, $"Проект-{small}"), false);
        // Only the extended probe has a device failure and a changed layout.
        // Reopen that exact project once, alongside the normal-size control.
        if (!small && Environment.GetEnvironmentVariable("KNE_EDITOR_RECOVERY") is {} recovery)
            await CheckProject(recovery, true);
    });

    private static async Task CheckProject(string? folder, bool recovered)
    {
        using var copy = new CompatibilityProject("C");
        using var graph = new CompatibilityProject("B");
        const string scene = "game/scenes/main.krl";
        const string chapter = "game/scenes/chapter.knegraph";
        if (folder == null)
            File.Copy(Path.Combine(graph.Root, chapter), Path.Combine(copy.Root, chapter));
        else
        {
            string[] extras = recovered ? ["engine/screens.json", "game/copy.png"] : ["engine/build.json"];
            foreach (string file in new[] { "project.json", scene, chapter }.Concat(extras))
                File.Copy(Path.Combine(folder, file), Path.Combine(copy.Root, file), true);
        }

        string[] paths = recovered ? [scene, chapter, "engine/screens.json", "game/copy.png"] : [scene, chapter];
        var files = paths.Select(file => Path.Combine(copy.Root, file)).ToArray();
        var original = files.Select(File.ReadAllBytes).ToArray();
        var window = new MainWindow();
        try
        {
            await Invoke(window, "OpenProjectAsync", copy.Root, false);
            var tabs = Find<TabControl>(window, "DocumentTabs");
            foreach (string file in files.Take(2))
                await Invoke(window, "OpenScriptAsync", file);
            var documents = tabs.Items.Cast<TabItem>().Select(tab => tab.Tag).OfType<ScriptEditor>()
                .Select(editor => editor.Document!).ToArray();
            Assert.Equal(2, documents.Length);
            Assert.All(documents, document => Assert.False(document.IsDirty));
            Assert.Contains(folder == null ? "Инверсия" : recovered ? "После сбоя" : "Черновик текста", documents[0].Code);
            if (recovered)
            {
                Assert.Contains("game/copy.png", documents[0].Code);
                var appearance = await AppearanceDocument.OpenAsync(await copy.LoadAsync());
                Assert.Contains(appearance.Layout.Screens.SelectMany(s => s.Elements),
                    element => element.Text == "Новый элемент R08" && element.X == 350 && element.Y == 245);
            }
            var line = documents[1].Graph!.Nodes.Single(node => node.Id == "line");
            Assert.Equal(folder == null ? "Граф" : recovered ? "После сбоя" : "Черновик графа", line.Text);
            Assert.Equal("end", line.Next);
        }
        finally { window.Close(); }
        for (int i = 0; i < files.Length; i++)
            Assert.Equal(original[i], File.ReadAllBytes(files[i]));
    }
}

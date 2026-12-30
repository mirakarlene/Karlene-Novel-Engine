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
        using var copy = new CompatibilityProject("C");
        using var graph = new CompatibilityProject("B");
        const string scene = "game/scenes/main.krl";
        const string chapter = "game/scenes/chapter.knegraph";
        string? run = Environment.GetEnvironmentVariable("KNE_EDITOR_ACCEPTANCE");
        if (run == null)
            File.Copy(Path.Combine(graph.Root, chapter), Path.Combine(copy.Root, chapter));
        else
            foreach (string file in new[] { "project.json", "engine/build.json", scene, chapter })
                File.Copy(Path.Combine(run, $"Проект-{small}", file), Path.Combine(copy.Root, file), true);

        var files = new[] { scene, chapter }.Select(file => Path.Combine(copy.Root, file)).ToArray();
        var original = files.Select(File.ReadAllBytes).ToArray();
        var window = new MainWindow();
        try
        {
            await Invoke(window, "OpenProjectAsync", copy.Root, false);
            var tabs = Find<TabControl>(window, "DocumentTabs");
            foreach (string file in files)
                await Invoke(window, "OpenScriptAsync", file);
            var documents = tabs.Items.Cast<TabItem>().Select(tab => tab.Tag).OfType<ScriptEditor>()
                .Select(editor => editor.Document!).ToArray();
            Assert.Equal(2, documents.Length);
            Assert.All(documents, document => Assert.False(document.IsDirty));
            Assert.Contains(run == null ? "Инверсия" : "Черновик текста", documents[0].Code);
            var line = documents[1].Graph!.Nodes.Single(node => node.Id == "line");
            Assert.Equal(run == null ? "Граф" : "Черновик графа", line.Text);
            Assert.Equal("end", line.Next);
        }
        finally { window.Close(); }
        for (int i = 0; i < files.Length; i++)
            Assert.Equal(original[i], File.ReadAllBytes(files[i]));
    });
}

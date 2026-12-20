// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Xunit;
using static KNE.Tests.WorkspaceTabsTests;

namespace KNE.Tests.Compatibility;

public sealed class EditorTests
{
    [Fact]
    public Task D_LargeGraphUndoAndBothPreviewsMatchPlayer() => Sta(async () =>
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        Assert.Empty(await ProjectCompatibility.InspectAsync(project));
        var original = File.ReadAllBytes(project.MainScenePath);
        var window = new MainWindow();
        try
        {
            await Invoke(window, "OpenProjectAsync", copy.Root, false);
            await Invoke(window, "OpenScriptAsync", project.MainScenePath);
            var tabs = Find<TabControl>(window, "DocumentTabs");
            var editor = (ScriptEditor)Assert.Single(tabs.Items.Cast<TabItem>()).Tag;
            editor.ConfirmSave = _ => MessageBoxResult.No;
            Assert.Equal(203, editor.Document!.Graph!.Nodes.Count);
            editor.SelectGraphBlocks(["answer"]);
            var row = Find<StackPanel>(editor, "ChoiceRows").Children[0];
            var input = Children(row).OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == "Вариант 1");
            input.Text = "Черновик";
            CheckAnswer(editor, "Черновик");
            Find<Button>(editor, "UndoButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CheckAnswer(editor, "Начало");
            Assert.False(editor.Document.IsDirty);
            Find<Button>(editor, "RedoButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CheckAnswer(editor, "Черновик");
            Assert.True(editor.Document.IsDirty);
            Find<Button>(editor, "UndoButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            CheckAnswer(editor, "Начало");
            Assert.False(editor.Document.IsDirty);

            editor.SelectGraphBlocks(["line101"]);
            var target = await editor.CapturePreviewAsync(false, CancellationToken.None);
            var scene = await editor.CapturePreviewAsync(true, CancellationToken.None);
            Assert.Equal("line101", target!.NodeId);
            await using var player = new ProcessGameSession(project, _ => { });
            await using var preview = new EditorPreview(project, _ => { });
            await using var test = new SceneTestSession(project, scene!);
            await player.StartAsync();
            await Responsive(preview.SeekAsync(target));
            await Responsive(test.RestartAsync());
            Assert.Equal(new[] { "Начало", "Середина" }, player.Story.Options);
            Assert.Equal(player.Story.Options.ToArray(), preview.Story.Options.ToArray());
            Assert.Equal(player.Story.Options.ToArray(), test.Story.Options.ToArray());
            await player.ChooseAsync(2);
            await preview.ChooseAsync(2);
            await test.ChooseAsync(2);
            Assert.True(preview.Reached);
            Assert.Equal("Строка 101", player.Story.Text);
            Assert.Equal(player.Story.Text, preview.Story.Text);
            Assert.Equal(player.Story.Text, test.Story.Text);
            Assert.True(test.CanGoBack);
            await test.BackAsync();
            Assert.Equal("choice", test.Story.Kind);
            await Invoke(window, "CloseEditorTabAsync", editor);
            Assert.Empty(tabs.Items);
            Assert.Equal(original, File.ReadAllBytes(project.MainScenePath));
        }
        finally { window.Close(); }
    });

    private static async Task Responsive(Task launch)
    {
        // A dispatcher callback must run while the worker is starting. A synchronous wait
        // or dispatching the entire launch before processing input breaks this contract.
        await Dispatcher.Yield(DispatcherPriority.Input);
        Assert.False(launch.IsCompletedSuccessfully);
        await launch.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static void CheckAnswer(ScriptEditor editor, string text)
    {
        var node = editor.Document!.Graph!.Nodes.Single(item => item.Id == "answer");
        Assert.Equal(text, node.Options[0].Text);
        Assert.Equal("line1", node.Options[0].Target);
        Assert.Equal("line101", node.Options[1].Target);
        var ports = Children(Find<Canvas>(editor, "GraphCanvas")).OfType<GraphPort>();
        Assert.Equal(text, ports.Single(port => port.NodeId == node.Id && port.OutputIndex == 0).Content);
    }

    private static IEnumerable<DependencyObject> Children(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var next in Children(child)) yield return next;
        }
    }

    [Fact]
    public Task Phase2_EmptyAnswerKeepsItsBranchFromDraftToSavedDiagnosticAndPlayer() => Sta(async () =>
    {
        using var copy = new CompatibilityProject("D");
        var project = await copy.LoadAsync();
        var original = File.ReadAllBytes(project.MainScenePath);
        var window = new MainWindow();
        try
        {
            await Invoke(window, "OpenProjectAsync", copy.Root, false);
            await Invoke(window, "OpenScriptAsync", project.MainScenePath);
            var editor = (ScriptEditor)Assert.Single(Find<TabControl>(window, "DocumentTabs").Items.Cast<TabItem>()).Tag;
            editor.SelectGraphBlocks(["answer"]);
            var row = Find<StackPanel>(editor, "ChoiceRows").Children[0];
            var input = Children(row).OfType<TextBox>().Single(box => AutomationProperties.GetName(box) == "Вариант 1");
            CheckAnswer(editor, "Начало");
            input.Text = "";
            CheckAnswer(editor, "");
            Assert.True(editor.ConnectGraphPorts("answer", 0, "answer", 1));
            CheckMoved(editor.Document!.Graph!);
            var ports = Children(Find<Canvas>(editor, "GraphCanvas")).OfType<GraphPort>();
            Assert.Equal("", ports.Single(p => p.NodeId == "answer" && p.OutputIndex == 1).Content);

            // The preview owns the draft, whereas analysis must still see both
            // original labels on disk until the user actually saves the graph.
            editor.SelectGraphBlocks(["line1"]);
            var target = await editor.CapturePreviewAsync(false, default);
            Assert.Equal("line1", target!.NodeId);
            await using (var preview = new EditorPreview(project, _ => { }))
            {
                await preview.SeekAsync(target);
                Assert.Equal(new[] { "Середина", "" }, preview.Story.Options);
                await preview.ChooseAsync(2);
                Assert.True(preview.Reached);
                Assert.Equal("Строка 1", preview.Story.Text);
            }
            Assert.DoesNotContain((await ProjectAnalyzer.AnalyzeAsync(copy.Root)).Findings, f => f.Code == "KNE309");
            Assert.Equal(original, File.ReadAllBytes(project.MainScenePath));

            await editor.SaveAsync();
            var saved = VisualScript.Parse(File.ReadAllText(project.MainScenePath));
            CheckMoved(saved);
            var issue = Assert.Single((await ProjectAnalyzer.AnalyzeAsync(copy.Root)).Findings, f => f.Code == "KNE309");
            Assert.Equal((ProjectDiagnosticSeverity.Information, "game/scenes/main.knegraph", "answer"),
                (issue.Severity, issue.File, issue.BlockId));
            Assert.Equal("Оставлен пустой вариант ответа", issue.Message);
            var reloaded = await copy.LoadAsync();
            var frame = FrameCatalog.Load(reloaded).Entries.Single(e => e.File == issue.File && e.NodeId == issue.BlockId);
            Assert.Equal(frame.Identity, issue.Frame);
            Assert.Contains("kne_runtime_node(\"answer\")", saved.Compile().ReplaceLineEndings("\n").Split('\n')[frame.Line - 1]);

            await using var player = new ProcessGameSession(reloaded, _ => { });
            await player.StartAsync();
            Assert.Equal(issue.Frame, player.Story.Identity);
            Assert.Equal(new[] { "Середина", "" }, player.Story.Options);
            await player.ChooseAsync(2);
            Assert.Equal("line1", player.Story.Identity!.BlockId);
            Assert.Equal("Строка 1", player.Story.Text);
        }
        finally { window.Close(); }

        static void CheckMoved(VisualScript graph)
        {
            var outputs = graph.Nodes.Single(n => n.Id == "answer").Outputs().ToArray();
            Assert.Equal(2, outputs.Length);
            Assert.Equal(("Середина", "line101"), outputs[0]);
            Assert.Equal(("", "line1"), outputs[1]);
        }
    });
}

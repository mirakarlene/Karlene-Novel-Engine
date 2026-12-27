// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Xunit;
using static KNE.Tests.WorkspaceTabsTests;

namespace KNE.Tests.Phase9;

public sealed class DocumentRevisionTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task SavingNeverAcknowledgesALaterDraft(bool visual) => Sta(async () =>
    {
        using var fixture = new TempProject();
        string root = fixture.ProjectPath;
        var doc = visual
            ? await ScriptDocument.CreateVisualAsync(root, Path.Combine(root, "first.knegraph"))
            : await ScriptDocument.OpenAsync(root, fixture.Write("first.lua", "-- Original"));
        void Edit(string text)
        {
            if (doc.Graph is { } graph) graph.Nodes.Single(n => n.Kind == ScriptNodeKind.Dialogue).Text = text;
            else doc.Code = text;
        }
        Edit("Первая");
        string first = doc.Graph?.Serialize() ?? doc.Code;
        // Hold the dispatcher until both attempts have captured their input.
        var save = doc.SaveAsync();
        Assert.False(save.IsCompleted);
        Edit("Вторая");
        var concurrent = doc.SaveAsync();
        await save;
        await Assert.ThrowsAsync<InvalidOperationException>(() => concurrent);
        Assert.Equal(1, doc.SavedRevision);
        Assert.Equal(first, File.ReadAllText(doc.FilePath));
        Assert.True(doc.IsDirty);
        await doc.SaveAsync();
        Assert.Equal(2, doc.SavedRevision);
        Assert.False(doc.IsDirty);
        Assert.Equal(doc.Graph?.Serialize() ?? doc.Code, File.ReadAllText(doc.FilePath));
    });

    [Fact]
    public async Task Utf8LimitIsInclusiveAndFailurePreservesTheLastRevision()
    {
        using var fixture = new TempProject();
        string path = fixture.Write("limit.lua", "--");
        var document = await ScriptDocument.OpenAsync(fixture.ProjectPath, path);
        document.Code = new string('я', 4 * 1024 * 1024);
        await document.SaveAsync();
        Assert.Equal(8 * 1024 * 1024, new FileInfo(path).Length);
        document.Code += "a";
        await Assert.ThrowsAsync<InvalidDataException>(() => document.SaveAsync());
        Assert.True(document.IsDirty);
        Assert.Equal(1, document.SavedRevision);
        Assert.Equal(document.Code[..^1], File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(fixture.ProjectPath, "*.tmp"));
    }

    [Fact]
    public async Task ByteConflictAndDeniedReplacementAllowRetry()
    {
        using var fixture = new TempProject();
        var path = fixture.Write("story.lua", "-- исходный");
        var document = await ScriptDocument.OpenAsync(fixture.ProjectPath, path);
        var original = File.ReadAllBytes(path);
        File.WriteAllText(path, document.Code, Encoding.Unicode);
        var external = File.ReadAllBytes(path);
        document.Code = "-- изменённый";
        await Assert.ThrowsAsync<IOException>(() => document.SaveAsync());
        Assert.Equal(external, File.ReadAllBytes(path));

        File.WriteAllBytes(path, original);
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Assert.ThrowsAnyAsync<IOException>(() => document.SaveAsync());
        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(0, document.SavedRevision);
        Assert.True(document.IsDirty);
        Assert.Empty(Directory.GetFiles(fixture.ProjectPath, "*.tmp"));
        await document.SaveAsync();
        Assert.False(document.IsDirty);
    }

    [Fact]
    public Task StagedCancellationAndExternalEditCannotReplaceTheSource() => Sta(async () =>
    {
        using var fixture = new TempProject();
        var path = fixture.Write("manual.krl", "-- исходный");
        var doc = await ScriptDocument.OpenAsync(fixture.ProjectPath, path);
        doc.Code = new string('x', 65536);
        using var cancel = new CancellationTokenSource();
        var saving = doc.SaveAsync(cancel.Token);
        Assert.Single(Directory.GetFiles(fixture.ProjectPath, "*.tmp"));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => saving);
        Assert.Equal("-- исходный", File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(fixture.ProjectPath, "*.tmp"));

        saving = doc.SaveAsync();
        File.WriteAllText(path, "-- внешний");
        await Assert.ThrowsAsync<IOException>(() => saving);
        Assert.Equal("-- внешний", File.ReadAllText(path));
        Assert.Equal(0, doc.SavedRevision);
        Assert.True(doc.IsDirty);
        Assert.Empty(Directory.GetFiles(fixture.ProjectPath, "*.tmp"));
    });

    [Fact]
    public async Task ReplacingAParentWithAJunctionCannotRedirectSaving()
    {
        using var fixture = new TempProject();
        string parent = Path.Combine(fixture.ProjectPath, "nested");
        string outside = Path.Combine(fixture.Root, "outside");
        Directory.CreateDirectory(parent);
        string path = Path.Combine(parent, "story.lua");
        File.WriteAllText(path, "original");
        var doc = await ScriptDocument.OpenAsync(fixture.ProjectPath, path);
        doc.Code = "changed";
        Directory.Move(parent, outside);
        await Assert.ThrowsAsync<ArgumentException>(() => ScriptDocument.OpenAsync(fixture.ProjectPath,
            Path.Combine(outside, "story.lua")));
        // A junction works on a standard Windows account without developer mode.
        using var link = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            Arguments = $"/d /c mklink /J \"{parent}\" \"{outside}\"",
            UseShellExecute = false, CreateNoWindow = true
        })!;
        await link.WaitForExitAsync();
        Assert.Equal(0, link.ExitCode);
        try
        {
            await Assert.ThrowsAsync<IOException>(() => doc.SaveAsync());
            Assert.True(doc.IsDirty);
            Assert.Equal("original", File.ReadAllText(Path.Combine(outside, "story.lua")));
            Assert.Empty(Directory.GetFiles(outside, "*.tmp"));
        }
        finally { Directory.Delete(parent); }
    }

    [Fact]
    public Task CloseAfterSaveDoesNotDiscardNewerCode() => Sta(async () =>
    {
        using var fixture = new TempProject();
        string path = fixture.Write("draft.lua", "-- start");
        var editor = new ScriptEditor { ConfirmSave = _ => MessageBoxResult.Yes };
        await editor.OpenAsync(fixture.ProjectPath, path);
        var text = Find<KrlCodeEditor>(editor, "CodeEditor");
        text.AppendText(" 1");
        var closing = editor.CanLeaveAsync();
        text.AppendText(" 2");
        Assert.False(await closing);
        Assert.Equal("-- start 1", File.ReadAllText(path));
        Assert.Equal("-- start 1 2", editor.Document!.Code);
        Assert.True(editor.HasUnsavedChanges);
        editor.Clear();
    });

    [Fact]
    public async Task OnlyOneCopyCanReplaceTheSameDiskRevision()
    {
        using var fixture = new TempProject();
        var path = fixture.Write("shared.lua", "-- original");
        var first = await ScriptDocument.OpenAsync(fixture.ProjectPath, path);
        var second = await ScriptDocument.OpenAsync(fixture.ProjectPath, path);
        first.Code = "-- first";
        second.Code = "-- second";
        await Assert.ThrowsAsync<IOException>(() => Task.WhenAll(first.SaveAsync(), second.SaveAsync()));
        var winner = Assert.Single(new[] { first, second }, doc => !doc.IsDirty);
        Assert.Equal(winner.Code, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(fixture.ProjectPath, "*.tmp"));
    }

    [Fact]
    public async Task LayoutFirstSaveNeverOverwritesAnUnexpectedFile()
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        var path = Path.Combine(project.Path, "engine", "screens.json");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.Delete(path);
        var layout = await AppearanceDocument.OpenAsync(project);
        layout.Layout.Screens[0].Name = "Новое меню";
        File.WriteAllText(path, "external");
        await Assert.ThrowsAsync<IOException>(() => layout.SaveAsync());
        Assert.Equal("external", File.ReadAllText(path));
        Assert.True(layout.IsDirty);
        File.Delete(path);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => layout.SaveAsync(new CancellationToken(true)));
        Assert.False(File.Exists(path));
        await layout.SaveAsync();
        File.Delete(path);
        await Assert.ThrowsAsync<IOException>(() => layout.SaveAsync());
        Assert.False(File.Exists(path));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(path)!, "*.tmp"));
    }

    [Theory]
    [InlineData(1280, 850)]
    [InlineData(1000, 650)]
    public Task LayoutInputDuringSaveSurvivesAndUndoIsLocal(int width, int height) => Sta(async () =>
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        var editor = new AppearanceEditor();
        await editor.OpenAsync(project);
        editor.Measure(new Size(width, height));
        editor.Arrange(new Rect(0, 0, width, height));
        var name = Find<TextBox>(editor, "ScreenName");
        var original = name.Text;
        name.Text = "Первое меню";
        var write = editor.SaveAsync();
        Assert.False(write.IsCompleted);
        name.Text = "Поздняя правка";
        await write;
        Assert.True(editor.IsDirty);
        Assert.Equal("Поздняя правка", name.Text);
        Assert.Equal("Первое меню", (await AppearanceDocument.OpenAsync(project)).Layout.Screens[0].Name);
        await editor.SaveAsync();
        Assert.False(editor.IsDirty);
        Click(editor, "UndoAppearanceButton");
        Assert.Equal("Первое меню", name.Text);
        Click(editor, "UndoAppearanceButton");
        Assert.Equal(original, name.Text);
        Click(editor, "RedoAppearanceButton");
        Assert.Equal("Первое меню", name.Text);
        await editor.OpenAsync(project);
        Click(editor, "UndoAppearanceButton");
        Assert.Equal("Поздняя правка", name.Text);
    });

    [Fact]
    public Task ReusingTheViewSeparatesCodeGraphAndNextDocument() => Sta(async () =>
    {
        using var fixture = new TempProject();
        string root = fixture.ProjectPath;
        var code = fixture.Write("first.lua", "a");
        var graph = await ScriptDocument.CreateVisualAsync(root, Path.Combine(root, "second.knegraph"));
        var editor = new ScriptEditor();
        await editor.OpenAsync(root, code);
        var text = Find<KrlCodeEditor>(editor, "CodeEditor");
        text.AppendText("b");
        await editor.SaveAsync();
        Click(editor, "UndoButton");
        Assert.Equal("a", editor.Document!.Code);
        Click(editor, "RedoButton");
        Assert.Equal("ab", editor.Document.Code);
        await editor.OpenAsync(root, graph.FilePath);
        Assert.Empty(editor.Document!.History.UndoSnapshots);
        var function = Find<TextBox>(editor, "FunctionNameInput");
        string initial = function.Text;
        function.Text = "changed";
        Click(editor, "UndoButton");
        Assert.Equal(initial, editor.Document.Graph!.FunctionName);
        Click(editor, "RedoButton");
        Assert.Equal("changed", editor.Document.Graph!.FunctionName);
        await editor.OpenAsync(root, code);
        Assert.False(text.CanUndo);
        Assert.False(text.CanRedo);
        Assert.Equal("ab", text.Text);
        editor.Clear();
    });

    private static void Click(FrameworkElement view, string name) =>
        Find<Button>(view, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}

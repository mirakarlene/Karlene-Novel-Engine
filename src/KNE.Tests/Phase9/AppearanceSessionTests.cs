// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows.Controls;
using Xunit;
using static KNE.Tests.WorkspaceTabsTests;

namespace KNE.Tests.Phase9;

public sealed class AppearanceSessionTests
{
    [Fact]
    public Task RejectedSelectionKeepsBothDraftAndLastValidRevision() => Sta(async () =>
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        var editor = new AppearanceEditor();
        await editor.OpenAsync(project);
        var session = editor.Session;
        var screens = (ListBox)editor.FindName("ScreensList");
        var elements = (ListBox)editor.FindName("ElementsList");
        elements.SelectedItem = session.Screen!.Elements.Single(e => e.Id == "start");
        var x = (TextBox)editor.FindName("ElementX");
        var caption = (TextBox)editor.FindName("ElementText");
        caption.Text = "Черновик";
        x.Text = "ещё не число";
        var before = session.Document.Layout.Serialize();
        screens.SelectedItem = session.Document.Layout.Find("pause");
        Assert.Same(session.Screen,screens.SelectedItem);
        Assert.Equal("main_menu",session.Screen!.Id);
        Assert.Equal("start",session.Selected!.Id);
        Assert.Same(session.Selected,elements.SelectedItem);
        Assert.Equal("ещё не число",x.Text);
        Assert.Equal("Черновик",caption.Text);
        Assert.True(editor.IsDirty);
        Assert.False(session.Begin(500,370));
        await Assert.ThrowsAsync<InvalidOperationException>(editor.SaveAsync);
        Assert.Equal(before,session.Document.Layout.Serialize());
        Assert.Empty(session.Draft.UndoSnapshots);
        x.Text = "490,5";
        screens.SelectedItem = session.Document.Layout.Find("pause");
        Assert.Equal("pause",session.Screen!.Id);
        Assert.Single(session.Draft.UndoSnapshots);
        Assert.True(session.Command("undo"));
        Assert.Equal(before,session.Document.Layout.Serialize());
    });

    [Fact]
    public async Task DragDoesNotEnterSaveOrDestroyRedoUntilCompletion()
    {
        using var fixture = new TempProject();
        var project = await fixture.LoadAsync();
        var s = new AppearanceSession(project,await AppearanceDocument.OpenAsync(project));
        var before = s.Document.Layout.Serialize();
        Assert.True(s.Begin(460,310));
        s.Gesture!.Move(6000,-500);
        Assert.Equal((900d,0d),s.Gesture.Position);
        await s.SaveAsync();
        Assert.Equal(before,(await AppearanceDocument.OpenAsync(project)).Layout.Serialize());
        s.Finish();
        Assert.True(s.Command("undo"));
        Assert.True(s.Begin(460,310));
        s.Gesture!.Move(40,40);
        s.Cancel();
        Assert.Empty(s.Draft.UndoSnapshots);
        Assert.True(s.Command("redo"));
        Assert.Equal(900,s.Selected!.X);
        Assert.Equal(0,s.Selected.Y);
    }
}

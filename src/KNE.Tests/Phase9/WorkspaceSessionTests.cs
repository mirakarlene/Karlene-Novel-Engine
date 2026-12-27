// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Workspaces;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed class WorkspaceSessionTests
{
    private sealed record File(string Path);

    private sealed class Scope : IWorkspaceScope
    {
        private readonly CancellationTokenSource source = new();
        public CancellationToken Token { get; }
        public Scope() => Token = source.Token;
        public void Dispose()
        {
            Assert.False(Token.IsCancellationRequested);
            source.Cancel();
            source.Dispose();
        }
    }

    private static WorkspaceSession<File, File> Create() =>
        new(() => new Scope(), p => p.Path, d => d.Path);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SaveBatchDoesNotFollowReplacedOrReopenedDocuments(bool convert)
    {
        using var session = Create();
        session.SetProject(new("game"));
        var first = await session.OpenDocumentAsync("a.lua", (_, _) => Task.FromResult(new File("a.lua")));
        session.OpenTool(TabKind.Navigator);
        var second = await session.OpenDocumentAsync("b.lua", (_, _) => Task.FromResult(new File("b.lua")));
        var batch = session.CaptureDocuments();
        var saved = new List<File>();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => batch.SaveAsync(async (_, draft) =>
        {
            saved.Add(draft);
            if (convert) session.ReplaceDocument(second, new File("b.vlua"));
            else
            {
                session.Close(second);
                await session.OpenDocumentAsync("b.lua", (_, _) => Task.FromResult(new File("b.lua")));
            }
        }));
        Assert.Same(first.Document, Assert.Single(saved));
    }

    [Fact]
    public void ApplicationPluginCanOwnATabBeforeAProjectOpens()
    {
        using var session = Create();
        var tool = session.OpenTool(TabKind.Plugin);
        session.Select(tool);
        Assert.Null(session.Project);
        Assert.Null(session.ActiveDocument);
        Assert.Throws<InvalidOperationException>(() => session.OpenTool(TabKind.Navigator));
        session.Close(tool);
        Assert.True(tool.Cancellation.IsCancellationRequested);
        Assert.Empty(session.Tabs);
        session.Dispose();
        Assert.Throws<ObjectDisposedException>(() => session.OpenTool(TabKind.Plugin));
    }

    [Fact]
    public async Task SelectionAndConversionKeepIdentityUntilClose()
    {
        using var session = Create();
        session.SetProject(new("game"));
        var doc = await session.OpenDocumentAsync("a.lua", (_, _) => Task.FromResult(new File("a.lua")));
        session.Select(doc);
        var converted = new File("a.vlua");
        session.ReplaceDocument(doc, converted);
        Assert.Same(converted, session.ActiveDocument);
        Assert.Null(session.FindDocument("a.lua"));
        Assert.Same(doc, await session.OpenDocumentAsync("A.VLUA", (_, _) => throw new InvalidOperationException()));

        foreach (var kind in new[] { TabKind.Plugin, TabKind.RemoteDebug, TabKind.Navigator })
        {
            var tool = session.OpenTool(kind);
            session.Select(tool);
            Assert.Null(session.ActiveDocument);
            Assert.Same(tool, session.ActiveTab);
            Assert.Equal(new[] { doc, tool }, session.Tabs);
            session.Close(tool);
            Assert.True(tool.Cancellation.IsCancellationRequested);
            Assert.Null(session.ActiveTab);
        }
        session.Select(doc);
        session.Select(null);
        Assert.Null(session.ActiveDocument);
        Assert.False(doc.Cancellation.IsCancellationRequested);
        Assert.True(session.Close(doc));
        var reopened = await session.OpenDocumentAsync(converted.Path, (_, _) => Task.FromResult(converted));
        Assert.False(session.Close(doc));
        Assert.Throws<InvalidOperationException>(() => session.Select(doc));
        Assert.Same(reopened, Assert.Single(session.Tabs));
    }

    [Fact]
    public async Task LateReaderCannotReplaceNewTabAfterReturningToSameProject()
    {
        using var session = Create();
        session.SetProject(new("game"));
        var pending = new TaskCompletionSource<File>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken read = default;
        var task = session.OpenDocumentAsync("a", (_, token) => { read = token; return pending.Task; });
        session.SetProject(new("GAME"));
        Assert.False(read.IsCancellationRequested);
        session.SetProject(new("other"));
        Assert.True(read.IsCancellationRequested);
        session.SetProject(new("game"));
        var fresh = await session.OpenDocumentAsync("a", (_, _) => Task.FromResult(new File("a")));
        session.Select(fresh);
        pending.SetResult(new("a"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Same(fresh, Assert.Single(session.Tabs));
        Assert.Same(fresh, session.ActiveTab);
    }

    [Fact]
    public async Task FailedReadAndShutdownReleaseIndependentScopesOnce()
    {
        using var session = Create();
        session.SetProject(new("game"));
        var project = session.ProjectCancellation;
        var tool = session.OpenTool(TabKind.Navigator);
        CancellationToken failed = default;
        await Assert.ThrowsAsync<System.IO.IOException>(() =>
            session.OpenDocumentAsync("x", (_, token) => { failed = token; throw new System.IO.IOException(); }));
        Assert.True(failed.IsCancellationRequested);
        Assert.False(project.IsCancellationRequested);
        Assert.False(tool.Cancellation.IsCancellationRequested);
        session.Dispose();
        Assert.True(tool.Cancellation.IsCancellationRequested);
        Assert.True(project.IsCancellationRequested);
        Assert.Throws<ObjectDisposedException>(() => session.SetProject(new("game")));
    }
}

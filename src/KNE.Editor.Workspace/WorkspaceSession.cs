// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Workspaces;

public enum TabKind { Document, Navigator, RemoteDebug, Plugin }

public interface IWorkspaceScope : IDisposable
{
    CancellationToken Token { get; }
}

public sealed class WorkspaceTab<TDocument> where TDocument : class
{
    internal WorkspaceTab(TabKind kind, IWorkspaceScope scope, TDocument? document = null) =>
        (Kind, Scope, Document) = (kind, scope, document);

    internal IWorkspaceScope Scope { get; }
    public TabKind Kind { get; }
    public TDocument? Document { get; internal set; }
    public CancellationToken Cancellation => Scope.Token;
}

// The host serializes commands on its owner thread. Tab identity survives edits,
// conversion and a project refresh, but never a close/reopen of the same path.
public sealed class WorkspaceSession<TProject, TDocument>(
    Func<IWorkspaceScope> createScope, Func<TProject, string> projectPath, Func<TDocument, string> documentPath)
    : IDisposable where TProject : class where TDocument : class
{
    private readonly List<WorkspaceTab<TDocument>> tabs = [];
    private IReadOnlyList<WorkspaceTab<TDocument>>? view;
    private readonly HashSet<IWorkspaceScope> opening = [];
    private IWorkspaceScope? projectScope;
    private bool disposed;

    public TProject? Project { get; private set; }
    public CancellationToken ProjectCancellation => projectScope?.Token ?? new CancellationToken(true);
    public IReadOnlyList<WorkspaceTab<TDocument>> Tabs => view ??= tabs.AsReadOnly();
    public WorkspaceTab<TDocument>? ActiveTab { get; private set; }
    // A round trip through another tab must invalidate pending editor work,
    // even if the same tab is active again when the answer arrives.
    public long SelectionRevision { get; private set; }
    public TDocument? ActiveDocument => ActiveTab?.Document;

    public bool IsCurrentProject(TProject project) => Project != null &&
        StringComparer.OrdinalIgnoreCase.Equals(projectPath(Project), projectPath(project));

    public void SetProject(TProject project)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (!IsCurrentProject(project))
        {
            CloseProject();
            projectScope = createScope();
        }
        Project = project;
    }

    public WorkspaceTab<TDocument>? FindDocument(string path) => tabs.Find(tab =>
        tab.Document is { } document && StringComparer.OrdinalIgnoreCase.Equals(documentPath(document), path));

    // Capture identities before any asynchronous backup. Content is captured
    // independently by each document once its pending fields have been applied.
    public DocumentBatch CaptureDocuments() => new(tabs);

    public sealed class DocumentBatch
    {
        private readonly (WorkspaceTab<TDocument> Tab, TDocument Draft, CancellationToken Lifetime)[] entries;

        internal DocumentBatch(IEnumerable<WorkspaceTab<TDocument>> source) =>
            entries = source.Where(tab => tab.Document != null)
                .Select(tab => (tab, tab.Document!, tab.Cancellation)).ToArray();

        public async Task SaveAsync(Func<WorkspaceTab<TDocument>, TDocument, Task> save)
        {
            foreach (var (tab, draft, lifetime) in entries)
            {
                void CheckOwner()
                {
                    lifetime.ThrowIfCancellationRequested();
                    if (!ReferenceEquals(tab.Document, draft))
                        throw new OperationCanceledException("Document replaced during save.");
                }
                CheckOwner();
                await save(tab, draft);
                CheckOwner();
            }
        }
    }

    public async Task<WorkspaceTab<TDocument>> OpenDocumentAsync(string path,
        Func<TProject, CancellationToken, Task<TDocument>> load)
    {
        var project = Project ?? throw new InvalidOperationException("No open project.");
        if (FindDocument(path) is { } existing) return existing;

        var scope = createScope();
        var cancellation = scope.Token;
        opening.Add(scope);
        try
        {
            var document = await load(project, cancellation);
            // A reader may finish successfully after cancellation. Even when
            // the same path is open again, the old owner cannot publish a tab.
            cancellation.ThrowIfCancellationRequested();
            if (!opening.Contains(scope)) throw new OperationCanceledException(cancellation);
            if (FindDocument(path) is { } duplicate) return duplicate;
            var tab = new WorkspaceTab<TDocument>(TabKind.Document, scope, document);
            tabs.Add(tab);
            opening.Remove(scope);
            return tab;
        }
        finally
        {
            if (opening.Remove(scope)) scope.Dispose();
        }
    }

    public WorkspaceTab<TDocument> OpenTool(TabKind kind)
    {
        // The SDK can register, show and unload an application plugin before
        // opening a project. Its tab still belongs to this editor session.
        ObjectDisposedException.ThrowIf(disposed, this);
        if (kind is TabKind.Document || !Enum.IsDefined(kind))
            throw new ArgumentOutOfRangeException(nameof(kind));
        if (Project == null && kind != TabKind.Plugin)
            throw new InvalidOperationException("No open project.");
        var tab = new WorkspaceTab<TDocument>(kind, createScope());
        tabs.Add(tab);
        return tab;
    }

    public void ReplaceDocument(WorkspaceTab<TDocument> tab, TDocument document)
    {
        if (tab.Kind != TabKind.Document || !tabs.Contains(tab)) throw new InvalidOperationException();
        tab.Document = document;
    }

    // A null selection represents the file browser. A tool has no active document.
    public void Select(WorkspaceTab<TDocument>? tab)
    {
        if (tab != null && !tabs.Contains(tab)) throw new InvalidOperationException("Stale tab.");
        if (ActiveTab != tab) SelectionRevision++;
        ActiveTab = tab;
    }

    public bool Close(WorkspaceTab<TDocument> tab)
    {
        if (!tabs.Remove(tab)) return false;
        if (ActiveTab == tab) Select(null);
        tab.Scope.Dispose();
        return true;
    }

    public void CloseProject()
    {
        var old = projectScope;
        projectScope = null;
        Project = null;
        ActiveTab = null;
        // DI scopes are siblings. Remove before cancellation so reentrant
        // continuations cannot release the same scope twice.
        foreach (var pending in opening.ToArray())
            if (opening.Remove(pending)) pending.Dispose();
        foreach (var tab in tabs.ToArray()) Close(tab);
        old?.Dispose();
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CloseProject();
    }
}

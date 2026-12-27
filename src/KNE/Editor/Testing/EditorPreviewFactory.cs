// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace KNE;

// The launcher carries factories, never a document or a worker shared by two drafts.
internal sealed class EditorPreviewFactory
{
    internal Func<PreviewAdapter> CreateAdapter { get; init; } = () => new();
    internal Func<ProjectInfo, EditorPreview> CreateFrame { get; init; } = project => new(project, _ => { });
    internal Func<ProjectInfo, EditorSelection, SceneTestSession> CreateScene { get; init; } =
        (project, selection) => new(project, selection);
    internal Func<ProjectInfo, bool, IPreviewReceiver?>? TryCreateReceiver { get; init; }

    // Resolve capabilities before any worker starts. Unexpected errors must
    // surface to the editor instead of silently attempting another session.
    internal PreviewRun CreateRun(ProjectInfo project, EditorSelection selection, bool sceneTest,
        Func<IPreviewReceiver> fallback)
    {
        IPreviewReceiver? receiver;
        try { receiver = TryCreateReceiver?.Invoke(project, sceneTest); }
        catch (NotSupportedException) { receiver = null; }
        receiver ??= fallback();
        return new(selection, sceneTest ? () => CreateScene(project, selection) : null,
            sceneTest ? null : () => CreateFrame(project), receiver);
    }
    internal Func<string, Window, ProjectPlaytest> StartProject { get; init; } =
        (path, owner) => ProjectPlaytest.Start(path, WindowMonitor.WorkAreaFor(owner));
}

#if !KNE_PLAYER
internal sealed class EditorPreviewLauncher(TabControl tabs, Action<Window> show, EditorPreviewFactory? factory = null)
{
    private readonly EditorPreviewFactory previews = factory ?? new();
    internal ProjectPlaytest StartProject(string path, Window owner) => previews.StartProject(path, owner);

    internal async Task OpenAsync(ProjectInfo project, ScriptEditor editor, bool sceneTest, string theme,
        Func<bool> isCurrent, CancellationToken lifetime)
    {
        if (editor.Document is not { } document || lifetime.IsCancellationRequested) return;
        if (document.Graph is { IsShader: true } graph)
        {
            var shader = new ShaderPreviewWindow(project, graph, document.FilePath);
            EditorTheme.Apply(shader, theme);
            show(shader);
            return;
        }

        // Two launch clicks on the same draft are independent. Changing tabs, even
        // away and back, permanently invalidates the captures that were in flight.
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        SceneTestingWindow? waiting = null;
        void CancelPending()
        {
            request.Cancel();
            // Cancel on the Dispatcher before any queued result can paint a stale frame.
            waiting?.CancelPendingOpening();
        }
        void TabChanged(object sender, SelectionChangedEventArgs args)
        {
            if (args.Source == tabs) CancelPending();
        }
        void DocumentChanged(object? sender, EventArgs args)
        {
            if (!ReferenceEquals(document, editor.Document)) CancelPending();
        }
        tabs.SelectionChanged += TabChanged;
        editor.DocumentStateChanged += DocumentChanged;
        try
        {
            var selection = await editor.CapturePreviewAsync(sceneTest, request.Token);
            if (request.IsCancellationRequested || selection == null || !isCurrent() ||
                !ReferenceEquals(document, editor.Document)) return;
            waiting = new SceneTestingWindow(project, selection with { FromMain = false }, sceneTest, previews);
            show(waiting);
            // Loaded and the launcher await the same task. A host may also capture
            // an unopened window and initialize it later on its own schedule.
            if (waiting.IsVisible) await waiting.InitializeAsync();
        }
        catch (Exception) when (request.IsCancellationRequested || !isCurrent())
        {
            // A late compile failure belongs to the old document, not the new tab.
        }
        finally
        {
            tabs.SelectionChanged -= TabChanged;
            editor.DocumentStateChanged -= DocumentChanged;
        }
    }
}
#endif

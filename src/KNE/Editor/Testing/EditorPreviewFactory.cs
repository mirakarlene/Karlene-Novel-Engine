// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace KNE;

internal interface IStandalonePreview
{
    string ProjectPath { get; }
    Task OpenAsync();
    Task CloseAsync();
    event Action Closed;
}

// The launcher carries factories, never a document or a worker shared by two drafts.
internal sealed class EditorPreviewFactory
{
    internal Func<PreviewAdapter> CreateAdapter { get; init; } = () => new();
    internal Func<ProjectInfo, EditorPreview> CreateFrame { get; init; } = project => new(project, _ => { });
    internal Func<ProjectInfo, EditorSelection, SceneTestSession> CreateScene { get; init; } =
        (project, selection) => new(project, selection);
    internal Func<ProjectInfo, bool, IPreviewReceiver?>? TryCreateReceiver { get; init; }
    internal Func<ProjectInfo, EditorSelection, bool, IStandalonePreview?>? Standalone { get; init; }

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
internal sealed class EditorPreviewLauncher(TabControl tabs, Action<Window> show, EditorPreviewFactory? factory = null,
    Func<PlayerShellRequest>? selectPlayer = null)
{
    private readonly EditorPreviewFactory previews = factory ?? new();
    private readonly HashSet<IStandalonePreview> windows = [];
    internal bool HasWindows => windows.Count != 0;
    internal Task CloseAsync(string? path = null) => Task.WhenAll(windows
        .Where(w => path == null || w.ProjectPath.Equals(path, StringComparison.OrdinalIgnoreCase))
        .ToArray().Select(w => w.CloseAsync()));
    internal Task<ProjectPlaytest> StartProjectAsync(string path, Window owner, CancellationToken token) =>
        selectPlayer?.Invoke() is { Shell: PlayerShell.Lidara } request
            ? ProjectPlaytest.OpenNativeAsync(path, request.Api, null, token)
            : Task.FromResult(previews.StartProject(path, owner));

    internal async Task OpenAsync(ProjectInfo project, ScriptEditor editor, bool sceneTest, string theme,
        Func<bool> isCurrent, CancellationToken lifetime)
    {
        if (editor.Document is not { } document || lifetime.IsCancellationRequested) return;
        if (document.Graph is { IsShader: true } graph)
        {
            var tab=tabs.SelectedItem;
            var opening=CancellationTokenSource.CreateLinkedTokenSource(lifetime,editor.DocumentLifetime);
            var shader = new ShaderPreviewWindow(project, graph, document.FilePath,id=>
            {
                if (editor.Document!=document || lifetime.IsCancellationRequested) return;
                if (tab!=null && tabs.Items.Contains(tab)) tabs.SelectedItem=tab;
                if (isCurrent()) editor.NavigateToBlock(id);
            },opening.Token);
            var items=(System.Collections.Specialized.INotifyCollectionChanged)tabs.Items;
            void Removed(object? sender,System.Collections.Specialized.NotifyCollectionChangedEventArgs args)
            {
                if (tab!=null && !tabs.Items.Contains(tab)) shader.Close();
            }
            items.CollectionChanged+=Removed;
            shader.Closed+=(_,_)=>{ items.CollectionChanged-=Removed; opening.Dispose(); };
            try { EditorTheme.Apply(shader, theme); show(shader); }
            catch { shader.Close(); throw; }
            return;
        }

        // Two launch clicks on the same draft are independent. Changing tabs, even
        // away and back, permanently invalidates the captures that were in flight.
        using var request = CancellationTokenSource.CreateLinkedTokenSource(lifetime);
        bool preparingLua=false;
        SceneTestingWindow? waiting = null;
        IStandalonePreview? native = null;
        void CancelPending()
        {
            request.Cancel();
            // Cancel on the Dispatcher before any queued result can paint a stale frame.
            waiting?.CancelPendingOpening();
            if (native != null) _ = native.CloseAsync();
        }
        void TabChanged(object sender, SelectionChangedEventArgs args)
        {
            if (args.Source == tabs) CancelPending();
        }
        void DocumentChanged(object? sender, EventArgs args)
        {
            if (preparingLua || !ReferenceEquals(document, editor.Document)) CancelPending();
        }
        tabs.SelectionChanged += TabChanged;
        editor.DocumentStateChanged += DocumentChanged;
        try
        {
            EditorSelection? selection;
            try
            {
                var preparation=editor.CapturePreviewAsync(sceneTest,request.Token);
                // Applying fields can notify synchronously. From this point
                // on a change invalidates both the line map and error target.
                preparingLua=document.Graph?.IsVisualLua==true;
                selection=await preparation;
            }
            catch (System.IO.InvalidDataException error) when (preparingLua && isCurrent() &&
                !request.IsCancellationRequested && ReferenceEquals(document,editor.Document))
            {
                preparingLua=false;
                if (error.Data["KNE.VisualLua.NodeId"] is string id) editor.NavigateToBlock(id);
                editor.EditorStatus.Text=error.Message;
                return;
            }
            finally { preparingLua=false; }
            if (request.IsCancellationRequested || selection == null || !isCurrent() ||
                !ReferenceEquals(document, editor.Document)) return;
            selection = selection with { FromMain = false };
            native = selectPlayer?.Invoke() is { Shell: PlayerShell.Lidara } shell
                ? new NativePreview(project.Path, selection, sceneTest, shell.Api)
                : previews.Standalone?.Invoke(project, selection, sceneTest);
            if (native != null)
            {
                // Track independent SDL windows until their workers drain. Only
                // an opening window belongs to the tab cancellation scope.
                var owned = native;
                windows.Add(owned);
                owned.Closed += () => windows.Remove(owned);
                try { await owned.OpenAsync(); }
                catch { await owned.CloseAsync(); throw; }
                finally { native = null; }
                return;
            }
            waiting = new SceneTestingWindow(project, selection, sceneTest, previews);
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

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

// A receiver owns only its surface. It cannot reach the editor, seek a draft,
// run init or dispose the worker. Frames may outlive the operation that created them.
internal sealed record PreviewFrame(RuntimeSnapshot Snapshot, bool Animate, bool AllowChoices);

internal interface IPreviewReceiver : IAsyncDisposable
{
    Task PrepareAsync(PreviewFrame frame, CancellationToken token);
    void Present(PreviewFrame frame);
    void Complete();
    void Reset();
}

// The owner serializes commands, including recovery, on its own event loop.
// Standalone previews use the captured source even if the tab is later edited.
internal sealed class PreviewRun(EditorSelection selection, Func<SceneTestSession>? createScene,
    Func<EditorPreview>? createFrame, IPreviewReceiver receiver) : IAsyncDisposable
{
    private SessionSnapshotReader reader = new();
    private IPreviewReceiver output = receiver;
    private Task? opening;
    private bool disposed;
    private bool snapshotReady;

    internal SceneTestSession? Scene { get; private set; }
    internal EditorPreview? Frame { get; private set; }
    internal PreviewFrame? Current { get; private set; }
    internal bool AwaitingAnswer => !snapshotReady && Frame is ({ NeedsChoice: true } or { NeedsInput: true });

    internal Task StartAsync(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return opening ??= OpenAsync(token);
    }

    private async Task OpenAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (createScene != null)
        {
            Scene = createScene();
            await Scene.RestartAsync(token);
        }
        else
        {
            Frame = createFrame!();
            await Frame.SeekAsync(selection with { FromMain = false }, token);
            await FinishSeekAsync(token);
        }
    }

    // Before reaching the requested location the worker may need a branch or
    // input. A choice at the target itself is already a frozen frame.
    private async Task FinishSeekAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (Frame?.Reached != true) return;
        await Frame.SeekTextFrameAsync(token);
        snapshotReady = true;
    }

    internal async Task ChooseAsync(int option, CancellationToken token)
    {
        if (Scene != null) await Scene.ChooseAsync(option, token);
        else if (AwaitingAnswer)
        {
            await Frame!.ChooseAsync(option, token);
            await FinishSeekAsync(token);
        }
    }

    internal async Task SubmitAsync(string text, bool cancel, CancellationToken token)
    {
        if (Scene != null) await Scene.SubmitInputAsync(text, cancel, token);
        else if (AwaitingAnswer)
        {
            await Frame!.SubmitInputAsync(text, cancel, token);
            await FinishSeekAsync(token);
        }
    }

    internal void ResetPresentation()
    {
        reader = new();
        Current = null;
        output.Reset();
    }

    internal async Task PublishAsync(CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        token.ThrowIfCancellationRequested();
        if (Scene?.Completed == true)
        {
            output.Complete(); // The end overlay keeps the last visible scene.
            return;
        }
        var view = Scene?.ReadView() ?? Frame!.ReadView();
        var next = new PreviewFrame(reader.Publish(view), Scene != null, Scene != null || AwaitingAnswer);
        await DeliverAsync(output, next, token);
        Current = next;
    }

    private async Task DeliverAsync(IPreviewReceiver target, PreviewFrame frame, CancellationToken token)
    {
        await target.PrepareAsync(frame, token);
        // Image decoding or GPU setup may complete after the host has closed.
        token.ThrowIfCancellationRequested();
        ObjectDisposedException.ThrowIf(disposed, this);
        target.Present(frame);
    }

    // The old surface remains the owner until the replacement accepts the
    // last confirmed frame. No seek, tick, replay, or session restart here.
    internal async Task ReplaceReceiverAsync(IPreviewReceiver candidate, CancellationToken token)
    {
        if (ReferenceEquals(candidate, output)) return;
        var previous = output;
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            token.ThrowIfCancellationRequested();
            if (Current != null) await DeliverAsync(candidate, Current, token);
            if (Scene?.Completed == true) candidate.Complete();
            output = candidate;
        }
        catch
        {
            await candidate.DisposeAsync();
            throw;
        }
        await previous.DisposeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (disposed) return;
        disposed = true;
        Current = null;
        try { await output.DisposeAsync(); }
        finally
        {
            if (Scene != null) await Scene.DisposeAsync();
            if (Frame != null) await Frame.DisposeAsync();
        }
    }
}

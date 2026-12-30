// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Plugins.Sdk;
using KNE.Graphics.Abstractions;
using KNE.Rendering;

namespace KNE.Player.UI;

public sealed record Attempt(OutputMode Api, string Stage, string? Error = null);
public sealed class OutputUnavailable(IReadOnlyList<Attempt> attempts) : Exception("No usable graphics output")
{
    public IReadOnlyList<Attempt> Attempts { get; } = attempts;
}

// One window thread owns the candidate, acceptance and disposal. Only
// RequestClose may be called by another thread. Game turns and their effects
// stay with the caller, including while a new target is being prepared.
public sealed class SurfaceHost(SceneSession session, OutputMode mode,
    Func<OutputMode, CancellationToken, IFrameOutput> create) : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly List<Attempt> attempts = [];
    private SceneSurface? surface;
    private ScenePlayback? playback;
    private long playbackGeneration;
    private bool redraw;

    // A replacement output owns new native resources. The publication,
    // draft, animation clock and interrupted transitions belong to the window.
    private sealed class Destination(SurfaceHost host) : IDrawingTarget
    {
        public void Present(DrawingFrame frame) => host.Current.Present(frame);
        public void ReleaseTransition(long surface) => host.Active?.ReleaseTransition(surface);
    }

    // A pending local preview can observe window cancellation without
    // acquiring the device or a second worker. The UI joins it on close.
    public CancellationToken Closing => stop.Token;
    public TimeSpan? Deadline => playback?.Deadline;
    public InlineTarget? TargetAt(double x, double y) => Dialogue == null ? null : playback?.TargetAt(x,y);
    // A minimized window can still retain its last submitted frame.
    // Revoke input for pages and dialogue together until the next replay.
    public bool CanInteract => Active != null && !paused && !closed && !stop.IsCancellationRequested;
    public PresentedDialogue? Dialogue => CanInteract ? playback?.Dialogue : null;
    public bool InTransition => playback?.InTransition == true;
    public bool SkipTransition() => playback?.SkipTransition() == true;

    // Resolve the current publication at input time. A restored output
    // must not keep an old set of buttons or a stale session generation.
    public LidaraDialogue CreateDialogue(bool focusFirst = true) => new(() => Dialogue, focusFirst: focusFirst);

    public long BeginPlayback(ITextMetrics? typography = null, int fps = 60, string project = "prototype",
        ISceneDialogue? dialogue = null)
    {
        playbackGeneration = BeginSession(project);
        playback = new ScenePlayback(session,new Destination(this),fps,typography:typography,dialogue:dialogue);
        return playbackGeneration;
    }
    private bool closed, paused, stopped;
    // Some native stacks retain process handles on every device creation.
    // Charge successful replacements too, even across project restarts.
    public const int VulkanRecoveryLimit = 3;
    private int vulkanRecoveries, glRecoveries;
    private long revision = -1;
    public IReadOnlyList<Attempt> Attempts => attempts;
    public IFrameOutput? Active { get; private set; }
    // Native input hooks must be removed while the old window is still valid.
    // A swapchain-only repair keeps that window and its event subscription.
    public event Action<IFrameOutput>? Retiring;
    public SceneSurface? Surface => surface;
    public TimeSpan Elapsed { get; set; }
    public string Draft { get; set; } = "";

    public void Open(IReadOnlyList<ExtensionManifest>? plugins) => Open(plugins, singleAttempt: false);

    public void Open(IReadOnlyList<ExtensionManifest>? plugins, bool singleAttempt)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        if (stopped) throw new OutputUnavailable(attempts.ToArray());
        if (Active != null) throw new InvalidOperationException("Already open");
        if (plugins == null || plugins.Any(p => p == null || p.Roles.IsDefaultOrEmpty ||
            !p.Roles.Any(role=>role is ExtensionRole.Player or ExtensionRole.Worker)))
            throw new NotSupportedException("Для игровой поверхности требуется расширение SDK v2 с игровой ролью.");
        // This is a structural check only. Authorization belongs to the host
        // and can require the surface itself to display the permission prompt.
        foreach (var plugin in plugins) plugin.Validate();
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        var api = mode == OutputMode.Auto ? OutputMode.Vulkan : mode;
        if (TryOpen(api) || !singleAttempt && mode == OutputMode.Auto && TryOpen(OutputMode.OpenGL)) return;
        throw new OutputUnavailable(attempts.ToArray());
    }

    private bool TryOpen(OutputMode api, Action? preflight = null, GameViewport? restore = null)
    {
        var token = stop.Token;
        token.ThrowIfCancellationRequested();
        IFrameOutput? candidate = null;
        attempts.Add(new(api, "begin"));
        try
        {
            candidate = create(api, token);
            token.ThrowIfCancellationRequested();
            if (candidate.Api != api) throw new InvalidOperationException("Factory returned a different API");
            candidate.Verify(token);
            token.ThrowIfCancellationRequested();
            if (restore is { } view && candidate.View != view)
                candidate.Rebuild(view, OutputLoss.Outdated);
            token.ThrowIfCancellationRequested();
            preflight?.Invoke();
            token.ThrowIfCancellationRequested();
            var old = Active;
            surface?.Dispose();
            Active = candidate;
            redraw = playback != null;
            surface = new(session, candidate);
            candidate = null;
            old?.Dispose();
            attempts.Add(new(api, "ready"));
            return true;
        }
        catch (OutputFault fault)
        {
            attempts.Add(new(api, fault.Stage, fault.Message));
            token.ThrowIfCancellationRequested();
            return false;
        }
        finally { candidate?.Dispose(); }
    }

    // A project restart on the same host changes the stream generation,
    // never the native device. Drop even a prepared but unsubmitted frame.
    // Keep window geometry and minimization state independent of the story.
    public long BeginSession(string project = "prototype")
    {
        var output = Current;
        playback?.Dispose();
        playback = null;
        playbackGeneration = 0;
        surface!.Dispose();
        surface = new(session, output);
        Draft = "";
        Elapsed = TimeSpan.Zero;
        return session.BeginSession(project);
    }

    public bool Replace(SceneTheme theme, SceneResources resources)
    {
        var api = Current.Api;
        // Check the whole screen list again after preparation. A turn may
        // have completed while the device and text bridge were opening.
        return TryOpen(api, () =>
        {
            if (session.Current is { } state) SceneBuilder.Build(state, theme, resources);
        }, Current.View);
    }

    private IFrameOutput Current
    {
        get
        {
            ObjectDisposedException.ThrowIf(closed, this);
            stop.Token.ThrowIfCancellationRequested();
            return Active ?? throw new InvalidOperationException("Output stopped");
        }
    }

    private void Detach()
    {
        surface?.Dispose();
        surface = null;
        var old = Active;
        try { if (old != null) Retiring?.Invoke(old); }
        finally { Active = null; old?.Dispose(); }
    }

    // A surface repair keeps the device. Full Vulkan recovery is bounded
    // across the window's lifetime, not just within a single call to Paint.
    private void Recover(OutputFault fault, GameViewport view, Action replay)
    {
        var api = Current.Api;
        // A healthy window may receive thousands of size notifications.
        // Keep only faults in the client log, including failed size changes.
        bool resizing = fault is { Stage: "resize", Loss: OutputLoss.Outdated };
        if (!resizing) attempts.Add(new(api, fault.Stage, fault.Message));
        surface!.Dispose();
        surface = null;
        if (fault.Loss != OutputLoss.Device)
        {
            try
            {
                if (!resizing) attempts.Add(new(api, "rebuild-" + fault.Loss));
                Current.Rebuild(view, fault.Loss);
                surface = new(session, Current);
                replay();
                return;
            }
            catch (OutputFault retry)
            {
                attempts.Add(new(api, retry.Stage, retry.Message));
                // A resize can be the first call to detect device loss.
                fault = retry;
            }
        }
        Detach();
        if (fault.Loss == OutputLoss.Device)
        {
            // Repeated successful recreations followed by device loss must
            // eventually stop on the reserve API too.
            int remaining = api == OutputMode.Vulkan ? VulkanRecoveryLimit - vulkanRecoveries : 1 - glRecoveries;
            while (remaining-- > 0)
            {
                stop.Token.ThrowIfCancellationRequested();
                if (api == OutputMode.Vulkan) vulkanRecoveries++;
                else glRecoveries++;
                if (!TryOpen(api, restore: view)) continue;
                try { replay(); return; }
                catch (OutputFault retry)
                {
                    // Verification succeeded but the first real submission
                    // failed. Retire this candidate before opening another.
                    attempts.Add(new(api, retry.Stage, retry.Message));
                    Detach();
                }
            }
            if (api == OutputMode.Vulkan)
                attempts.Add(new(api, "recovery-limit", $"Used {VulkanRecoveryLimit} device retries"));
        }
        stop.Token.ThrowIfCancellationRequested();
        if (mode == OutputMode.Auto && api == OutputMode.Vulkan && TryOpen(OutputMode.OpenGL, restore: view))
        {
            try { replay(); return; }
            catch (OutputFault reserve) { attempts.Add(new(OutputMode.OpenGL, reserve.Stage, reserve.Message)); }
            Detach();
        }
        stopped = true;
        throw new OutputUnavailable(attempts.ToArray());
    }

    public bool Resize(long sequence, GameViewport view, SceneTheme theme, SceneResources resources)
    {
        var output = Current;
        if (sequence <= revision) return false;
        revision = sequence;
        bool resume = paused;
        paused = view.Width <= 0 || view.Height <= 0;
        if (paused)
        {
            if (playback != null) playback.Render(Elapsed,default,theme,resources,input:Draft);
            else surface!.Prepare(default, Elapsed, theme, resources);
            return false;
        }
        if (output.View == view && !output.RefreshPending)
            return resume && Paint(theme, resources);
        Recover(new("resize", "extent changed", OutputLoss.Outdated), view, () => Replay(theme, resources));
        return true;
    }

    private void Replay(SceneTheme theme, SceneResources resources)
    {
        var output = Current;
        if (playback != null)
        {
            if (!playback.Render(Elapsed,output.View,theme,resources,input:Draft,restored:true))
                throw new InvalidOperationException("Stale playback");
            redraw = false;
            return;
        }
        var frame = surface!.Prepare(output.View, Elapsed, theme, resources, Draft);
        if (frame == null || !surface.TryPresent(frame)) throw new InvalidOperationException("Stale replay");
    }

    public void Invalidate() => redraw = true;
    public void SetFrameRate(int fps) => playback?.SetFrameRate(fps);

    // Texture publication can lose the same device as Present. Replay the
    // current snapshot through the same bounded recovery path in either case.
    public void Recover(OutputFault failure, GameViewport view, SceneTheme theme, SceneResources resources,
        Action? rebind = null)
    {
        if (view.Width <= 0 || view.Height <= 0) throw new ArgumentOutOfRangeException(nameof(view));
        var previous = Current;
        paused = false;
        Recover(failure, view, () =>
        {
            // New devices load the current textures in their factory. On a
            // repaired surface retry the interrupted upload before drawing.
            if (Current == previous) rebind?.Invoke();
            Replay(theme, resources);
        });
    }

    public bool Paint(SceneTheme theme, SceneResources resources)
    {
        var output = Current;
        if (paused) return false;
        // SUBOPTIMAL owns a valid acquired image. Rebuild only after
        // completing that frame, immediately before the next submission.
        if (output.RefreshPending)
            Recover(new("suboptimal", "completed previous frame", OutputLoss.Outdated), output.View, () => Replay(theme, resources));
        else
        {
            try
            {
                if (playback != null)
                {
                    bool painted = playback.Render(Elapsed,output.View,theme,resources,input:Draft,restored:redraw);
                    if (painted) redraw = false;
                    return painted;
                }
                Replay(theme, resources);
            }
            catch (OutputFault failure) { Recover(failure, output.View, () => Replay(theme, resources)); }
        }
        return true;
    }

    public void RequestClose()
    {
        if (closed) return;
        stop.Cancel();
        session.EndSession(playbackGeneration);
    }
    public void Dispose()
    {
        if (closed) return;
        RequestClose();
        closed = true;
        try
        {
            try { playback?.Dispose(); }
            finally { Detach(); }
        }
        finally { stop.Dispose(); }
    }
}

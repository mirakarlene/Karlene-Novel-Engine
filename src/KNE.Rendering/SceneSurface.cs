// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;

namespace KNE.Rendering;

/// <summary>Owned by one window thread. Targets are borrowed from the host.</summary>
public sealed class SceneSurface(SceneSession session, IDrawingTarget target, ITextMetrics? typography = null,
    ISceneDialogue? dialogue = null) : IDisposable
{
    private static long nextSurface;
    private readonly long generation = Interlocked.Increment(ref nextSurface);
    private long number;
    private DrawingFrame? pending;
    private PresentedState? last;
    private SceneTheme? lastTheme;
    private SceneResources? lastResources;
    private SceneContent? content;
    private FramePlan? plan;
    private ResourceTable? table;
    private bool closed;
    private long localRevision;
    internal bool DialogueChanged => dialogue != null && localRevision != dialogue.LocalRevision;
    private double layoutDpi;

    // Do not expose the old hit targets after a session change or new turn.
    public SceneContent? Content => last != null && plan != null && session.IsCurrent(last, plan) ? content : null;

    private PresentedDialogue? accepted;
    public PresentedDialogue? Dialogue => Content != null ? accepted : null;

    internal void SuspendDialogue() => accepted = null;

    public DrawingFrame? Prepare(GameViewport viewport, TimeSpan elapsed, SceneTheme theme,
        SceneResources resources, string draft = "", SceneMotion? motion = null) =>
        PrepareSnapshot(session.Current, viewport, elapsed, theme, resources, draft, motion);

    internal DrawingFrame? PrepareSnapshot(PresentedState? state, GameViewport viewport, TimeSpan elapsed,
        SceneTheme theme, SceneResources resources, string draft, SceneMotion? motion)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        // A minimized window or failed preparation must also invalidate any
        // earlier not-yet-presented frame, even at the same publication.
        pending = null;
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        // Acceptance below also checks that this exact snapshot is still current.
        if (state == null || viewport.Width <= 0 || viewport.Height <= 0)
        {
            Forget();
            return null;
        }
        if (viewport.LogicalWidth != 1280 || viewport.LogicalHeight != 720 ||
            !(viewport.DpiX > 0 && viewport.DpiY > 0) ||
            !double.IsFinite(viewport.Width * viewport.DpiX) || !double.IsFinite(viewport.Height * viewport.DpiY))
            throw new ArgumentOutOfRangeException(nameof(viewport));

        if (!ReferenceEquals(last, state) || theme != lastTheme || !ReferenceEquals(resources, lastResources) ||
            DialogueChanged || (dialogue != null && layoutDpi != viewport.DpiY))
        {
            var bindings = ReferenceEquals(lastResources, resources) ? table : null;
            Forget();
            var next = SceneBuilder.Build(state, theme, resources, typography, dialogue, viewport.DpiY);
            localRevision = dialogue?.LocalRevision ?? 0;
            layoutDpi = viewport.DpiY;
            table = bindings ?? resources.Bind();
            // The common case is a static publication or a time uniform.
            // Keep the verified plan across ticks, DPI changes and resizes.
            plan = FramePlan.Compose(SceneMotion.Project(next, theme), table, resources.Format);
            content = next;
            last = state;
            lastTheme = theme;
            lastResources = resources;
        }
        var local = state.Frame(elapsed, draft);
        if (resources.BottomInset != 0)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(resources.BottomInset);
            if (!double.IsFinite(resources.BottomInset)) throw new ArgumentOutOfRangeException(nameof(resources));
            viewport = viewport with { LogicalHeight = viewport.LogicalHeight + resources.BottomInset };
        }
        var origin = viewport.ToPixels(0, 0);
        var projection = new Projection(origin.X, origin.Y, viewport.Scale * viewport.DpiX, viewport.Scale * viewport.DpiY);
        var frame = new DrawingFrame(new(state.Generation, state.Version, generation, ++number),
            projection, local.Elapsed, plan!.WithCommands(content!.At(local,
                motion == null ? plan.Commands : SceneMotion.Project(content, theme, motion))))
        {
            Width = Projection.Physical(viewport.Width, viewport.DpiX),
            Height = Projection.Physical(viewport.Height, viewport.DpiY)
        };
        if (session.Accept(state, frame.Plan)) return pending = frame;
        Forget();
        return null;
    }

    public bool TryPresent(DrawingFrame frame) => TryPresent(frame,frame);

    internal bool TryPresent(DrawingFrame frame, DrawingFrame result)
    {
        if (closed || !ReferenceEquals(pending, frame)) return false;
        pending = null;
        // A failed native submission invalidates interaction. A frozen
        // transition can transform both pictures, so neither owns input.
        var previous = accepted;
        accepted = null;
        if (!session.Submit(result, target)) return false;
        if (result.Transition == null && content is { UiRevision: > 0 })
        {
            // Animated ticks retain pointer capture. A resize, failed submit,
            // hidden window or transition starts a new uninterrupted sequence.
            long first = previous is { } prior && prior.Projection == result.Projection
                ? prior.FirstFrame : result.Id.Frame;
            accepted = new(result.Id, content.UiRevision, result.Projection, first);
        }
        return true;
    }

    private void Forget()
    {
        accepted = null;
        content = null;
        table = null;
        plan = null;
        last = null;
        lastResources = null;
        lastTheme = null;
    }

    internal void ReleaseTransition() => target.ReleaseTransition(generation);

    public void Dispose()
    {
        closed = true;
        pending = null;
        Forget();
    }
}

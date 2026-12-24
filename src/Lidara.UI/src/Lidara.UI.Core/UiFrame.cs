// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

/// <summary>One immutable presentation. Node and command arrays never refer back to components or models.</summary>
public readonly record struct UiFrame
{
    internal UiFrame(long revision, UiViewport? viewport, List<UiNode>? nodes = null, List<UiDraw>? commands = null)
    {
        Revision = revision;
        Viewport = viewport;
        Nodes = nodes == null ? Array.Empty<UiNode>() : nodes.AsReadOnly();
        Commands = commands == null ? Array.Empty<UiDraw>() : commands.AsReadOnly();
    }

    /// <summary>Starts at one for the initial empty frame.</summary>
    public long Revision { get; }

    /// <summary>Null for a revision-only receiver.</summary>
    public UiViewport? Viewport { get; }

    /// <summary>Pre-order snapshot including clipped nodes for accessibility.</summary>
    public IReadOnlyList<UiNode> Nodes { get; }

    /// <summary>Paint order. Fully clipped nodes produce no commands.</summary>
    public IReadOnlyList<UiDraw> Commands { get; }

    /// <summary>Pick the topmost enabled target in physical client pixels.</summary>
    public UiNode? Hit(double x, double y)
    {
        for (int i = Nodes.Count - 1; i >= 0; i--)
        {
            var node = Nodes[i];
            if (node.HitTest && !node.Semantics.Disabled && node.Visible.Contains(x, y)) return node;
        }
        return null;
    }
}

public sealed partial class UiRoot
{
    private UiViewport? viewport;
    private IUiTextMetrics? textMetrics;
    private long measured, arranged, lines, commands;

    /// <summary>Create a view with a host-provided single-line text measurer.</summary>
    public UiRoot(IFrameReceiver receiver, IUiTextMetrics metrics) : this(receiver) =>
        textMetrics = metrics ?? throw new ArgumentNullException(nameof(metrics));

    /// <summary>Last accepted snapshot. Resizing, losing the surface or closing clears this value.</summary>
    public UiFrame? LastPresented { get; private set; }

    /// <summary>Layout work since the view was created.</summary>
    public UiLayoutStatistics LayoutStatistics => new(measured, arranged, lines, commands);

    /// <summary>Enable layout. Zero dimensions suspend delivery until a non-empty size returns.</summary>
    public void SetViewport(UiViewport value)
    {
        value.Validate();
        Request(new(null, false, null, value));
    }

    /// <summary>Discard stale hit regions and schedule a replay on the replacement target.</summary>
    public void InvalidateSurface() => Request(new(null, false, null, Lost: true));

    private UiFrame BuildFrame()
    {
        if (viewport is not { } view || content == null) return new(revision, viewport);
        var nodes = new List<UiNode>();
        var draws = new List<UiDraw>();
        var available = view.LogicalSize;
        Measure(content, available);
        var layout = content.Visual.Layout;
        var size = new UiSize(layout.Width ?? available.Width, layout.Height ?? available.Height);
        var clip = view.Projection.Map(new(0, 0, available.Width, available.Height))
            .Intersect(new(0, 0, view.PixelWidth, view.PixelHeight));
        Arrange(content, -1, view.Projection, size, clip, false, nodes, draws);
        commands += draws.Count;
        return new(revision, viewport, nodes, draws);
    }
}

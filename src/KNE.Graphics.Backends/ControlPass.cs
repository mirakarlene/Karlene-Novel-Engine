// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;

namespace KNE.Graphics.Backends;

// Restricted to the two reference programs until the general shader stage.
internal static class ControlPass
{
    internal static System.Numerics.Vector4 Stage(DrawingFrame frame)
    {
        var p = frame.Projection;
        return new((float)p.Left, (float)p.Top, (float)(1280 * p.ScaleX), (float)(720 * p.ScaleY));
    }

    internal static float Mode(DrawingFrame frame, bool enabled)
    {
        if (frame.Commands.IsEmpty || frame.Commands[^1].Paint is not ApplyProgram filter) return 0;
        var last = frame.Commands[^1];
        if (!enabled || filter.Source != "scene" || !filter.Textures.IsEmpty || !filter.Parameters.IsEmpty || filter.Program != new Asset("negative", 1) ||
            last.Bounds != new Rect(0, 0, 1280, 720) || last.Bounds != last.Clip)
            throw new NotSupportedException("Expected a full scene filter at the end");
        return (filter.EntryPoint, filter.UsesTime) switch
        {
            ("invertScene", false) => 3,
            ("movingScene", true) => 4,
            _ => throw new NotSupportedException("Unknown filter")
        };
    }
}

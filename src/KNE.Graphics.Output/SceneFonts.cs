// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Typography;
using SkiaSharp;

namespace KNE.Graphics.Output;

// Layout and drawing share the same font lookup, shaping and glyph caches.
internal class SceneFonts(TextEngine engine) : ITextPainter, IDisposable
{
    internal TextEngine Engine { get; } = engine;
    public int Layouts => Engine.Layouts;
    public virtual void Draw(SKCanvas canvas, Rect bounds, Text text, SKPaint paint, double? sourceScale, double seconds) =>
        Engine.Draw(canvas, bounds, text, paint, sourceScale, seconds);
    public virtual void Dispose() => Engine.Dispose();
}

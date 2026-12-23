// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Typography;
using SkiaSharp;

namespace Kne.GraphicsPrototype.WindowProbe;

// Only the diagnostic host records samples. The renderer never reads WPF
// measurements. They are compared separately against the resulting layout.
internal sealed class SceneTypography : ITextPainter, IDisposable
{
    private readonly string folder;
    private readonly HashSet<(Rect,Text)> recorded = [];
    private readonly List<GlyphSample> samples = [];
    internal TextEngine Engine { get; }
    public int Layouts => Engine.Layouts;

    internal SceneTypography(string folder)
    {
        this.folder = folder;
        Engine = new(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)) { Trace = samples.Add };
    }

    public void Draw(SKCanvas canvas, Rect bounds, Text text, SKPaint paint, double? sourceScale)
    {
        if (recorded.Count < 64 && recorded.Add((bounds,text))) Engine.Describe(bounds,text);
        Engine.Draw(canvas,bounds,text,paint,sourceScale);
    }

    public void Dispose()
    {
        Engine.Dispose();
        File.WriteAllBytes(Path.Combine(folder,"glyphs.json"),JsonSerializer.SerializeToUtf8Bytes(samples));
    }
}

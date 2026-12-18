// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Numerics;
using Vector = System.Windows.Vector;

namespace KNE;

/// <summary>Scalable vector patterns with a seamless phase loop and reduced-motion support.</summary>
public sealed class AnimatedBackground : FrameworkElement
{
    public static readonly DependencyProperty PhaseProperty = DependencyProperty.Register(nameof(Phase), typeof(double), typeof(AnimatedBackground),
        new FrameworkPropertyMetadata(0d, static (owner, _) => ((AnimatedBackground)owner).UpdatePhase()));
    public double Phase { get => (double)GetValue(PhaseProperty); set => SetValue(PhaseProperty, value); }
    private GameTheme theme = new();
    private bool motion = true;
    internal bool IsAnimating => IsVisible && motion && quality != "low" && theme.Pattern && theme.PatternStyle is not ("none" or "ornament");
    private readonly GraphicsFrameClock clock;
    private GraphicsLayer? graphics;
    private string quality = "high";
    private GraphicsFrame? preparedFrame;
    private (double Width, double Height, double RasterScale) preparedSize;
    private double viewportScale = 1;
    private ImageDrawing? atlasImage;
    private DrawingGroup? atlasDrawing;
    private TranslateTransform? atlasOffset;
    private DrawingGroup? fallbackDrawing;
    private TranslateTransform? fallbackOffset;
    private Size fallbackSize;
    private BitmapSource? shaderAtlas;
    private (Size Size, double Scale) shaderAtlasRevision;
    public AnimatedBackground()
    {
        IsHitTestVisible = false;
        clock = new(this, Step, primary: true, hasMotion: () => IsAnimating);
        Loaded += (_, _) =>
        {
            Start();
            // WPF can draw the fallback before Loaded. Moving its retained transform
            // never calls OnRender again, so request one pass for the native atlas.
            if (graphics == null && GraphicsEnvironment.ResolveSettings(this).PrepareDecorations)
                InvalidateVisual();
        };
        Unloaded += (_, _) => { graphics?.Dispose(); graphics = null; preparedFrame = null; ForgetAtlasDrawing(); };
        IsVisibleChanged += (_, args) => { if (args.NewValue is false) { preparedFrame = null; ForgetAtlasDrawing(); } };
    }
    public void Configure(GameTheme value, bool animate)
    {
        theme = value; motion = animate && value.AnimationEnabled; preparedFrame = null;
        ForgetAtlasDrawing();
        InvalidateVisual(); Start();
    }
    private void Start()
    {
        BeginAnimation(PhaseProperty, null); Phase = 0;
        clock.Refresh();
    }
    internal void SetQuality(string value)
    {
        if (quality == value) return;
        quality = value; preparedFrame = null; ForgetAtlasDrawing(); InvalidateVisual();
        clock.Refresh();
    }
    internal void SetViewportScale(double scale)
    {
        if (viewportScale == scale) return;
        viewportScale = scale;
        preparedFrame = null;
        ForgetAtlasDrawing();
        InvalidateVisual();
    }
    internal void Step(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (motion && quality != "low" && theme.Pattern && theme.PatternStyle is not ("none" or "ornament"))
            Phase = (Phase + Math.Min(.05, seconds) * Math.Tau * theme.AnimationSpeed / 12) % Math.Tau;
    }
    public static double WaveY(double x, double width, double baseline, double amplitude, double phase) =>
        baseline + amplitude * Math.Sin(x / Math.Max(width, 1) * 4 * Math.PI + phase);
    private Rect WaveBounds => new(-Phase / Math.Tau * ActualWidth / 2, 0, ActualWidth * 1.5, ActualHeight);
    private Rect AtlasBounds => theme.PatternStyle == "waves" ? WaveBounds
        : new Rect(-60 + Phase / Math.Tau * 60, -60 + Phase / Math.Tau * 60, ActualWidth + 120, ActualHeight + 120);

    private void UpdatePhase()
    {
        var offset = atlasOffset ?? fallbackOffset;
        if (offset == null) InvalidateVisual();
        else
        {
            var bounds = AtlasBounds;
            offset.X = bounds.X;
            offset.Y = bounds.Y;
        }
    }
    private void ForgetAtlasDrawing()
    {
        atlasImage = null;
        atlasDrawing = null;
        atlasOffset = null;
        fallbackDrawing = null;
        fallbackOffset = null;
        ReleaseShaderAtlas();
    }
    internal void ReleaseShaderAtlas() => shaderAtlas = null;

    internal bool TryGetWaveAtlas(int targetWidth, int targetHeight, long budget, out BitmapSource? atlas, out Rect bounds)
    {
        atlas = null;
        bounds = WaveBounds;
        if (theme.PatternStyle != "waves" || !IsAnimating || ActualWidth < 1 || ActualHeight < 1) return false;
        if (GraphicsEnvironment.ResolveSettings(this).PrepareDecorations)
        {
            atlas = graphics?.Bitmap;
            return atlas != null && (long)atlas.PixelWidth * atlas.PixelHeight * 4 <= budget;
        }

        // A shader samples a frozen copy of one wave pattern, so moving waves
        // remain renderable without capturing the WPF tree on every frame.
        // Match the shader's raster scale and prepare it only on first use.
        double scale = Math.Min(targetWidth / ActualWidth, targetHeight / ActualHeight);
        int width = Math.Max(1, (int)Math.Ceiling(bounds.Width * scale));
        int height = Math.Max(1, (int)Math.Ceiling(bounds.Height * scale));
        long bytes = (long)width * height * 4;
        if (bytes > budget) return false;
        var revision = (RenderSize, scale);
        if (shaderAtlas == null || shaderAtlasRevision != revision)
        {
            using var timing = RuntimeProfile.Measure("wpf.shader.wave-atlas", bytes: bytes);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                dc.PushOpacity(0.28);
                DrawFallbackPattern(dc, bounds.Width, bounds.Height);
                dc.Pop();
            }
            var bitmap = new RenderTargetBitmap(width, height, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            shaderAtlas = bitmap;
            shaderAtlasRevision = revision;
        }
        atlas = shaderAtlas;
        return true;
    }
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (Window.GetWindow(this)?.WindowState == WindowState.Minimized) return;
        if (!theme.Pattern || theme.PatternStyle is "none" or "ornament" || ActualWidth < 1 || ActualHeight < 1) return;
        if (IsLoaded && IsVisible && Window.GetWindow(this)?.IsVisible == true &&
            GraphicsEnvironment.ResolveSettings(this).PrepareDecorations)
        {
            if (graphics == null || graphics.IsDisposed)
            {
                graphics = new(this);
                graphics.Released += () => { ForgetAtlasDrawing(); InvalidateVisual(); };
            }
            var size = (Width: ActualWidth, Height: ActualHeight, RasterScale: VisualTreeHelper.GetDpi(this).DpiScaleX * viewportScale);
            if (preparedFrame == null || preparedSize != size)
            {
                using var timing = RuntimeProfile.Measure("wpf.atlas.geometry", theme.PatternStyle);
                preparedFrame = CreateFrame(size.RasterScale);
                preparedSize = size;
            }
            if (graphics.TryGetBitmap(() => preparedFrame, preparedFrame, out var bitmap))
            {
                fallbackDrawing = null;
                fallbackOffset = null;
                var clipBounds = new Rect(RenderSize);
                if (atlasImage?.ImageSource != bitmap || atlasDrawing?.ClipGeometry is not RectangleGeometry clip || clip.Rect != clipBounds)
                {
                    clip = new RectangleGeometry(clipBounds);
                    clip.Freeze();
                    var bounds = AtlasBounds;
                    // Keep the atlas and its dimensions in the retained drawing.
                    // Only the translation changes between composition frames.
                    atlasImage = new ImageDrawing(bitmap, new Rect(bounds.Size));
                    atlasImage.Freeze();
                    atlasOffset = new TranslateTransform(bounds.X, bounds.Y);
                    var translated = new DrawingGroup { Transform = atlasOffset };
                    translated.Children.Add(atlasImage);
                    atlasDrawing = new DrawingGroup { ClipGeometry = clip };
                    atlasDrawing.Children.Add(translated);
                }
                dc.DrawDrawing(atlasDrawing);
                return;
            }
        }
        else if (graphics != null)
        {
            graphics.Dispose();
            graphics = null;
            preparedFrame = null;
        }
        atlasImage = null;
        atlasDrawing = null;
        atlasOffset = null;
        if (fallbackDrawing == null || fallbackSize != RenderSize)
            BuildFallbackDrawing();
        dc.DrawDrawing(fallbackDrawing);
    }

    private void BuildFallbackDrawing()
    {
        using var timing = RuntimeProfile.Measure("wpf.fallback.geometry", theme.PatternStyle);
        var bounds = AtlasBounds;
        // A phase shift translates each periodic pattern. Retain the vector drawing
        // across frames and extend it past the clip for one full phase of motion.
        var pattern = new DrawingGroup();
        using (var dc = pattern.Open()) DrawFallbackPattern(dc, bounds.Width, bounds.Height);
        pattern.Freeze();
        var clip = new RectangleGeometry(new Rect(RenderSize));
        clip.Freeze();
        fallbackOffset = new TranslateTransform(bounds.X, bounds.Y);
        var translated = new DrawingGroup { Transform = fallbackOffset };
        translated.Children.Add(pattern);
        fallbackDrawing = new DrawingGroup { ClipGeometry = clip, Opacity = 0.28 };
        fallbackDrawing.Children.Add(translated);
        fallbackSize = RenderSize;
    }

    private void DrawFallbackPattern(DrawingContext dc, double width, double height)
    {
        var ink = new SolidColorBrush((Color)ColorConverter.ConvertFromString(theme.PatternColor));
        ink.Freeze();
        var pen = new Pen(ink, 1.5);
        pen.Freeze();
        if (theme.PatternStyle == "waves")
        {
            int steps = quality == "high" ? 150 : quality == "medium" ? 90 : 45;
            for (int row = 0; row < 9; row++)
            {
                var geometry = new StreamGeometry();
                using (var path = geometry.Open())
                {
                    double baseline = (row - 0.5) * ActualHeight / 7;
                    path.BeginFigure(new Point(0, WaveY(0, ActualWidth, baseline, theme.WaveAmplitude, row * 0.5)), false, false);
                    for (int step = 1; step <= steps; step++)
                    {
                        double x = step * width / steps;
                        path.LineTo(new Point(x, WaveY(x, ActualWidth, baseline, theme.WaveAmplitude, row * 0.5)), true, false);
                    }
                }
                geometry.Freeze(); dc.DrawGeometry(null, pen, geometry);
            }
        }
        else
        {
            for (double x = 0; x < width; x += 60)
                for (double y = 0; y < height; y += 60)
                    if (theme.PatternStyle == "dots") dc.DrawEllipse(ink, null, new Point(x, y), 2.5, 2.5);
                    else { dc.DrawLine(pen, new Point(x, y), new Point(x + 60, y)); dc.DrawLine(pen, new Point(x, y), new Point(x, y + 60)); }
        }
    }
    private GraphicsFrame CreateFrame(double rasterScale)
    {
        var vertices = new List<GraphicsVertex>(6000);
        Color ink = (Color)ColorConverter.ConvertFromString(theme.PatternColor);
        float alpha = ink.A / 255f * .28f;
        var color = new Vector4(ink.R / 255f * alpha, ink.G / 255f * alpha, ink.B / 255f * alpha, alpha);
        void Triangle(Point a, Point b, Point c)
        {
            vertices.Add(new(new((float)(a.X * rasterScale), (float)(a.Y * rasterScale)), Vector2.Zero, color));
            vertices.Add(new(new((float)(b.X * rasterScale), (float)(b.Y * rasterScale)), Vector2.Zero, color));
            vertices.Add(new(new((float)(c.X * rasterScale), (float)(c.Y * rasterScale)), Vector2.Zero, color));
        }
        void Line(Point a, Point b)
        {
            Vector v = b - a; if (v.Length < .001) return;
            var n = new Vector(-v.Y, v.X); n.Normalize(); n *= .75;
            Triangle(a + n, b + n, b - n); Triangle(a + n, b - n, a - n);
        }
        if (theme.PatternStyle == "waves")
        {
            int steps = quality == "high" ? 150 : quality == "medium" ? 90 : 45;
            for (int row = 0; row < 9; row++)
            {
                double baseline = (row - .5) * ActualHeight / 7;
                Point previous = new(0, WaveY(0, ActualWidth, baseline, theme.WaveAmplitude, row * .5));
                for (int step = 1; step <= steps; step++) { double x = step * ActualWidth * 1.5 / steps; Point next = new(x, WaveY(x, ActualWidth, baseline, theme.WaveAmplitude, row * .5)); Line(previous, next); previous = next; }
            }
        }
        else
        {
            for (double x = 0; x < ActualWidth + 120; x += 60)
                for (double y = 0; y < ActualHeight + 120; y += 60)
                    if (theme.PatternStyle == "dots")
                    { for (int i = 0; i < 12; i++) Triangle(new(x, y), new(x + 2.5 * Math.Cos(i * Math.Tau / 12), y + 2.5 * Math.Sin(i * Math.Tau / 12)), new(x + 2.5 * Math.Cos((i + 1) * Math.Tau / 12), y + 2.5 * Math.Sin((i + 1) * Math.Tau / 12))); }
                    else { Line(new(x, y), new(x + 60, y)); Line(new(x, y), new(x, y + 60)); }
        }
        double width = theme.PatternStyle == "waves" ? ActualWidth * 1.5 : ActualWidth + 120;
        double height = theme.PatternStyle == "waves" ? ActualHeight : ActualHeight + 120;
        return new(Math.Max(1, (int)Math.Ceiling(width * rasterScale)), Math.Max(1, (int)Math.Ceiling(height * rasterScale)), [], vertices);
    }
}

public static class ThemePalettes
{
    public static readonly string[] Names = new[] { "violet", "custom" }.Concat(EditorTheme.BuiltInThemes.Select(t => t.Id)).Distinct().ToArray();
    public static void Apply(GameTheme theme, string palette)
    {
        var colors = palette switch
        {
            "violet" => new[] { "#FF201134", "#FF704697", "#FFD3ACFF", "#EB3C2654" },
            "ocean" => new[] { "#FF0D2435", "#FF368AA3", "#FFA5E9FF", "#EB21475C" },
            "rose" => new[] { "#FF321824", "#FF9F5677", "#FFFFB8D4", "#EB562C40" },
            "forest" => new[] { "#FF122A24", "#FF4B9178", "#FFBBE5C2", "#EB284D40" },
            "amber" => new[] { "#FF30251A", "#FFA98748", "#FFFFDCA1", "#EB52402A" },
            "custom" => null,
            _ => null
        };
        if (colors == null && palette != "custom")
        {
            if (!Names.Contains(palette)) throw new ArgumentException("Неизвестная палитра.");
            GamePalette.Apply(theme, new ScreenLayouts(), palette); return;
        }
        theme.Palette = palette;
        if (colors == null) return;
        theme.BackgroundColor = colors[0]; theme.PatternColor = colors[1]; theme.AccentColor = colors[2]; theme.ButtonColor = colors[3];
        theme.Dialogue.SpeakerColor = colors[2]; theme.Dialogue.BorderColor = colors[1]; theme.Dialogue.BackgroundColor = colors[0];
    }
}

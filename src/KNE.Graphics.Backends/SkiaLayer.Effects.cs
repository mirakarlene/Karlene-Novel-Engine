// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace KNE.Graphics.Backends;

internal sealed partial class SkiaLayer
{
    internal static bool ProjectPass(DrawingFrame frame)
    {
        if (frame.Plan.Passes.Length > 1)
            foreach (var pass in frame.Plan.Passes)
                if (frame.Commands[pass.First].Paint is ApplyProgram { EntryPoint: EffectKernel.Entry }) return true;
        return false;
    }

    private static string Target(string layer) => layer switch
    {
        "base" or "theme" or "background" or "pattern" => "background",
        "title" or "dialogue" => "ui",
        "sprite" => layer,
        _ when layer.StartsWith("overlay:") || layer.StartsWith("main:") || layer.StartsWith("plugin:") =>
            "screen:" + layer[(layer.IndexOf(':')+1)..],
        _ => ""
    };

    private void DrawFiltered(GRContext context, SKCanvas canvas, DrawingFrame frame, Func<Asset,SKImage> image, DeviceResources resources, EffectLibrary programs)
    {
        var p = frame.Projection;
        var origin = screenOrigin?.Invoke() ?? default;
        var commands = frame.Commands;
        int first = 0;
        while (commands[first].Paint is not ApplyProgram) first++;
        int end = first;
        var chains = new Dictionary<string,List<ApplyProgram>>(StringComparer.OrdinalIgnoreCase);
        while (end < commands.Length && commands[end].Paint is ApplyProgram fx)
        {
            if (!chains.TryGetValue(fx.Source,out var queue)) chains.Add(fx.Source,queue = []);
            queue.Add(fx);
            end++;
        }

        // Resolve child targets inside their parent, then apply the parent
        // chain. The script overlay, timer and HUD are outside SceneArea.
        SKRect stage = SKRect.Create(1280,720);
        if (chains.TryGetValue("scene",out var scene))
            Chain(canvas,stage,scene,c => Layers(c,0,first));
        else Layers(canvas,0,first);
        Layers(canvas,end,commands.Length);

        void Layers(SKCanvas parent, int begin, int stop)
        {
            for (int i = begin; i < stop;)
            {
                string key = Target(commands[i].Layer);
                int j = i+1;
                while (j < stop && Target(commands[j].Layer) == key) j++;
                if (chains.TryGetValue(key,out var effects))
                {
                    var area = stage;
                    if (key == "sprite" && commands[i].Paint is Image sprite)
                    {
                        area = Bounds(commands[i].Bounds);
                        if (sprite.Angle != 0)
                            area = SKMatrix.CreateRotationDegrees((float)sprite.Angle,area.MidX,area.MidY).MapRect(area);
                    }
                    if (!area.IsEmpty) Chain(parent,area,effects,c => PaintRange(c,frame,i,j,image,p));
                }
                else PaintRange(parent,frame,i,j,image,p,frame.Projection.SourceScale != null && p.SourceScale == null);
                i = j;
            }
        }

        void Chain(SKCanvas parent, SKRect bounds, List<ApplyProgram> filters, Action<SKCanvas> draw)
        {
            var pixels = p.Pixels(new(bounds.Left,bounds.Top,bounds.Width,bounds.Height));
            var area = Bounds(pixels);
            area.Offset(origin.X,origin.Y);
            int w = Math.Max(1,checked((int)Math.Round(pixels.Width)));
            int h = Math.Max(1,checked((int)Math.Round(pixels.Height)));
            // A capture may project a physical shader target into a smaller
            // client. Render *and filter* on the original grid before the
            // final linear resolve. The fractional crop affects the texture
            // extent only, never the positions of glyphs or panel edges.
            double? sourceScale = filters == scene ? p.SourceScale : null;
            if (sourceScale is double scale)
            {
                w = Math.Max(1,checked((int)(bounds.Width*scale)));
                h = Math.Max(1,checked((int)(bounds.Height*scale)));
                area = SKRect.Create(w,h);
            }
            var info = new SKImageInfo(w,h,SKColorType.Rgba8888,SKAlphaType.Premul);

            // Lease distinct targets from the device budget. Delay the
            // second lease until child layers have returned theirs.
            // Only a single scene filter leaves its input untouched. Child
            // filters can change with time and ping-pong passes overwrite it.
            bool cache = chains.Count == 1 && filters.Count == 1 && filters == scene &&
                filters[0].UsesTime && ReferenceEquals(programs,Effects);
            using var a = resources.Scratch(context,info,cache ? frame : null,out bool cached);
            var source = a.Value;
            if (!cached)
            {
                var layer = source.Canvas;
                layer.Clear(SKColors.Transparent);
                var output = p;
                int saved = layer.SaveCount;
                layer.Save();
                try
                {
                    if (sourceScale is double dpi)
                    {
                        layer.Scale((float)dpi);
                        p = new(0,0,dpi,dpi);
                    }
                    else layer.Scale(w/bounds.Width,h/bounds.Height);
                    layer.Translate(-bounds.Left,-bounds.Top);
                    draw(layer);
                }
                finally { p = output; layer.RestoreToCount(saved); }
                if (cache) resources.RememberSource(frame,source);
            }

            // Release each snapshot before reusing its surface for output.
            using var b = resources.Scratch(context,info);
            var destination = b.Value;
            foreach (var filter in filters)
            {
                using var input = source.Snapshot();
                Faults?.Step("apply");
                // Ganesh batches work across targets. Only in the pass probe,
                // flush dependencies before tagging the filter's render pass.
                // Neither flush waits for the device or reads back pixels.
                var trace = TraceFilter;
                if (trace != null)
                {
                    source.Flush(false, false);
                    trace(true);
                }
                try
                {
                    programs.Filter(destination.Canvas,input,filter,frame.Time,area);
                    if (trace != null) destination.Flush(false, false);
                }
                finally { trace?.Invoke(false); }
                (source,destination) = (destination,source);
            }
            using var result = source.Snapshot();
            if (sourceScale != null)
                ResolveProjection(parent,result,bounds,commands[0] is { Layer: "base", Paint: Rectangle bg } ? bg.Argb : 0u);
            else parent.DrawImage(result,bounds,new SKSamplingOptions(SKFilterMode.Linear));
        }
    }

    // The projected WPF client clips the bitmap to SceneArea and
    // GameStage to the viewport. The stage colour remains visible
    // underneath partial coverage, including in the letterbox columns.
    private SKRuntimeEffect? projection;
    private void ResolveProjection(SKCanvas canvas, SKImage image, SKRect bounds, uint? background, double opacity = 1)
    {
        projection ??= SKRuntimeEffect.CreateShader("""
            uniform shader bitmap;
            uniform float4 clip;
            uniform float4 mapping;
            uniform float4 background;
            uniform float opacity;
            uniform float stage;
            half4 main(float2 p) {
                float2 coverage = clamp(min(p-clip.xy,clip.zw-p)+.5,0.,1.);
                float a = coverage.x * coverage.y;
                // WPF walks the source with a 16.16 inverse transform
                // and uses the top eight fraction bits as bilinear weights.
                // Use integer products before extracting the fraction.
                // Single precision loses low bits at typical client widths.
                int2 fixedPos = int2(p)*int2(mapping.zw)+int2(mapping.xy);
                float2 pos = floor(float2(fixedPos)/256.)/256.;
                float2 tl = floor(pos)+.5;
                float2 weight = fract(pos);
                float4 c0 = mix(float4(bitmap.eval(tl)),float4(bitmap.eval(tl+float2(1,0))),weight.x);
                float4 c1 = mix(float4(bitmap.eval(tl+float2(0,1))),float4(bitmap.eval(tl+float2(1,1))),weight.x);
                float4 color = floor(mix(c0,c1,weight.y)*255.+.50001)/255.;
                if (stage == 0.) return half4(color*(a*opacity));
                return half4((color+background*(1.-color.a*a))*a*a);
            }
            """,out string error) ?? throw new InvalidDataException(error);
        using var sample = image.ToShader(SKShaderTileMode.Clamp,SKShaderTileMode.Clamp,
            new SKSamplingOptions(SKFilterMode.Nearest));
        var dst = canvas.TotalMatrix.MapRect(bounds);
        var c = new SKColor(background ?? 0);
        float alpha = c.Alpha/255f;
        static float Fixed(double x) => (float)Math.Round(x*65536);
        double sx = image.Width/(double)dst.Width, sy = image.Height/(double)dst.Height;
        var args = new SKRuntimeEffectUniforms(projection)
        {
            ["mapping"] = new float[] { Fixed((.5-dst.Left)*sx-.5),Fixed((.5-dst.Top)*sy-.5),Fixed(sx),Fixed(sy) },
            ["clip"] = new float[] { Snap(dst.Left),Snap(dst.Top),Snap(dst.Right),Snap(dst.Bottom) },
            ["opacity"] = (float)opacity,
            ["stage"] = background.HasValue ? 1f : 0f,
            ["background"] = new float[] { c.Red*alpha/255,c.Green*alpha/255,c.Blue*alpha/255,alpha }
        };
        var inputs = new SKRuntimeEffectChildren(projection) { ["bitmap"] = sample };
        using var shader = projection.ToShader(args,inputs);
        using var fill = new SKPaint { Shader = shader };
        canvas.Save();
        try
        {
            canvas.ResetMatrix();
            canvas.DrawRect(new SKRect(MathF.Floor(dst.Left),MathF.Floor(dst.Top),
                MathF.Ceiling(dst.Right),MathF.Ceiling(dst.Bottom)),fill);
        }
        finally { canvas.Restore(); }
    }

    // In a filtered composition the native quad pass cannot paint the
    // backdrop ahead of the layer. Mirror Scene.frag in the same GPU pass.
    private SKRuntimeEffect? backdrop;
    private void PatternFill(SKCanvas canvas, Draw draw, Pattern pattern, Projection projection)
    {
        backdrop ??= SKRuntimeEffect.CreateShader("""
            uniform float4 style;
            uniform float4 ink;
            half4 main(float2 point) {
                float edge = 1000.0;
                if (style.x == 0) {
                    float phase = (point.x/640.0 + style.y)*6.28318530718;
                    float row = floor(point.y*7.0/720.0+1.0);
                    for (int j=-1;j<=1;++j) {
                        float i = clamp(row+float(j),0.0,8.0);
                        float y = (i-.5)*720.0/7.0 + style.z*sin(phase+i*.5);
                        edge = min(edge,abs(point.y-y)-.75);
                    }
                } else {
                    float2 d = abs(mod(point-style.y*60.0+30.0,60.0)-30.0);
                    edge = style.x == 1 ? length(d)-2.5 : min(d.x,d.y)-.75;
                }
                return half4(ink*clamp(.5-edge*style.w,0.0,1.0));
            }
            """,out string error) ?? throw new InvalidDataException(error);
        var c = new SKColor(pattern.Argb);
        float a = c.Alpha/255f*(float)draw.Opacity;
        using var shader = backdrop.ToShader(new SKRuntimeEffectUniforms(backdrop)
        {
            ["style"] = new float[] { (float)pattern.Kind,(float)pattern.Phase,(float)pattern.Amplitude,(float)projection.ScaleY },
            ["ink"] = new float[] { c.Red*a/255,c.Green*a/255,c.Blue*a/255,a }
        });
        using var fill = new SKPaint { Shader = shader };
        canvas.DrawRect(Bounds(draw.Bounds),fill);
    }
}

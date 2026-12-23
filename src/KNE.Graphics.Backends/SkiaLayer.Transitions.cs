// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using SkiaSharp;

namespace KNE.Graphics.Backends;

// Owned by DeviceResources, never by a session or by a shared text painter.
// Return leases before retiring the target pool or abandoning its context.
internal sealed class TransitionPictures
{
    internal readonly Dictionary<DrawingFrame,DeviceResources.Entry<SKSurface>> Frames =
        new(ReferenceEqualityComparer.Instance);
    internal readonly EffectLibrary Programs = new();
    internal SKImageInfo Size;
    internal long Owner;
    internal int Builds;
    internal void Clear()
    {
        if (Frames.Count == 0 && Size.Width == 0) return;
        foreach (var target in Frames.Values) target.Dispose();
        Frames.Clear();
        Programs.Dispose();
        Size = default;
    }
}

internal sealed partial class SkiaLayer
{
    // A block is an area average, not one sample at the cell centre.
    // Two separable passes avoid quadratic work and differences between
    // drivers when constructing mip levels of odd-sized images.
    private SKRuntimeEffect? average;
    private void Average(SKImage source, SKSurface output, bool horizontal, int width, int height)
    {
        average ??= SKRuntimeEffect.CreateShader("""
            uniform shader picture;
            uniform float2 axis;
            uniform float scale;
            half4 main(float2 p) {
                float pos = dot(p,axis);
                float left = (pos-.5)*scale;
                float right = left+scale;
                // WPF's Fant reduction samples the first partial pixel at
                // the fractional edge. Distribute that width between its
                // two neighbours; the remaining pixels use box weights.
                float fraction = fract(left);
                float carry = fraction*(1-fraction);
                float4 sum = float4(0);
                for (int i=0;i<98;++i) {
                    float s = floor(left)+float(i);
                    if (s >= right) break;
                    float weight = min(s+1,right)-max(s,left);
                    if (i==0) weight -= carry;
                    if (i==1) weight += carry;
                    sum += picture.eval(p + axis*(s+.5-pos))*weight;
                }
                return half4(sum/scale);
            }
            """,out string error) ?? throw new InvalidDataException(error);
        using var sample = source.ToShader(SKShaderTileMode.Clamp,SKShaderTileMode.Clamp,new SKSamplingOptions(SKFilterMode.Nearest));
        var uniforms = new SKRuntimeEffectUniforms(average)
        {
            ["axis"] = horizontal ? new SKPoint(1,0) : new SKPoint(0,1),
            ["scale"] = horizontal ? (float)source.Width/width : (float)source.Height/height
        };
        using var shader = average.ToShader(uniforms,new SKRuntimeEffectChildren(average) { ["picture"] = sample });
        using var paint = new SKPaint { Shader=shader, BlendMode=SKBlendMode.Src };
        output.Canvas.DrawRect(0,0,width,height,paint);
    }

    // The WPF bitmap scaler truncates the subpixel fraction to eight
    // bits before bilinear interpolation. Keep this only on the scaled
    // bitmap path. Normal scenes are rendered at their target resolution.
    private SKRuntimeEffect? resample;
    private SKShader BitmapSampler(SKImage image, int width, int height, float left = 0, float top = 0)
    {
        resample ??= SKRuntimeEffect.CreateShader("""
            uniform shader picture;
            uniform float2 scale;
            uniform float2 offset;
            float4 texel(float2 p) { return floor(float4(picture.eval(p))*255+.5); }
            half4 main(float2 p) {
                float2 pos = (p-offset)*scale-.5;
                float2 origin = floor(pos)+.5;
                float2 f = floor(fract(pos)*256)/256;
                float4 top = mix(texel(origin),texel(origin+float2(1,0)),f.x);
                float4 bottom = mix(texel(origin+float2(0,1)),texel(origin+1),f.x);
                return half4(floor(mix(top,bottom,f.y)+.5)/255);
            }
            """,out string error) ?? throw new InvalidDataException(error);
        using var sample = image.ToShader(SKShaderTileMode.Clamp,SKShaderTileMode.Clamp,new SKSamplingOptions(SKFilterMode.Nearest));
        var uniforms = new SKRuntimeEffectUniforms(resample) { ["scale"] = new SKPoint((float)image.Width/width,(float)image.Height/height),
            ["offset"] = new SKPoint(left,top) };
        return resample.ToShader(uniforms,new SKRuntimeEffectChildren(resample) { ["picture"] = sample });
    }

    private void ScaleBitmap(SKCanvas canvas, SKImage image, int width, int height)
    {
        using var shader = BitmapSampler(image,width,height);
        using var brush = new SKPaint { Shader = shader };
        canvas.DrawRect(0,0,width,height,brush);
    }

    private static SKImage? Original(DrawingFrame picture,Func<Asset,SKImage> image)
    {
        var stage = new Rect(0,0,1280,720);
        return picture.Transition == null &&
            picture.Commands is [{ Paint: Image { Angle: 0 } still, Opacity: 1, GroupOpacity: 1 } item] &&
            item.Bounds == stage && item.Clip == stage ? image(still.Texture) : null;
    }

    // One analytic coverage pass for the entire grid. Accumulate the
    // adjacent cells too: two disjoint tiles can cover the same pixel
    // near the end. Separate source-over draws would leave dark seams.
    private SKRuntimeEffect? tiles;
    private void Grid(SKCanvas canvas, SKShader back, SKShader front, int w, int h, int rows, float progress)
    {
        tiles ??= SKRuntimeEffect.CreateShader("""
            uniform shader previous;
            uniform shader next;
            uniform float2 cell;
            uniform float2 inset;
            uniform float2 extent;
            uniform float opacity;
            float2 edge(float2 p) { return ceil(floor(p*16+.5)*.5)*.125; }
            half4 main(float2 p) {
                float t = opacity;
                if (t < 0) {
                    float2 index = floor(p/cell);
                    float2 coverage = float2(0);
                    for (int i=-1;i<=1;i++) {
                        float2 start = (index+float(i)+inset)*cell;
                        coverage += max(float2(0),min(p+.5,edge(start+extent*cell))-max(p-.5,edge(start)));
                    }
                    t = coverage.x*coverage.y;
                }
                // Round each premultiplied contribution separately as in
                // WPF's byte compositor. A single rounded mix loses edges
                // when both inputs have a half-byte fractional component.
                float4 a = floor(float4(previous.eval(p))*255+.5);
                float4 b = floor(float4(next.eval(p))*255+.5);
                return half4((floor(a*(1-t)+.5)+floor(b*t+.5))/255);
            }
            """,out string error) ?? throw new InvalidDataException(error);
        float gap = rows == 1 ? 0 : (1-progress)/2;
        var uniforms = new SKRuntimeEffectUniforms(tiles)
        {
            ["cell"] = new SKPoint(w/12f,(float)h/Math.Max(rows,1)),
            ["inset"] = new SKPoint(gap,gap),
            ["extent"] = new SKPoint(progress,1-2*gap),
            ["opacity"] = rows == 0 ? progress : -1f
        };
        using var shader = tiles.ToShader(uniforms,new SKRuntimeEffectChildren(tiles) { ["previous"]=back,["next"]=front });
        using var brush = new SKPaint { Shader = shader, BlendMode = SKBlendMode.Src };
        canvas.DrawRect(0,0,w,h,brush);
    }

    private void DrawTransition(GRContext context, SKCanvas canvas, DrawingFrame frame,
        Func<Asset,SKImage> image, DeviceResources resources)
    {
        var mix = frame.Transition!;
        var cache = resources.Pictures;
        var projection = frame.Projection;
        int w = Math.Max(1,checked((int)Math.Round(1280*projection.ScaleX)));
        int h = Math.Max(1,checked((int)Math.Round(720*projection.ScaleY)));
        var info = new SKImageInfo(w,h,SKColorType.Rgba8888,SKAlphaType.Premul);
        if (cache.Size != info || cache.Owner != frame.Id.Surface) cache.Clear();
        cache.Owner = frame.Id.Surface;
        cache.Size = info;
        var frames = cache.Frames;
        bool vk = context.Backend == GRBackend.Vulkan;
        using var black = new SKPaint { Color = SKColors.Black };
        try
        {
            Prepare(mix.Back?.Picture);
            Prepare(mix.Front?.Picture);
            canvas.ClipRect(SKRect.Create(1280,720));
            canvas.Scale(1280f/w,720f/h);
            Faults?.Step("transition");
            Composite(canvas,mix);
            foreach (var key in frames.Keys.ToArray()) ReleaseChild(key);
        }
        catch
        {
            // Neither partially painted surfaces nor shader bindings survive
            // a failed attempt. The caller still owns both CPU descriptions.
            cache.Clear();
            throw;
        }

        void ReleaseChild(DrawingFrame? key)
        {
            if (key == null || ReferenceEquals(mix.Back?.Picture,key) || ReferenceEquals(mix.Front?.Picture,key)) return;
            if (frames.Remove(key,out var lease)) lease.Dispose();
        }

        void Prepare(DrawingFrame? picture)
        {
            if (picture == null || frames.ContainsKey(picture)) return;
            // Each interruption adds one older composite. Replay bottom-up
            // after device loss without recursive calls or one GPU allocation
            // per interruption. A replacement normally hits both children.
            var stack = new Stack<DrawingFrame>();
            stack.Push(picture);
            while (stack.TryPeek(out var part))
            {
                if (part.Id.Session != frame.Id.Session || part.Id.Surface != frame.Id.Surface || part.Plan.Project != frame.Plan.Project)
                    throw new InvalidDataException("Stale transition picture");
                var older = part.Transition;
                if (older?.Back?.Picture is {} back && !frames.ContainsKey(back)) { stack.Push(back); continue; }
                if (older?.Front?.Picture is {} front && !frames.ContainsKey(front)) { stack.Push(front); continue; }
                stack.Pop();
                var lease = resources.Scratch(context,info);
                frames.Add(part,lease);
                var c = lease.Value.Canvas;
                int original = c.SaveCount;
                c.Save();
                try
                {
                    if (older != null)
                    {
                        Composite(c,older);
                        ReleaseChild(older.Back?.Picture);
                        ReleaseChild(older.Front?.Picture);
                    }
                    else
                    {
                        resources.Validate(part.Plan);
                        c.Clear(SKColors.Black);
                        var p = new Projection(0,0,w/1280d,h/720d);
                        c.Scale((float)p.ScaleX,(float)p.ScaleY);
                        if (Original(part,image) is {} bitmap && (bitmap.Width != w || bitmap.Height != h))
                        {
                            c.ResetMatrix();
                            ScaleBitmap(c,bitmap,w,h);
                        }
                        else if (ProjectPass(part))
                        {
                            // A previous visit may have already left the live
                            // program cache. Rebuild from its frozen revision.
                            using var saved = new EffectLibrary();
                            saved.Publish([..part.Plan.Kernels.Values],vk,part.Plan.Result.Format,()=>true);
                            saved.Validate(part,vk);
                            DrawFiltered(context,c,part with { Projection = p },image,resources,saved);
                        }
                        else PaintRange(c,part,0,part.Commands.Length,image,p);
                    }
                    cache.Builds++;
                }
                finally { c.RestoreToCount(original); }
            }
        }

        void Composite(SKCanvas c, FrameTransition value)
        {
            static bool Full(TransitionPlane plane) => plane.Bounds == new Rect(0,0,1,1) &&
                plane.Clips.IsEmpty && plane.PixelBlock == 0 && plane.Kernel == null;
            if (value.Front is {} grid && (grid.TileRows > 0 ||
                value.Back is { Opacity: 1, TileRows: 0 } back && Full(back) && grid.Opacity < 1 && Full(grid)))
            {
                using var a = value.Back?.Picture is {} before ? frames[before].Value.Snapshot() : null;
                using var b = grid.Picture is {} after ? frames[after].Value.Snapshot() : null;
                using var from = a?.ToShader() ?? SKShader.CreateColor(SKColors.Black);
                using var to = b?.ToShader() ?? SKShader.CreateColor(SKColors.Black);
                Grid(c,from,to,w,h,grid.TileRows,(float)(grid.TileRows == 0 ? grid.Opacity : value.Progress));
                return;
            }
            c.DrawRect(0,0,w,h,black);
            Plane(c,value.Back,value.Progress);
            Plane(c,value.Front,value.Progress);
        }

        SKRect Physical(Rect r) => SKRect.Create((float)(r.X*w),(float)(r.Y*h),(float)(r.Width*w),(float)(r.Height*h));

        void Plane(SKCanvas c, TransitionPlane? plane, double progress)
        {
            if (plane == null || plane.Opacity <= 0 || plane.Bounds.Width <= 0 || plane.Bounds.Height <= 0) return;
            int original = c.SaveCount;
            c.Save();
            try
            {
                var dest = Physical(plane.Bounds);

                using var source = plane.Picture == null ? null : frames[plane.Picture].Value.Snapshot();
                // When a frozen picture is already a single full-size
                // bitmap, avoid prefiltering it before the transform.
                var raw = plane.Picture != null &&
                    (plane.PixelBlock > 0 || dest.Width != w || dest.Height != h || dest.Left != 0 || dest.Top != 0)
                    ? Original(plane.Picture,image) ?? source : source;
                using var opacity = new SKPaint { IsAntialias = true, Color = SKColors.White.WithAlpha((byte)Math.Round(255*plane.Opacity)) };
                if (plane.Kernel is {} kernel && source != null)
                {
                    cache.Programs.Publish([kernel],vk,frame.Plan.Result.Format,()=>true);
                    var fx = new ApplyProgram(kernel.Key,EffectKernel.Entry,"scene",[],plane.Parameters,true);
                    using var output = resources.Scratch(context,info);
                    cache.Programs.Filter(output.Value.Canvas,source,fx,TimeSpan.FromSeconds(progress),SKRect.Create(w,h));
                    using var result = output.Value.Snapshot();
                    c.DrawImage(result,dest,opacity);
                }
                else if (!plane.Clips.IsEmpty ||
                    dest.Width == w && dest.Height == h && (dest.Left != 0 || dest.Top != 0))
                {
                    // Rasterize each disjoint tile using analytic rectangle
                    // coverage instead of a driver-dependent multisample mask.
                    static float Edge(float edge) => MathF.Ceiling(MathF.Floor(edge*16+.5f)/2)/8;
                    using var texture = raw == null ? SKShader.CreateColor(SKColors.Black)
                        : raw.Width == w && raw.Height == h && dest.Left == 0 && dest.Top == 0
                        ? raw.ToShader(SKShaderTileMode.Clamp,SKShaderTileMode.Clamp,new SKSamplingOptions(SKFilterMode.Nearest))
                        : BitmapSampler(raw,w,h,dest.Left,dest.Top);
                    opacity.Shader = texture;
                    void Tile(SKRect r)
                    {
                        if (r.IsEmpty) return;
                        float x = Edge(r.Left), y = Edge(r.Top), right = Edge(r.Right), bottom = Edge(r.Bottom);
                        // Skia clips a corner by the smaller of the two edge
                        // coverages. WPF covers their product. Separate the
                        // first and last partial scanlines from the interior.
                        void Strip(float top,float end,float coverage)
                        {
                            if (coverage <= 0 || end <= top) return;
                            opacity.Color = SKColors.White.WithAlpha((byte)Math.Round(255*coverage));
                            c.DrawRect(new SKRect(x,top,right,end),opacity);
                        }
                        float first = MathF.Floor(y), last = MathF.Floor(bottom);
                        if (first == last) Strip(first,first+1,bottom-y);
                        else
                        {
                            if (first < y) Strip(first,first+1,first+1-y);
                            Strip(MathF.Ceiling(y),last,1);
                            if (last < bottom) Strip(last,last+1,bottom-last);
                        }
                    }
                    if (plane.Clips.IsEmpty) Tile(dest);
                    else foreach (var rect in plane.Clips) Tile(Physical(rect));
                }
                else if (raw == null) c.DrawRect(dest,black);
                else if (plane.PixelBlock > 0)
                {
                    // Reduce once, then enlarge by nearest neighbour. The
                    // two halves use opposite pictures and powers of two.
                    if (plane.PixelBlock == 1)
                    {
                        c.DrawImage(raw,dest,new SKSamplingOptions(SKFilterMode.Nearest),opacity);
                        return;
                    }
                    double scale = Math.Max(1d/plane.PixelBlock,1d/Math.Min(raw.Width,raw.Height));
                    int cols = (int)Math.Round(raw.Width*scale), rows = (int)Math.Round(raw.Height*scale);
                    using var small = resources.Scratch(context,info.WithSize(new SKSizeI(cols,rows)));
                    using var horizontal = resources.Scratch(context,info.WithSize(new SKSizeI(cols,raw.Height)));
                    Average(raw,horizontal.Value,true,cols,raw.Height);
                    using var strips = horizontal.Value.Snapshot();
                    Average(strips,small.Value,false,cols,rows);
                    using var reduced = small.Value.Snapshot();
                    c.DrawImage(reduced,dest,new SKSamplingOptions(SKFilterMode.Nearest),opacity);
                }
                else c.DrawImage(raw,dest,new SKSamplingOptions(SKFilterMode.Linear),opacity);
            }
            finally { c.RestoreToCount(original); }
        }
    }
}

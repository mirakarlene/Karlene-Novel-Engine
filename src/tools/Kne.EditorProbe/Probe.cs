// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;
using Lidara.UI.Skia;
using SkiaSharp;
using Xunit;

namespace Kne.EditorProbe;

// Use the physical client extents in the 7.0 capture, not the outer window
// dimensions. No production HWND, editor settings or project files are needed.
internal sealed class Probe : IDisposable
{
    private readonly SKSurface surface;
    private readonly SkiaReceiver skia;
    internal UiRoot Root { get; }
    internal UiFrame Frame => Root.LastPresented!.Value;
    internal UiInput Input => Root.Input;
    internal UiViewport View { get; }

    internal Probe(int sample,bool list=false)
    {
        View = list ? (sample==640 ? new(938,664,144) : new(1898,1024,144))
            : (sample==640 ? new(1628,994,144) : new(2228,1369,144));
        surface = SKSurface.Create(new SKImageInfo(View.PixelWidth,View.PixelHeight));
        using var font = SKTypeface.FromFamilyName("Segoe UI");
        skia = new(()=>surface,typeface:font);
        Root = new(skia,skia);
        Root.SetViewport(View);
    }

    internal UiNode Node(string key) => Frame.Nodes.Single(n=>n.Key==key);
    internal (double X,double Y) Center(string key)
    {
        var node = Node(key);
        var r = node.Visible;
        Assert.False(r.IsEmpty);
        double x = r.X+r.Width/2, y = r.Y+r.Height/2;
        Assert.Equal(node.Id,Frame.Hit(x,y)?.Id);
        return (x,y);
    }

    internal byte[] Capture(string name)
    {
        using var image = surface.Snapshot();
        using var data = image.Encode(SKEncodedImageFormat.Png,100);
        var bytes = data.ToArray();
        if (Environment.GetEnvironmentVariable("KNE_EDITOR_PROBE") is { Length:>0 } path)
        {
            Directory.CreateDirectory(path);
            File.WriteAllBytes(Path.Combine(path,name+".png"),bytes);
        }
        return bytes;
    }

    public void Dispose()
    {
        Root.Dispose();
        skia.Dispose();
        surface.Dispose();
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Editor.UI;
using SkiaSharp;

namespace KNE.Tests.Phase9;

// WindowsFileIcons uses file type metadata. Never decode arbitrary project
// files in the tree. Resolve once per visible type, not once per row.
internal sealed class BrowserIcons : Editor.Sdl.IEditorIcons
{
    private readonly Dictionary<string,SKImage?> images = new(StringComparer.OrdinalIgnoreCase);
    private long revision;
    private bool disposed;
    private string? last;
    internal int Count => images.Count;
    private static string Type(BrowserItem item) => item.Folder ? "<folder>" : Path.GetExtension(item.Name);
    public SKImage? Resolve(BrowserPanel panel,string key) =>
        panel.Icons.TryGetValue(key,out var item) ? images.GetValueOrDefault(Type(item)) : null;

    internal async Task<bool> UpdateAsync(BrowserBinding binding,Task? delay=null)
    {
        var panel = binding.Panel;
        var types = panel.Icons.Values.Select(Type).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var request = binding.Model.Request(BrowserVerb.Open,binding.Model.Folder);
        var stamp = request.Generation+"|"+string.Join("|",types);
        if (stamp == last || disposed) return false;
        last = stamp;
        long batch = ++revision;
        foreach (var old in images.Keys.Except(types,StringComparer.OrdinalIgnoreCase).ToArray())
        {
            images[old]?.Dispose();
            images.Remove(old);
        }
        var missing = types.Where(t => !images.ContainsKey(t)).ToArray();
        if (missing.Length == 0) return true;
        if (delay != null) await delay;
        var pixels = await Task.Run(() => missing.Select(Read).ToArray());
        // A -> B -> A and replacing a project by another instance at the
        // same path must both retire old completions. Allocate Skia resources
        // only after returning to the owning thread and checking both leases.
        if (disposed || batch != revision || !binding.Alive || !binding.Model.Current(request)) return false;
        foreach (var (type,info,data) in pixels)
            images[type] = data == null ? null : SKImage.FromPixelCopy(info,data);
        return true;
    }

    private static (string,SKImageInfo,byte[]?) Read(string type)
    {
        try
        {
            if (WindowsFileIcons.Get(type,type == "<folder>") is BitmapSource bitmap)
            {
                var converted = new FormatConvertedBitmap(bitmap,PixelFormats.Pbgra32,null,0);
                var info = new SKImageInfo(bitmap.PixelWidth,bitmap.PixelHeight,SKColorType.Bgra8888,SKAlphaType.Premul);
                var pixels = new byte[info.BytesSize];
                converted.CopyPixels(pixels,info.RowBytes,0);
                return (type,info,pixels);
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException)
        { System.Diagnostics.Trace.TraceWarning(ex.Message); }
        return (type,default,null);
    }

    public void Dispose()
    {
        disposed = true;
        foreach (var image in images.Values) image?.Dispose();
        images.Clear();
    }
}
#endif

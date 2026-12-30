// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiaSharp;
using KNE;
using KNE.Editor.Sdl;
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using Lidara.UI.Core;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    [DllImport("user32")] private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32")] private static extern bool PostMessageW(nint hwnd,int message,nint w,nint l);

    private static void VisualRoute(OutputMode api,string root,string fixtures,bool desktop,int width,int scale)
    {
        Check(width is 1500 or 1100 && scale is 100 or 125 or 150 or 200,"Unsupported viewport");
        SetThreadDpiAwarenessContext(-4);
        int height=width==1500 ? 950 : 700;
        int w=width*scale/100,h=height*scale/100,dpi=96*scale/100;
        Console.WriteLine($"{root} {api} requested={width}x{height} DIP {scale}% desktop={desktop}");
        using var display=new SceneDisplay();
        var queue=new System.Collections.Concurrent.ConcurrentQueue<Action>();
        using var host=new EditorSurface<Workspace,Artwork>(display,api,m=>new(m,queue.Enqueue),queue.Enqueue,
            new(w,h,dpi),title:"KNE · R05 · "+api);
        if (!desktop) host.SimulationDpi=dpi;
        var app=host.Binding;
        var panel=host.Panel;
        // The file browser renders its absolute path. Both backends must open
        // the same fixture, otherwise the per-process GUID changes the image.
        string folder=Path.Combine(desktop ? root : Path.GetDirectoryName(root)!,"project");
        void Fixture(string file,string relative)
        {
            string target=Path.Combine(folder,relative);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (!File.Exists(target)) File.Copy(file,target);
            else Check(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(target)),"Changed fixture "+relative);
        }
        string source=Path.Combine(fixtures,"C");
        foreach (var file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories))
            Fixture(file,Path.GetRelativePath(source,file));
        const string chapter=@"game\scenes\chapter.knegraph",main=@"game\scenes\main.krl";
        Fixture(Path.Combine(fixtures,"B",chapter),chapter);
        var settings=new UserSettings();
        settings.Editor.PlayerApi=api.ToString().ToLowerInvariant();
        app.Start(host,display,folder,settings,"");
        void Drain()
        {
            while (queue.TryDequeue(out var callback)) callback();
            host.Pump();
            Check(!host.Closed,"Window closed");
            app.UpdateTesting();
            host.Draw();
        }
        void Wait(Func<bool> done,int ms=12000)
        {
            var clock=Stopwatch.StartNew();
            do
            {
                Drain();
                if (done()) return;
                Thread.Sleep(10);
            } while (clock.ElapsedMilliseconds<ms);
            throw new TimeoutException(panel.Status);
        }
        void Settle(int ms)
        {
            var clock=Stopwatch.StartNew();
            Wait(()=>clock.ElapsedMilliseconds>=ms);
        }
        void Capture(string name)
        {
            var bytes=host.Draw(true)!;
            var view=panel.View;
            Check(view.PixelWidth==w && view.PixelHeight==h && view.Dpi==dpi,"Viewport changed "+view);
            SavePixels(root,name,bytes,w,h);
        }
        // The R05 case positions the menu over the preview. Exercise the
        // same menu in the browser to check keyboard traversal and dismissal.
        void ShowMenu() => typeof(BrowserPanel)
            .GetMethod("Menu",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!
            .Invoke(panel,[panel.Model.Files.First(),380d,260d]);

        Drain();
        Capture("files");
        if (!desktop)
        {
            ShowMenu();
            Check(panel.Focused=="menu/0","Initial menu focus");
            panel.Key(UiKey.Tab);
            Check(panel.Focused=="menu/1","Tab");
            panel.Key(UiKey.Tab,shift:true);
            Check(panel.Focused=="menu/0","Shift+Tab");
            panel.Key(UiKey.Escape);
            Check(panel.Focused=="files" && !panel.Frame.Nodes.Any(n=>n.Key.StartsWith("menu/")),"Return to files");
        }
        panel.Command!("document",chapter);
        Drain();
        var graph=(GraphSession)panel.Graph!;
        graph.Select(["line"]);
        Drain();
        Capture("graph");
        panel.Command("document",main);
        Drain();
        Capture("code");
        if (!desktop)
        {
            var code=panel.Code!.View.Buffer;
            string original=code.Text;
            Check(panel.InCode,"Code focus");
            panel.Root.Input.Compose("かな");
            Check(code.Text==original,"Provisional input");
            panel.Root.Input.Compose(null);
            Check(code.Text==original,"Cancelled composition");
            panel.Root.Input.Text("仮名");
            Check(code.Text.Contains("仮名"),"Composition commit");
            code.History(false);
            Check(code.Text==original,"Undo composition");
            return;
        }
        Check(GetDpiForWindow(host.Handle)==dpi,"Select the physical display scale");
        host.Visible(true);
        PositionClient(host.Handle,w,h);
        SetForegroundWindow(host.Handle);
        Settle(250);
        panel.Command("code.embed",main);
        Drain();
        var preview=Field(app,"testing") ?? throw new InvalidOperationException(panel.Status);
        try
        {
            Wait(()=>(nint)Field(preview,"child")! != 0);
            nint hwnd=(nint)Field(preview,"child")!;
            Settle(700);
            var bounds=new int[4];
            Check(GetClientRect(hwnd,bounds),"No preview client");
            Console.WriteLine($"Client {w}x{h} dpi={dpi}, preview {bounds[2]}x{bounds[3]}");
            DesktopFrame(root,"first",host.Handle,w,h);
            double zoom=Math.Min(bounds[2]/1280d,bounds[3]/784d);
            int point=(int)(bounds[2]/2+480*zoom) | ((int)(bounds[3]/2+358*zoom)<<16);
            foreach (int msg in new[]{512,513,514})
                Check(PostMessageW(hwnd,msg,msg==513?1:0,point),"Next frame");
            Settle(750);
            DesktopFrame(root,"scene",host.Handle,w,h);
            ShowMenu();
            Settle(300);
            var rows=panel.Frame.Nodes.Where(n=>n.Key.StartsWith("menu/",StringComparison.Ordinal)).ToArray();
            Check(rows.Length==5,"Menu rows");
            var child=panel.Frame.Nodes.Single(n=>n.Key=="testing-surface").Visible;
            var boxes=rows.Select(n=>n.Visible).ToArray();
            File.WriteAllText(Path.Combine(root,"boxes.json"),System.Text.Json.JsonSerializer.Serialize(new{child,boxes}));
            Capture("host-menu");
            DesktopFrame(root,"menu",host.Handle,w,h);
            panel.Key(UiKey.Escape);
            Settle(400);
            DesktopFrame(root,"restored",host.Handle,w,h);
            Console.WriteLine("Captured scene, menu and return");
        }
        finally
        {
            host.Visible(false);
            if (panel.Testing is {} tab) panel.Command("dismiss",tab);
            Wait(()=>((System.Collections.ICollection)Field(app,"games")!).Count==0);
        }
    }

    private static void SavePixels(string root,string name,byte[] pixels,int w,int h)
    {
        Check(pixels.Length==w*h*4,"Capture dimensions");
        using var bitmap=new SKBitmap(w,h,SKColorType.Bgra8888,SKAlphaType.Opaque);
        Marshal.Copy(pixels,0,bitmap.GetPixels(),pixels.Length);
        using var png=bitmap.Encode(SKEncodedImageFormat.Png,100);
        using var target=File.Create(Path.Combine(root,name+".png"));
        png.SaveTo(target);
    }
}

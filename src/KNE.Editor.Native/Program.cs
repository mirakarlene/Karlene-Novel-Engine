// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using KNE.Editor.Sdl;
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using SkiaSharp;

namespace KNE;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (args is ["--analyze-syntax"]) return SyntaxCheckWorker.RunAsync().GetAwaiter().GetResult();
            // SDL accepts physical pixels. Derive the initial size before
            // opening the window, then follow the scale of its own monitor.
            SetThreadDpiAwarenessContext(-4);
            var dpi=GetDpiForSystem();
            var startup=Workspace.ReadPreferences(out var problem);
            using var instance=EditorInstance.Enter(Workspace.PreferencesFile,startup.Editor.AllowMultipleInstances);
            bool duplicate=instance==null;
            using var display = new SceneDisplay { VSync=startup.Graphics.VSync, MatchDesktopWhite=true };
            var queue = new ConcurrentQueue<Action>();
            EditorSurface<Workspace,Artwork> Open(OutputMode api) =>
                new(display,api,metrics=>new Workspace(metrics,queue.Enqueue),queue.Enqueue,
                    new((int)Math.Round((duplicate?480:1500)*dpi/96d),(int)Math.Round((duplicate?180:950)*dpi/96d),dpi),
                    title:"Karlene Novel Engine",minWidth:duplicate?480:1100,minHeight:duplicate?180:700,
                    initial:duplicate?new DuplicateSheet(SettingsBinding.PaletteFor(startup.Theme)):null);
            EditorSurface<Workspace,Artwork> window;
            var preference=Environment.GetEnvironmentVariable("KNE_EDITOR_API")??startup.Graphics.Api;
            if (!Enum.TryParse<OutputMode>(preference,true,out var mode) || !Enum.IsDefined(mode))
                throw new ArgumentException("KNE_EDITOR_API допускает Auto, Vulkan или OpenGL.");
            if (mode!=OutputMode.Auto) window=Open(mode);
            else try { window=Open(OutputMode.Vulkan); }
            catch(Exception first)
            {
                try { window=Open(OutputMode.OpenGL); }
                catch(Exception second) { throw new AggregateException(first,second); }
            }
            using (window)
            {
                var app=window.Binding;
                try
                {
                    if (!duplicate)
                    {
                        window.ShellInput=app.Input;
                        app.Start(window,display,args.FirstOrDefault(),startup,problem);
                    }
                    else window.FixedSize();
                    window.Draw();
                    window.Visible(true);
                    long shown=-1;
                    while (!app.Done && !window.Closed)
                    {
                        window.Pump();
                        // Run dialogs and tab changes after SDL finishes dispatching.
                        // Never re-enter the gesture that requested a modal window.
                        while (!app.Done && queue.TryDequeue(out var callback)) callback();
                        if (app.Done) break;
                        if (!duplicate)
                        {
                            app.Automation();
                            app.UpdateShader();
                            app.UpdateProperties();
                            app.UpdateTesting();
                        }
                        window.Refresh();
                        if (window.Repaint || shown!=window.Panel.Frame.Revision)
                        {
                            window.Draw();
                            shown=window.Panel.Frame.Revision;
                        }
                        else Thread.Sleep(8);
                    }
                }
                catch (OutputFault failure)
                {
                    // The UI can no longer display an SDL dialog. Copy the
                    // live buffers before Dispose releases their workspace.
                    var report=app.RescueDrafts();
                    var message="Не удалось восстановить графический вывод. "+failure.Message+"\n"+report;
                    Console.Error.WriteLine(message);
                    // A WinExe launched by Explorer can have no stderr at all.
                    // Always give the user the path before releasing the process.
                    MessageBoxW(0,message,"Karlene Novel Engine",16);
                    return 1;
                }
            }
            return 0;
        }
        catch(Exception ex)
        {
            Console.Error.WriteLine(ex);
            if (!Console.IsErrorRedirected) MessageBoxW(0,ex.Message,"Karlene Novel Engine",16);
            return 1;
        }
    }

    [DllImport("user32")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);
    [DllImport("user32")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32",CharSet=CharSet.Unicode)]
    private static extern int MessageBoxW(nint parent,string text,string title,uint flags);
}

internal sealed class Artwork : IEditorIcons
{
    private readonly FormIcons icons=new();
    private SKImage? logo;
    public SKImage Resolve(BrowserPanel panel,string key)
    {
        if (key=="logo") return logo??=Brand();
        var item=panel.Icons.GetValueOrDefault(key);
        string icon=item?.Folder==true ? "folder" : Path.GetExtension(item?.Path)?.ToLowerInvariant() switch
        {
            ".krl"=>"krl",".lua"=>"lua",".knegraph" or ".kneshader" or ".vlua"=>"graph",
            ".json"=>"json",".txt"=>"text",_=>"file"
        };
        return icons.Resolve($"form/{icon}/fff49a47");
    }

    private static SKImage Brand()
    {
        using var bitmap=new SKBitmap(960,125);
        using var canvas=new SKCanvas(bitmap);
        canvas.Clear(SKColors.Transparent);
        using var face=SKTypeface.FromFamilyName("Georgia",SKFontStyle.Bold);
        using var font=new SKFont(face,84);
        using var wash=SKShader.CreateLinearGradient(new(0,0),new(960,90),
            [new(0xff7c5cff),new(0xffe6a5d9)],null,SKShaderTileMode.Clamp);
        using var paint=new SKPaint{IsAntialias=true,Shader=wash};
        canvas.DrawText("Karlene Novel Engine",480,90,SKTextAlign.Center,font,paint);
        return SKImage.FromBitmap(bitmap);
    }

    public void Dispose() { logo?.Dispose(); icons.Dispose(); }
}

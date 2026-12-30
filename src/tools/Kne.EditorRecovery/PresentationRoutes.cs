// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using KNE;
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using Lidara.UI.Core;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    private static void DebugRoute(Workspace app,BrowserPanel panel,string folder,string file,OutputMode api,
        Action<string,string?> command,Action drain)
    {
        var view=panel.Code!.View;
        view.ToggleBreakpoint!(3);
        drain();
        Check(view.IsBreakpoint!(3),"Set breakpoint");
        // Use the normal editor attachment with a preview process so the
        // script starts immediately without sending desktop input to a menu.
        var start=new System.Diagnostics.ProcessStartInfo(GameBuildExporter.NativePlayerPath)
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardError=true,RedirectStandardOutput=true,
            StandardInputEncoding=new System.Text.UTF8Encoding(false),
            ArgumentList={"--preview",folder,api.ToString()}
        };
        var project=ProjectLoader.LoadProjectAsync(folder).GetAwaiter().GetResult();
        typeof(Workspace).GetMethod("Attach",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)!
            .Invoke(app,[project,start]);
        var page=panel.Debug!;
        Check(page.Points.Length==1,"Remote Debug attachment");
        using var player=System.Diagnostics.Process.Start(start)!;
        var errors=player.StandardError.ReadToEndAsync();
        var output=player.StandardOutput.ReadToEndAsync();
        try
        {
            player.StandardInput.WriteLine(System.Text.Json.JsonSerializer.Serialize(new
                {File=file,Source=view.Buffer.Text,Line=1,Function="main",Scene=true}));
            var clock=System.Diagnostics.Stopwatch.StartNew();
            bool continued=false;
            while (view.Stopped!=3)
            {
                drain();
                if (player.HasExited) throw new InvalidOperationException(errors.Result);
                if (view.Stopped is not null and not 3 && !continued)
                {
                    continued=true;
                    page.Invoke("debug-continue");
                }
                Check(clock.Elapsed.TotalSeconds<12,"Breakpoint timeout "+page.Status);
                Thread.Sleep(10);
            }
            page.Invoke("debug-source");
            drain();
            Check(panel.Code?.View==view && view.Row==2,"Go to breakpoint");
            view.ToggleBreakpoint(3);
            drain();
            Check(!view.IsBreakpoint(3) && page.Points.Length==0,"Remove breakpoint");
            page.Invoke("debug-continue");
            drain();
            player.StandardInput.Close();
            Check(player.WaitForExit(8000) && player.ExitCode==0,"Debug player shutdown");
            Task.WaitAll(errors,output);
            Console.WriteLine("R15 Remote Debug stopped at main.krl:3, jumped to source, removed point and resumed");
        }
        finally
        {
            if (!player.HasExited) { player.Kill(true); player.WaitForExit(); }
            command("dismiss",page.Id);
        }
    }

    [DllImport("user32")] private static extern int GetWindowRgn(nint window,nint region);
    [DllImport("gdi32")] private static extern nint CreateRectRgn(int x,int y,int right,int bottom);
    [DllImport("gdi32")] private static extern bool PtInRegion(nint region,int x,int y);
    [DllImport("gdi32")] private static extern bool DeleteObject(nint handle);

    private static void Preview(Workspace app,BrowserPanel panel,string path,Action<string,string?> command,Action drain)
    {
        command("code.embed",path);
        var pipes=PlayerPipes.Observe(app);
        string tab=panel.Testing!;
        object preview=Field(app,"testing")!;
        void PumpUntil(Func<bool> ready)
        {
            var clock=System.Diagnostics.Stopwatch.StartNew();
            while (!ready())
            {
                Check(clock.Elapsed.TotalSeconds<15,"Preview timeout "+panel.Status);
                drain();
                app.UpdateTesting();
                Thread.Sleep(10);
            }
        }
        PumpUntil(()=>(nint)Field(preview,"child")! != 0);
        nint hwnd=(nint)Field(preview,"child")!;
        // Force a real retained popup across the child window. A native
        // region check works even on a desktop without a DWM scanout.
        var flags=System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance;
        typeof(BrowserPanel).GetMethod("Menu",flags)!.Invoke(panel,[panel.Model.Files.First(),380d,260d]);
        app.UpdateTesting();
        var box=panel.Frame.Nodes.Single(n=>n.Key=="testing-surface").Visible;
        var menu=panel.Frame.Nodes.Single(n=>n.Key=="menu/0").Visible;
        int x=(int)(menu.X-box.X+10),y=(int)(menu.Y-box.Y+10);
        var region=CreateRectRgn(0,0,0,0);
        try
        {
            Check(GetWindowRgn(hwnd,region)>1 && PtInRegion(region,10,10) && !PtInRegion(region,x,y),"Menu region");
            panel.Key(UiKey.Escape);
            app.UpdateTesting();
            Check(GetWindowRgn(hwnd,region)>1 && PtInRegion(region,x,y),"Restored region");
        }
        finally { DeleteObject(region); }
        // Exercise logical DPI changes without touching the user's monitor.
        var view=panel.View;
        foreach (var dpi in new[]{120,144,192,96})
        {
            panel.Resize(new(1100*dpi/96,700*dpi/96,dpi));
            app.UpdateTesting();
            var size=panel.Frame.Nodes.Single(n=>n.Key=="testing-surface").Visible;
            var bounds=new int[4];
            Check(GetClientRect(hwnd,bounds) && bounds[2]==Math.Round(size.Width) &&
                  bounds[3]==Math.Round(size.Height),"Child area at "+dpi);
        }
        panel.Resize(view);
        command("dismiss",tab);
        PumpUntil(()=>((System.Collections.ICollection)Field(app,"games")!).Count==0);
        pipes.CheckClosed("tab dismissed");
        command("document",path);

        // Cancel before the child reports a surface. Also exercise stderr
        // and a non-zero exit after the cancelled tab is no longer current.
        var preferences=(UserSettings)Field(app,"preferences")!;
        var saved=preferences.Editor.PlayerApi;
        foreach(bool reject in new[]{false,true})
        {
            try
            {
                if(reject) preferences.Editor.PlayerApi="invalid-preview-probe";
                command("code.embed",path);
            }
            finally { preferences.Editor.PlayerApi=saved; }
            var pending=Field(app,"testing")!;
            Check((nint)Field(pending,"child")! == 0,"Expected a pending surface");
            var pendingPipes=PlayerPipes.Observe(app);
            var game=((IEnumerable<System.Diagnostics.Process>)Field(app,"games")!).Single();
            using var observer=System.Diagnostics.Process.GetProcessById(game.Id);
            // Keep a handle while the workspace is free to dispose its Process.
            _=observer.SafeHandle;
            command("dismiss",panel.Testing!);
            PumpUntil(()=>((System.Collections.ICollection)Field(app,"games")!).Count==0);
            Check(observer.HasExited && (!reject || observer.ExitCode!=0),"Expected player exit");
            pendingPipes.CheckClosed(reject?"failed startup":"early cancellation");
            command("document",path);
        }

        // Let the player initiate shutdown with the editor tab still open.
        command("code.embed",path);
        var last=Field(app,"testing")!;
        var childPipes=PlayerPipes.Observe(app);
        PumpUntil(()=>(nint)Field(last,"child")! != 0);
        Check(PostMessageW((nint)Field(last,"child")!,16,0,0),"Close child");
        PumpUntil(()=>Field(app,"testing")==null && ((System.Collections.ICollection)Field(app,"games")!).Count==0);
        childPipes.CheckClosed("player closed");
        command("document",path);
        Console.WriteLine("R05 pipes retired on dismissal, early cancellation, rejected startup and player exit");
        Console.WriteLine("R05 preview, menu exclusion, restored native region and process retirement");
    }

    [DllImport("user32")] private static extern bool GetClientRect(nint hwnd,[Out] int[] bounds);

    private static void ShaderRevisions(Workspace app,BrowserPanel panel,string folder,Action<string,string?> command)
    {
        // The shader window owns a single job. Observe it from this probe
        // without injecting a scheduler or adding test commands to KNE.

        const string path="game/palette.kneshader";
        var palette=GraphDocument.Parse(File.ReadAllText(Path.Combine(folder,"game/negative.kneshader")));
        var node=palette.Nodes.Single(n=>n.Id=="texture");
        node.Kind=ScriptNodeKind.ShaderColor;
        node.Shader!.Name="Палитра";
        var file=Path.Combine(folder,path);
        File.WriteAllText(file,palette.Serialize());
        command("document",path);
        var graph=(GraphSession)panel.Graph!;
        var saved=graph.Source;
        graph.Connect(new("negative",0),new("negative",-1));
        Check(graph.Source!=saved,"Cycle");
        command("code.shader",path);
        app.UpdateShader();
        object view=Field(app,"shader")!;
        Task Job()=>(Task)Field(view,"compiling")!;
        var stale=Job();
        graph.History(false);
        Check(graph.Source==saved,"Undo cycle");
        // Even a completed fault cannot reach the panel before the next
        // editor tick. Change the revision before consuming the old result.
        Check(SpinWait.SpinUntil(()=>stale.IsCompleted,10000) && stale.IsFaulted &&
            stale.Exception!.GetBaseException().Data["KNE.Shader.NodeId"] as string=="negative","Expected cycle");
        app.UpdateShader();
        Check(Field(view,"errorNode")==null,"Obsolete shader error");
        Job().WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        app.UpdateShader();
        var before=(KNE.Rendering.ProgramAsset)Field(view,"program")!;
        var controls=(ShaderPanel)Field(view,"Panel")!;
        Check(controls.Fields.Count==4,"RGBA");
        var slider=controls.Frame.Nodes.Single(n=>n.Key=="field/0").Visible;
        double x=slider.X+slider.Width*.4,y=slider.Y+10;
        controls.Press(x,y);
        controls.Release(x,y);
        app.UpdateShader();
        var after=(KNE.Rendering.ProgramAsset)Field(view,"program")!;
        Check(before.Parameters[0].Values[0]!=after.Parameters[0].Values[0] && graph.Source==saved,"Uniform preview");
        graph.History(true);
        app.UpdateShader();
        var last=Job();
        graph.History(false);
        command("dismiss",path);
        app.UpdateShader();
        Check(Field(app,"shader")==null && SpinWait.SpinUntil(()=>last.IsCompleted,10000),"Shader close");
        Check(File.ReadAllText(file)==palette.Serialize(),"Preview changed file");
        File.Delete(file);
        Console.WriteLine("R07 stale fault, valid recompilation, uniform, close before consuming last result");
    }
}

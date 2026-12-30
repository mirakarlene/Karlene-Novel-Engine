// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Editor.Sdl;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Output;
using Lidara.UI.Core;

namespace Kne.EditorRecovery;

// Exercise the real editor objects in a separate process. Fault injection is
// confined to this executable and uses the existing backend diagnostics seam.
internal static partial class Recovery
{
    private sealed class Losses(OutputMode api) : OutputDiagnostics(api,new(),new(),false,false)
    {
        internal int Pending;
        internal override void OnStep(string name) { }
        internal override bool Refresh(string stage)=>false;
        internal override OutputLoss? Loss(string stage)
        {
            if (stage!="submitted" || Pending==0) return null;
            Pending--;
            return OutputLoss.Device;
        }
    }

    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--sdk-v2"]) { ExtensionForms(); return; }
        if (args is ["--sdk-v2-export",var sample,var target,..] && args.Length<=4)
        {
            ExportExtensions(sample,target,args.ElementAtOrDefault(3)??"framework_dependent");
            return;
        }
        if (args is ["--compare", var layers, var visible, var reference, var output, ..]
            && (args.Length == 5 || args is [.., "--strict"]))
        {
            CompareFrames(layers, visible, reference, output, args.Length == 6);
            return;
        }
        var api=Enum.Parse<OutputMode>(args[0]);
        string root=Directory.CreateDirectory(Path.Combine(args[1],api+"-"+Guid.NewGuid().ToString("N"))).FullName;
        Environment.SetEnvironmentVariable("KNE_EDITOR_PROFILE",Path.Combine(root,"profile"));
        if (args is [_,_,var data,"--motion" or "--offscreen",var size,var duration])
        {
            Motion(api,root,Path.GetFullPath(data),int.Parse(size),int.Parse(duration),args[3]=="--motion");
            return;
        }
        if (args is [_,_,var cycleFixtures,"--cycles" or "--tabs" or "--pipes"])
        {
            VisualRoute(api,root,Path.GetFullPath(cycleFixtures),false,1500,150,args[3]);
            return;
        }
        if (args is [_,_,var fixtures,"--visual" or "--desktop",var width,var scale])
        {
            VisualRoute(api,root,Path.GetFullPath(fixtures),args[3]=="--desktop",int.Parse(width),int.Parse(scale));
            return;
        }
        if (args.Length==3 || (args.Length==4 && args[3] is "--export" or "--baseline"))
        {
            Routes(api,root,Path.GetFullPath(args[2]),args.Length==4,args.ElementAtOrDefault(3)!="--baseline");
            return;
        }
        string project=Directory.CreateDirectory(Path.Combine(root,"project")).FullName;
        File.WriteAllText(Path.Combine(project,"project.json"),"""{"name":"Recovery","kne_format_version":2}""");
        const string text="function main()\nend";
        const string graph="""{"FunctionName":"chapter","Nodes":[{"Id":"start","Kind":"Start","Next":"line"},{"Id":"line","Kind":"Dialogue","Text":"Граф","X":300}]}""";
        File.WriteAllText(Path.Combine(project,"chapter.knegraph"),graph);
        File.WriteAllText(Path.Combine(project,"main.krl"),text);
        var plan=new Losses(api);
        using var display=new SceneDisplay {Probe=plan};
        var queue=new Queue<Action>();
        using var host=new EditorSurface<Workspace,Artwork>(display,api,m=>new(m,queue.Enqueue),queue.Enqueue,new(1100,700,96));
        var app=host.Binding;
        var panel=host.Panel;
        app.Start(host,display,project,new(),"");
        void Drain()
        {
            while (queue.TryDequeue(out var callback)) callback();
            host.Pump();
            host.Draw();
        }
        Drain();
        panel.Command!("document","main.krl");
        Drain();
        var buffer=panel.Code!.View.Buffer;
        buffer.Select(0,0);
        buffer.Replace("-- Черновик\n");
        int caret=buffer.Caret;
        panel.Command("document","chapter.knegraph");
        Drain();
        var session=(GraphSession)panel.Graph!;
        session.Select(["line"]);
        session.Inspector.Focus("body");
        panel.Root.Input.Key(UiKey.SelectAll);
        panel.Root.Input.Text("Изменение");
        Drain();
        var source=session.Source;
        if(!session.CanUndo || session.Inspector.Focused!="body") throw new Exception("Missing graph edit");
        var handle=host.Handle;
        int budget=api==OutputMode.Vulkan ? 3 : 1;
        for(int i=0;i<budget;i++)
        {
            plan.Pending=1;
            var frame=host.Draw(true);
            if(plan.Pending!=0 || frame is not {Length:>0} || handle!=host.Handle || session.Source!=source ||
                session.Inspector.Focused!="body" || session.Canvas.Selected!="line" || buffer.Caret!=caret ||
                buffer.Text!="-- Черновик\n"+text) throw new Exception("Recovery lost state");
        }
        session.History(false);
        if(session.CanUndo || !session.CanRedo) throw new Exception("Replayed edit");
        session.History(true);
        plan.Pending=1;
        try { host.Draw(); throw new Exception("Unbounded device retry"); }
        catch(OutputFault error) when(error.Stage=="editor-recovery") { Console.WriteLine(app.RescueDrafts()); }
        string[] copies=Directory.GetFiles(Path.Combine(root,"profile","Recovery"),"draft.*",SearchOption.AllDirectories);
        if(copies.Length!=2 || copies.SingleOrDefault(p=>File.ReadAllText(p)==source)==null ||
            copies.SingleOrDefault(p=>File.ReadAllText(p)==buffer.Text)==null ||
            File.ReadAllText(Path.Combine(project,"chapter.knegraph"))!=graph ||
            File.ReadAllText(Path.Combine(project,"main.krl"))!=text) throw new Exception("Invalid recovery copies");
        Console.WriteLine($"{api}: {budget} replacements, two copies, unchanged project");
    }
}

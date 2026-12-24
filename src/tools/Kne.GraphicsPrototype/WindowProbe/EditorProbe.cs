// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;
using KNE.UI.Adapter;
using Kne.EditorProbe;
using Kne.GraphicsPrototype.Adapter;
using Lidara.UI.Controls;
using Lidara.UI.Core;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    internal static int Editor(string[] args)
    {
        if (args is not ["editor","vk" or "gl",var shaders]) throw new ArgumentException("editor vk|gl shaders");
        string folder = Directory.CreateDirectory(Path.Combine(shaders,args[1])).FullName;
        using var video = new SdlVideo();
        var (assets,_,theme) = LoadScene();
        using var typography = new SceneTypography(folder);
        var log = new AllocationLog();
        var mode = args[1]=="vk" ? OutputMode.Vulkan : OutputMode.OpenGL;
        using var window = new RecoveryWindow(mode,new(default,new(),mode,log,new(),true),
            typography,shaders,assets,1280,720,controls:false);
        window.Verify(default);
        var (width,height) = window.Handle.Pixels();
        int submitted = 0;
        var baseline = new Dictionary<string,byte[]>();
        foreach (bool mvvm in new[]{ true,false })
        {
            var drawing = new UiDrawing(typography.Engine,theme.Font,"ru");
            using var root = new UiRoot(drawing,drawing);
            root.SetViewport(new(1280,720));
            using var view = new Inspector(root,mvvm);
            var model = Fixtures.Create();
            view.Open(model);
            var input = root.Input;

            void Present(string name)
            {
                Pump();
                // The editor emits a separate outline over the field fill.
                // Align its two edges at rasterization, leaving logical layout,
                // text origins and the input transform untouched.
                var commands = drawing.Translate("editor").Select(d=>d.Paint is Rectangle { Thickness:>0 } border
                    ? d with { Paint=border with { SnapToPixels=true } } : d);
                var plan = FramePlan.Compose([..commands],ResourceTable.Empty);
                var frame = new DrawingFrame(new(1,model.Revision,1,++submitted),
                    new(0,0,width/1280d,height/720d),default,plan) { Width=width,Height=height };
                window.Present(frame);
                byte[] pixels = window.Pixels!;
                if (mvvm)
                {
                    baseline.Add(name,pixels.ToArray());
                    WritePng(folder,name,pixels,width,height);
                }
                else RequirePixels(baseline[name],pixels);
                if (mode==OutputMode.OpenGL)
                {
                    using var vk = SkiaSharp.SKBitmap.Decode(Path.Combine(shaders,"vk",name+".png"));
                    using var recorded = vk.Copy(SkiaSharp.SKColorType.Bgra8888);
                    RequirePixels(recorded.Bytes,pixels);
                }
            }

            (double X,double Y) Center(string key)
            {
                var box = view.Node(key).Visible;
                return (box.X+box.Width/2,box.Y+box.Height/2);
            }
            CheckProbe(input.Focus(view.Node("edit-3").Id) && input.Text("К морю"),"editor input");
            Present("rename");
            var start = Center("port-3");
            var end = Center("port-1");
            CheckProbe(input.Press(start.X,start.Y),"editor port");
            input.Drag(end.X,end.Y);
            view.Drop(end.X,end.Y);
            CheckProbe(model.Choice.Options[0].Target=="dialogue","editor target");
            Present("move");
            view.RightClick(end.X,end.Y);
            CheckProbe(model.Choice.Options.Count==2,"editor delete");
            Present("remove");
            view.Key(UiKey.Undo);
            CheckProbe(model.Revision==4 && model.Choice.Options[0].Text=="К морю" &&
                input.Focused==view.Node("edit-3").Id,"editor undo");
            Present("undo");
            var graph = new GraphViewport(Fixtures.Source(1000));
            view.Replace(graph.Describe(new(1280,720),new(0,0,1)));
            CheckProbe(model.Listeners==0,"editor subscription");
            Present("replace");
            root.SetContent(graph.Describe(new(1280,720),new(-320,-220,1)));
            root.TryPresent();
            Present("pan");
            UiListState state = new(1224,1234);
            var ui = new UiControls(UiTheme.Light);
            void ShowRows()
            {
                root.SetContent(ui.Panel("background",new(),ui.Theme.Canvas,
                    ui.VirtualList("rows","Строки",10000,22,i=>new("row-"+i,$"Sample {i:D5}"),state,s=>state=s)));
                root.TryPresent();
            }
            ShowRows();
            Present("list");
            CheckProbe(input.Wheel(10,10,1) && state.First==1225,"editor wheel");
            ShowRows();
            Present("scroll");
        }
        window.Dispose();
        CheckProbe(log.Balanced && submitted==16,"editor teardown");
        Console.WriteLine($"editor {mode} frames={submitted} balanced");
        return 0;
    }
}

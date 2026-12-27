// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Sdl;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase2;
using KNE.Tests.Phase8;
using Lidara.UI.Core;
using Xunit;
using Key=System.Windows.Input.Key;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private static string ExpectedGraph(string name)=>File.ReadAllText(Path.Combine(GraphBaselineTests.DirectoryPath,"Expected",name));

    [CanvasTheory]
    [InlineData(1100,700)]
    [InlineData(1500,950)]
    public Task SpecialGraphs(int width,int height)=>LidaraPumpTests.OnVideoThread(async ()=>
    {
        using var copy=new CompatibilityProject("C");
        var project=await copy.LoadAsync();
        var editor=new ScriptEditor();
        var host=new Window { Title="KNE · R07", Content=new Grid {Children={editor}}, Width=width,Height=height,
            ShowInTaskbar=Desktop,ShowActivated=Desktop,Left=Desktop ? 32 : -16000,Top=Desktop ? 32 : -16000,
            WindowStartupLocation=WindowStartupLocation.Manual, ResizeMode=ResizeMode.NoResize };
        try
        {
            host.Show();
            foreach (string file in new[]{"source.vlua","animated.kneshader","negative.kneshader","loop.kneshader"})
            {
                string path=Path.Combine(copy.Root,"game",file);
                // The compiler fixtures omit positioning. Give the same
                // stable IDs distinct coordinates for hit testing.
                string data=ExpectedGraph("source.vlua");
                if (file.EndsWith(".kneshader"))
                {
                    var graph=VisualScript.Parse(file=="negative.kneshader" ? File.ReadAllText(path) : GraphBaselineTests.Input(file));
                    int i=0;
                    foreach (var node in graph.Nodes)
                    {
                        node.X=42+290*(i%3);
                        node.Y=62+230*(i/3);
                        i++;
                    }
                    data=graph.Serialize();
                }
                File.WriteAllText(path,data);
                foreach (var api in new[]{OutputMode.Vulkan,OutputMode.OpenGL})
                foreach (bool embedded in new[]{true,false})
                {
                    editor.UseExternalCanvas(true);
                    await editor.OpenAsync(copy.Root,path);
                    editor.GraphMode.IsChecked=true;
                    host.UpdateLayout();
                    var dpi=VisualTreeHelper.GetDpi(editor.GraphScroll);
                    var view=new UiViewport((int)Math.Round(editor.GraphScroll.ActualWidth*dpi.DpiScaleX),
                        (int)Math.Round(editor.GraphScroll.ActualHeight*dpi.DpiScaleY),dpi.PixelsPerInchX);
                    await CanvasRoute(editor,Snapshot(editor),new WindowInteropHelper(host).Handle,view,
                        api,embedded,[],copy.Root,project);
                    var model=editor.Document!.Graph;
                    var history=editor.Document.History;
                    var selection=editor.SelectedBlockIds.ToArray();
                    var camera=(editor.CanvasPan.X,editor.CanvasPan.Y,editor.ZoomSlider.Value);
                    editor.UseExternalCanvas(false);
                    Assert.Same(model,editor.Document.Graph);
                    Assert.Same(history,editor.Document.History);
                    Assert.Equal(selection,editor.SelectedBlockIds.ToArray());
                    Assert.Equal(camera,(editor.CanvasPan.X,editor.CanvasPan.Y,editor.ZoomSlider.Value));
                    Assert.Equal(model!.Nodes.Count,editor.GraphCanvas.Children.OfType<Border>().Count(b=>b.Tag is string));
                    Assert.Equal(data,File.ReadAllText(path));
                }
            }
            if (Folder!=null) CompareGraphCaptures(Folder);
        }
        finally { host.Close(); }
    },180+16*Inspection);

    // Compare decoded channels. Driver rounding and PNG encoding can
    // differ across APIs. Keep measurements separate from pass criteria.
    private static void CompareGraphCaptures(string folder)
    {
        static BitmapSource Read(string file)
        {
            using var input=File.OpenRead(file);
            return BitmapFrame.Create(input,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnLoad);
        }
        var rows=new List<string>{"capture,pixels,different,over2,maxChannelDelta"};
        foreach (var file in Directory.EnumerateFiles(folder,"Vulkan-*.png").Order(StringComparer.Ordinal))
        {
            string name=Path.GetFileName(file)["Vulkan-".Length..];
            var a=Read(file);
            var b=Read(Path.Combine(folder,"OpenGL-"+name));
            Assert.Equal((a.PixelWidth,a.PixelHeight),(b.PixelWidth,b.PixelHeight));
            int stride=4*a.PixelWidth;
            byte[] left=new byte[stride*a.PixelHeight],right=new byte[left.Length];
            new FormatConvertedBitmap(a,PixelFormats.Bgra32,null,0).CopyPixels(left,stride,0);
            new FormatConvertedBitmap(b,PixelFormats.Bgra32,null,0).CopyPixels(right,stride,0);
            int count=0,over=0,max=0;
            for (int i=0;i<left.Length;i+=4)
            {
                int delta=0;
                for (int k=i;k<i+4;k++) delta=Math.Max(delta,Math.Abs(left[k]-right[k]));
                if (delta>0) count++;
                if (delta>2) over++;
                max=Math.Max(max,delta);
            }
            rows.Add($"{name},{left.Length/4},{count},{over},{max}");
        }
        Assert.Equal(12,rows.Count);
        File.WriteAllLines(Path.Combine(folder,"comparison.csv"),rows);
    }

    private static async Task<byte[]> ReplaySpecial(ScriptEditor editor,FlowCanvas canvas,CanvasBinding binding,
        ProjectInfo project,Func<string,byte[]> capture,string key,Func<Task<CanvasShaderPreview>> opened)
    {
        var doc=editor.Document!;
        void Click(string name,bool right=false)
        {
            var n=(name.StartsWith("toolbar/") ? binding.Panels!.Frame : canvas.Frame).Nodes
                .Single(n=>n.Key==name.Replace("toolbar/","")).Visible;
            double x=n.X+n.Width/2,y=n.Y+n.Height/2;
            binding.Pointer(WindowAction.Press,x,y,right);
            binding.Pointer(WindowAction.Release,x,y,right);
            binding.Sync();
        }
        void Undo()
        {
            Assert.True(binding.HandleKey(Key.Z,true));
            binding.Sync();
        }
        if (binding.Panels is {} palette)
        {
            Click("toolbar/library");
            string group=doc.Graph!.IsShader ? "shaders" : "lua_flow";
            Assert.Contains(palette.Frame.Nodes,n=>n.Key=="group/"+group && n.Semantics.Selected==true);
            Assert.Contains(palette.Frame.Nodes,n=>n.Key.StartsWith("result/"+group+"/"));
            binding.HandleKey(Key.Escape);
        }
        if (doc.Graph!.IsVisualLua)
        {
            var lines=new Dictionary<string,int>();
            Assert.Equal(ExpectedGraph("source.lua"),VisualLua.Compile(doc.Graph,lines));
            using var json=JsonDocument.Parse(ExpectedGraph("source.lines.json"));
            Assert.Equal(json.RootElement.EnumerateArray().Select(e=>e.GetProperty("Line").GetInt32()),
                doc.Graph.Nodes.Select(n=>lines.GetValueOrDefault(n.Id)));
            Assert.True(editor.NavigateToBlock("generated-1"));
            binding.Sync();
            var field=editor.ExtendedProperties.Children.OfType<StackPanel>()
                .SelectMany(p=>p.Children.OfType<TextBox>()).First();
            field.Text=field.Text.Replace("1","7");
            editor.SelectGraphBlocks([]);
            binding.Sync();
            Assert.Contains("n + 7",VisualLua.Compile(doc.Graph!));
            Undo();
            Assert.Equal(ExpectedGraph("source.lua"),VisualLua.Compile(doc.Graph!));
            Assert.True(editor.NavigateToBlock("generated-3"));
            binding.Sync();
            var card=canvas.Index.Blocks.Single(b=>b.Id=="generated-3");
            Assert.True(card.DarkTitle);
            Assert.NotEqual(card.Color,card.PortColor);
            Assert.DoesNotContain('\r',card.Summary);
            var conditional=canvas.Index.Blocks.Single(b=>b.Id=="generated-3");
            int row=Array.FindIndex(conditional.Outputs,p=>p.Target=="generated-2");
            Click($"Output/{row}/generated-3",true);
            var launcher=new EditorPreviewLauncher(new TabControl(),_=>Assert.Fail("Invalid Lua opened a player"));
            await launcher.OpenAsync(project,editor,false,"kne",()=>true,default);
            binding.Sync();
            Assert.Equal("generated-2",Assert.Single(editor.SelectedBlockIds));
            Assert.Contains("Соедините все блоки Lua",editor.EditorStatus.Text);
            Assert.Contains(canvas.Frame.Nodes,n=>n.Key=="Card/0/generated-2" && n.Semantics.Selected==true);
            Undo();
            Assert.Equal(ExpectedGraph("source.lua"),VisualLua.Compile(doc.Graph!));
            return capture("");
        }

        bool loop=Path.GetFileName(doc.FilePath)=="loop.kneshader";
        bool invert=Path.GetFileName(doc.FilePath)=="negative.kneshader";
        if (invert) Assert.Equal(ExpectedGraph("negative.glsl"),ShaderGraphCompiler.Compile(doc.Graph,project.Path,doc.FilePath).Glsl);
        else if (!loop)
        {
            Assert.Equal(ExpectedGraph("animated.glsl"),ShaderGraphCompiler.Compile(doc.Graph,project.Path,doc.FilePath).Glsl);
            Assert.Equal(3,canvas.Index.Wires.Length);
            // Fan out the gain to a second channel, remove that input
            // only and restore the exact original graph.
            Click("Output/0/gain"); Click("Input/2/combine");
            Assert.Equal(4,canvas.Index.Wires.Length);
            Click("Input/2/combine",true);
            Assert.Equal(3,canvas.Index.Wires.Length);
            Assert.Equal("gain",doc.Graph!.Nodes.Single(n=>n.Id=="combine").Shader!.Inputs["G"].Node);
            Undo(); Undo();
            Click("Card/0/gain");
            var input=editor.ExtendedProperties.Children.OfType<TextBox>().Single(b=>b.Name=="Shader_x");
            input.Text="0.4";
            editor.SelectGraphBlocks([]);
            binding.Sync();
            Assert.Equal(.4,ShaderGraphCompiler.Compile(doc.Graph!,project.Path,doc.FilePath).Parameters.Single().Values[0]);
            Undo();
            if (binding.Panels==null)
            {
                // Remove the real owner before the Dispatcher can publish
                // the worker's result, even if the CPU compile already ran.
                var tabs=new TabControl();
                tabs.Items.Add(new TabItem {Tag=editor});
                tabs.SelectedIndex=0;
                ShaderPreviewWindow? closing=null;
                var launcher=new EditorPreviewLauncher(tabs,w=>
                {
                    closing=(ShaderPreviewWindow)w;
                    w.Left=-16000; w.ShowActivated=false; w.ShowInTaskbar=false;
                    w.Show();
                });
                await launcher.OpenAsync(project,editor,false,"kne",()=>true,default);
                tabs.Items.Clear();
                await System.Windows.Threading.Dispatcher.Yield();
                Assert.False(closing!.IsVisible);
                Assert.False(closing.HasGpu);
            }
        }
        if (binding.Panels!=null)
        {
            Click("toolbar/preview");
            var preview=await opened();
            Assert.NotNull(preview);
            byte[] Picture()
            {
                var pixels=preview.Draw(TimeSpan.FromSeconds(.25),true);
                return Assert.IsType<byte[]>(pixels);
            }
            var before=Picture();
            var view=preview.Panel.View;
            Save(key+"-preview",BitmapSource.Create(view.PixelWidth,view.PixelHeight,96,96,
                PixelFormats.Bgra32,null,before,view.PixelWidth*4));
            if (loop)
            {
                Assert.Equal(ExpectedGraph("loop.error.txt"),preview.Failure);
                Assert.Equal("negative",preview.ErrorNode);
                Assert.Equal(0,preview.Publications);
                preview.Panel.Key(key.StartsWith("OpenGL") ? UiKey.Space : UiKey.Enter);
            }
            else if (invert)
            {
                Assert.Null(preview.Failure);
                // Change only the source texture. Inverting opaque red
                // must give cyan, including on the OpenGL framebuffer.
                var sample=BitmapSource.Create(1,1,96,96,PixelFormats.Bgra32,null,new byte[]{0,0,255,255},4);
                preview.SetSource(sample);
                var changed=Picture();
                var r=preview.Panel.Picture;
                int centre=4*((int)((r.Y+r.Height/2)*view.Projection.Scale)*view.PixelWidth+(int)((r.X+r.Width/2)*view.Projection.Scale));
                Assert.Equal(new byte[]{255,255,0,255},changed[centre..(centre+4)]);
                Assert.Equal(1,preview.Publications);
                preview.SetSource(ShaderPreviewWindow.Sample());
            }
            else
            {
                Assert.Null(preview.Failure);
                Assert.Equal(ExpectedGraph("animated.glsl"),preview.Compiled!.Glsl);
                Assert.Equal(1,preview.Publications);
                preview.Panel.Key(UiKey.Tab);
                preview.Panel.Key(UiKey.Home);
                Assert.Equal(0,preview.Panel.Fields.Single().Value);
                var after=Picture();
                var r=preview.Panel.Picture;
                int centre=4*((int)((r.Y+r.Height/2)*view.Projection.Scale)*view.PixelWidth+(int)((r.X+r.Width/2)*view.Projection.Scale));
                Assert.InRange(before[centre+1],(byte)250,(byte)255);
                Assert.InRange(after[centre+1],(byte)0,(byte)5);
                Assert.Equal(1,preview.Publications);
                Assert.Equal(1,doc.Graph!.Nodes.Single(n=>n.Id=="gain").Shader!.Values["x"]);
                preview.Panel.Key(UiKey.End);
            }
        }
        else if (loop)
        {
            await NavigateShaderError(project,editor);
        }
        if (loop)
        {
            binding.Sync();
            Assert.Equal("negative",Assert.Single(editor.SelectedBlockIds));
            Assert.Contains(canvas.Frame.Nodes,n=>n.Key=="Card/0/negative" && n.Semantics.Selected==true);
            Click("Input/0/negative",true);
            Assert.NotNull(ShaderGraphCompiler.Compile(doc.Graph!,project.Path,doc.FilePath));
            Undo();
            Assert.Equal(ExpectedGraph("loop.error.txt"),Assert.Throws<InvalidDataException>(()=>
                ShaderGraphCompiler.Compile(doc.Graph!,project.Path,doc.FilePath)).Message);
        }
        return capture("");
    }

    private static async Task NavigateShaderError(ProjectInfo project,ScriptEditor editor)
    {
        var tabs=new TabControl();
        tabs.Items.Add(new TabItem {Tag=editor});
        tabs.SelectedIndex=0;
        ShaderPreviewWindow? preview=null;
        var launcher=new EditorPreviewLauncher(tabs,w=>
        {
            preview=(ShaderPreviewWindow)w;
            w.ShowActivated=false; w.ShowInTaskbar=false; w.Left=-16000; w.Show();
        });
        await launcher.OpenAsync(project,editor,false,"kne",()=>true,default);
        try
        {
            for (int i=0;preview!.DiagnosticNode==null && i<200;i++) await Task.Delay(10);
            Assert.Equal("negative",preview.DiagnosticNode);
            Assert.False(preview.HasGpu);
            var button=((DockPanel)((Grid)preview.Content).Children[1]).Children.OfType<Button>().Single();
            var peer=new System.Windows.Automation.Peers.ButtonAutomationPeer(button);
            Assert.Contains("negative",peer.GetName());
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        finally { tabs.Items.Clear(); if (preview!.IsVisible) preview.Close(); }
    }
}
#endif

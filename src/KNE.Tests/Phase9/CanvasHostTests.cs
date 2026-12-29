// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Editor.UI;
using KNE.Editor.Sdl;
using Lidara.UI.Core;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase8;
using SkiaSharp;
using SDL;
using static SDL.SDL3;
using Xunit;
using Image=System.Windows.Controls.Image;
using Rect=KNE.Graphics.Abstractions.Rect;

namespace KNE.Tests.Phase9;

public sealed class CanvasTheoryAttribute : TheoryAttribute
{
    public CanvasTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("KNE_GPU_TEST")!="1" ||
            Environment.GetEnvironmentVariable("KNE_CANVAS_TEST")!="1")
            Skip="Run tools/Kne.EditorReference/Canvas.ps1 on Windows with texture sharing";
    }
}

public sealed partial class PreviewEmbeddingTests
{
    [DllImport("user32")] private static extern bool SetForegroundWindow(nint hwnd);
    private static bool Editing => Environment.GetEnvironmentVariable("KNE_CANVAS_EDIT")=="1";
    private static int Inspection => int.TryParse(Environment.GetEnvironmentVariable("KNE_CANVAS_INSPECT"),
        out int seconds) && seconds is >0 and <=15 ? seconds : 0;

    // Send to the probe's own SDL queue, without touching global input.
    private static unsafe void SelectStart()
    {
        int count;
        var windows=SDL_GetWindows(&count);
        SDL_Event e=default;
        try
        {
            Assert.Equal(1,count);
            e.key.windowID=SDL_GetWindowID(windows[0]);
        }
        finally { SDL_free(windows); }
        e.type=(uint)SDL_EventType.SDL_EVENT_KEY_DOWN;
        e.key.scancode=SDL_Scancode.SDL_SCANCODE_TAB;
        Assert.True(SDL_PushEvent(&e));
        e.key.scancode=SDL_Scancode.SDL_SCANCODE_RETURN;
        Assert.True(SDL_PushEvent(&e));
    }

    // D uses ordinary flow inputs and a single document revision. Never
    // attach a second editing controller or write this selection to disk.
    internal static CanvasIndex Snapshot(ScriptEditor editor)
    {
        return new(editor.Document!.Graph!.Nodes.Select(node=>
        {
            var outputs=node.Outputs().Select((p,i)=>(p.Label,p.Target,node.TargetInput(i))).ToArray();
            bool values=ShaderLibrary.IsData(node);
            string[] inputs=values ? ShaderLibrary.Get(node.Kind).Inputs : node.Plugin?.Inputs ?? (node.Kind is ScriptNodeKind.Start or ScriptNodeKind.Comment or
                ScriptNodeKind.Initialization ? [] : ["Вход"]);
            int rows=Math.Max(outputs.Length,inputs.Length);
            bool lua=editor.Document.Graph.IsVisualLua;
            string category=lua && node.Kind==ScriptNodeKind.Start ? "lua_flow" : node.Category;
            var mode=BlockAccessibility.GetMode(editor);
            bool dark=lua ? BlockAccessibility.Presentation(category,mode).Foreground==Colors.Black :
                node.Kind==ScriptNodeKind.Start || CalculationCompiler.IsCalculation(node.Kind) || editor.Document.Graph.IsShader;
            string summary=editor.Summary(node);
            return new CanvasBlock(node.Id,new(node.X,node.Y,node.Width,node.Height ?? Math.Max(136,88+rows*28)),
                node.Title,lua ? summary.ReplaceLineEndings(" ").Replace('\t',' ') : summary,
                (uint)SKColor.Parse(BlockLibrary.ColorFor(node)),dark,inputs,outputs)
            {
                Values=values,
                ShaderHeader=values && mode=="normal",
                Sources=values ? node.Shader!.Inputs.Select(p=>(Array.IndexOf(inputs,p.Key),p.Value.Node,p.Value.Output)).ToArray() : []
            };
        }).ToArray());
    }

    [CanvasTheory]
    [InlineData(1100,700)]
    [InlineData(1500,950)]
    public Task CanvasHosts(int width,int height) => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var copy=new CompatibilityProject("D");
        var project=await copy.LoadAsync();
        var editor=new ScriptEditor();
        if (Editing) editor.UseExternalCanvas(true);
        await editor.OpenAsync(copy.Root,project.MainScenePath);
        editor.GraphMode.IsChecked=true;
        var index=Snapshot(editor);
        Assert.Equal(203,index.Blocks.Length);
        Assert.Equal(203,index.Wires.Length);
        var host=new Window { Title="KNE · R06 · D", Content=Editing ? new Grid {Children={editor}} : editor, Width=width, Height=height,
            ShowInTaskbar=Desktop,ShowActivated=Desktop,Left=Desktop ? 32 : -16000,Top=Desktop ? 32 : -16000,
            WindowStartupLocation=WindowStartupLocation.Manual, ResizeMode=ResizeMode.NoResize };
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(60));
        Process? monitor=null;
        Task<string>? errors=null;
        var samples=new List<string>{Editing ? "route,samples,previewUs,commitUs,historyBytes,nodes,wires" :
            "route,frame,frequency,start,ready,end,visible,wires,commands,width,height,dpi"};
        try
        {
            host.Show();
            host.UpdateLayout();
            var hwnd=new WindowInteropHelper(host).Handle;
            if (Desktop)
            {
                host.Activate();
                while (GetForegroundWindow()!=hwnd) await Task.Delay(100,timeout.Token);
                if (!Editing && Inspection==0)
                {
                    monitor=StartMonitor();
                    errors=monitor.StandardError.ReadToEndAsync();
                    await Task.Delay(1100);
                }
            }
            Assert.True(editor.GraphScroll.IsVisible);
            var dpi=VisualTreeHelper.GetDpi(editor.GraphScroll);
            int w=(int)Math.Round(editor.GraphScroll.ActualWidth*dpi.DpiScaleX);
            int h=(int)Math.Round(editor.GraphScroll.ActualHeight*dpi.DpiScaleY);
            Assert.True(w>300 && h>200,$"Unexpected canvas size {w} × {h}");
            foreach (var api in new[]{OutputMode.Vulkan,OutputMode.OpenGL})
            {
                // Reverse host order on the second size. Each host gets a
                // new UI tree and device. Capture only before timed motion.
                byte[]? first=null;
                foreach (bool embedded in new[]{width==1100,width!=1100})
                {
                    // The linked WPF window remains visible in manual SDL
                    // inspection. Automated runs need only its inspector.
                    if (Editing) editor.UseExternalCanvas(embedded || Inspection==0);
                    var bytes=await CanvasRoute(editor,index,hwnd,new(w,h,dpi.PixelsPerInchX),api,embedded,samples,copy.Root);
                    if (!Editing && first!=null) Assert.True(bytes.AsSpan().SequenceEqual(first),$"{api} host pixel mismatch");
                    first=bytes;
                    if (monitor!=null) Assert.False(monitor.HasExited);
                }
            }
            if (Editing)
            {
                var model=editor.Document!.Graph!;
                var selection=editor.SelectedBlockIds.ToArray();
                var history=editor.Document.History;
                var camera=(editor.CanvasPan.X,editor.CanvasPan.Y,editor.ZoomSlider.Value);
                editor.UseExternalCanvas(false);
                Assert.Same(model,editor.Document.Graph);
                Assert.Same(history,editor.Document.History);
                Assert.Equal(selection,editor.SelectedBlockIds.ToArray());
                Assert.Equal(camera,(editor.CanvasPan.X,editor.CanvasPan.Y,editor.ZoomSlider.Value));
                Assert.Equal(model.Nodes.Count,editor.GraphCanvas.Children.OfType<Border>().Count(b=>b.Tag is string));
            }
        }
        finally
        {
            host.Close();
            if (Folder!=null) File.WriteAllLines(Path.Combine(Folder,"canvas.csv"),samples);
            if (monitor!=null)
            {
                using (monitor)
                {
                    await monitor.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(32));
                    var log=await errors!;
                    File.WriteAllText(Path.Combine(Folder!,"present.log"),log);
                    Assert.True(monitor.ExitCode==0,log);
                }
            }
        }
    },(Editing ? 300 : 125)+4*Inspection);

    private static async Task<byte[]> CanvasRoute(ScriptEditor editor,CanvasIndex index,nint hwnd,UiViewport view,
        OutputMode api,bool embedded,List<string> samples,string projectRoot,ProjectInfo? special=null)
    {
        int w=view.PixelWidth,h=view.PixelHeight;
        string key=api+(embedded ? "-WPF" : "-SDL");
        if (special!=null) key+="-"+Path.GetFileNameWithoutExtension(editor.Document!.FilePath);
        var target=embedded ? Shared(api) : null;
        OutputDiagnostics probe=target!=null ? target : new PreviewCapture(api);
        using var display=new SceneDisplay {Probe=probe};
        using var gpu=display.Open(api,"KNE · R06 · "+key,w,h,default,hidden:true);
        using var texture=target;
        target?.Attach(hwnd,w,h);
        using var events=gpu.Observe(()=>{});
        using var canvas=new FlowCanvas(index);
        SKColor Theme(string name,SKColor fallback) => editor.GraphScroll.TryFindResource("Editor."+name)
            is SolidColorBrush brush ? new(brush.Color.R,brush.Color.G,brush.Color.B) : fallback;
        using var ink=new CanvasInk(canvas,Theme("Surface",SKColors.White),
            Theme("Text",SKColors.DarkSlateGray),Theme("Muted",SKColors.SlateGray));
        gpu.Layer.CanvasContent=ink.Draw;
        Rect bounds=new(0,0,w,h);
        var bg=new KNE.Graphics.Abstractions.Rectangle((uint)Theme("Canvas",SKColors.WhiteSmoke));
        var frame=new DrawingFrame(new(1,1,1,1),new(0,0,1,1),default,
            FramePlan.Compose([new(bounds,bounds,bg)],ResourceTable.Empty)) {Width=w,Height=h};
        void Submit() => gpu.Present(frame);
        void Draw()
        {
            if (target==null) Submit();
            else target.Present(Submit);
        }
        var grid=(Grid)editor.GraphScroll.Child;
        var image=new Image { Source=target?.Image,Stretch=Stretch.Fill,Focusable=true,SnapsToDevicePixels=true };
        var input=canvas.Root.Input;
        void Mouse(MouseButtonEventArgs e,bool press)
        {
            var p=e.GetPosition(image);
            double x=p.X*w/image.ActualWidth,y=p.Y*h/image.ActualHeight;
            if (press) { image.Focus(); image.CaptureMouse(); input.Press(x,y); }
            else { input.Release(x,y); image.ReleaseMouseCapture(); }
            e.Handled=true;
        }
        if (!Editing)
        {
            image.MouseLeftButtonDown+=(_,e)=>Mouse(e,true);
            image.MouseLeftButtonUp+=(_,e)=>Mouse(e,false);
        }
        image.LostMouseCapture+=(_,_)=>input.CancelPress();
        image.LostKeyboardFocus+=(_,_)=>input.Activate(false);
        image.GotKeyboardFocus+=(_,_)=>input.Activate(true);
        var host=Window.GetWindow(grid);
        // The editor resolves its own graph shortcuts during tunnelling.
        // Route only events addressed to our surface before that handler.
        void CanvasKey(object sender,KeyEventArgs e)
        {
            if (e.OriginalSource!=image) return;
            if (e.Key is Key.Enter or Key.Space or Key.Tab)
                e.Handled=input.Key(Enum.Parse<UiKey>(e.Key==Key.Enter ? "Enter" : e.Key.ToString()),
                    Keyboard.Modifiers.HasFlag(ModifierKeys.Shift),e.IsRepeat);
        }
        void Native(WindowInput e)
        {
            if (embedded) return;
            switch (e.Action)
            {
                case WindowAction.Press: input.Press(e.X,e.Y); break;
                case WindowAction.Release: input.Release(e.X,e.Y); break;
                case WindowAction.Blur: input.Activate(false); break;
                case WindowAction.Focus: input.Activate(true); break;
                case WindowAction.Key when e.Key is WindowKey.Tab or WindowKey.Enter or WindowKey.Space:
                    input.Key(Enum.Parse<UiKey>(e.Key.ToString()),e.Shift,e.Repeat); break;
                case WindowAction.Close: throw new OperationCanceledException(key);
            }
        }

        var old=editor.GraphCanvas.Visibility;
        try
        {
            if (embedded)
            {
                if (!Editing) host.PreviewKeyDown+=CanvasKey;
                editor.GraphCanvas.Visibility=Visibility.Hidden;
                grid.Children.Insert(grid.Children.IndexOf(editor.GraphCanvas)+1,image);
                grid.UpdateLayout();
                Assert.Equal(w,(int)Math.Round(image.ActualWidth*view.Dpi/96));
                Assert.Equal(h,(int)Math.Round(image.ActualHeight*view.Dpi/96));
            }
            var owner=embedded ? hwnd : gpu.NativeHandle;
            if (Desktop)
            {
                if (!embedded) gpu.Show();
                SetForegroundWindow(owner);
                if (embedded) image.Focus();
                await Task.Delay(200);
                Assert.Equal(owner,GetForegroundWindow());
            }
            if (Editing)
            {
                return await RunEdits(editor,canvas,view,gpu,events,target,ink,image,Draw,key,samples,projectRoot,display,special);
            }
            events.Drain(Native);
            input.Activate(true);
            CanvasView initial=new(view,new(0,0,1));
            canvas.Update(initial);
            Draw();
            if (embedded)
            {
                var source=PresentationSource.FromVisual(image)!;
                foreach (var k in new[]{Key.Tab,Key.Enter})
                {
                    var args=new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,k)
                        {RoutedEvent=Keyboard.PreviewKeyDownEvent};
                    image.RaiseEvent(args);
                    Assert.True(args.Handled);
                }
            }
            else
            {
                SelectStart();
                events.Drain(Native);
            }
            Assert.Equal("start",canvas.Selected);
            var hit=initial.Pixels.Map(index.Blocks[1].Box);
            Assert.True(input.Press(hit.X+10,hit.Y+10));
            Assert.True(input.Release(hit.X+10,hit.Y+10));
            Assert.Equal("answer",canvas.Selected);
            canvas.Update(initial);
            byte[]? capture=null;
            if (!embedded) gpu.Device.Capture=bytes=>capture=bytes.ToArray();
            try { Draw(); }
            finally { gpu.Device.Capture=null; }
            capture ??= target!.ReadPixels();
            Assert.Equal(4*w*h,capture.Length);
            Save(key,BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,capture,4*w));
            Assert.True(capture.Distinct().Take(10).Count()==10);
            if (!Desktop) return capture;
            if (Inspection>0)
            {
                // Manual reading and selection use a fixed camera and are
                // explicitly excluded from the automated motion series.
                var until=Stopwatch.StartNew();
                while (until.Elapsed.TotalSeconds<Inspection)
                {
                    events.Drain(Native);
                    canvas.Update(initial);
                    Draw();
                    await Task.Delay(16);
                }
                return capture;
            }

            // Same deterministic 60 Hz trajectory. Wait asynchronously so
            // WPF can service layout and D3DImage during the interval.
            TaskCompletionSource? wake=null;
            using var timer=FrameTimer.TryCreate(()=>wake!.TrySetResult());
            Assert.NotNull(timer);
            var start=Stopwatch.GetTimestamp();
            for (int i=-24;i<150;i++)
            {
                var delay=TimeSpan.FromSeconds((i+24)/60d)-Stopwatch.GetElapsedTime(start);
                if (delay>TimeSpan.Zero)
                {
                    wake=new(TaskCreationOptions.RunContinuationsAsynchronously);
                    Assert.True(timer.Arm(delay));
                    await wake.Task.WaitAsync(TimeSpan.FromSeconds(2));
                }
                // Skip missed deadlines instead of flooding the presentation queue.
                i=Math.Max(i,(int)(Stopwatch.GetElapsedTime(start).TotalSeconds*60)-24);
                if (i>=150) break;
                events.Drain(Native);
                Assert.Equal(owner,GetForegroundWindow());
                long tick=Stopwatch.GetTimestamp();
                canvas.Update(initial with {Camera=new(-2*i,-.75*i,1)});
                long ready=Stopwatch.GetTimestamp();
                Draw();
                long end=Stopwatch.GetTimestamp();
                if (i>=0) samples.Add(FormattableString.Invariant(
                    $"{key},{i},{Stopwatch.Frequency},{tick},{ready},{end},{canvas.VisibleCards},{canvas.VisibleLinks.Count},{canvas.Frame.Commands.Count},{w},{h},{view.Dpi}"));
            }
            if (embedded) CheckForeground(grid);
            await Task.Delay(150);
            return capture;
        }
        finally
        {
            gpu.Layer.CanvasContent=null;
            host.PreviewKeyDown-=CanvasKey;
            image.Source=null;
            if (embedded) grid.Children.Remove(image);
            editor.GraphCanvas.Visibility=old;
        }
    }
}
#endif

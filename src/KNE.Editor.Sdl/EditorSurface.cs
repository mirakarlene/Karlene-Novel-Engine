// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using SkiaSharp;

namespace KNE.Editor.Sdl;

// Standalone design surfaces use the same presentation layer without
// exposing the graphics device to the editor assembly.
internal static class EditorCanvas
{
    // The next SDL pump rebuilds the surface using fresh client metrics.
    // Device/surface loss and readback failures still reach the owner.
    internal static bool TryPresent(SceneWindow window,DrawingFrame frame)
    {
        try { window.Present(frame); return true; }
        catch (OutputFault error) when (error.Loss==OutputLoss.Outdated && window.RefreshPending) { return false; }
    }

    internal static void Attach(SceneWindow surface,Action<SKCanvas> paint) => surface.Layer.CanvasContent=paint;
    internal static (int W,int H) Size(GameViewport metrics) => SceneWindow.Size(metrics);
}

internal interface IEditorBinding : IDisposable
{
    BrowserPanel Panel { get; }
    bool Ready { get; }
}

internal interface IEditorIcons : IDisposable
{
    SKImage? Resolve(BrowserPanel panel,string key);
}

internal partial class EditorSurface<TBinding,TIcons> : IDisposable
    where TBinding:class,IEditorBinding
    where TIcons:class,IEditorIcons,new()
{
    private readonly SceneWindow window;
    private readonly WindowEvents events;
    private readonly SKTypeface face,mono;
    private readonly SkiaReceiver renderer;
    private readonly FormIcons formIcons = new();
    private readonly EditorAutomation automation;
    private bool typing,disposed;
    private long revision;
    private readonly int minimumWidth,minimumHeight;
    internal TBinding Binding { get; }
    internal BrowserPanel Panel => Binding.Panel;
    internal TIcons Icons { get; } = new();
    internal bool Repaint { get; private set; }
    internal bool Closed { get; private set; }
    internal nint Handle => window.NativeHandle;
    internal void Own(SceneWindow child) => child.SetModalParent(window);

    internal Func<string,SKImage?>? ShellImage { get; set; }
    internal Func<bool>? Enabled { get; set; }
    internal IUiClipboard Clipboard=>automation.Clipboard;
    internal Func<WindowInput,bool>? ShellInput { get; set; }
    // Hidden test windows simulate the selected display DPI. A queued SDL
    // resize event otherwise replaces it with the physical desktop's DPI.
    internal double? SimulationDpi { get; set; }
    internal void FitHeight(int pixels)
    {
        if (Panel.View.PixelHeight==pixels) return;
        var metrics=window.Resize(Panel.View.PixelWidth,pixels);
        ResizeOutput(metrics);
        var (w,h)=SceneWindow.Size(metrics);
        Panel.Resize(new(w,h,Panel.View.Projection.Scale*96));
    }

    internal void Visible(bool value)
    {
        if (value) window.Show();
        else window.Hide();
    }

    internal OutputMode Api { get; }
    internal EditorSurface(SceneDisplay display,OutputMode api,Func<IUiTextMetrics,TBinding> create,
        Action<Action> post,UiViewport view,bool show=false,string title="Проект",int minWidth=1100,int minHeight=700,
        EditorSurface<TBinding,TIcons>? parent=null,FormSheet? initial=null)
    {
        Api = api;
        minimumWidth=minWidth;
        minimumHeight=minHeight;
        window = display.Open(api,title,view.PixelWidth,view.PixelHeight,default,hidden:true);
        try
        {
            if (parent != null) window.SetModalParent(parent.window);
            if (initial is BreakSheet or CreationForm and not CompatibilitySheet or TransferForm { Resizable:false }) window.FixedSize();
            events = window.Observe(() => {});
            events.EditorInput = true;
            face = SKTypeface.FromFamilyName("Segoe UI");
            mono = SKTypeface.FromFamilyName("Consolas");
            renderer = new(() => null,key => key.StartsWith("form/") ? formIcons.Resolve(key) : ShellImage?.Invoke(key) ?? Icons.Resolve(Panel,key),face,mono)
            {
                SnapControlEdges = true,
                // Fractional scaling can place a sample exactly between two icon
                // texels. Keep the existing sampling for minimaps and other artwork.
                ImageSampling = static key => key.StartsWith("icon/",StringComparison.Ordinal)
                    ? new(SKFilterMode.Linear) : default
            };
            Binding = create(renderer);
            Panel.Resize(view,initial);
            window.Layer.CanvasContent = Paint;
            window.MinimumSize((int)(minWidth*view.Projection.Scale),(int)(minHeight*view.Projection.Scale));
            automation = new(Handle,Panel.Root,() => (Binding.Ready || Panel.Running || Panel.Sheet != null) && !Closed && Enabled?.Invoke() != false,Refresh,post);
            if (show) window.Show();
        }
        catch
        {
            automation?.Dispose();
            Binding?.Dispose();
            renderer?.Dispose();
            mono?.Dispose();
            face?.Dispose();
            events?.Dispose();
            window.Dispose();
            throw;
        }
    }

    internal void Refresh()
    {
        if (Closed || disposed) return;
        Panel.UpdateCode();
        Panel.Root.TryPresent();
        automation.Publish();
        if (typing != Panel.Typing) window.TextInput(typing = Panel.Typing);
        if (typing && Panel.InCode && Panel.Root.Input.Caret is {} cursor)
            window.InputArea((int)cursor.X,(int)cursor.Y,1,Math.Max(1,(int)Math.Ceiling(cursor.Height)));
    }

    internal void Input(WindowInput input)
    {
        if (Closed || disposed) return;
        if (Enabled?.Invoke() == false || ShellInput?.Invoke(input) == true) return;
        if (input.Action==WindowAction.Move && Panel.WelcomeVisible)
        {
            var (x,y)=Panel.View.Projection.ToLocal(input.X,input.Y);
            pointer=new(x,y);
        }
        if (input.Action==WindowAction.Blur) pointer=null;
        if (input.Action == WindowAction.Repaint) Repaint=true;
        if (input.Action == WindowAction.Close) { Closed = true; return; }
        if (input.Action is WindowAction.Blur or WindowAction.Focus)
        {
            Panel.Cancel();
            Panel.Root.Input.Activate(input.Action == WindowAction.Focus);
        }
        // Launch refreshes the project before publish. The old file snapshot
        // is no longer actionable, but cancellation still belongs to this task.
        if (!Binding.Ready && !Panel.Running && Panel.Sheet == null) return;
        if (GraphInput(input)) { Refresh(); return; }
        switch (input.Action)
        {
            case WindowAction.Press: Panel.Press(input.X,input.Y,input.RightButton,input.Shift); break;
            case WindowAction.Release: Panel.Release(input.X,input.Y,input.DoubleClick); break;
            case WindowAction.Move: Panel.Move(input.X,input.Y); break;
            case WindowAction.Wheel: Panel.Wheel(input.X,input.Y,input.Steps,input.Control,input.Shift); break;
            case WindowAction.Composition when Panel.InCode:
                Panel.Root.Input.Compose(string.IsNullOrEmpty(input.Text) ? null : input.Text);
                break;
            case WindowAction.Text: Panel.Root.Input.Text(input.Text ?? ""); break;
            case WindowAction.Key when Panel.InCode && input.Control && input.Key==WindowKey.Tab:
                Panel.Root.Input.MoveFocus(input.Shift);
                break;
            case WindowAction.Key:
                if ((input.Control && input.Shortcut=='F' || input.ScanCode==66) &&
                    Panel.CodeShortcut(input.Shortcut,input.ScanCode==66 && !input.Repeat)) break;
                if (input.Repeat && input.Key is WindowKey.Enter or WindowKey.Space) break;
                if (input.Control && input.Shortcut is 'A' or 'V' or 'X' or 'C' or 'Z' or 'Y')
                    Panel.Key(input.Shortcut switch
                    {
                        'A'=>UiKey.SelectAll, 'V'=>UiKey.Paste, 'X'=>UiKey.Cut, 'C'=>UiKey.Copy,
                        'Z'=>UiKey.Undo, _=>UiKey.Redo
                    },clipboard:automation.Clipboard);
                else if (Enum.TryParse<UiKey>(input.Key.ToString(),out var key))
                    Panel.Key(key,input.Shift,input.Alt);
                break;
        }
        Refresh();
    }

    internal Action? BeforePump { get; set; }
    private long nextDraw;
    internal int FrameRate { get; set; }
    internal void Cache(long budget,bool clear=false)
    {
        window.Layer.CanvasCacheLimit=budget;
        if (!clear) return;
        window.Layer.PurgeCanvasCache=true;
        formIcons.Dispose();
        Repaint=true;
    }
    internal void FixedSize()=>window.FixedSize();
    internal void Minimize() => window.Resize(0,0);
    internal void Restore() => window.Restore();

    internal void Pump()
    {
        BeforePump?.Invoke();
        bool resized = false;
        events.Drain(e => { if (e.Action == WindowAction.Resize) resized = true; else Input(e); });
        if (Closed) return;
        if (resized || window.RefreshPending)
        {
            var metrics = window.Metrics();
            var (width,height) = SceneWindow.Size(metrics);
            if (width <= 0 || height <= 0) return;
            ResizeOutput(metrics);
            var dpi=SimulationDpi ?? metrics.DpiX*96;
            if (Math.Abs(dpi-Panel.View.Dpi)>.01)
                window.MinimumSize((int)Math.Round(minimumWidth*dpi/96),(int)Math.Round(minimumHeight*dpi/96));
            Panel.Resize(new(width,height,dpi));
            Repaint=true;
        }
        Refresh();
    }

    private void Paint(SKCanvas c)
    {
        if (Panel.WelcomeVisible) WelcomeArt(c);
        renderer.Draw(c,Panel.Frame);
        if (Panel.Sheet != null) return;
        if (Panel.InspectorWindow)
        {
            if (Panel.LocalInspector is {} inspector) InspectorInk.Paint(c,inspector,face);
            return;
        }
        using (new SKAutoCanvasRestore(c))
        {
            // Skia paints the canvas after the retained UI. Do not cover the
            // popup or its focus outline when it overlaps the scene.
            if (Panel.Picking)
            {
                var r=Panel.PickerBox;
                float scale=(float)Panel.View.Projection.Scale;
                c.ClipRect(SKRect.Create((float)r.X*scale,(float)r.Y*scale,(float)r.Width*scale,(float)r.Height*scale),SKClipOperation.Difference);
            }
            if (Panel.TriggerPrompt!=null)
            {
                // The card is in the retained tree. Keep it above the custom
                // canvas and darken the graph pixels drawn after that tree.
                var box=Panel.TriggerBox;
                float scale=(float)Panel.View.Projection.Scale;
                c.ClipRect(SKRect.Create((float)box.X*scale,(float)box.Y*scale,(float)box.Width*scale,(float)box.Height*scale),SKClipOperation.Difference);
                DrawGraph(c);
                var a=Panel.CanvasArea;
                using var shade=new SKPaint { Color=new SKColor(0xb0101827) };
                c.DrawRect(SKRect.Create((float)a.X*scale,(float)a.Y*scale,(float)a.Width*scale,(float)a.Height*scale),shade);
                return;
            }
            DrawGraph(c);
        }
        if (Panel.SpeakerColor is {} picker) PaintPicker(c,picker);
        // Draw chevrons as strokes. Segoe UI does not contain every
        // directional glyph and missing glyphs obscure the expansion state.
        using (var arrow = new SKPaint { Color=SKColors.White,IsAntialias=true,StrokeWidth=1.5f })
        {
            foreach (var n in Panel.Frame.Nodes)
            {
                bool fold = n.Key.StartsWith("fold/");
                if (n.Visible.IsEmpty || !fold && !n.Key.StartsWith("actions/")) continue;
                using var state = new SKAutoCanvasRestore(c);
                c.Translate((float)n.Bounds.X,(float)n.Bounds.Y);
                c.Scale((float)n.Transform.Scale);
                c.Translate(fold ? 10 : 164,fold ? 13 : 17);
                if (fold && !Panel.Model.Expanded(n.Key[5..])) c.RotateDegrees(-90);
                c.DrawLine(-4,-2,0,2,arrow);
                c.DrawLine(0,2,4,-2,arrow);
            }
        }
        if (Panel.Scenes is not {} scenes) return;
        var map = Panel.Map;
        using var restore = new SKAutoCanvasRestore(c);
        c.Scale((float)Panel.View.Projection.Scale);
        c.Translate((float)map.X,(float)map.Y);
        c.ClipRect(SKRect.Create((float)map.Width,(float)map.Height));
        c.Translate((float)Panel.PanX+20,(float)Panel.PanY+20);
        c.Scale((float)Panel.Zoom);
        var nodes = scenes.Nodes.ToDictionary(n => n.Id);
        // Keep connectors behind the opaque cards despite drawing the Skia
        // overlay after the retained UI pass.
        foreach (var n in scenes.Nodes)
            c.ClipRect(SKRect.Create((float)n.X,(float)n.Y,320,100),SKClipOperation.Difference);
        using var paint = new SKPaint { Color=new SKColor(0xfff49a47),IsAntialias=true,StrokeWidth=1.5f };
        foreach (var edge in scenes.Edges)
        {
            var from = nodes[edge.From];
            var to = nodes[edge.To];
            float x = (float)from.X+320, y = (float)from.Y+48, end = (float)to.X, top = (float)to.Y+48;
            float bend = Math.Max(50,Math.Abs(end-x)/2);
            using var path = new SKPath();
            path.MoveTo(x,y);
            if (edge.From == edge.To) path.CubicTo(x+50,y+90,end-50,top+90,end,top);
            else path.CubicTo(x+bend,y,end-bend,top,end,top);
            paint.Style = SKPaintStyle.Stroke;
            c.DrawPath(path,paint);
            path.Reset();
            path.MoveTo(end,top);
            path.LineTo(end-9,top-5);
            path.LineTo(end-9,top+5);
            path.Close();
            paint.Style = SKPaintStyle.Fill;
            c.DrawPath(path,paint);
        }
    }

    private int replacements;
    private void ResizeOutput(GameViewport view)
    {
        try { window.Rebuild(view,OutputLoss.Outdated); }
        catch (OutputFault error) { RestoreOutput(view,error); }
    }

    private void RestoreOutput(GameViewport view,OutputFault error)
    {
        Panel.Cancel();
        Panel.Graph?.Gestures.Cancel();
        Panel.LocalInspector?.Cancel();
        inspectorPressed=sliding=false;
        if (error.Loss!=OutputLoss.Device)
        {
            try { window.Rebuild(view,error.Loss); return; }
            catch (OutputFault retry) { error=retry; }
        }
        // The lifetime limit includes a replacement that fails on its first
        // real frame. Normal resizes and surface-only repairs cost no retries.
        while (replacements < (Api==OutputMode.Vulkan ? 3 : 1))
        {
            replacements++;
            try { window.ReplaceCanvasDevice(view); return; }
            catch (OutputFault retry) { error=retry; }
        }
        throw new OutputFault("editor-recovery",error.Message,cause:error);
    }

    internal byte[]? Draw(bool capture=false)
    {
        // Keep pumping input between frame deadlines. Repaint retains the
        // latest revision even when the caller already marked it as shown.
        if (!capture && FrameRate>0)
        {
            long now=System.Diagnostics.Stopwatch.GetTimestamp();
            if (nextDraw>now) { Repaint=true; Thread.Sleep(1); return null; }
            nextDraw=now+System.Diagnostics.Stopwatch.Frequency/FrameRate;
        }
        Refresh();
        var view = Panel.View;
        Rect r = new(0,0,view.PixelWidth,view.PixelHeight);
        var plan = FramePlan.Compose([new(r,r,new Rectangle(0xff191527))],ResourceTable.Empty);
        var frame = new DrawingFrame(new(1,1,1,++revision),new(0,0,1,1),default,plan)
            { Width=view.PixelWidth,Height=view.PixelHeight };
        // Retry only presentation of the retained revision. Never dispatch
        // the input or the command that produced this frame a second time.
        for (int attempt=0;;attempt++)
        {
            try { return Submit(frame,capture); }
            catch (OutputFault error)
            {
                var metrics=window.Metrics();
                var (w,h)=SceneWindow.Size(metrics);
                if (w<=0 || h<=0) { Repaint=true; return null; }
                RestoreOutput(metrics,attempt==0 ? error : new OutputFault(error.Stage,error.Message,cause:error));
                if (w!=frame.Width || h!=frame.Height)
                {
                    Panel.Resize(new(w,h,SimulationDpi??metrics.DpiX*96));
                    Repaint=true;
                    return null;
                }
            }
        }
    }

    private byte[]? Submit(DrawingFrame frame,bool capture)
    {
        byte[]? pixels = null;
        if (capture) window.Device.Capture = data => pixels = data.ToArray();
        try
        {
            if (capture) window.Present(frame);
            else if (!EditorCanvas.TryPresent(window,frame)) { Repaint=false; return null; }
            Repaint=Panel.WelcomeVisible || Panel.Style.LuaMotion && Panel.Graph?.Overlay?.LuaLibrary==true ||
                Panel.Style.Gradient && Panel.Style.Vision=="normal" && Panel.Graph?.Canvas.Index.Blocks.Any(b=>b.ShaderHeader)==true;
        }
        finally { window.Device.Capture = null; }
        return pixels;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        wash?.Dispose();
        particle.Dispose();
        canvasInk?.Dispose();
        automation.Dispose();
        events.Dispose();
        Binding.Dispose();
        Icons.Dispose();
        formIcons.Dispose();
        renderer.Dispose();
        mono.Dispose();
        face.Dispose();
        window.Dispose();
    }
}

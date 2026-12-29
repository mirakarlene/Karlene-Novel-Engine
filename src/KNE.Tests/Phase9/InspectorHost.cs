// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using KNE.Editor.Sdl;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using SkiaSharp;

namespace KNE.Tests.Phase9;

// One panel and one graph command owner. Detaching changes only the
// projection, input mailbox and automation provider, not the UiEditor objects.
internal sealed partial class InspectorHost : IDisposable
{
    private readonly SceneDisplay display;
    private readonly ScriptEditor editor;
    private readonly bool show;
    private UiViewport separate;
    private readonly SceneWindow main;
    private readonly WindowEvents events;
    private readonly SKTypeface face;
    private readonly SkiaReceiver renderer;
    private readonly FlowCanvas canvas;
    private readonly CanvasInk ink;
    private UiViewport view;
    private CanvasBinding graph = null!;
    private Editor.Sdl.EditorAutomation automation = null!;
    private WindowEvents? floatingEvents;
    private SceneWindow? floating;
    private bool changeWindow, inspectorFocus, disposed, mainText, separateText;
    private long revision;
    internal InspectorBinding Binding { get; }
    internal InspectorPanel Panel => Binding.Panel;
    internal CanvasBinding Graph => graph;
    internal FlowCanvas Canvas => canvas;
    internal bool Detached => floating != null;
    internal nint InspectorHandle => (floating ?? main).NativeHandle;
    internal bool Closed { get; private set; }

    internal InspectorHost(SceneDisplay display,OutputMode api,ScriptEditor editor,UiViewport view,
        UiViewport separate,bool show = false)
    {
        this.display = display;
        this.editor = editor;
        this.view = view;
        this.show = show;
        this.separate = separate;
        main = display.Open(api,"Блок-схема",view.PixelWidth,view.PixelHeight,default,hidden:true);
        try
        {
            events = main.Observe(() => {});
            events.EditorInput = true;
            face = SKTypeface.FromFamilyName("Segoe UI");
            renderer = new(() => null,typeface:face);
            Binding = new(editor,renderer,() => changeWindow = true);
            canvas = new(PreviewEmbeddingTests.Snapshot(editor));
            ink = new(canvas,new SKColor(0xff241e32),SKColors.White,SKColors.LightSlateGray);
            main.Layer.CanvasContent = Paint;
            main.MinimumSize((int)(860*view.Projection.Scale),(int)(510*view.Projection.Scale));
            Project();
            if (show) main.Show();
        }
        catch
        {
            automation?.Dispose();
            graph?.Dispose();
            ink?.Dispose();
            canvas?.Dispose();
            Binding?.Dispose();
            renderer?.Dispose();
            face?.Dispose();
            events?.Dispose();
            main.Dispose();
            throw;
        }
    }

    private UiViewport GraphView => Detached ? view : view with
        { PixelWidth = view.PixelWidth-(int)Math.Round(210*view.Projection.Scale) };

    private void Project()
    {
        graph?.Dispose();
        graph = new(editor,canvas,GraphView,false);
        Binding.Resize(Detached ? separate : view,Detached);
        var dispatcher=System.Windows.Threading.Dispatcher.CurrentDispatcher;
        automation = new(InspectorHandle,Binding.Panel.Root,()=>Binding.Current,Refresh,a=>dispatcher.BeginInvoke(a));
        Refresh();
    }

    private void Switch()
    {
        changeWindow = false;
        Panel.Cancel();
        automation.Dispose();
        if (floating != null)
        {
            floatingEvents!.Dispose();
            floatingEvents = null;
            floating.Dispose();
            floating = null;
            separateText = false;
        }
        else
        {
            floating = display.Open(main.Api,"Свойства блока",separate.PixelWidth,separate.PixelHeight,default,hidden:true);
            floatingEvents = floating.Observe(() => {});
            floatingEvents.EditorInput = true;
            int min = (int)Math.Ceiling(320*separate.Projection.Scale);
            floating.MinimumSize(min,min);
            floating.Layer.CanvasContent = PaintInspector;
            if (show) floating.Show();
        }
        inspectorFocus = true;
        Project();
    }

    internal void Refresh()
    {
        if (disposed || Closed) return;
        if (!Binding.Alive) { Closed = true; return; }
        graph.Sync();
        Binding.Sync();
        Panel.Root.TryPresent();
        automation.Publish();
        bool typing = graph.Modal || (!Detached && inspectorFocus && Panel.Typing);
        if (typing != mainText) main.TextInput(mainText = typing);
        if (floating != null && separateText != Panel.Typing) floating.TextInput(separateText = Panel.Typing);
    }

    internal void Input(WindowInput e,bool separateWindow = false)
    {
        if (disposed || Closed || separateWindow && !Detached) return;
        Refresh();
        if (Closed) return;
        if (e.Action == WindowAction.Close)
        {
            if (separateWindow) changeWindow = true;
            else Closed = true;
            return;
        }
        var input = Panel.Root.Input;
        var previous = Panel.Focused;
        bool pointer = e.Action is WindowAction.Move or WindowAction.Press or WindowAction.Release or WindowAction.Wheel;
        bool over = pointer && e.X >= GraphView.PixelWidth;
        bool here = separateWindow || !Detached && !graph.Modal &&
            (pointer ? Panel.Captured || over && !graph.Gestures.Captured : inspectorFocus);
        if (e.Action == WindowAction.Press)
        {
            editor.EndInspectorTyping();
            inspectorFocus = here;
            if (!here && !Detached) input.ClearFocus();
        }
        if (e.Action is WindowAction.Blur or WindowAction.Focus)
        {
            if (separateWindow || !Detached)
            {
                if (e.Action == WindowAction.Blur) { Panel.Cancel(); editor.EndInspectorTyping(); }
                input.Activate(e.Action == WindowAction.Focus);
            }
            if (!separateWindow) graph.Native(e);
        }
        else if (!here)
        {
            if (e.Action == WindowAction.Move && !Detached && !over) Panel.Leave();
            if ((!over || graph.Gestures.Captured || graph.Modal) &&
                !editor.TryInspectorCommand(() => graph.Native(e)))
            {
                graph.Gestures.Cancel();
                inspectorFocus = true;
                Binding.Sync(true,previous);
            }
        }
        else if (!e.RightButton)
        {
            switch (e.Action)
            {
                case WindowAction.Press: Panel.Press(e.X,e.Y,e.Shift); break;
                case WindowAction.Move:
                    if (e.LeftPressed == false && Panel.Captured) Panel.Cancel();
                    Panel.Motion(e.X,e.Y);
                    break;
                case WindowAction.Release: Panel.Release(e.X,e.Y); break;
                case WindowAction.Wheel: Panel.Wheel(e.Steps); break;
                case WindowAction.Text: Panel.Text(e.Text ?? ""); break;
                case WindowAction.Key:
                    if (e.Repeat && (e.Control || e.Alt || e.Key is WindowKey.Enter or WindowKey.Space)) break;
                    if (e.Key == WindowKey.Tab) editor.EndInspectorTyping();
                    if (e.Control && e.Shortcut is 'A' or 'Z' or 'Y' or 'C' or 'X' or 'V')
                        Panel.Key(e.Shortcut switch { 'A'=>UiKey.SelectAll,'Z'=>UiKey.Undo,'Y'=>UiKey.Redo,
                            'C'=>UiKey.Copy,'X'=>UiKey.Cut,_=>UiKey.Paste },clipboard:automation.Clipboard);
                    else if (Enum.TryParse<UiKey>(e.Key.ToString(),out var key)) Panel.Key(key,e.Shift,e.Alt);
                    break;
            }
        }
        Refresh();
    }

    internal void Pump()
    {
        if (Closed || disposed) return;
        // Never dispose a route from inside its own Drain. Events after a
        // detach request still belong to the previous input generation.
        void Drain(SceneWindow window,WindowEvents route,bool other)
        {
            bool resize = false;
            route.Drain(e =>
            {
                if (changeWindow) return;
                if (e.Action == WindowAction.Resize) resize = true;
                else Input(e,other);
            });
            if (Closed || changeWindow || !resize && !window.RefreshPending) return;
            var metrics = window.Metrics();
            var (width,height) = SceneWindow.Size(metrics);
            if (width <= 0 || height <= 0) return;
            window.Rebuild(metrics,OutputLoss.Outdated);
            var next = new UiViewport(width,height,metrics.DpiX*96);
            if (other) Binding.Resize(separate = next,true);
            else
            {
                view = next;
                graph.Dispose();
                graph = new(editor,canvas,GraphView,false);
                if (!Detached) Binding.Resize(view,false);
            }
        }
        Drain(main,events,false);
        if (floating != null) Drain(floating,floatingEvents!,true);
        if (Closed) return;
        if (changeWindow) Switch();
        Refresh();
    }

    private void Paint(SKCanvas c)
    {
        using (new SKAutoCanvasRestore(c))
        {
            c.ClipRect(SKRect.Create(GraphView.PixelWidth,view.PixelHeight));
            ink.DrawEditing(c,graph.Gestures,graph.Panels,graph.Modal);
        }
        if (!Detached) PaintInspector(c);
    }

    internal byte[]? Draw(bool capture=false)
    {
        Refresh();
        if (Closed) return null;
        byte[]? pixels = null;
        void Present(SceneWindow target,UiViewport v)
        {
            Rect r = new(0,0,v.PixelWidth,v.PixelHeight);
            var plan = FramePlan.Compose([new(r,r,new Rectangle(0xff191527))],ResourceTable.Empty);
            var frame = new DrawingFrame(new(1,1,1,++revision),new(0,0,1,1),default,plan)
                { Width=v.PixelWidth,Height=v.PixelHeight };
            if (capture && target == (floating ?? main)) target.Device.Capture = data => pixels = data.ToArray();
            try { target.Present(frame); }
            finally { target.Device.Capture = null; }
        }
        Present(main,view);
        if (floating != null) Present(floating,Panel.View);
        return pixels;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        automation.Dispose();
        floatingEvents?.Dispose();
        floating?.Dispose();
        graph.Dispose();
        Binding.Dispose();
        ink.Dispose();
        canvas.Dispose();
        renderer.Dispose();
        face.Dispose();
        events.Dispose();
        main.Dispose();
    }
}
#endif

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST || KNE_NATIVE_EDITOR
using System.IO;
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using SkiaSharp;

#if KNE_NATIVE_EDITOR
namespace KNE;
#else
namespace KNE.Tests.Phase9;
#endif

// Check the entire document before allocating an SDL window,
// including screens which won't be visible on the first frame.
internal sealed partial class AppearanceWindow : IDisposable
{
    private readonly SceneWindow window;
    private readonly WindowEvents events;
    private readonly AppearanceSession session;
    private readonly SkiaReceiver receiver;
    private readonly SKTypeface face;
    private bool typing, disposed;
    private long revision;
    private double? motion;
    private double time;
    internal AppearanceForm Form { get; }
    internal bool Closed { get; private set; }
    internal Task Write { get; private set; } = Task.CompletedTask;

    internal static void Check(ScreenLayouts layout)
    {
        foreach (var e in layout.Screens.SelectMany(s => s.Elements))
            if (!AppearanceSession.Types.Any(t => t.Value == e.Type))
                throw new NotSupportedException($"Оформление · неизвестный тип {e.Type} ({e.Id})");
        layout.Validate();
    }

    internal AppearanceWindow(SceneDisplay display, OutputMode api, AppearanceSession session,
        UiViewport view, bool show = false)
    {
        Check(session.Document.Layout);
        this.session = session;
        session.Cancel();
        window = display.Open(api,"Оформление",view.PixelWidth,view.PixelHeight,default,hidden:true);
        try
        {
            events = window.Observe(() => {});
            events.EditorInput = true;
            Minimum(view);
            face = SKTypeface.FromFamilyName("Segoe UI");
            receiver = new(() => null,typeface:face);
            Form = new(view,receiver,Snapshot(),Edit,Execute,new Clipboard(window.NativeHandle));
#if KNE_NATIVE_EDITOR
            KNE.Editor.Sdl.EditorCanvas.Attach(window,Paint);
#else
            window.Layer.CanvasContent = Paint;
#endif
            if (show) window.Show();
        }
        catch
        {
            Form?.Dispose();
            receiver?.Dispose();
            face?.Dispose();
            events?.Dispose();
            window.Dispose();
            throw;
        }
    }

    private sealed class Clipboard(nint owner) : IUiClipboard
    {
        public string? Read() => Lidara.UI.Platform.Windows.WindowsClipboard.Read(owner);
        public bool Write(string text) => Lidara.UI.Platform.Windows.WindowsClipboard.Write(owner,text);
    }

    internal SceneWindow Surface => window;
    internal bool Animating => motion != null;

    private void Minimum(UiViewport view) => window.MinimumSize((int)Math.Ceiling(960*view.Projection.Scale),
        (int)Math.Ceiling(600*view.Projection.Scale));

    private FormOption[] Options(string key)
    {
        if (key == "TargetScreen") return [new("","—"),..session.Targets.Select(s => new FormOption(s.Id,s.Name))];
        AppearanceChoice[] options = key switch
        {
            "ElementAction" => AppearanceSession.ElementAction,
            "PaletteChoice" => AppearanceSession.PaletteChoice,
            "PatternChoice" => AppearanceSession.PatternChoice,
            "ScreenRole" => AppearanceSession.ScreenRole,
            "NewType" => AppearanceSession.Types.Where(t => t.Value != "history_list" || session.Screen?.Kind == "history").ToArray(),
            _ => []
        };
        return options.Select(o => new FormOption(o.Value,o.Label)).ToArray();
    }

    private AppearanceData Snapshot()
    {
        var theme = session.Document.Layout.Theme!;
        var layers = new List<FormLayer>();
        foreach (var element in session.Screen?.Elements ?? [])
        {
            (double x,double y) = element == session.Selected && session.Gesture != null
                ? session.Gesture.Position : (element.X,element.Y);
            if (motion != null && theme.AnimationEnabled)
            {
                double offset = Offset(element,time-motion.Value);
                x += element.MotionX*offset;
                y += element.MotionY*offset;
            }
            string label = string.IsNullOrWhiteSpace(element.Text)
                ? AppearanceSession.Types.First(t => t.Value == element.Type).Label : session.Resolve(element.Text);
            layers.Add(new(element.Id,label,new(x,y,element.Width,element.Height)));
        }
        return new(session.Document.Layout.Screens.Select(s => new FormOption(s.Id,s.Name)).ToArray(),
            layers.ToArray(),session.Screen?.Id,session.Selected?.Id,session.Screen?.Kind == "gameplay",
            session.Selected?.SupportsOpacity == true,key => key == "NewType" ? session.NewType : session[key],
            Options,session.Status);
    }

    // Same delayed sine easing and optional auto-reverse as ScreenRenderer.
    internal static double Offset(ScreenElement e,double seconds)
    {
        double t = Math.Max(0,seconds-e.Delay-e.MotionOrder*0.12)/e.Duration;
        return (1+Math.Cos(Math.PI*(e.Loop ? t%2 : Math.Min(t,1))))/2;
    }

    private void Edit(string key,string value)
    {
        if (key == "NewType") session.NewType = value;
        else session.Edit(key,value);
        Form.Set(Snapshot());
    }

    private void Execute(string key)
    {
        motion = null;
        switch (key)
        {
            case "yes": case "save":
                if (!session.Saving) Write = SaveAsync(key == "yes");
                break;
            case "no": Closed = true; break;
            case "cancel": Form.Confirm(false); break;
            case "preview": if (session.ApplyPending()) motion = time; break;
            case "theme": case "rename": session.Command("apply"); break;
            default:
                if (key.StartsWith("screen/")) session.Choose(key[7..]);
                else if (key.StartsWith("layer/")) session.Choose(session.Screen?.Id,key[6..]);
                else session.Command(key);
                break;
        }
        Form.Set(Snapshot());
        if (session.FieldsDirty && session.Screen != null && (key.StartsWith("screen/") || key.StartsWith("layer/")))
            Form.Focus(key.StartsWith("layer/") && session.Selected != null ? "layer/" + session.Selected.Id : "screen/" + session.Screen.Id);
        if (key == "addScreen" && !session.FieldsDirty && session.Screen?.Kind == "custom")
        {
            Form.Focus("ScreenName");
            Form.Key(UiKey.SelectAll);
        }
    }

    private async Task SaveAsync(bool close)
    {
        if (close) Form.Confirm(false);
        try
        {
            await session.SaveAsync();
            if (close && !session.Dirty) Closed = true;
        }
        catch (Exception ex) { session.Status = ex.Message; }
        if (!disposed) Form.Set(Snapshot());
    }

    private (double X,double Y) Local(double x,double y)
    {
        var point = Form.View.Projection.ToLocal(x,y);
        return Form.Canvas.ToLocal(point.Item1,point.Item2);
    }

    private void Cancel()
    {
        session.Cancel();
        Form.Root.Input.CancelPress();
        Form.Set(Snapshot());
    }

    internal void Input(WindowInput e)
    {
        if (disposed || Closed || e.RightButton || session.Saving) return;
        var input = Form.Root.Input;
        var point = Local(e.X,e.Y);
        switch (e.Action)
        {
            case WindowAction.Close:
                Cancel();
                if (!session.Saving)
                {
                    if (session.Dirty) Form.Confirm(true);
                    else Closed = true;
                }
                break;
            case WindowAction.Blur: input.Activate(false); Cancel(); break;
            case WindowAction.Focus: input.Activate(true); break;
            case WindowAction.Press:
                if (!Form.Confirming && new UiRect(0,0,1280,720).Contains(point.X,point.Y))
                {
                    input.ClearFocus();
                    motion = null;
                    session.Begin(point.X,point.Y);
                    Form.Set(Snapshot());
                }
                else input.Press(e.X,e.Y,e.Shift);
                break;
            case WindowAction.Move:
                if (e.LeftPressed == false && session.Gesture != null) { Cancel(); break; }
                if (session.Gesture is {} drag)
                {
                    drag.Move(point.X,point.Y);
                    Form.Set(Snapshot());
                }
                else input.Drag(e.X,e.Y);
                break;
            case WindowAction.Release:
                if (session.Gesture is {} end)
                {
                    end.Move(point.X,point.Y);
                    session.Finish();
                    Form.Set(Snapshot());
                }
                else input.Release(e.X,e.Y);
                break;
            case WindowAction.Text: if (e.Text != null) Form.Text(e.Text); break;
            case WindowAction.Wheel: Form.Wheel(e.X,e.Steps); break;
            case WindowAction.Key:
                if (e.Key == WindowKey.Escape && session.Gesture != null) Cancel();
                else if (e.Control && !Form.Confirming)
                {
                    if (!Form.Typing && e.Shortcut is 'Z' or 'Y') Execute(e.Shortcut == 'Z' ? "undo" : "redo");
                    else if (e.Shortcut == 'S') Execute("save");
                    else if (e.Shortcut is 'A' or 'C' or 'V' or 'X' or 'Z' or 'Y')
                        Form.Key(e.Shortcut switch { 'A'=>UiKey.SelectAll,'C'=>UiKey.Copy,'V'=>UiKey.Paste,
                            'X'=>UiKey.Cut,'Z'=>UiKey.Undo,_=>UiKey.Redo });
                }
                else if (Enum.TryParse<UiKey>(e.Key.ToString(),out var key) && (!e.Repeat || key is not (UiKey.Enter or UiKey.Space)))
                    Form.Key(key,e.Shift);
                break;
        }
        Form.Root.TryPresent();
        if (typing != Form.Typing) window.TextInput(typing = Form.Typing);
    }

    internal void Pump()
    {
        bool resize = false;
        events.Drain(e => { if (e.Action == WindowAction.Resize) resize = true; else Input(e); });
        if (Closed || !resize && !window.RefreshPending) return;
        Cancel();
        var metrics = window.Metrics();
#if KNE_NATIVE_EDITOR
        var (w,h) = KNE.Editor.Sdl.EditorCanvas.Size(metrics);
#else
        var (w,h) = SceneWindow.Size(metrics);
#endif
        if (w == 0 || h == 0) return;
        window.Rebuild(metrics,OutputLoss.Outdated);
        var view = new UiViewport(w,h,metrics.DpiX*96);
        Minimum(view);
        Form.Resize(view);
    }

    internal byte[]? Draw(double seconds,bool capture = false)
    {
        time = seconds;
        if (motion != null) Form.Set(Snapshot());
        var view = Form.View;
        Rect bounds = new(0,0,view.PixelWidth,view.PixelHeight);
        var plan = FramePlan.Compose([new(bounds,bounds,new Rectangle(0xff171423))],ResourceTable.Empty);
        var frame = new DrawingFrame(new(1,1,1,++revision),new(0,0,1,1),TimeSpan.FromSeconds(seconds),plan)
            { Width=view.PixelWidth, Height=view.PixelHeight };
#if KNE_NATIVE_EDITOR
        KNE.Editor.Sdl.EditorCanvas.TryPresent(window,frame);
        return null;
#else
        byte[]? pixels = null;
        if (capture) window.Device.Capture = data => pixels = data.ToArray();
        try { window.Present(frame); }
        finally { window.Device.Capture = null; }
        return pixels;
#endif
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        session.Cancel();
        if (typing) window.TextInput(false);
        events.Dispose();
        Form.Dispose();
        receiver.Dispose();
        face.Dispose();
        foreach (var image in images.Values) image.Dispose();
        window.Dispose();
    }
}
#endif

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using SkiaSharp;

namespace KNE.Editor.Sdl;

internal partial class EditorSurface<TBinding,TIcons>
{
    private CanvasInk? canvasInk;
    private FlowCanvas? painted;
    private FormColors? canvasColors;
    private bool inspectorPressed,sliding;

    private void DrawGraph(SKCanvas c)
    {
        if (Panel.Graph?.Canvas!=painted || canvasColors!=Panel.Palette)
        {
            canvasInk?.Dispose();
            painted=Panel.Graph?.Canvas;
            canvasColors=Panel.Palette;
            canvasInk=painted==null ? null : new(painted,new(canvasColors?.Surface??0xff302940),
                new(canvasColors?.Text??0xffffffff),new(canvasColors?.Muted??0xffc7bed7));
        }
        if (Panel.Graph is not {} graph) return;
        var rect=Panel.CanvasArea;
        float scale=(float)Panel.View.Projection.Scale;
        using (new SKAutoCanvasRestore(c))
        {
            c.Translate((float)rect.X*scale,(float)rect.Y*scale);
            c.ClipRect(SKRect.Create((float)rect.Width*scale,(float)rect.Height*scale));
            var overlay=graph.Overlay is {Panel:not CanvasPanel.None} active ? active : null;
            canvasInk!.Style=Panel.Style;
            canvasInk.DrawEditing(c,graph.Gestures,overlay,overlay!=null);
        }
        if (Panel.LocalInspector is {} inspector) InspectorInk.Paint(c,inspector,face);
    }

    private bool GraphInput(WindowInput e)
    {
        if (Panel.Picking)
        {
            switch(e.Action)
            {
                case WindowAction.Press: case WindowAction.Release: case WindowAction.Move:
                    Panel.PickerPointer(e.X,e.Y,e.Action==WindowAction.Press,e.Action==WindowAction.Release);
                    return true;
                case WindowAction.Wheel: Panel.ScrollCharacters(e.Steps); return true;
                case WindowAction.Blur: Panel.ClosePicker(); return true;
                default: return false;
            }
        }
        if (Panel.InspectorWindow)
        {
            if (Panel.LocalInspector is not {} floating) return false;
            switch(e.Action)
            {
                case WindowAction.Blur: floating.Cancel(); return false;
                case WindowAction.Press: floating.Press(e.X,e.Y,e.Shift); return true;
                case WindowAction.Release: floating.Release(e.X,e.Y); return true;
                case WindowAction.Move: floating.Motion(e.X,e.Y); return true;
                case WindowAction.Wheel: floating.Wheel(e.Steps,e.Y/Panel.View.Projection.Scale); return true;
                case WindowAction.Key when floating.InCode && e.Key==WindowKey.Tab && !e.Control:
                    floating.Text("\t"); return true;
                case WindowAction.Key when e.Control && e.Shortcut is 'Z' or 'Y':
                    Panel.FloatingGraph?.History(e.Shortcut=='Y'); return true;
            }
            return false;
        }
        if (Panel.Graph is not {} graph) return false;
        var inspector=Panel.LocalInspector;
        var gestures=graph.Gestures;
        var area=Panel.CanvasArea;
        var p=Panel.View.Projection;
        var (px,py)=p.ToLocal(e.X,e.Y);
        var x=px-area.X;
        var y=py-area.Y;
        if (e.Action==WindowAction.Blur)
        {
            gestures.Cancel();
            inspector?.Cancel();
            inspectorPressed=sliding=false;
            Panel.Layout();
            return false;
        }
        if (graph.Overlay is {Panel:not CanvasPanel.None} overlay)
        {
            if (e.Action==WindowAction.Close) return false;
            switch(e.Action)
            {
                case WindowAction.Press: overlay.Press(x*p.Scale,y*p.Scale); break;
                case WindowAction.Release: overlay.Root.Input.Release(x*p.Scale,y*p.Scale); break;
                case WindowAction.Text: overlay.Text(e.Text??""); break;
                case WindowAction.Wheel: overlay.Wheel(x*p.Scale,y*p.Scale,e.Steps); break;
                case WindowAction.Key when Enum.TryParse<UiKey>(e.Key.ToString(),out var key): overlay.Key(key,e.Shift); break;
                default: return true;
            }
            Panel.Layout();
            return true;
        }
        if (e.Action==WindowAction.Key)
        {
            if (inspector?.InCode==true && e.Key==WindowKey.Tab)
            {
                if (e.Control) Panel.Key(UiKey.Tab,e.Shift);
                else inspector.Text("\t");
                return true;
            }
            if (Panel.Focused==null && e.Key==WindowKey.Tab) { graph.ShowLibrary(true); return true; }
            if (Panel.Focused==null && e.Key==WindowKey.Delete) { graph.Delete(); return true; }
            if (e.Control && e.Shortcut is 'Z' or 'Y') { graph.History(e.Shortcut=='Y'); return true; }
            if (e.Key==WindowKey.Escape && gestures.Captured) { gestures.Cancel(); Panel.Layout(); return true; }
            if (e.Alt && inspector?.Typing==true && e.Key is WindowKey.Up or WindowKey.Down)
            {
                inspector.Key(e.Key==WindowKey.Up ? UiKey.Up : UiKey.Down,alt:true);
                return true;
            }
            return false;
        }
        if (e.Action is not (WindowAction.Press or WindowAction.Release or WindowAction.Move or WindowAction.Wheel))
            return false;
        if (!gestures.Captured && (sliding || e.Action==WindowAction.Press && Panel.Frame.Hit(e.X,e.Y)?.Key=="graph-zoom"))
        {
            var bar=Panel.Frame.Nodes.First(n=>n.Key=="graph-zoom").Bounds;
            sliding=e.Action!=WindowAction.Release;
            double target=.4+Math.Clamp((e.X-bar.X)/bar.Width,0,1)*1.1;
            graph.Zoom(target-graph.Canvas.View.Camera.Scale,area.Width/2,area.Height/2);
            return true;
        }
        if (inspector!=null && !gestures.Captured && (inspectorPressed || inspector.Area.Contains(px,py) && Panel.Root.Input.Captured==0))
        {
            switch(e.Action)
            {
                case WindowAction.Press: inspectorPressed=true; inspector.Press(e.X,e.Y,e.Shift); break;
                case WindowAction.Release: inspectorPressed=false; inspector.Release(e.X,e.Y); break;
                case WindowAction.Move: inspector.Motion(e.X,e.Y); break;
                case WindowAction.Wheel: inspector.Wheel(e.Steps,py); break;
            }
            return true;
        }
        if (!gestures.Captured && (!area.Contains(px,py) || Panel.Root.Input.Captured!=0)) return false;
        // The flow canvas has its own local physical viewport. Subtract
        // the chrome once, retaining the device scale for hit testing.
        switch(e.Action)
        {
            case WindowAction.Press:
                Panel.Root.Input.ClearFocus();
                if (e.DoubleClick && !e.RightButton && graph.Canvas.Frame.Hit(x*p.Scale,y*p.Scale) is {Semantics.Role:"button"} block &&
                    graph.OpenNested(graph.Canvas.Index.Blocks[graph.Canvas.Part(block).Index].Id)) return true;
                gestures.Press(x*p.Scale,y*p.Scale,e.RightButton,e.Shift,e.Control);
                break;
            case WindowAction.Release: gestures.Release(x*p.Scale,y*p.Scale,e.RightButton); break;
            case WindowAction.Move:
                if (!gestures.Captured) return false;
                if (gestures.MovingCamera)
                {
                    // Camera already rebuilt the visible graph. Its retained
                    // root is separate from Panel, so request paint explicitly.
                    gestures.Move(x*p.Scale,y*p.Scale);
                    Repaint=true;
                    return true;
                }
                gestures.Move(x*p.Scale,y*p.Scale);
                break;
            case WindowAction.Wheel: graph.Zoom(e.Steps*.1,x,y); return true;
        }
        graph.Canvas.Update(graph.Canvas.View);
        Panel.Layout();
        return true;
    }
}

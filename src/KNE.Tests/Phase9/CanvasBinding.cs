// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using KNE.Editor.UI;
using KNE.Graphics.Sdl;
using Lidara.UI.Core;
using Lidara.UI.Skia;
using SkiaSharp;
using System.Windows;
using System.Windows.Input;

namespace KNE.Tests.Phase9;

// Both windows edit the same live ScriptDocument through its existing
// validation, graph history, clipboard and inspector. No shadow history.
internal sealed class CanvasBinding : ICanvasActions, IDisposable
{
    private readonly ScriptEditor editor;
    private readonly ScriptDocument document;
    private readonly FlowCanvas canvas;
    private readonly UiViewport viewport;
    private readonly SkiaReceiver metrics=new(()=>null);
    private readonly BlockLibraryPreferences preferences=new();
    private bool dirty=true, panelPress;
    internal CanvasGestures Gestures { get; }
    internal CanvasPanels? Panels { get; }
    internal bool Modal => Panels is {Panel:not CanvasPanel.None};

    internal CanvasBinding(ScriptEditor editor,FlowCanvas canvas,UiViewport view,bool embedded,Action? preview=null)
    {
        this.editor=editor;
        document=editor.Document!;
        this.canvas=canvas;
        viewport=view;
        Gestures=new(canvas,this);
        if (!embedded)
        {
            var categories=document.Graph!.IsVisualLua ? LuaPalette.Groups : BlockLibrary.Groups;
            CanvasEntry[] groups=[new("recent","Недавнее"),..categories.Select(g=>
                new CanvasEntry(g.Id,g.Title,Color:(uint)SKColor.Parse(g.Color)))];
            Panels=new(view,metrics,groups,Query,Choose,document.Graph.IsVisualLua ? "lua_flow" :
                document.Graph.IsShader ? "shaders" : "narrative",document.Graph.IsShader ? preview : null);
        }
        editor.DocumentStateChanged+=Changed;
        Sync();
    }

    private IEnumerable<BlockDefinition> Definitions => document.Graph!.IsVisualLua ? LuaPalette.Definitions : BlockLibrary.Definitions;
    private CanvasEntry[] Query(string? group,string query)
    {
        if (group==null)
            return editor.SearchGraphBlocks(query).Select(r=>new CanvasEntry(r.Id,r.Label)).ToArray();
        var definitions=Definitions;
        var entries=group=="recent" ? preferences.Recent.SelectMany(id=>definitions.Where(b=>BlockLibraryPreferences.Key(b)==id))
            : definitions.Where(b=>b.Group==group);
        return entries.Where(b=>b.Title.Contains(query.Trim(),StringComparison.OrdinalIgnoreCase) ||
            b.Description.Contains(query.Trim(),StringComparison.OrdinalIgnoreCase)).Select(b=>
        {
            string? reason=editor.GetBlockUnavailableReason(b.Kind);
            return new CanvasEntry(BlockLibraryPreferences.Key(b),b.Title,reason ?? b.Description,
                reason==null,(uint)SKColor.Parse(b.Color));
        }).ToArray();
    }

    private void Choose(CanvasPanel panel,string id)
    {
        if (panel==CanvasPanel.Search) editor.NavigateToBlock(id);
        else
        {
            var definition=Definitions.FirstOrDefault(b=>BlockLibraryPreferences.Key(b)==id);
            if (definition==null || !editor.CanAddBlock(definition.Kind)) return;
            editor.AddBlock(definition);
            preferences.RecordUse(definition);
        }
    }

    private void Changed(object? sender,EventArgs args) => dirty=true;

    internal void Sync()
    {
        if (editor.Document!=document || document.Graph==null)
        {
            Gestures.Cancel();
            throw new InvalidOperationException("The graph session has ended.");
        }
        if (dirty)
        {
            // Inspector text edits can mutate a node in place. Relying on
            // object identity would miss them. Retire a stale drag first.
            Gestures.Cancel();
            canvas.Replace(PreviewEmbeddingTests.Snapshot(editor));
            Panels?.Refresh();
            dirty=false;
        }
        if (!Gestures.Captured && !canvas.Selection.SetEquals(editor.SelectedBlockIds))
            canvas.SetSelection(editor.SelectedBlockIds);
        canvas.Update(new(viewport,new(editor.CanvasPan.X,editor.CanvasPan.Y,editor.ZoomSlider.Value)));
        var map=editor.GraphMinimap;
        var size=viewport.LogicalSize;
        Gestures.UpdateMap(Panels==null ? null : new UiRect(
            map.HorizontalAlignment==HorizontalAlignment.Left ? 8 : size.Width-map.Width-8,
            map.VerticalAlignment==VerticalAlignment.Top ? 46 : size.Height-map.Height-8,map.Width,map.Height));
    }

    public void Select(string[] ids)
    {
        // Selection alone also raises DocumentStateChanged. Only a
        // committed draft replacing the model invalidates the pressed card.
        var model=document.Graph;
        bool invalidate=dirty;
        editor.SelectGraphBlocks(ids);
        dirty=invalidate || document.Graph!=model;
    }
    public void Move(double dx,double dy) => editor.MoveSelectedBlocks(new(dx,dy));
    public void Resize(string id,UiRect bounds) =>
        editor.ResizeGraphNode(id,new(bounds.X,bounds.Y,bounds.Width,bounds.Height));
    public void Connect(CanvasPort a,CanvasPort b) => editor.ConnectGraphPorts(a.Id,a.Output,b.Id,b.Output);
    public void Disconnect(CanvasPort p)
    {
        if (document.Graph!.IsShader && ShaderLibrary.IsData(document.Graph.Nodes.Single(n=>n.Id==p.Id)))
            editor.DisconnectShaderPort(p.Id,p.Output!.Value);
        else editor.DisconnectGraphOutput(p.Id,p.Output!.Value);
    }
    public void Camera(UiTransform camera) => editor.PanGraph(camera.X-editor.CanvasPan.X,camera.Y-editor.CanvasPan.Y);

    internal void LoseCapture()
    {
        if (dirty || document!=editor.Document) Gestures.Cancel();
        else Gestures.LostCapture();
        panelPress=false;
        Panels?.Root.Input.CancelPress();
    }

    internal void Pointer(WindowAction action,double x,double y,bool right=false,bool shift=false,bool control=false)
    {
        if (dirty) Sync();
        if (action==WindowAction.Press)
        {
            if (!right && Panels?.Press(x,y)==true)
            {
                Gestures.Cancel();
                panelPress=true;
            }
            else if (!Modal) Gestures.Press(x,y,right,shift,control);
        }
        else if (action==WindowAction.Release)
        {
            if (panelPress)
            {
                panelPress=false;
                Panels!.Root.Input.Release(x,y);
            }
            else Gestures.Release(x,y,right);
        }
        else if (action==WindowAction.Move && !panelPress) Gestures.Move(x,y);
    }

    internal void Wheel(double x,double y,int steps,bool control)
    {
        if (Modal) Panels!.Wheel(x,y,steps);
        else if (control && !Gestures.Captured) editor.ChangeZoom(steps);
    }

    internal bool HandleKey(Key key,bool control=false,bool shift=false,bool repeat=false)
    {
        if (dirty) Sync();
        if (Modal)
        {
            if (control && key==Key.A) Panels!.Key(UiKey.SelectAll);
            else if (key==Key.Enter) Panels!.Key(UiKey.Enter);
            else if (Enum.TryParse<UiKey>(key.ToString(),out var ui)) Panels!.Key(ui,shift);
            else if (key==Key.Back) Panels!.Key(UiKey.Backspace);
            return true;
        }
        if (key==Key.Escape) { Gestures.Cancel(); return true; }
        if (Gestures.Captured) return true;
        if (control || key==Key.Delete)
            return repeat || editor.HandleGraphShortcut(key,control ? ModifierKeys.Control : ModifierKeys.None,editor);
        if (key==Key.Tab)
        {
            Gestures.Cancel();
            if (Panels!=null) Panels.Open(CanvasPanel.Search);
            else editor.OpenQuickSearch();
            return true;
        }
        var input=canvas.Root.Input;
        if (key is Key.Enter or Key.Space)
        {
            if (!repeat && input.Key(UiKey.Enter) && canvas.Selected!=null) Select([canvas.Selected]);
            return true;
        }
        if (key is not (Key.Up or Key.Down or
            Key.Left or Key.Right)) return false;
        var nodes=canvas.Frame.Nodes.Where(n=>n.Semantics.Role=="button").ToArray();
        if (nodes.Length==0) return true;
        var origin=nodes.FirstOrDefault(n=>n.Id==input.Focused);
        if (origin.Id==0) origin=nodes.FirstOrDefault(n=>n.Semantics.Selected==true);
        if (origin.Id==0) return input.Focus(nodes[0].Id);
        bool vertical=key is Key.Up or Key.Down;
        int direction=key is Key.Up or Key.Left ? -1 : 1;
        double Distance(UiNode node)
        {
            double x=node.Bounds.X+node.Bounds.Width/2-origin.Bounds.X-origin.Bounds.Width/2;
            double y=node.Bounds.Y+node.Bounds.Height/2-origin.Bounds.Y-origin.Bounds.Height/2;
            if ((vertical ? y : x)*direction<=0) return double.PositiveInfinity;
            return vertical ? y*y+4*x*x : x*x+4*y*y;
        }
        var next=nodes.MinBy(Distance);
        if (double.IsFinite(Distance(next))) input.Focus(next.Id);
        return true;
    }

    internal void Native(WindowInput e)
    {
        switch (e.Action)
        {
            case WindowAction.Press or WindowAction.Release or WindowAction.Move:
                Pointer(e.Action,e.X,e.Y,e.RightButton,e.Shift,e.Control); break;
            case WindowAction.Blur: LoseCapture(); canvas.Root.Input.Activate(false); break;
            case WindowAction.Focus: canvas.Root.Input.Activate(true); break;
            case WindowAction.Wheel: Wheel(e.X,e.Y,e.Steps,e.Control); break;
            case WindowAction.Text: Panels?.Text(e.Text ?? ""); break;
            case WindowAction.Key:
                if (e.Shortcut!='\0') HandleKey((Key)((int)Key.A+e.Shortcut-'A'),true,e.Shift,e.Repeat);
                else if (e.Key==WindowKey.Backspace) HandleKey(Key.Back);
                else if (Enum.TryParse<Key>(e.Key.ToString(),out var key)) HandleKey(key,e.Control,e.Shift,e.Repeat);
                break;
            case WindowAction.Close: throw new OperationCanceledException("SDL closed");
        }
    }

    public void Dispose()
    {
        editor.DocumentStateChanged-=Changed;
        Gestures.Cancel();
        Panels?.Dispose();
        metrics.Dispose();
    }
}
#endif

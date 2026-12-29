// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed partial class BrowserPanel
{
    private readonly Dictionary<string,(UiRect Rail,double Thumb,int Maximum)> tracks = [];
    private (string Text,double X,double Y)? tooltip;
    private void HideTip()
    {
        if (tooltip == null) return;
        tooltip = null;
        Layout();
    }

    private string? tracking;
    private double grip;
    internal void Focus(string key)
    {
        if (Frame.Nodes.FirstOrDefault(n => n.Key == key) is {Id:>0} node)
            Root.Input.Focus(node.Id);
        Root.TryPresent();
    }

    private void Scroll(string key,int first)
    {
        if (Debug!=null && form==null && key is "options" or "debug-list") { debugControls!.Scroll(key,first); return; }
        if (form != null) { form.Scroll(key,first); return; }
        if (key == "tree") firstTree = first;
        else if (key == "extension-list" && Extension != null) Extension.First = first;
        else if (key == "findings")
        {
            firstFinding = Offset(first,findingPage,Analysis!.Rows.Length,-1);
            finding = Math.Clamp(finding,firstFinding,firstFinding+findingPage-1);
        }
        else firstFile = first;
        Layout();
    }

    private void Thumb(string key,double y)
    {
        if (!tracks.TryGetValue(key,out var t)) return;
        Scroll(key,(int)Math.Round((y-t.Rail.Y-grip)*t.Maximum/(t.Rail.Height-t.Thumb)));
    }

    internal void Wheel(double x,double y,int steps,bool control=false,bool shift=false)
    {
        HideTip();
        if (menu != null) return;
        var (px,py) = View.Projection.ToLocal(x,y);
        if (Debug!=null && form==null && debugArea.Contains(px,py))
        {
            debugControls!.Wheel(px-debugArea.X,py-debugArea.Y,steps);
            return;
        }
        if (Viewport is {} code && code.Bounds.Contains(px,py))
        {
            code.Scroll(shift ? 0 : -steps*3,shift ? -steps*6 : 0);
            Layout();
            return;
        }
        if (form != null) { form.Wheel(px,py,steps); return; }
        if (shell is { Home:true }) { PageRecent(-steps); return; }
        if (Scenes != null && Map.Contains(px,py))
        {
            if (control) Scale(Zoom+steps*.1,px,py);
            else { PanY += steps*44; Layout(); }
        }
        else if (px < 220 && LongNames && shift) ShiftTree(-steps*36);
        else if (px < 220) Scroll("tree",firstTree-steps*3);
        else if (Extension != null) Scroll("extension-list",Extension.First-steps*3);
        else if (ShowingAnalysis) Scroll("findings",firstFinding-steps*3);
        else if (Scenes == null) Scroll("files",firstFile-steps*(Model.Table ? 3 : 1));
    }

    internal void Press(double x,double y,bool right=false,bool shift=false)
    {
        var (px,py) = View.Projection.ToLocal(x,y);
        HideTip();
        var hit = Frame.Hit(x,y);
        var key = hit is {} node && !InComponent(node.Id) ? node.Key : null;
        if(form!=null && Sheet is TutorialsSheet) form.PointerGuide=key=="mira";
        if (form != null && !right && key != null && form.BeginSlide(key,px))
        { Focus(key); return; }
        if (right)
        {
            if (menu != null) { Dismiss(); return; }
            if (Scenes != null && Map.Contains(px,py))
            {
                panning = true;
                (pointerX,pointerY) = (px,py);
            }
            else if (key?.StartsWith("file/") == true && Model.Get(key[5..]) is {} item) Menu(item,px,py);
            return;
        }
        if (menu == null)
        {
            foreach (var (id,t) in tracks)
            {
                if (!t.Rail.Contains(px,py)) continue;
                tracking = id;
                double offset = py-t.Rail.Y-(t.Rail.Height-t.Thumb)*(id == "tree" ? firstTree : id == "findings" ? firstFinding : id == "extension-list" ? Extension!.First : firstFile)/t.Maximum;
                grip = offset >= 0 && offset <= t.Thumb ? offset : t.Thumb/2;
                Thumb(id,py);
                return;
            }
            if (key == "zoom") { zooming = true; Focus(key); ZoomAt(px); return; }
        }
        bool before = Typing;
        Viewport?.BeginPress();
        Root.Input.Press(x,y,shift);
        UpdateCode();
        if (before != Typing) Layout();
        Root.TryPresent();
    }

    internal void Move(double x,double y)
    {
        var (px,py) = View.Projection.ToLocal(x,y);
        if (form?.Slide(px)==true) return;
        if (tracking != null) Thumb(tracking,py);
        else if (zooming) ZoomAt(px);
        else if (panning)
        {
            PanX += px-pointerX;
            PanY += py-pointerY;
            (pointerX,pointerY) = (px,py);
            Layout();
        }
        else if (Root.Input.Captured != 0) { Root.Input.Drag(x,y); UpdateCode(); Root.TryPresent(); }
        else if (menu == null && form == null)
        {
            var hit = Frame.Hit(x,y);
            string? hint = hit?.Semantics.Role == "row" ? hit.Value.Semantics.Name : null;
            if (hint != tooltip?.Text)
            {
                tooltip = hint == null ? null : (hint,px,py);
                Layout();
            }
        }
    }

    internal void Cancel()
    {
        tooltip = null;
        tracking = null;
        form?.EndSlide();
        panning = zooming = false;
        Root.Input.CancelPress();
    }

    internal void Release(double x,double y,bool doubleClick=false)
    {
        if (form?.Sliding==true) { Move(x,y); Cancel(); return; }
        if (tracking != null || panning || zooming) { Move(x,y); Cancel(); return; }
        twice = doubleClick;
        try { Root.Input.Release(x,y); }
        finally { twice = false; }
        Root.TryPresent();
    }

    internal void Key(UiKey key,bool shift=false,bool alt=false,IUiClipboard? clipboard=null)
    {
        HideTip();
        if (Picking) { PickerKey(key,shift,clipboard); return; }
        if (Graph?.Inspector.Navigate(key,shift,alt,clipboard)==true) return;
        if (EditKey(key,shift,clipboard)) return;
        var active = Focused;
        if (Debug!=null && form==null && active!=null && (active.StartsWith("debug-") || active=="variables" ||
            active.StartsWith("option/")) && key!=UiKey.Tab && debugControls!.Key(active,key,shift)) return;
        if (form != null)
        {
            if(form.PointerGuide)
            {
                form.PointerGuide=false;
                Layout();
            }
            if (!form.Key(active,key,shift))
            {
                if (active!=null && form.Multiline(active) && key==UiKey.Enter) Root.Input.Text("\n");
                else Root.Input.Key(key,shift,clipboard:clipboard);
                if (active!=null && form.Multiline(active)) Layout();
            }
            Root.TryPresent();
            return;
        }
        if (shell is { Home:true } && key is UiKey.PageUp or UiKey.PageDown)
            PageRecent(key == UiKey.PageUp ? -recentPage : recentPage);
        else if (menu != null)
        {
            if (key == UiKey.Escape) Dismiss();
            else if (key is UiKey.Tab or UiKey.Down or UiKey.Up)
            {
                int i = active?.StartsWith("menu/") == true ? active[^1]-'0' : 0;
                Focus("menu/"+((i+(key == UiKey.Up || shift ? 4 : 1))%5));
            }
            else if (key is UiKey.Enter or UiKey.Space) Root.Input.Key(key);
        }
        else if (Extension != null && MoveExtension(active,key,shift)) { }
        else if (key == UiKey.Tab)
        {
            Root.Input.Key(key,shift);
            Layout();
        }
        else if (Typing) Root.Input.Key(key,shift,clipboard:clipboard);
        else if (active == "findings" && ShowingAnalysis) FindingKeyDown(key);
        else if (active == "map") SceneKey(key);
        else if (active == "zoom" && key is UiKey.Left or UiKey.Right)
            Scale(Zoom+(key == UiKey.Left ? -.1 : .1),Map.X+Map.Width/2,Map.Y+Map.Height/2);
        else if (active is "tree" or "files") ListKey(active == "tree",key,shift,alt);
        else Root.Input.Key(key,shift);
        Root.TryPresent();
    }

    private void ListKey(bool tree,UiKey key,bool shift,bool alt)
    {
        if (!tree && (key == UiKey.Backspace || alt && key == UiKey.Up)) { Back(); return; }
        var entries = tree ? Model.Tree : Model.Files;
        if (entries.Length == 0) return;
        int i = Array.FindIndex(entries,f => f.Path == (tree ? treeSelection : Model.Selected));
        int stride = tree ? 1 : columns, page = tree ? treePage : filePage*stride;
        if (i >= 0)
        {
            var item = entries[i];
            if (key == UiKey.Enter) { Open(item); return; }
            if (!tree && key == UiKey.Space)
            {
                var box = Frame.Nodes.FirstOrDefault(n => n.Key == "file/"+item.Path).Bounds;
                var (x,y) = View.Projection.ToLocal(box.X,box.Y);
                Menu(item,x,y+24);
                return;
            }
            if (tree && key is UiKey.Left or UiKey.Right)
            {
                if (LongNames && shift) { ShiftTree(key == UiKey.Left ? -36 : 36); return; }
                if (item.Folder && Model.Expanded(item.Path) == (key == UiKey.Left))
                {
                    Model.Toggle(item.Path);
                    Layout(true);
                }
                else if (key == UiKey.Left && Model.Get(item.Parent) is {} parent) PickTree(parent);
                else if (key == UiKey.Right && i+1 < entries.Length && entries[i+1].Parent == item.Path)
                    PickTree(entries[i+1]);
                return;
            }
        }
        int next = key switch
        {
            UiKey.Down => i < 0 ? 0 : i+stride, UiKey.Up => i-stride,
            UiKey.Left => i-1, UiKey.Right => i+1,
            UiKey.Home => 0, UiKey.End => entries.Length-1,
            UiKey.PageDown => i+page, UiKey.PageUp => i-page, _ => i
        };
        var chosen = entries[Math.Clamp(next,0,entries.Length-1)];
        if (tree) PickTree(chosen);
        else { Model.Select(chosen.Path); Layout(true); }
    }
}

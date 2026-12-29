// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed partial class InspectorPanel
{
    private string? Owner(string? key)
    {
        if (key == null) return null;
        string owner = key[(key.LastIndexOf('/')+1)..];
        return model.GetValueOrDefault(owner)?.Kind == InspectorKind.Answer ? owner : null;
    }

    internal void Invoke(long id)
    {
        var key = Frame.Nodes.First(n => n.Id == id).Key;
        if (key.StartsWith("option/"))
        {
            var parts = key.Split('/',3);
            if (popup != parts[2]) return;
            popup = null;
            var target=parts[2];
            if (target.StartsWith("suggest/"))
            {
                target=target[8..];
                edit(target,model[target].Options![int.Parse(parts[1],CultureInfo.InvariantCulture)]);
            }
            else edit(target,parts[1]);
            Layout(target);
        }
        else if (key.StartsWith("wrap/"))
        {
            var row = key[5..];
            if (!wrapped.Add(row)) wrapped.Remove(row);
            Layout(row);
        }
        else if (key.StartsWith("badge/")) Layout(key[6..]);
        else if (key.StartsWith("suggest/") || model.GetValueOrDefault(key)?.Kind == InspectorKind.Select)
        {
            popup = popup == key ? null : key;
            Layout(key);
        }
        else
        {
            popup = null;
            invoke(key);
        }
    }

    internal void Focus(string key) => Layout(key);

    internal void Press(double x,double y,bool extend = false)
    {
        var hit = Frame.Hit(x,y);
        if (hit == null) return;
        var key = hit.Value.Key;
        if (key.StartsWith("badge/"))
        {
            // Don't move keyboard focus to the drag handle. The retained editor
            // owns the text selection throughout this gesture.
            dragging = key[6..];
            return;
        }
        if (hit.Value.Semantics.Role == "slider") sliding = key;
        if (Cell(key)) TableRow=Array.IndexOf(cells,key)/2;
        Root.Input.Press(x,y,extend);
        if (sliding != null) SetSlider(x);
        Layout();
    }

    private void SetSlider(double x)
    {
        if (sliding == null || !model.TryGetValue(sliding,out var f)) return;
        var r = Frame.Nodes.First(n => n.Key == sliding).Bounds;
        var fraction = Math.Clamp((x-r.X)/r.Width,0,1);
        edit(sliding,(f.Min+(f.Max-f.Min)*fraction).ToString("R",CultureInfo.InvariantCulture));
    }

    internal void Motion(double x,double y)
    {
        if (sliding != null) { SetSlider(x); return; }
        if (dragging != null)
        {
            double local = View.Projection.ToLocal(x,y).Item2;
            // A partially visible row is still a valid drop target. A
            // scroll here would replace it between motion and release.
            if ((local < 16 || local > Area.Height-16) && RowAt(x,y) == null)
                Wheel(local < 16 ? 1 : -1);
            return;
        }
        Root.Input.Drag(x,y);
        var row = RowAt(x,y);
        if (hover != row) { hover = row; Layout(); }
        Root.TryPresent();
    }

    internal void Leave()
    {
        if (hover == null) return;
        hover = null;
        Layout();
    }

    private string? RowAt(double x,double y)
    {
        var local = View.Projection.ToLocal(x,y);
        if (!Area.Contains(local.Item1,local.Item2)) return null;
        return order.FirstOrDefault(p => model.GetValueOrDefault(p.Key)?.Kind == InspectorKind.Answer &&
            local.Item2+scroll >= p.Box.Y && local.Item2+scroll < p.Box.Y+p.Box.Height).Key;
    }

    internal void Release(double x,double y)
    {
        if (dragging is {} from)
        {
            dragging = null;
            if (RowAt(x,y) is {} to && to != from) move(from,to);
        }
        else if (sliding != null) { SetSlider(x); Cancel(); }
        else Root.Input.Release(x,y);
        Root.TryPresent();
    }

    internal void Cancel()
    {
        dragging = sliding = null;
        Root.Input.CancelPress();
    }

    internal void Wheel(int steps,double? pointerY=null)
    {
        if (pointerY is {} py)
            foreach (var (key,box) in order)
            {
                if (!codeScroll.TryGetValue(key,out var state) || py<Area.Y+box.Y-scroll ||
                    py>=Area.Y+box.Y+box.Height-scroll) continue;
                double target=Math.Clamp(state.Offset-steps*44,0,state.Limit);
                if (target==state.Offset) break;
                codeScroll[key]=state with {Offset=target};
                Layout();
                return;
            }
        if (pointerY is {} y && y>=Area.Y+tableStart-scroll && y<Area.Y+tableEnd-scroll)
        {
            int target=Math.Clamp(firstRow-steps,0,cells.Length/2-visibleRows);
            if (firstRow!=target)
            {
                firstRow=target;
                Layout();
                return;
            }
        }
        scroll = Math.Clamp(scroll-steps*44,0,maximum);
        Layout();
    }

    internal bool InCode=>Focused is {} key && model.GetValueOrDefault(key)?.Code==true;

    internal void Text(string text)
    {
        Root.Input.Text(text);
        Root.TryPresent();
    }

    // Traverse the logical order, including off-screen properties. At either
    // end the workspace owns Tab again, so the inspector is not a focus trap.
    internal bool Navigate(UiKey key,bool shift,bool alt,IUiClipboard? clipboard)
    {
        if (!Owns(Focused)) return false;
        if (key==UiKey.Tab)
        {
            int position=Array.IndexOf(cells,Focused);
            if (position>=0 && (uint)(position+(shift?-1:1))<cells.Length)
            {
                Layout(cells[position+(shift?-1:1)]);
                return true;
            }
            int index=order.FindIndex(row=>row.Key==Focused);
            if (index<0 || index==(shift?0:order.Count-1)) return false;
        }
        Key(key,shift,alt,clipboard);
        return true;
    }

    internal void Key(UiKey key,bool shift=false,bool alt=false,IUiClipboard? clipboard=null)
    {
        string? active = Focused;
        if (alt && key is UiKey.Up or UiKey.Down && active != null && Owner(active) == active)
        {
            var rows = model.Values.Where(f => f.Kind == InspectorKind.Answer).Select(f => f.Key).ToArray();
            int target = Array.IndexOf(rows,active) + (key == UiKey.Up ? -1 : 1);
            if ((uint)target < rows.Length) move(active,rows[target]);
        }
        else if (key == UiKey.Escape)
        {
            Cancel();
            var previous = popup;
            popup = null;
            Layout(previous);
        }
        else if (key is UiKey.Undo or UiKey.Redo)
        {
            // Graph history owns Ctrl+Z including continuous text input.
            invoke(key == UiKey.Undo ? "undo" : "redo");
        }
        else if (key == UiKey.Tab || !Typing && key is UiKey.Down or UiKey.Up)
        {
            if (order.Count == 0) return;
            int index = order.FindIndex(p => p.Key == active);
            bool back = key == UiKey.Up || key == UiKey.Tab && shift;
            if (index < 0 && back) index = 0;
            var next=order[(index+(back ? -1 : 1)+order.Count)%order.Count].Key;
            if (Cell(next) && !Cell(active??"")) next=back?cells[^1]:cells[0];
            Layout(next);
        }
        else if (active != null && model.GetValueOrDefault(active) is { Kind:InspectorKind.Slider } f &&
            key is UiKey.Left or UiKey.Right)
        {
            double value = double.Parse(f.Value,CultureInfo.InvariantCulture);
            double delta = (f.Max-f.Min)/100*(key == UiKey.Left ? -1 : 1);
            edit(active,Math.Clamp(value+delta,f.Min,f.Max).ToString("R",CultureInfo.InvariantCulture));
        }
        else if (key == UiKey.Enter && active != null && model.GetValueOrDefault(active)?.Multiline == true)
            Text("\n");
        else
        {
            Root.Input.Key(key,shift,clipboard:clipboard);
            if (InCode) Layout(active);
        }
        Root.TryPresent();
    }
}

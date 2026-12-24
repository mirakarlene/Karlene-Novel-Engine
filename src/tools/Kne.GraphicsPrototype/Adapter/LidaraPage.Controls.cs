// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Lidara.UI.Core;

namespace Kne.GraphicsPrototype.Adapter;

public sealed partial class LidaraPage
{
    private sealed class ScrollArea : UiComponent<(UiVisual View, Action<int> Move)>
    {
        protected override UiVisual Describe() => Parameters.View;
        protected override void OnScroll(int value) => Parameters.Move(value);
    }

    private readonly Dictionary<string,PageItem> sliders = [];
    private readonly Dictionary<string,Asset> images = [];
    private UiEditor? editor;
    private string? screen;
    private int first;
    public string SlotName => editor?.Value ?? "";
    public int FirstRow => first;
    public double SliderValue { get; private set; }

    private static UiElement Node(string id,UiVisual view,params UiElement[] children) =>
        UiElement.Create<Element,UiVisual>(id,view,children);

    private void AddControl(PageItem item,SceneTheme theme,List<UiElement> children,Dictionary<string,string> actions)
    {
        var box = new UiLayout(Width:item.Width,Height:item.Height);
        var position = new UiPlacement(item.X,item.Y);
        if (item.Type == "save_name")
        {
            editor ??= new(item.Text,singleLine:true);
            children.Add(Node(item.Id,new(box with { Padding=7 },position,new("edit","Имя слота"),
                HitTest:true,Fill:0xFFFFFFFF,Text:new("",16,0xFF000000),Editor:editor)));
            actions.Add(item.Id,"edit_slot");
            return;
        }
        if (item.Type == "slider")
        {
            double progress = Math.Clamp(item.Value ?? .8,0,1);
            string label = item.Action == "text_speed" ? item.Text + (progress == 0 ? " · мгновенно" :
                $" · {Math.Round(progress*KNE.CommandDefaults.MaximumDialogueSpeed)} симв/с") : item.Text;
            var size = new UiLayout(Width:item.Width-16,Height:4);
            children.Add(Node(item.Id,new(box,position,new("slider",item.Text,Disabled:!item.Enabled,
                    Action:item.Action,Progress:progress),HitTest:true),
                Node(item.Id+"/title",new(new(Width:item.Width,Height:28),Text:new(label,16,theme.Foreground))),
                Node(item.Id+"/track",new(size,new(8,38),Fill:theme.Border)),
                Node(item.Id+"/value",new(size with { Width=(item.Width-16)*progress },new(8,38),Fill:theme.Name)),
                Node(item.Id+"/handle",new(new(Width:12,Height:20),new(2+(item.Width-16)*progress,30),Fill:theme.Foreground))));
            if (item.Enabled)
            {
                actions.Add(item.Id,item.Action);
                sliders.Add(item.Id,item);
            }
            return;
        }

        // Bind only visible rows. Their keys identify the source entry so a
        // press on a scrolled-out item cannot activate its replacement.
        bool saves = item.Type == "save_list";
        var lines = saves || item.Text.Length == 0 ? [] : item.Text.Split('\n');
        int count = saves ? item.Slots.Count : lines.Length;
        int height = saves ? 100 : 36;
        int page = Math.Max(1,(int)item.Height/height);
        first = Math.Clamp(first,0,Math.Max(0,count-page));
        var entries = new List<UiElement>();
        for (int i=first;i<Math.Min(count,first+page);i++)
        {
            string key = item.Id+"/"+i;
            var slot = saves ? item.Slots[i] : null;
            string label = slot == null ? lines[i] : slot.Name+" · "+slot.Preview;
            var parts = new List<UiElement>();
            if (slot?.Thumbnail is { } asset)
            {
                images.Add(key,asset);
                parts.Add(Node(key+"/image",new(new(Width:160,Height:90),new(4,3),Image:key)));
            }
            int offset = parts.Count == 0 ? 8 : 172;
            parts.Add(Node(key+"/text",new(new(Width:Math.Max(0,item.Width-offset-8),Height:height-10),
                new(offset,5),Text:new(label,item.FontSize,theme.Foreground,Wrap:true))));
            entries.Add(Node(key,new(new(Width:item.Width,Height:height-4),new(0,(i-first)*height),
                new(saves ? "button":"text",label,Selected:saves && slot!.Name==SlotName,
                Action:saves ? "select" : null),HitTest:saves,
                Fill:saves && slot!.Name==SlotName ? theme.Button : null),parts.ToArray()));
            if (saves) actions.Add(key,"slot:"+slot!.Name);
        }
        var view = new UiVisual(box,position,new("list",item.Type,Action:"scroll",
            Scroll:new(first,page,count)),HitTest:true,Fill:saves ? null : 0x66000000u,Outline:saves ? theme.Border : null);
        children.Add(UiElement.Create<ScrollArea,(UiVisual,Action<int>)>(item.Id,
            (view,n => first=n),entries.ToArray()));
    }

    private bool Current(DrawingFrame frame) => ReferenceEquals(accepted,frame) && ReferenceEquals(displayed(),frame);

    public bool Scroll(DrawingFrame frame,double x,double y,int rows)
    {
        if (!Current(frame)) return false;
        var pt = frame.Projection.Logical(x,y);
        int before = first;
        if (!root.Input.Wheel(pt.X,pt.Y,rows) || first == before) return false;
        accepted = null;
        return true;
    }

    public bool EditSlot(DrawingFrame frame,string value)
    {
        if (!Current(frame) || editor == null || value.Length>80 || !verbs.TryGetValue(Focus,out var action) ||
            action != "edit_slot" || !root.Input.SetValue(Focus,value)) return false;
        accepted = null;
        return true;
    }

    // Pointer moves use the same projection as the last submitted track.
    // The host repaints after each accepted change, including during drag.
    private bool Adjust(DrawingFrame frame,double x,double y)
    {
        var p = frame.Projection.Logical(x,y);
        if (Frame.Hit(p.X,p.Y) is not { } hit || !sliders.TryGetValue(hit.Key,out var item)) return false;
        SliderValue = Math.Clamp((p.X-item.X-8)/Math.Max(1,item.Width-16),0,1);
        root.Input.Focus(hit.Id);
        invoked = item.Action;
        accepted = null;
        return true;
    }
}

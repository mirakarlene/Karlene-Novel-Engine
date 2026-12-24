// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.UI.Adapter;
using Lidara.UI.Core;

namespace Kne.GraphicsPrototype.Adapter;

// The host resolves language and project defaults. Only immutable geometry,
// captions and action identifiers cross into the portable window.
public sealed record PageItem(string Id, string Type, string Action, string Text, double X, double Y,
    double Width, double Height, double FontSize, double Opacity = 1, bool Enabled = true)
{
    public double? Value { get; init; }
    public IReadOnlyList<PageSlot> Slots { get; init; } = [];
}

public sealed record PageSlot(string Name,string Preview,bool Damaged,Asset? Thumbnail = null);

public sealed partial class LidaraPage : IDisposable
{
    private sealed class Element : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private readonly Func<DrawingFrame?> displayed;
    private readonly UiRoot root;
    private readonly string language;
    private readonly UiDrawing drawing;
    private readonly Dictionary<long,string> verbs = [];
    private ImmutableArray<Draw> pending;
    private DrawingFrame? accepted;
    private string? invoked;
    public UiFrame Frame => drawing.Current!.Value;
    public long Focus => root.Input.Focused;

    public LidaraPage(ITextMetrics fonts, string family, string language, Func<DrawingFrame?> displayed)
    {
        this.displayed = displayed;
        this.language = language;
        drawing = new(fonts, family, language);
        root = new(drawing, drawing);
        root.SetViewport(new(1280,720));
        root.Input.Invoked += id => invoked = verbs.GetValueOrDefault(id);
    }

    public ImmutableArray<Draw> Build(string name, IEnumerable<PageItem> items, SceneTheme theme, string? focus = null, bool modal = true)
    {
        accepted = null;
        pending = default;
        verbs.Clear();
        if (screen != name)
        {
            editor = null;
            first = 0;
            screen = name;
        }
        sliders.Clear();
        images.Clear();
        var children = new List<UiElement>();
        var styles = new Dictionary<string,UiInk>();
        var actions = new Dictionary<string,string>();
        foreach (var item in items)
        {
            if (item.Type is not ("panel" or "button" or "text" or "toggle" or "slider" or
                "history_list" or "save_list" or "save_name"))
                throw new NotSupportedException($"Unsupported portable control: {item.Type} ({item.Id})");
            if (item.Type is "history_list" or "save_list" or "save_name" or "slider")
            {
                AddControl(item,theme,children,actions);
                continue;
            }
            bool button = item.Type is "button" or "toggle";
            bool panel = item.Type == "panel";
            var size = new UiLayout(Width: item.Width, Height: item.Height);
            uint? fill = panel ? theme.Panel : button ? theme.Button :
                item.Type == "text" ? null : 0x66000000;
            bool toggle = item.Type == "toggle";
            bool selected = toggle && (item.Value is double check ? check > 0 : item.Action == "animation" && theme.Animate);
            var value = toggle ? (selected ? "[x]  " : "[ ]  ") + item.Text : item.Text;
            UiText? caption = panel ? null : new UiText(value,item.FontSize,theme.Foreground, Wrap: true);
            var role = panel ? "group" : toggle ? "checkbox" : button ? "button" : "text";
            children.Add(UiElement.Create<Element,UiVisual>(item.Id, new(size, new(item.X,item.Y),
                new(role, item.Text, Disabled: !item.Enabled, Selected: selected, Action: button ? item.Action : null), HitTest: button, Fill: fill, Text: caption)));
            if (button && item.Enabled) actions.Add(item.Id,item.Action);
            var label = caption == null ? null : new Text(value,theme.Font,language,item.FontSize,400,
                theme.Foreground,[], Alignment.Center);
            styles.Add(item.Id, new(label, fill == null ? null :
                new Rectangle(fill.Value,panel ? 16 : 8,theme.Border,button ? 1 : 0), item.Enabled ? item.Opacity : .4));
        }
        root.ReplaceDocument(UiElement.Create<Element,UiVisual>("page",new(new(Width:1280,Height:720),
            Semantics: new(modal ? "dialog" : "group",name,Modal:modal),Fill:modal ? 0xAA160D24 : null),children.ToArray()));
        root.TryPresent();
        foreach (var node in Frame.Nodes)
            if (actions.TryGetValue(node.Key,out var action))
            {
                verbs.Add(node.Id,action);
                if (action == focus) root.Input.Focus(node.Id);
            }
        root.TryPresent();
        var result = drawing.Translate("shell:" + name,n => styles.GetValueOrDefault(n.Key),key => images[key]);
        if (modal) pending = result;
        return result;
    }

    // Bind only after the actual backend submission. A new page, failed
    // submission, stale frame or previous click cannot issue another action.
    public void Accept(DrawingFrame frame, ImmutableArray<Draw> page)
    {
        accepted = null;
        if (!ReferenceEquals(displayed(),frame) || page != pending || page.IsDefaultOrEmpty || frame.Transition != null || page.Length > frame.Commands.Length ||
            !frame.Commands.AsSpan().EndsWith(page.AsSpan())) throw new InvalidOperationException("Stale page");
        pending = default;
        accepted = frame;
    }

    public string? Click(DrawingFrame frame,double x,double y)
    {
        if (!ReferenceEquals(frame,accepted) || !ReferenceEquals(displayed(),frame)) return null;
        var pt = frame.Projection.Logical(x,y);
        invoked = null;
        if (Adjust(frame,x,y)) return invoked;
        if (!root.Input.Press(pt.X,pt.Y) || !root.Input.Release(pt.X,pt.Y)) return null;
        if (invoked != null)
        {
            if (invoked.StartsWith("slot:",StringComparison.Ordinal)) editor = new(invoked[5..],singleLine:true);
            accepted = null;
        }
        return invoked;
    }

    public string? Key(DrawingFrame frame,UiKey key,bool shift = false,bool repeat = false)
    {
        if (!Current(frame)) return null;
        invoked = null;
        if (key == UiKey.Escape && !repeat)
        {
            string? dismiss = verbs.Values.FirstOrDefault(v => v is "no" or "back" or "resume");
            if (dismiss != null) accepted = null;
            return dismiss;
        }
        var focused = Frame.Nodes.FirstOrDefault(node => node.Id == Focus);
        if (key is UiKey.Left or UiKey.Right && focused.Key != null && sliders.TryGetValue(focused.Key,out var item))
        {
            double step = item.Action == "text_speed" ? 1d/KNE.CommandDefaults.MaximumDialogueSpeed : .05;
            SliderValue = Math.Clamp((item.Value ?? .8) + (key == UiKey.Left ? -step : step),0,1);
            accepted = null;
            return item.Action;
        }
        if (!root.Input.Key(key,shift,repeat)) return null;
        if (invoked != null) accepted = null;
        return invoked;
    }

    public void Dispose()
    {
        accepted = null;
        root.Dispose();
    }
}

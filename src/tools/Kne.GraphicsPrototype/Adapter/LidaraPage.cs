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
    public string? SourceId { get; init; }
    public string? Image { get; init; }
    public PageMotion? Motion { get; init; }
    public double? Value { get; init; }
    public IReadOnlyList<PageSlot> Slots { get; init; } = [];
}

public sealed record PageMotion(double MotionX,double MotionY,int MotionOrder,double Duration,double Delay,bool Loop)
{
    // Match ScreenRenderer.Animate. Move the entire element before layout
    // so the accepted hit region follows the painted pixels at every sample.
    internal PageItem Sample(PageItem item,TimeSpan elapsed)
    {
        if (MotionX == 0 && MotionY == 0) return item;
        double age = elapsed.TotalSeconds - Delay - MotionOrder*.12;
        double phase = age <= 0 ? 0 : Duration <= 0 ? 1 : age/Duration;
        double amount = .5 + .5*Math.Cos(Math.PI*(Loop ? phase%2 : Math.Min(1,phase)));
        return item with { X=item.X+amount*MotionX, Y=item.Y+amount*MotionY };
    }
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

    public ImmutableArray<Draw> Build(string name, IEnumerable<PageItem> items, SceneTheme theme, string? focus = null, bool modal = true,
        TimeSpan? elapsed = null, SceneResources? resources = null, uint? backdrop = null)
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
        foreach (var source in items)
        {
            var item = theme.Animate && elapsed is { } time && source.Motion != null
                ? source.Motion.Sample(source,time) : source;
            if (item.Type == "image")
            {
                if (string.IsNullOrWhiteSpace(item.Image)) continue;
                // Resolve only the project resources prepared by the host.
                // A clipped child implements the WPF UniformToFill viewport.
                if (resources == null || !resources.Images.TryGetValue(item.Image.Replace('\\','/'),out var texture))
                    throw new NotSupportedException("Unbound screen image: " + item.Id);
                double scale = Math.Max(item.Width/texture.Width,item.Height/texture.Height);
                double w = scale*texture.Width, h = scale*texture.Height;
                string key = item.Id+"/image";
                images.Add(key,new(texture.Id,resources.Revision,resources.Project,texture.Variant));
                styles.Add(key,new(GroupOpacity:item.Opacity));
                children.Add(Node(item.Id,new(new(Width:item.Width,Height:item.Height),new(item.X,item.Y)),
                    Node(key,new(new(Width:w,Height:h),new((item.Width-w)/2,(item.Height-h)/2),Image:key))));
                continue;
            }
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
            bool authored = item.SourceId != null;
            uint? fill = panel ? (authored ? theme.Button : theme.Panel) : button ? theme.Button : null;
            bool toggle = item.Type == "toggle";
            bool selected = toggle && (item.Value is double check ? check > 0 : item.Action == "animation" && theme.Animate);
            var value = toggle ? (selected ? "[x]  " : "[ ]  ") + item.Text : item.Text;
            // The WPF subtitle is a single translucent label. Applying its
            // alpha before coverage avoids a second rounded blend on the GPU.
            uint foreground = item.SourceId == "subtitle"
                ? (theme.Foreground & 0x00ffffff) | ((uint)Math.Round((theme.Foreground >> 24)*.7) << 24)
                : theme.Foreground;
            UiText? caption = panel ? null : new UiText(value,item.FontSize,foreground, Wrap: true);
            var role = panel ? "group" : toggle ? "checkbox" : button ? "button" : "text";
            children.Add(UiElement.Create<Element,UiVisual>(item.Id, new(size, new(item.X,item.Y),
                new(role, item.Text, Disabled: !item.Enabled, Selected: selected, Action: button ? item.Action : null), HitTest: button, Fill: fill, Text: caption)));
            if (button && item.Enabled) actions.Add(item.Id,item.Action);
            var label = caption == null ? null : new Text(value,theme.Font,language,item.FontSize,
                item.SourceId == "title" ? 300 : 400,foreground,[],
                authored && !button ? Alignment.Left : Alignment.Center);
            double opacity = authored && !button && !panel ? 1 : item.Opacity;
            styles.Add(item.Id, new(label, fill == null ? null :
                new Rectangle(fill.Value,panel ? 16 : 8,theme.Border,button ? 1 : 0), item.Enabled ? opacity : .4*opacity));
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
        foreach (var node in Frame.Nodes)
            if (node.Id == Focus && styles.TryGetValue(node.Key,out var ink) && ink.Shape is { } shape)
                styles[node.Key] = ink with { Shape=shape with { Thickness=2 } };
        var result = drawing.Translate("shell:" + name,n => styles.GetValueOrDefault(n.Key),key => images[key]);
        // Returning to the menu clears the scene. The menu must supply its
        // own background so the overlay blends over the same color on restart.
        if (backdrop is { } color)
        {
            Rect stage = new(0,0,1280,720);
            result = result.Insert(0,new Draw(stage,stage,new Rectangle(color),Layer:"shell:"+name));
        }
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

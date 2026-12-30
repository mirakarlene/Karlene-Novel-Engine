// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using KNE.Graphics.Abstractions;
using KNE.Rendering;
using KNE.UI.Adapter;
using Lidara.UI.Core;

namespace KNE.Player.UI;

// The host resolves language and project defaults. Only immutable geometry,
// captions and action identifiers cross into the portable window.
public sealed record PageItem(string Id, string Type, string Action, string Text, double X, double Y,
    double Width, double Height, double FontSize, double Opacity = 1, bool Enabled = true)
{
    internal bool PromptPanel { get; init; }
    internal bool FixedPrompt { get; init; }
    public string? SourceId { get; init; }
    public string? Image { get; init; }
    public PageMotion? Motion { get; init; }
    public double? Value { get; init; }
    public IReadOnlyList<KNE.DialogueHistoryEntry>? Journal { get; init; }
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
    private readonly ITextMetrics metrics;
    private readonly int height;
    private readonly Dictionary<long,string> verbs = [];
    private ImmutableArray<Draw> pending;
    private DrawingFrame? accepted;
    private string? invoked;
    public UiFrame Frame => drawing.Current!.Value;
    public UiRoot AutomationRoot => root;

    public string? TakeAutomationAction()
    {
        var action = invoked;
        invoked = null;
        return action;
    }

    public string? FocusedAction => verbs.GetValueOrDefault(Focus);
    public long Focus => root.Input.Focused;

    public LidaraPage(ITextMetrics fonts, string family, string language, Func<DrawingFrame?> displayed)
        : this(fonts, family, language, displayed, 720) { }

    public LidaraPage(ITextMetrics fonts, string family, string language, Func<DrawingFrame?> displayed, int height)
    {
        this.height = height;
        this.displayed = displayed;
        this.language = language;
        metrics = fonts;
        drawing = new(fonts, family, language);
        root = new(drawing, drawing);
        root.SetViewport(new(1280,height));
        root.Input.Invoked += id =>
        {
            invoked = verbs.GetValueOrDefault(id);
            if (invoked?.StartsWith("slot:", StringComparison.Ordinal) == true)
                editor = new(invoked[5..], singleLine: true);
        };
    }

    public ImmutableArray<Draw> Build(string name, IEnumerable<PageItem> items, SceneTheme theme, string? focus = null, bool modal = true,
        TimeSpan? elapsed = null, SceneResources? resources = null, uint? backdrop = null)
    {
        accepted = null;
        pending = default;
        verbs.Clear();
        invoked = null;
        bool opening = screen != name;
        if (opening)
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
        var elements = items.ToArray();
        bool prompt = elements is [{ PromptPanel:true }, ..];
        if (prompt && !elements[0].FixedPrompt) ArrangePrompt(elements,theme);
        foreach (var source in elements)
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
            if (item.Type == "history_list" && item.Journal != null)
            {
                AddJournal(item,theme,children,opening);
                continue;
            }
            if (item.Type is "history_list" or "save_list" or "save_name" or "slider")
            {
                AddControl(item,theme,children,actions);
                // One device-aligned contour avoids blending two fractional
                // edges independently at the field and checkbox perimeter.
                if (item.Type=="save_name")
                    styles.Add(item.Id,new(Shape:new Rectangle(0xFFFFFFFF,0,0xFFABADB3,1){ SnapToPixels=true }));
                continue;
            }
            bool button = item.Type == "button";
            bool panel = item.Type == "panel";
            var size = new UiLayout(Width: item.Width, Height: item.Height);
            bool authored = item.SourceId != null;
            uint? fill = panel ? (authored ? theme.Button : theme.Panel) : button ? theme.Button : null;
            if (item.PromptPanel) fill = SceneBuilder.Color(theme.BackgroundColor ?? "#FF201134");
            bool toggle = item.Type == "toggle";
            bool selected = toggle && (item.Value is double check ? check > 0 : item.Action == "animation" && theme.Animate);
            if (toggle)
            {
                // Keep one focusable checkbox. The mark and label only paint,
                // so a click on either part goes to the same parent.
                styles.Add(item.Id+"/mark",new(Shape:new Rectangle(0xFFFFFFFF,0,0xFF707070,1){ SnapToPixels=true }));
                double lineHeight = drawing.Measure(item.Text,item.FontSize).Height;
                var mark = new UiVisual(new(Width:13,Height:13),new(2,(item.Height-13)/2),
                    Fill:0xFFFFFFFF,Text:selected ? new("✓",12,0xFF000000) : null);
                children.Add(Node(item.Id,new(size,new(item.X,item.Y),
                        new("checkbox",item.Text,Disabled:!item.Enabled,Selected:selected,Action:item.Action),
                        HitTest:true,Outline:item.Action==focus ? theme.Border : null),
                    Node(item.Id+"/mark",mark),
                    Node(item.Id+"/caption",new(new(Width:Math.Max(0,item.Width-20),Height:item.Height),
                        new(20,Math.Max(0,(item.Height-lineHeight)/2)),Text:new(item.Text,item.FontSize,theme.Foreground)))));
                if (item.Enabled) actions.Add(item.Id,item.Action);
                continue;
            }
            var value = item.Text;
            // The WPF subtitle is a single translucent label. Applying its
            // alpha before coverage avoids a second rounded blend on the GPU.
            uint foreground = item.SourceId == "subtitle"
                ? (theme.Foreground & 0x00ffffff) | ((uint)Math.Round((theme.Foreground >> 24)*.7) << 24)
                : theme.Foreground;
            UiText? caption = panel ? null : new UiText(value,item.FontSize,foreground, Wrap: true);
            var role = panel ? "group" : button ? "button" : "text";
            children.Add(UiElement.Create<Element,UiVisual>(item.Id, new(size, new(item.X,item.Y),
                new(role, item.Text, Disabled: !item.Enabled, Action: button ? item.Action : null), HitTest: button, Fill: fill, Text: caption)));
            if (button && item.Enabled) actions.Add(item.Id,item.Action);
            var label = caption == null ? null : new Text(value,theme.Font,language,item.FontSize,
                name != "history" && item.SourceId == "title" ? 300 : prompt && item.Id=="title" ? 600 : 400,foreground,[],
                (authored || prompt) && !button ? Alignment.Left : Alignment.Center);
            double opacity = authored && !button && !panel ? 1 : item.Opacity;
            styles.Add(item.Id, new(label, fill == null ? null :
                new Rectangle(fill.Value,item.PromptPanel ? 12 : panel ? 16 : 8,theme.Border,button || item.PromptPanel ? 1 : 0), item.Enabled ? opacity : .4*opacity));
        }
        // UI Automation may send focus and invoke as separate requests.
        // Replacing the document on focus alone invalidates the target id.
        var content = UiElement.Create<Element,UiVisual>("page",new(new(Width:1280,Height:height),
            Semantics: new(modal ? "dialog" : "group",name,Modal:modal),Fill:modal ? (prompt ? 0x99000000u : 0xAA160D24u) : null),children.ToArray());
        if (opening) root.ReplaceDocument(content);
        else root.SetContent(content);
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

    // The WPF overlay centers the whole stack, including the wrapped message.
    // Derive button widths from localized captions before anchoring the pair
    // to the right edge. Never change the host's shared item array.
    private void ArrangePrompt(PageItem[] items,SceneTheme theme)
    {
        const double inset=21, left=380+inset, width=520-2*inset;
        TextMetrics Measure(PageItem item) => metrics.Measure(new(0,0,width,0),
            new Text(item.Text,theme.Font,language,item.FontSize,item.Id=="title"?600:400,theme.Foreground,[]));
        double Height(PageItem item) => Measure(item).Lines.Sum(line=>line.Height);
        double ButtonWidth(PageItem item) => Math.Min((width-8)/2,26+Measure(item).Lines.Max(line=>line.Advance));
        double title=Height(items[1]), body=Math.Min(240,Height(items[2]));
        double buttons=14+Math.Max(Height(items[3]),Height(items[4]));
        double height=2*inset+title+12+body+16+buttons;
        double y=(720-height)/2;
        items[0]=items[0] with { Y=y, Height=height };
        y+=inset;
        items[1]=items[1] with { X=left, Y=y, Width=width, Height=title };
        y+=title+12;
        items[2]=items[2] with { X=left, Y=y, Width=width, Height=body };
        y+=body+16;
        double no=ButtonWidth(items[4]), yes=ButtonWidth(items[3]);
        items[3]=items[3] with { X=left+width-no-8-yes, Y=y, Width=yes, Height=buttons };
        items[4]=items[4] with { X=left+width-no, Y=y, Width=no, Height=buttons };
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

    public bool Edit(DrawingFrame frame, string value)
    {
        if (extension!=null) return Current(frame) && root.Input.Text(value);
        if (!Current(frame) || editor == null || !verbs.TryGetValue(Focus, out var action) ||
            action != "edit_slot" || editor.Value.Length + value.Length > 80) return false;
        return root.Input.Text(value);
    }

    public string? Click(DrawingFrame frame,double x,double y)
    {
        if (!ReferenceEquals(frame,accepted) || !ReferenceEquals(displayed(),frame)) return null;
        var pt = frame.Projection.Logical(x,y);
        invoked = null;
        if (Adjust(frame,x,y)) return invoked;
        if (!root.Input.Press(pt.X,pt.Y) || !root.Input.Release(pt.X,pt.Y)) return null;
        if (invoked != null) accepted = null;
        return invoked;
    }

    public string? Key(DrawingFrame frame,UiKey key,bool shift = false,bool repeat = false)
    {
        if (!Current(frame)) return null;
        invoked = null;
        if (key == UiKey.Escape && !repeat)
        {
            if (extension!=null) { accepted=null; return "back"; }
            string? dismiss = verbs.Values.FirstOrDefault(v => v is "no" or "back" or "resume");
            if (dismiss != null) accepted = null;
            return dismiss;
        }
        if (NavigateExtension(key,shift)) return null;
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

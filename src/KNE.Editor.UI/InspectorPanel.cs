// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal enum InspectorKind { Caption, Edit, Answer, Select, Toggle, Button, Slider, Divider }

internal sealed record InspectorField(string Key, InspectorKind Kind, string Name, string Value = "",
    bool Disabled = false, bool Multiline = false, string[]? Options = null, int Index = -1,
    double Min = 0, double Max = 1, uint Color = 0, bool Number = false, bool Chevron = false,
    bool Expanded = false, bool CanRemove = false, int Column = -1, bool Code = false);

internal sealed partial class InspectorPanel : IFrameReceiver, IDisposable
{
    private sealed record Parameter(UiVisual Visual, string Key, Action<string,string> Edit);
    private sealed class Item : UiComponent<Parameter>
    {
        protected override UiVisual Describe() => Parameters.Visual;
        protected override void OnEdited() => Parameters.Edit(Parameters.Key,Parameters.Visual.Editor!.Value);
    }

    private readonly IUiTextMetrics metrics;
    private readonly Dictionary<string,UiEditor> fields = [];
    private readonly HashSet<string> wrapped = [];
    private readonly Dictionary<string,(double Offset,double Limit,int Caret,string Value)> codeScroll=[];
    private readonly List<(string Key,UiRect Box)> order = [];
    private readonly Dictionary<string,InspectorField> model = [];
    private readonly Action<string,string> edit;
    private readonly Action<string> invoke;
    private readonly Action<string,string> move;
    private long revision = -1;
    private string? popup, dragging, sliding, hover;
    private double scroll, maximum;
    private double tableStart,tableEnd;
    private string[] cells=[];
    private int firstRow,visibleRows;
    internal int TableRow { get; set; }=-1;
    private bool Cell(string key)=>model.GetValueOrDefault(key) is {Kind:InspectorKind.Edit,Column:>=0};
    private const uint Foreground = 0xfff3f1fa, Accent = 0xffffa450;
    internal UiRoot Root { get; }
    private readonly BrowserPanel? host;
    private UiFrame local;
    internal UiFrame Frame => host?.Frame ?? local;
    private UiElement? content;

    // The embedded inspector shares keyboard focus, IME and the automation
    // tree with its document. A detached inspector still owns its own root.
    internal UiElement Embed(UiViewport view,UiRect area)
    {
        if (View!=view || Area!=area || content==null)
        {
            View=view;
            Area=area;
            Layout(embedding:true);
        }
        return content!;
    }

    internal bool Owns(string? key) => key!=null && (model.ContainsKey(key) ||
        key.Contains('/') && model.ContainsKey(key[(key.LastIndexOf('/')+1)..]));
    internal UiViewport View { get; private set; }
    internal UiRect Area { get; private set; }
    internal IReadOnlyCollection<InspectorField> Fields => model.Values;
    internal string? Focused => Frame.Nodes?.FirstOrDefault(n => n.Id == Root.Input.Focused).Key;
    internal bool Typing => Focused != null && fields.ContainsKey(Focused);
    internal bool Captured => dragging != null || sliding != null || Root.Input.Captured != 0;
    internal UiEditor Editor(string key) => fields[key];
    internal bool Wrapped(string key) => wrapped.Contains(key);
    internal bool Open(string key) => popup == key;
    internal bool ShowDelete(string key) => hover == key || Owner(Focused) == key;

    internal InspectorPanel(IUiTextMetrics metrics, Action<string,string> edit, Action<string> invoke,
        Action<string,string> move,BrowserPanel? host=null)
    {
        this.metrics = metrics;
        this.edit = edit;
        this.invoke = invoke;
        this.move = move;
        this.host=host;
        Root = host?.Root ?? new(this,metrics);
        if (host==null) Root.Input.Invoked += Invoke;
    }

    void IFrameReceiver.Receive(UiFrame frame) => local = frame;

    internal void Resize(UiViewport view,bool detached)
    {
        Cancel();
        View = view;
        var size = view.LogicalSize;
        Area = detached ? new(0,0,size.Width,size.Height) : new(size.Width-210,0,210,size.Height);
        Root.SetViewport(view);
        Layout(Focused);
    }

    internal void Set(long generation,IEnumerable<InspectorField> items,string? focus = null)
    {
        if (generation != revision)
        {
            // Undo creates a new graph. Even static fields with the same name
            // must get fresh provider IDs before accepting queued UIA input.
            Cancel();
            Root.Input.ClearFocus();
            revision = generation;
            fields.Clear();
            codeScroll.Clear();
            wrapped.Clear();
            popup = hover = null;
            scroll = 0;
            firstRow=0;
            TableRow=-1;
        }
        model.Clear();
        foreach (var item in items) model.Add(item.Key,item);
        foreach (var key in fields.Keys.Where(k => !model.ContainsKey(k)).ToArray())
        {
            fields.Remove(key);
            wrapped.Remove(key);
        }
        if (popup != null && !Owns(popup)) popup = null;
        if (dragging != null && !model.ContainsKey(dragging)) Cancel();
        Layout(focus);
    }

    private void Layout(string? focus = null,bool embedding=false)
    {
        if (View.IsEmpty) return;
        var children = new List<UiElement>();
        order.Clear();
        double inset = Area.Width == 210 ? 5 : 14, w = Area.Width-2*inset, y = inset;
        double Height(string text,double width) => Math.Max(18,
            metrics.Shape(text,13,width)?.Metrics.Height ?? metrics.Measure(text,13).Height);
        void Add(string key,UiRect box,string name,string role,string text = "",bool disabled = false,
            bool? selected = null,UiEditor? field = null,bool wrap = false,bool icon = false,string? value = null)
        {
            bool hit = role != "text";
            if (hit && !disabled) order.Add((key,box));
            bool delete = key.StartsWith("remove/");
            bool visible = !delete || ShowDelete(key[7..]);
            bool badge = key.StartsWith("badge/");
            uint? fill = !hit || !visible || badge ? null :
                field != null ? 0xff191527 : selected == true ? 0xff574068 : 0xff352e45;
            var semantics = new UiSemantics(role,name,value,disabled,selected,
                hit ? field != null || role == "slider" ? "setValue" : role=="listitem" ? "select" : "invoke" : null);
            var visual = new UiVisual(new(Width:box.Width,Height:box.Height,Padding:hit ? 4 : 0),
                new(box.X,box.Y-scroll),semantics,HitTest:hit && visible,Fill:fill,
                Outline:fill != null ? 0xff675e79u : null,FocusColor:Accent,Editor:field,
                Text:icon ? null : new(text,13,disabled ? 0xffada6ba : Foreground,wrap));
            children.Add(UiElement.Create<Item,Parameter>(key,new(visual,key,edit)));
        }
        double tableHeader = model.Values.Where(f => f.Column >= 0 && f.Kind == InspectorKind.Caption)
            .Select(f => Height(f.Name,(w-2)/2)).DefaultIfEmpty().Max();
        // Keep only complete rows below the shared header. Tab still walks
        // all cells, including those outside the inner scroll viewport.
        cells=model.Values.Where(f=>f.Column>=0 && f.Kind==InspectorKind.Edit).Select(f=>f.Key).ToArray();
        visibleRows=Math.Min(cells.Length/2,Math.Max(1,(int)((240-tableHeader-2)/34)));
        firstRow=Math.Clamp(firstRow,0,cells.Length/2-visibleRows);
        if (focus!=null && Cell(focus))
        {
            TableRow=Array.IndexOf(cells,focus)/2;
            firstRow=Math.Clamp(firstRow,TableRow-visibleRows+1,TableRow);
        }
        int cell=0;
        tableStart=tableEnd=0;
        foreach (var f in model.Values)
        {
            string key = f.Key;
            if (f.Kind == InspectorKind.Divider) { y += 6; continue; }
            // The calculation editor has two equal columns. Both cells
            // share the row origin even when a heading wraps at 210 DIP.
            double columnWidth = (w-2)/2;
            if (f.Column >= 0 && f.Kind == InspectorKind.Caption)
            {
                Add(key,new(inset+f.Column*(columnWidth+2),y,columnWidth,tableHeader),f.Name,"text",f.Name,wrap:true);
                if (f.Column == 1)
                {
                    y+=tableHeader+2;
                    tableStart=y;
                    tableEnd=y+visibleRows*34;
                }
                continue;
            }
            if (f.Column>=0 && f.Kind==InspectorKind.Button)
            {
                if (f.Column==0) y=Math.Max(y,tableStart+100-tableHeader-2);
                Add(key,new(inset+f.Column*(columnWidth+2),y,columnWidth,30),f.Name,"button",f.Name,f.Disabled);
                if (f.Column==1) y+=36;
                continue;
            }
            if (f.Column>=0)
            {
                int row=cell++/2;
                if (row<firstRow || row>=firstRow+visibleRows) continue;
            }
            bool answer = f.Kind == InspectorKind.Answer;
            if (answer || f.Kind == InspectorKind.Edit)
            {
                if (!fields.TryGetValue(key,out var field) || field.Value != f.Value)
                    fields[key] = field = new(f.Value,singleLine:!f.Multiline && !answer);
                bool suggestions=f.Options is {Length:>0};
                double width = answer ? w-108 : f.Column >= 0 ? columnWidth : suggestions ? w-30 : w;
                if (f.Code)
                {
                    var plan=metrics.Monospace.Shape(f.Value,13,double.PositiveInfinity);
                    double extent=(plan?.Metrics.Height??metrics.Monospace.Measure(f.Value,13).Height)+10;
                    double page=Math.Clamp(extent,72,200);
                    var state=codeScroll.GetValueOrDefault(key);
                    // Scroll the actual editor under a fixed clip so hit tests,
                    // IME and selection share one transform even at high DPI.
                    double top=state.Offset;
                    if (plan!=null && (state.Caret!=field.Caret || state.Value!=field.Value))
                    {
                        var caret=plan.Caret(field.Caret);
                        top=Math.Min(caret.Y,Math.Max(top,caret.Y+caret.Height+8-page));
                    }
                    double limit=Math.Max(0,extent-page);
                    top=Math.Clamp(top,0,limit);
                    codeScroll[key]=(top,limit,field.Caret,field.Value);
                    var slot=new UiRect(inset,y,w,page);
                    order.Add((key,slot));
                    var clip=new UiVisual(new(Width:w,Height:page),new(inset,y-scroll),
                        Fill:0xff191527,Outline:Focused==key?Accent:0xff675e79);
                    var input=new UiVisual(new(Width:w,Height:Math.Max(page,extent),Padding:4),new(0,-top),
                        new("edit",f.Name,Action:"setValue"),HitTest:true,Editor:field,
                        Text:new UiText("",13,Foreground){ Monospace=true },FocusColor:Accent);
                    children.Add(UiElement.Create<Item,Parameter>("clip/"+key,new(clip,"",edit),
                        UiElement.Create<Item,Parameter>(key,new(input,key,edit))));
                    y+=page+6;
                    continue;
                }
                bool overflow = answer && (f.Value.AsSpan().IndexOfAny('\n','\r') >= 0 ||
                    metrics.Measure(f.Value,13).Width > width-8);
                if (!overflow) wrapped.Remove(key);
                bool wrap = f.Multiline || wrapped.Contains(key);
                double h = wrap ? Math.Max(answer ? 30 : 60,Height(f.Value,width-8)+10) : 28;
                if (answer)
                    Add("badge/"+key,new(inset,y,24,26),f.Name+", ярлык","button",icon:true);
                Add(key,new(inset+(answer ? 24 : f.Column == 1 ? columnWidth+2 : 0),y,width,h),f.Name,"edit",
                    disabled:f.Disabled,field:field,wrap:wrap);
                if (answer)
                {
                    Add("wrap/"+key,new(inset+w-82,y,26,26),wrapped.Contains(key) ?
                        "Свернуть текст ответа" : "Развернуть текст ответа","button",disabled:!overflow,icon:true);
                    Add("settings/"+key,new(inset+w-54,y,26,26),
                        (f.Expanded ? "Свернуть" : "Раскрыть")+" настройки. "+f.Name,
                        "button",selected:f.Expanded,icon:true);
                    Add("remove/"+key,new(inset+w-26,y,26,26),
                        f.CanRemove ? "Удалить вариант. "+f.Name : "Нужен минимум два варианта",
                        "button",disabled:!f.CanRemove,icon:true);
                }
                if (suggestions)
                    Add("suggest/"+key,new(inset+w-28,y,28,28),"Варианты · "+f.Name,"combobox","⌄",value:f.Value);
                if (f.Column != 0) y += h + 6;
                Options(f,"suggest/"+key);
                continue;
            }

            string label = f.Kind switch
            {
                InspectorKind.Select => "      "+f.Value,
                InspectorKind.Toggle => "      "+f.Name,
                InspectorKind.Slider => f.Value,
                _ => f.Name
            };
            bool caption = f.Kind == InspectorKind.Caption;
            double height = caption ? Height(label,w)+2 : Math.Max(28,Height(label,w-8)+10);
            if (f.Kind == InspectorKind.Slider) height += 14;
            string role = f.Kind switch
            {
                InspectorKind.Caption => "text", InspectorKind.Toggle => "checkbox",
                InspectorKind.Select => "combobox", InspectorKind.Slider => "slider", _ => "button"
            };
            Add(key,new(inset,y,w,height),f.Name,role,label,f.Disabled,
                f.Kind == InspectorKind.Toggle ? f.Value == "True" : null,wrap:true,value:f.Value);
            y += height + (caption ? 2 : 6);
            Options(f,key);
        }

        void Options(InspectorField f,string key)
        {
            if (key == popup && f.Options != null)
            {
                for (int i=0;i<f.Options.Length;i++)
                {
                    string option = f.Options[i];
                    double h = Math.Max(28,Height(option,w-14)+10);
                    Add("option/"+i+"/"+key,new(inset+6,y,w-6,h),option,"listitem",option,selected:i==f.Index,wrap:true);
                    y += h+2;
                }
            }
        }
        maximum = Math.Max(0,y+inset-Area.Height);
        double offset = Math.Clamp(scroll,0,maximum);
        if (focus != null && order.FirstOrDefault(p => p.Key == focus) is { Key: not null, Box: var box })
        {
            // A selector at the bottom of the inspector must expose at least
            // its first option when expanded, keeping the selector in view.
            if (focus==popup && order.FirstOrDefault(p=>p.Key=="option/0/"+focus) is {Key:not null,Box:var first})
                box=box with {Height=Math.Min(Area.Height,first.Y+first.Height-box.Y)};
            if (box.Y < offset || box.Height > Area.Height) offset = Math.Max(0,box.Y-inset);
            else if (box.Y+box.Height > offset+Area.Height) offset = Math.Min(maximum,box.Y+box.Height+inset-Area.Height);
        }
        if (offset != scroll) { scroll = offset; Layout(focus,embedding); return; }
        content=UiElement.Create<Item,Parameter>("inspector/"+revision,
            new(new(new(Width:Area.Width,Height:Area.Height),new(Area.X,Area.Y),
                new("group","Свойства блока"),Fill:0xff241e32),"",edit),children.ToArray());
        if (embedding) return;
        if (host==null) Root.SetContent(content);
        else host.Layout();
        Root.TryPresent();
        if (focus != null && Frame.Nodes.FirstOrDefault(n => n.Key == focus) is { Id: >0 } target)
        {
            string? previous = Owner(Focused);
            Root.Input.Focus(target.Id);
            Root.TryPresent();
            if (previous != Owner(Focused)) Layout();
        }
    }

    public void Dispose()
    {
        Root.Input.Invoked -= Invoke;
        if (host==null) Root.Dispose();
        fields.Clear();
        model.Clear();
    }
}

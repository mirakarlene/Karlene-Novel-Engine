// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

// Only visible rows become components. The two list containers survive
// recycling, so keyboard focus does not silently follow a recycled index.
internal sealed partial class BrowserPanel : IFrameReceiver, IDisposable
{
    private sealed record Part(UiVisual Visual,BrowserPanel Owner,string Key);
    private sealed class Element : UiComponent<Part>
    {
        protected override UiVisual Describe() => Parameters.Visual;
        protected override void OnEdited() { if (Parameters.Key == "search") Parameters.Owner.Filter(); else if (Parameters.Key=="function") Parameters.Owner.Graph?.Rename(); else Parameters.Owner.EditColor(Parameters.Key); }
        protected override void OnScroll(int first) => Parameters.Owner.Scroll(Parameters.Key,first);
    }

    internal FormColors? Palette { get; set; }
    private uint Accent=>Palette?.Accent??0xfff49a47;
    private uint Surface=>Palette?.Surface??0xff302940;
    private uint Background=>Palette?.Background??0xff191527;
    private uint Foreground=>Palette?.Text??0xfff3f1fa;
    private uint Selected=>Palette?.Selection??0xff59436d;
    private uint Muted=>Palette?.Muted??0xffc7bed7;
    private const string Intro = "В этом окне можно выбрать папку и файл, который вы хотите отредактировать. Чтоб перемещаться по папкам вы можете использовать либо файловый инспектор в панели слева, либо проводник в этом окне";
    private readonly Dictionary<string,Action> actions = [];
    private readonly List<UiElement> parts = [];
    private readonly IUiTextMetrics metrics;
    private readonly Action<BrowserRequest> send;
    private UiEditor search = new(singleLine:true);
    private BrowserRequest? menu;
    private double menuX,menuY;
    private int firstTree,firstFile,treePage,filePage,columns;
    private string? treeSelection;
    private bool twice;
    private object? owner;
    private long epoch;
    internal BrowserModel Model { get; }
    internal UiRoot Root { get; }
    internal UiFrame Frame { get; private set; }
    internal UiViewport View { get; private set; }
    internal string? Focused => Frame.Nodes?.FirstOrDefault(n => n.Id == Root.Input.Focused).Key;
    private FormSurface? form;
    internal FormSheet? Sheet { get; private set; }
    internal bool InspectorWindow { get; init; }
    internal bool AllowDetach { get; set; }
    internal IGraphTab? FloatingGraph { get; set; }
    internal InspectorPanel? LocalInspector => (FloatingGraph??Graph)?.Inspector is {} p && p.Root==Root ? p : null;
    internal bool Typing => InspectorWindow ? LocalInspector?.Typing==true : form?.Typing(Focused) ?? (Graph!=null && (Focused=="function" || LocalInspector?.Typing==true || Graph.Overlay is {Panel:not CanvasPanel.None}) || InCode && !Viewport!.ReadOnly || Focused?.StartsWith("query/")==true || Focused=="debug-line" || Focused == "search" || Extension?.Fields.ContainsKey(Focused ?? "") == true || InComponent(Root.Input.Focused));

    internal void PresentForm(FormSheet? model)
    {
        if (Sheet != model)
        {
            Cancel();
            menu = null;
            Sheet = model;
            form = model == null ? null : new(metrics);
            epoch++;
        }
        Layout();
    }
    internal bool LongNames { get; set; }
    internal string Status { get; set; } = "";
    internal int Columns => columns;
    internal BrowserScenes? Scenes { get; private set; }
    internal Dictionary<string,BrowserItem> Icons { get; } = [];
    internal string? MenuPath => menu?.Path;

    internal BrowserPanel(BrowserModel model,IUiTextMetrics metrics,Action<BrowserRequest> send)
    {
        Model = model;
        this.metrics = metrics;
        this.send = send;
        Root = new(this,metrics);
        Root.Input.Invoked += Invoke;
    }

    void IFrameReceiver.Receive(UiFrame frame) => Frame = frame;
    private void Invoke(long id)
    {
        var node = Frame.Nodes.First(n => n.Id == id);
        if (TriggerPrompt!=null && node.Key!="cancel-trigger") return;
        if (Picking && !node.Key.StartsWith("picker-")) return;
        if (InComponent(id)) return;
        if (LocalInspector is {} inspector && inspector.Owns(node.Key)) { inspector.Invoke(id); return; }
        string key = node.Key;
        if (form != null)
        {
            var box = node.Bounds;
            var (x,y) = View.Projection.ToLocal(box.X,box.Y);
            form.Execute(key,new(x,y,box.Width/View.Projection.Scale,box.Height/View.Projection.Scale));
            if (twice && Sheet is ResourceSheet picker && key.StartsWith("resource/"))
                picker.Invoke("open");
            return;
        }
        if (Debug!=null && (key.StartsWith("debug-") || key.StartsWith("option/") || key=="dismiss-options"))
        {
            var bounds=node.Bounds;
            var (dx,dy)=View.Projection.ToLocal(bounds.X,bounds.Y);
            debugControls!.Execute(key,new(dx-debugArea.X,dy-debugArea.Y,bounds.Width/View.Projection.Scale,bounds.Height/View.Projection.Scale));
            return;
        }
        if (actions.TryGetValue(key,out var execute)) execute();
    }

    internal void Resize(UiViewport view,FormSheet? initial=null)
    {
        Cancel();
        View = view;
        Root.SetViewport(view);
        // A compact modal cannot fit the workspace, even for one intermediate layout.
        if (initial != null) PresentForm(initial);
        else Layout(reveal:true);
    }

    internal void Rebind()
    {
        Cancel();
        menu = null;
        Scenes = null;
        firstTree = firstFile = 0;
        treeSelection = Model.Selected;
        if (!ReferenceEquals(owner,Model.Project))
        {
            owner = Model.Project;
            epoch++;
            search = new(Model.Query,singleLine:true);
            Status = "";
            horizontal = 0;
        }
        Layout(reveal:true);
    }

    private void Filter()
    {
        Model.Filter(search.Value);
        firstTree = firstFile = 0;
        menu = null;
        Layout();
    }

    private string Fit(string label,double width)
    {
        if (metrics.Measure(label,14).Width <= width) return label;
        int low = 0, high = label.Length;
        while (low+1 < high)
        {
            int mid = (low+high)/2;
            if (metrics.Measure(label[..mid]+"…",14).Width <= width) low = mid;
            else high = mid;
        }
        if (low > 0 && char.IsHighSurrogate(label[low-1])) low--;
        return label[..low]+"…";
    }

    // A native host can expose only the commands it implements. Keep their
    // positions, but remove keyboard, pointer and automation activation together.
    internal Func<string,bool>? Available { get; set; }
    private UiElement Node(string key,UiRect box,string label="",string role="text",Action? click=null,
        uint? fill=null,uint? stroke=null,bool? selected=null,string? name=null,bool wrap=false,
        bool skip=false,string? image=null,UiElement[]? children=null,UiScroll? scroll=null,
        uint? color=null,double size=14,double padding=0,double scale=1,UiEditor? field=null,bool disabled=false,bool modal=false)
    {
        if (click != null && Available?.Invoke(key)==false)
        {
            disabled=true;
            color=Muted;
            fill=Background;
        }
        bool blocked = disabled || Running && key != "cancel";
        if (!blocked && click != null) actions.Add(key,click);
        var editor = key == "search" ? search : field;
        string? command = editor != null ? "setValue" : click == null ? null : role == "row" ? "select" : "invoke";
        var visual = new UiVisual(new(Width:box.Width,Height:box.Height,Padding:padding),
            new(box.X,box.Y,Scale:scale),new(role,name ?? label,Disabled:blocked && (command != null || scroll != null),Selected:selected,Action:blocked ? null : command,SkipTab:skip,Modal:modal,Scroll:blocked ? null : scroll),
            HitTest:!blocked && command != null,Fill:fill,Outline:stroke,FocusColor:Accent,Editor:editor,Image:image,
            Text:label == "" && editor == null ? null : new(label,size,color??Foreground,wrap));
        return UiElement.Create<Element,Part>(key,new(visual,this,key),children ?? []);
    }

    private void Button(string key,UiRect box,string text,Action click,bool? selected=null,string? name=null) =>
        parts.Add(Node(key,box,text,"button",click,selected == true ? Selected : Surface,
            selected == true ? Accent : 0xff686079,selected,name,padding:box.Height < 30 ? 2 : 7));

    internal void Layout(bool reveal=false)
    {
        if (View.IsEmpty) return;
        parts.Clear();
        actions.Clear();
        Icons.Clear();
        tracks.Clear();
        var (w,h) = View.LogicalSize;
        if (InspectorWindow)
        {
            if (LocalInspector is {} inspector) parts.Add(inspector.Embed(View,new(0,0,w,h)));
            Root.SetContent(Node("properties/"+epoch,new(0,0,w,h),role:"group",name:"Свойства блока",
                fill:Background,children:parts.ToArray()));
            Root.TryPresent();
            return;
        }
        if (Sheet is {} sheet && form != null)
        {
            form.CodeFocused=InCode;
            Root.SetContent(form.Build(sheet,w,h,() => Layout(),Running && sheet is not BreakSheet));
            Root.TryPresent();
            if (sheet.NextFocus is {} target)
            {
                sheet.NextFocus = null;
                Focus(target);
            }
            return;
        }
        if (shell is { Home:true })
        {
            Welcome(w,h);
            return;
        }
        double top = shell == null ? 0 : 52;
        if (shell != null) ProjectChrome(w,h);
        parts.Add(Node("search",new(0,top,220,36),role:"edit",fill:Background,stroke:0xff686079,
            name:"Поиск файлов",padding:8));
        if (search.Value.Length == 0 && !Typing)
            parts.Add(Node("hint",new(9,top+8,194,22),"Поиск...",color:Muted));
        if (shell == null && Scenes == null) Button("navigator",new(228,0,166,36),"Навигатор сцен",() => send(Model.Request(BrowserVerb.Refresh,"")));
        var area = new UiRect(228,top+46,w-228,h-80-top-(shell == null ? 0 : 92));
        Tree(area.Height,reveal,area.Y);
        if (Testing!=null)
            parts.Add(Node("testing-surface",area,role:"group",name:"Тестирование",fill:Background));
        else if (Code is {} code) CodeBody(code,area);
        else if (Debug is {} debug) DebugBody(debug,area);
        else if (Extension is {} extension) ExtensionBody(extension,area);
        else if (ShowingAnalysis) Findings(area);
        else if (Scenes != null) Navigation(area);
        else Browser(area,reveal);
        if (tooltip is {} tip)
        {
            double width = Math.Min(500,metrics.Measure(tip.Text,14).Width+20);
            double height = (metrics.Shape(tip.Text,14,width-16)?.Metrics.Height ?? 20)+16;
            // Keep the hint outside the pointer hit path. Long names and
            // diagnostics remain readable even when the column is narrow.
            parts.Add(Node("tip",new(Math.Min(tip.X+14,w-width),Math.Max(0,Math.Min(tip.Y+18,h-height)),width,height),
                tip.Text,fill:Background,stroke:Muted,padding:8,wrap:true));
        }
        StatusLine(w,h);
        if (menu is {} request && Model.Current(request)) Popup(request,w,h);
        if (Picking)
        {
            // The popup is a sibling of the entire workspace, outside the
            // 210-DIP inspector clip. It owns keyboard and automation focus.
            int start=parts.Count;
            PickerLayout(w,h);
            var overlay=parts.GetRange(start,parts.Count-start).ToArray();
            parts.RemoveRange(start,overlay.Length);
            parts.Add(Node("graph-picker",new(0,0,w,h),role:"dialog",name:SpeakerColor!=null?
                "Палитра цвета имени":"Персонажи сценария",children:overlay,modal:true));
        }
        if (TriggerPrompt!=null) TriggerOverlay(w,h);
        Root.SetContent(Node("workspace/"+epoch,new(0,0,w,h),role:"group",name:"Проект",
            fill:0xff241e32,children:parts.ToArray()));
        Root.TryPresent();
        if (Debug?.NextFocus is {} targetKey) { Debug.NextFocus=null; Focus(targetKey); }
    }

    private static int Offset(int first,int page,int count,int selected)
    {
        if (selected >= 0) first = Math.Clamp(first,selected-page+1,selected);
        return Math.Clamp(first,0,Math.Max(0,count-page));
    }

    private double horizontal;
    private void Tree(double height,bool reveal,double top)
    {
        const int pitch = 26;
        var tree = Model.Tree;
        treePage = Math.Max(1,(int)((height-(LongNames ? 24 : 0))/pitch));
        firstTree = Offset(firstTree,treePage,tree.Length,reveal && treeSelection != null ? Array.FindIndex(tree,f => f.Path == treeSelection) : -1);
        List<UiElement> rows = [];
        for (int i=firstTree;i<Math.Min(tree.Length,firstTree+treePage);i++)
        {
            var item = tree[i];
            double y = (i-firstTree)*pitch;
            double x = Math.Min(154,item.Depth*16)-(LongNames ? horizontal : 0);
            bool active = item.Path == treeSelection;
            string label = LongNames ? item.Name : Fit(item.Name,184-x);
            double width = LongNames ? Math.Max(184-x,metrics.Measure(label,14).Width+8) : 184-x;
            rows.Add(Node("tree/"+item.Path,new(x+21,y,width,pitch),label,"row",() => PickTree(item),
                active ? Selected : null,selected:active,name:item.Path,skip:true,padding:3));
            if (!item.Folder) continue;
            bool open = Model.Expanded(item.Path);
            rows.Add(Node("fold/"+item.Path,new(x,y,21,pitch),"","button",() =>
            {
                Model.Toggle(item.Path);
                if (open) horizontal = 0;
                Layout();
            },name:(open ? "Свернуть " : "Развернуть ")+item.Name,skip:true,padding:3));
        }
        AddList("tree","Файлы проекта",new(0,top,220,height),rows,firstTree,treePage,tree.Length);
        if (LongNames)
        {
            Button("prev",new(0,top+height-22,36,22),"←",() => ShiftTree(-40));
            Button("next",new(184,top+height-22,36,22),"→",() => ShiftTree(40));
        }
    }

    private void ShiftTree(double delta)
    {
        double max = Model.Tree.Skip(firstTree).Take(treePage)
            .Select(f => metrics.Measure(f.Name,14).Width+f.Depth*16-174).DefaultIfEmpty().Max();
        horizontal = Math.Clamp(horizontal+delta,0,Math.Max(0,max));
        Layout();
    }

    private void AddList(string key,string name,UiRect box,List<UiElement> rows,int first,int page,int count)
    {
        parts.Add(Node(key,box,role:"list",name:name,fill:Background,click:() => {},
            scroll:new(first,page,count),children:rows.ToArray()));
        if (count <= page) return;
        double thumb = Math.Max(22,box.Height*page/count);
        var rail = new UiRect(box.X+box.Width-10,box.Y,10,box.Height);
        tracks[key] = (rail,thumb,count-page);
        parts.Add(Node(key+"-rail",rail,fill:Surface));
        parts.Add(Node(key+"-thumb",rail with {Y=box.Y+(box.Height-thumb)*first/(count-page),Height=thumb},fill:Muted));
    }

    public void Dispose()
    {
        Root.Input.Invoked -= Invoke;
        Root.Dispose();
        actions.Clear();
        Icons.Clear();
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal enum CanvasPanel { None, Library, Search }
internal sealed record CanvasEntry(string Id,string Title,string Detail="",bool Enabled=true,uint Color=0);

// A separate retained root keeps a modal search from moving graph focus.
// Its only knowledge of the editor is a query and a stable command key.
internal sealed class CanvasPanels : IFrameReceiver, IDisposable
{
    private sealed class Part : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private readonly UiViewport viewport;
    private readonly CanvasEntry[] groups;
    private readonly Func<string?,string,CanvasEntry[]> query;
    private readonly Action<CanvasPanel,string> choose;
    private readonly List<UiElement> parts=[];
    private readonly Dictionary<string,Action> commands=[];
    private readonly Dictionary<string,CanvasEntry> entries=[];
    private UiEditor searchField=new(singleLine:true);
    private string group;
    private readonly string initialGroup;
    internal bool LuaLibrary=>Panel==CanvasPanel.Library && initialGroup=="lua";
    private readonly Action? preview;
    private int groupStart,page,current,capacity,columns,groupRows;
    private CanvasEntry[] results=[];
    internal CanvasPanel Panel { get; private set; }
    internal UiRoot Root { get; }
    internal UiFrame Frame { get; private set; }
    internal UiRect Bounds { get; private set; }
    internal string Query => searchField.Value;
    internal int Caret => searchField.Caret;
    internal int Columns => columns;
    internal CanvasEntry Entry(string key) => entries[key];

    internal CanvasPanels(UiViewport viewport,IUiTextMetrics metrics,CanvasEntry[] groups,
        Func<string?,string,CanvasEntry[]> query,Action<CanvasPanel,string> choose,
        string initialGroup="narrative",Action? preview=null)
    {
        this.viewport=viewport;
        this.groups=groups;
        this.query=query;
        this.choose=choose;
        this.preview=preview;
        group=this.initialGroup=initialGroup;
        Root=new(this,metrics);
        Root.SetViewport(viewport);
        Root.Input.Invoked+=Invoke;
        Layout();
    }

    void IFrameReceiver.Receive(UiFrame frame) => Frame=frame;
    private void Invoke(long id)
    {
        var key=Frame.Nodes.First(n=>n.Id==id).Key;
        if (commands.TryGetValue(key,out var action)) action();
    }

    internal void Open(CanvasPanel panel)
    {
        Root.Input.CancelPress();
        Panel=panel;
        searchField=new(singleLine:true);
        group=initialGroup;
        groupStart=0;
        Filter();
        int row=Array.FindIndex(groups,g=>g.Id==group);
        if (panel==CanvasPanel.Library && row>=groupRows)
        {
            groupStart=row-groupRows+1;
            Layout();
        }
        if (panel!=CanvasPanel.None) FocusField();
        else Root.Input.ClearFocus();
    }

    private void FocusField() => Root.Input.Focus(Frame.Nodes.First(n=>n.Key=="query").Id);
    internal void Refresh()
    {
        // The WPF inspector can edit the graph while an SDL result is
        // pressed. Never dispatch that release against a different row.
        if (Panel==CanvasPanel.None) return;
        Root.Input.CancelPress();
        Filter();
        FocusField();
    }

    private void Filter()
    {
        results=Panel==CanvasPanel.None ? [] : query(Panel==CanvasPanel.Library ? group : null,searchField.Value);
        current=page=0;
        Layout();
    }

    private void Pick(CanvasEntry item)
    {
        if (!item.Enabled) return;
        var panel=Panel;
        Open(CanvasPanel.None);
        choose(panel,item.Id);
    }

    private void Layout()
    {
        parts.Clear(); commands.Clear(); entries.Clear();
        var size=viewport.LogicalSize;
        void Add(string key,UiRect r,CanvasEntry entry,Action? command=null,bool selected=false)
        {
            entries.Add(key,entry);
            if (command!=null) commands.Add(key,command);
            bool edit=key=="query";
            bool hit=edit || command!=null;
            var semantics=new UiSemantics(edit ? "edit" : hit ? "button" : "text",
                entry.Title,edit ? searchField.Value : entry.Detail,Disabled:!entry.Enabled,Selected:selected,
                Action:hit && !edit ? "invoke" : null);
            parts.Add(UiElement.Create<Part,UiVisual>(key,new(new(Width:r.Width,Height:r.Height),
                new(r.X,r.Y,1),semantics,HitTest:hit,Image:key,Editor:edit ? searchField : null,
                Text:edit ? new("",13,0xff000000) : null)));
        }

        bool library=Panel==CanvasPanel.Library;
        if (Panel==CanvasPanel.None)
        {
            Bounds=new(0,0,size.Width,38);
            Add("library",new(8,5,157,28),new("","+ Добавить блок"),()=>Open(CanvasPanel.Library));
            Add("search",new(173,5,144,28),new("","Поиск блока"),()=>Open(CanvasPanel.Search));
            if (preview!=null) Add("preview",new(325,5,200,28),new("","Предпросмотр шейдера"),preview);
        }
        else
        {
            double width=Math.Min(library ? 1200 : 520,size.Width-32);
            double height=Math.Min(library ? 680 : 520,size.Height-32);
            double x=(size.Width-width)/2,y=16;
            Bounds=new(x,y,width,height);
            Add("heading",new(x+14,y+6,width-130,28),new("",library ? "Библиотека блоков" : "Поиск блока на схеме"));
            Add("close",new(x+width-100,y+6,86,28),new("","Закрыть"),()=>Open(CanvasPanel.None));
            Add("query",new(x+14,y+42,width-28,32),new("","Поиск"));
            double left=x+14,top=y+84,available=width-28,body=height-136;
            if (library)
            {
                double rail=Math.Min(198,Math.Floor(available*.29));
                groupRows=Math.Max(1,(int)(body/30));
                for (int i=0;i<groupRows && i+groupStart<groups.Length;i++)
                {
                    var g=groups[i+groupStart];
                    Add("group/"+g.Id,new(left,top+i*30,rail-8,27),g,()=>{group=g.Id; Filter(); FocusField();},g.Id==group);
                }
                left+=rail;
                available-=rail;
                if (groups.Length>groupRows)
                {
                    Add("up",new(x+14,y+height-42,55,28),new("","Вверх",Enabled:groupStart>0),()=>ScrollGroups(-1));
                    Add("down",new(x+73,y+height-42,55,28),new("","Вниз",Enabled:groupStart+groupRows<groups.Length),()=>ScrollGroups(1));
                }
            }
            columns=library ? Math.Max(1,(int)(available/200)) : 1;
            double cell=available/columns,row=library ? 80 : 34;
            capacity=columns*Math.Max(1,(int)(body/row));
            for (int i=0;i<capacity && i+page*capacity<results.Length;i++)
            {
                int position=i+page*capacity;
                var entry=results[position];
                Add("result/"+entry.Id,new(left+i%columns*cell,top+i/columns*row,cell-6,row-5),
                    entry,()=>Pick(entry),position==current);
            }
            if (results.Length==0) Add("empty",new(left,top,available,30),new("","Блоки не найдены"));
            int pages=Math.Max(1,(results.Length+capacity-1)/capacity);
            double footer=y+height-42;
            Add("prev",new(left,footer,78,28),new("","Назад",Enabled:page>0),()=>Scroll(-1));
            Add("page",new(left+85,footer,76,28),new("",$"{page+1} / {pages}"));
            Add("next",new(left+160,footer,78,28),new("","Далее",Enabled:page+1<pages),()=>Scroll(1));
        }
        Root.SetContent(UiElement.Create<Part,UiVisual>("panels",new(Semantics:new("group",
            "Команды схемы",Modal:Panel!=CanvasPanel.None)),parts.ToArray()));
        Root.TryPresent();
    }

    private void ScrollGroups(int delta)
    {
        groupStart=Math.Clamp(groupStart+delta,0,Math.Max(0,groups.Length-groupRows));
        Layout();
    }

    private void Scroll(int delta)
    {
        page=Math.Clamp(page+delta,0,Math.Max(0,results.Length-1)/capacity);
        current=page*capacity;
        Layout();
    }

    internal bool Press(double x,double y)
    {
        var (px,py)=viewport.Projection.ToLocal(x,y);
        if (!Bounds.Contains(px,py))
        {
            if (Panel==CanvasPanel.None) return false;
            Open(CanvasPanel.None);
            return true;
        }
        Root.Input.Press(x,y);
        return true;
    }

    internal void Wheel(double x,double y,int steps)
    {
        if (Panel==CanvasPanel.None) return;
        if (Frame.Hit(x,y)?.Key.StartsWith("group/",StringComparison.Ordinal)==true) ScrollGroups(-steps);
        else Scroll(-steps);
    }

    internal void Text(string value)
    {
        if (Panel==CanvasPanel.None) return;
        FocusField();
        if (Root.Input.Text(value)) Filter();
    }

    internal void Key(UiKey key,bool shift=false)
    {
        if (Panel==CanvasPanel.None) return;
        if (key==UiKey.Escape) { Open(CanvasPanel.None); return; }
        if (key==UiKey.Enter && Frame.Nodes.Any(n=>n.Key=="query" && n.Id==Root.Input.Focused))
        {
            if (current<results.Length) Pick(results[current]);
            return;
        }
        if (key is UiKey.Down or UiKey.Up && results.Length>0)
        {
            current=Math.Clamp(current+(key==UiKey.Down ? 1 : -1),0,results.Length-1);
            page=current/capacity;
            Layout();
            FocusField();
            return;
        }
        if (key is UiKey.PageUp or UiKey.PageDown) { Scroll(key==UiKey.PageDown ? 1 : -1); return; }
        string before=searchField.Value;
        Root.Input.Key(key,shift);
        if (searchField.Value!=before) Filter();
    }

    public void Dispose()
    {
        Root.Input.Invoked-=Invoke;
        Root.Dispose();
    }
}

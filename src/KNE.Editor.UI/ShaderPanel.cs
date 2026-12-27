// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record ShaderField(string Name,double Minimum,double Maximum,double Value);

// The sidebar owns only presentation values. The host resolves a slot
// to the compiler's stable parameter ID and component index.
internal sealed class ShaderPanel : IFrameReceiver, IDisposable
{
    private sealed class Item : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }
    private readonly Action texture, navigate;
    private readonly Action<int,double> change;
    private readonly List<(string Key,UiRect Box)> controls=[];
    private ShaderField[] fields=[];
    private string status="";
    private bool linked;
    private double scroll,limit;
    private int drag=-1;
    internal UiRoot Root { get; }
    internal UiFrame Frame { get; private set; }
    internal UiViewport View { get; private set; }
    internal IReadOnlyList<ShaderField> Fields=>fields;
    internal UiRect Picture => new(20,20,View.LogicalSize.Width-316,View.LogicalSize.Height-40);

    internal ShaderPanel(UiViewport view,Action texture,Action navigate,Action<int,double> change)
    {
        this.texture=texture;
        this.navigate=navigate;
        this.change=change;
        Root=new(this);
        Root.Input.Invoked+=Invoke;
        Resize(view);
    }

    void IFrameReceiver.Receive(UiFrame frame)=>Frame=frame;
    internal void Resize(UiViewport view)
    {
        Cancel();
        View=view;
        Root.SetViewport(view);
        Layout();
    }

    internal void Set(ShaderField[] values,string message,bool canNavigate)
    {
        Cancel();
        fields=values;
        status=message;
        linked=canNavigate;
        scroll=0;
        Layout();
        Focus(linked ? "status" : "texture");
    }

    private void Layout()
    {
        var size=View.LogicalSize;
        double x=size.Width-280;
        double bottom=152+fields.Length*52;
        limit=Math.Max(0,bottom+116-size.Height+20);
        scroll=Math.Clamp(scroll,0,limit);
        controls.Clear();
        var children=new List<UiElement>();
        void Add(string key,double y,double h,string name,string role="text",string? value=null)
        {
            var box=new UiRect(x,y,260,h);
            bool hit=role!="text";
            if (hit) controls.Add((key,box));
            if (y+h<=scroll || y>=scroll+size.Height) return;
            var semantics=new UiSemantics(role,name,value,Action:role=="button" ? "invoke" : role=="slider" ? "setValue" : null);
            children.Add(UiElement.Create<Item,UiVisual>(key,new(new(Width:260,Height:h),
                new(x,y-scroll,1),semantics,HitTest:hit,Image:key)));
        }
        Add("title",20,30,"Внешние параметры");
        Add("hint",54,44,"Изменения здесь влияют только на предпросмотр.");
        Add("texture",102,34,"Выбрать текстуру…","button");
        for (int i=0;i<fields.Length;i++)
            Add("field/"+i,152+i*52,46,fields[i].Name,"slider",fields[i].Value.ToString("0.###"));
        Add("status",bottom,108,status,linked ? "button" : "text");
        Root.SetContent(UiElement.Create<Item,UiVisual>("parameters",new(Semantics:new("group","Предпросмотр шейдера")),children.ToArray()));
        Root.TryPresent();
    }

    private void Invoke(long id)
    {
        string key=Frame.Nodes.First(n=>n.Id==id).Key;
        if (key=="texture") texture();
        if (key=="status" && linked) navigate();
    }

    private void Focus(string key)
    {
        var box=controls.First(c=>c.Key==key).Box;
        double h=View.LogicalSize.Height;
        if (box.Y<scroll || box.Y+box.Height>scroll+h)
        {
            scroll=box.Y<scroll ? box.Y-12 : box.Y+box.Height-h+12;
            Layout();
        }
        Root.Input.Focus(Frame.Nodes.First(n=>n.Key==key).Id);
    }

    internal void Key(UiKey key,bool shift=false)
    {
        string? active=Frame.Nodes.FirstOrDefault(n=>n.Id==Root.Input.Focused).Key;
        if (key==UiKey.Tab)
        {
            int i=controls.FindIndex(c=>c.Key==active);
            if (i<0) i=shift ? 0 : -1;
            Focus(controls[(i+(shift ? -1 : 1)+controls.Count)%controls.Count].Key);
        }
        else if (active?.StartsWith("field/")==true)
        {
            int i=int.Parse(active[6..]);
            var f=fields[i];
            double step=(f.Maximum-f.Minimum)/100;
            SetValue(i,key switch
            {
                UiKey.Left or UiKey.Down=>f.Value-step, UiKey.Right or UiKey.Up=>f.Value+step,
                UiKey.Home=>f.Minimum,UiKey.End=>f.Maximum,_=>f.Value
            });
        }
        else if (key is UiKey.Enter or UiKey.Space) Root.Input.Key(UiKey.Enter);
    }

    internal void Press(double x,double y)
    {
        if (Frame.Hit(x,y) is not {} n) return;
        if (n.Key.StartsWith("field/"))
        {
            drag=int.Parse(n.Key[6..]);
            Root.Input.Focus(n.Id);
            Move(x);
        }
        else Root.Input.Press(x,y);
    }

    internal void Move(double x)
    {
        if (drag<0) return;
        var field=fields[drag];
        double t=(View.Projection.ToLocal(x,0).Item1-(View.LogicalSize.Width-280+8))/244;
        SetValue(drag,field.Minimum+Math.Clamp(t,0,1)*(field.Maximum-field.Minimum));
    }

    private void SetValue(int i,double value)
    {
        var f=fields[i];
        value=Math.Clamp(value,f.Minimum,f.Maximum);
        if (value==f.Value) return;
        fields[i]=f with {Value=value};
        Layout();
        change(i,value);
    }

    internal void Release(double x,double y)
    {
        if (drag>=0) { Move(x); drag=-1; }
        else Root.Input.Release(x,y);
    }

    internal void Wheel(int steps) { Cancel(); scroll-=steps*52; Layout(); }
    internal void Cancel() { drag=-1; Root.Input.CancelPress(); }
    public void Dispose() { Root.Input.Invoked-=Invoke; Root.Dispose(); }
}

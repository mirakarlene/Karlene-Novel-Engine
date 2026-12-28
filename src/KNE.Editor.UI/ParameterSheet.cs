// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

// Stable values are independent of labels. A change to a dependent field
// affects interactivity only and never destroys text typed on another page.
internal abstract class ParameterSheet(FormColors colors) : FormSheet
{
    internal override FormColors Colors => colors;
    internal Action<string> Command { get; set; } = _=>{};
    internal Action<string> Update { get; set; } = _=>{};
    internal int Page { get; private set; }
    internal string Status { get; set; } = "";
    internal bool Ready { get; set; } = true;
    internal readonly Dictionary<string,FormValue> Fields = [];
    private readonly Dictionary<string,string[]> options = [];

    internal void Text(string key,string name,string text,bool readOnly=false,bool multiline=false) =>
        Fields[key]=new TextValue(key,name,text,readOnly,multiline);
    internal void Check(string key,string name,bool value) => Fields[key]=new FlagValue(key,name,value);
    internal void List(string key,string name,string? value,params (string Value,string Label)[] items)
    {
        options[key]=items.Select(item=>item.Value).ToArray();
        Fields[key]=new ChoiceValue(key,name,items.Select(item=>item.Label).ToArray(),Array.IndexOf(options[key],value));
    }

    internal T Get<T>(string key) where T:FormValue => (T)Fields[key];
    internal string Input(string key) => Get<TextValue>(key).Text;
    internal bool On(string key) => Get<FlagValue>(key).Checked;
    internal string Value(string key) => options[key].ElementAtOrDefault(Get<ChoiceValue>(key).Index) ?? "";
    internal void Select(string key,string value) => Get<ChoiceValue>(key).Index=Array.IndexOf(options[key],value);
    internal override void Changed(string key)
    {
        Status="";
        Update(key);
    }
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key!=UiKey.Escape) return false;
        Command("cancel");
        return true;
    }

    internal override void Invoke(string action)
    {
        if (action is "previous" or "next")
        {
            Page=Math.Clamp(Page+(action=="next"?1:-1),0,3);
            NextFocus=Page==0 ? "next" : Page==3 ? "previous" : action;
            Update("page");
        }
        else Command(action);
    }

    internal override void Draw(FormSurface s,double width,double height)
    {
        double center=width/2;
        double footer=height-88;
        int message=Status=="" ? 0 : (int)Math.Clamp(s.Height(Status,width-32,11)+3,20,36);
        Content(s,width,footer-message-8);
        if (message>0) s.Label("status",new(16,footer-message,width-32,message),Status,11,wrap:true,status:true);
        s.CompactButton("save",new(center-92,footer,94,34),"Сохранить",Ready,
            fill:this is ProjectSheet ? Colors.Accent : Colors.Surface,ink:this is ProjectSheet ? 0xffffffff : Colors.Text);
        s.CompactButton("cancel",new(center+10,footer,80,34),"Отмена");
        s.CompactButton("previous",new(center-65,footer+43,30,26)," ‹",Page>0,"Предыдущая страница",size:16);
        s.Label("page",new(center-19,footer+47,42,23),$"{Page+1} / 4",13,status:true);
        s.CompactButton("next",new(center+35,footer+43,30,26)," ›",Page<3,"Следующая страница",size:16);
    }

    protected abstract void Content(FormSurface s,double width,double bottom);

    protected void Card(FormSurface s,string id,string title,double x,double y,double w,double h,int size=15)
    {
        s.Box("card/"+id,new(x,y,w,h),Colors.Surface,Colors.Border);
        if (title!="") s.Label("heading/"+id,new(x+12,y+6,w-24,size+8),title,size);
    }

    protected void Field(FormSurface s,string key,double x,double y,double w,double height=24) =>
        s.Compact(Fields[key],new(x,y,w,height));
    protected void Row(FormSurface s,string key,double x,double y,double w,double ratio=.43,int h=24)
    {
        double label=Math.Round(w*ratio);
        s.Label("label/"+key,new(x,y+2,label-4,Math.Max(34,h)),Fields[key].Name,12,wrap:true);
        Field(s,key,x+label,y,w-label,h);
    }
    protected void PathRow(FormSurface s,string key,double x,double y,double w,bool tiny=false)
    {
        double browse=tiny?26:70;
        Field(s,key,x,y,w-browse-5);
        s.CompactButton("browse/"+key,new(x+w-browse,y,browse,24),tiny?"…":"Выбрать…",
            Fields[key].Enabled,"Выбрать · "+Fields[key].Name);
    }
}

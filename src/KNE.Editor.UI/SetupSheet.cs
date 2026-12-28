// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record SetupPalette(string Title,uint Background,uint[] Samples);
internal sealed class SetupSheet(FormColors colors,(int Width,int Height)[] presets,SetupPalette[] palettes,
    ChoiceValue api,ChoiceValue fps) : CreationForm("Параметры нового проекта",colors)
{
    internal int Size { get; private set; }
    internal int Palette { get; private set; }
    internal readonly TextValue Width=new("width","Ширина окна","1920");
    internal readonly TextValue Height=new("height","Высота окна","1080");
    internal int Api => api.Index;
    internal int Fps => fps.Index;
    internal override string Default => "create";
    internal override void Invoke(string action)
    {
        Error="";
        if(action.StartsWith("size/")) Size=int.Parse(action[5..]);
        else if(action.StartsWith("palette/")) Palette=int.Parse(action[8..]);
        else Send(action);
    }
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if(focused!=null && (focused.StartsWith("size/") || focused.StartsWith("palette/")) &&
            key is UiKey.Left or UiKey.Right or UiKey.Up or UiKey.Down)
        {
            bool size=focused.StartsWith("size/");
            int columns=size?4:5;
            int current=int.Parse(focused[(focused.IndexOf('/')+1)..]);
            int move=key switch { UiKey.Left=>-1,UiKey.Right=>1,UiKey.Up=>-columns,_=>columns };
            int index=Math.Clamp(current+move,0,size?presets.Length:palettes.Length-1);
            NextFocus=(size?"size/":"palette/")+index;
            Invoke(NextFocus);
            return true;
        }
        return base.Key(focused,key,shift);
    }

    internal override void Draw(FormSurface s,double w,double h)
    {
        // Match the fixed WPF canvas and its down-only uniform Viewbox.
        double scale=Math.Min(1,Math.Min((w-48)/992,(h-48)/640));
        s.Group("setup",new((w-992*scale)/2,(h-640*scale)/2,992,640),()=>Content(s),scale:scale);
    }

    private void Content(FormSurface s)
    {
        s.Label("title",new(0,0,992,38),Title,23);
        for(int i=0;i<=presets.Length;i++)
        {
            bool custom=i==presets.Length;
            var (width,height)=custom?(1920,1080):presets[i];
            string text=custom?"Свой вариант":$"{width}×{height}";
            double x=248*(i%4),y=48+154*(i/4);
            s.Button("size/"+i,new(x+5,y+5,238,144),"",selected:Size==i,name:text);
            s.Box("screen/"+i,new(x+124-width*.0175,y+56-height*.0175,width*.035,height*.035),0xff604b9b,0xffa790f1);
            if(custom) Center(s,"question",new(x,y+48,248,20),"?",10,0xffffffff);
            Center(s,"sizeText/"+i,new(x,y+100,248,30),text,15);
        }
        Width.Enabled=Height.Enabled=Size==presets.Length;
        s.Label("custom",new(0,364,118,26),"Свой размер:");
        s.Field(Width,new(118,358,84,32));
        s.Label("times",new(211,364,18,26),"×");
        s.Field(Height,new(230,358,84,32));
        s.Label("limits",new(328,364,400,26),"От 640×480 до 3840×2160",14,Colors.Muted);
        void Choice(ChoiceValue value,int x)
        {
            s.Label(value.Key+"/label",new(x,398,484,22),value.Name);
            s.Field(value,new(x,422,484,32));
            s.Label(value.Key+"/help",new(x,457,484,20),"Если не знаете, оставьте по умолчанию",11,Colors.Muted);
        }
        Choice(api,0);
        Choice(fps,508);
        s.Label("paletteLabel",new(4,478,940,22),"Цветовая палитра");
        for(int i=0;i<palettes.Length;i++)
        {
            var p=palettes[i];
            double x=i*198.4+5;
            s.Button("palette/"+i,new(x,504,188,78),"",selected:i==Palette,name:p.Title);
            s.Box("background/"+i,new(x+10,514,168,28),p.Background);
            for(int j=0;j<3;j++) s.Box($"color/{i}/{j}",new(x+20+51*j,521,45,14),p.Samples[j]);
            Center(s,"theme/"+i,new(x,548,188,24),p.Title,12);
        }
        if(Error!="") s.Label("error",new(0,586,992,22),s.Fit(Error,990,13),13,status:true);
        s.Button("cancel",new(0,608,100,32),"Отмена");
        s.Button("back",new(718,608,96,32),"Назад");
        s.Button("create",new(824,608,168,32),"Создать проект");
    }
}

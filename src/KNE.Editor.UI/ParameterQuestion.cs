// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed class ParameterQuestion(string title,string message,bool warning,FormColors colors,Action<bool> answer) : FormSheet
{
    internal override FormColors Colors => colors;
    internal override string Title => title;
    internal override void Invoke(string action) => answer(action=="yes");
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key!=UiKey.Escape) return false;
        answer(false);
        return true;
    }

    private int offset,maximum;
    internal override void Scroll(string key,int first) => offset=Math.Clamp(first,0,maximum);
    internal override bool Wheel(double x,double y,int steps) { Scroll("message",offset-steps*35); return true; }
    internal override void Draw(FormSurface s,double width,double height)
    {
        int page=(int)height-86;
        double x=warning ? 46 : 18, w=width-x-18;
        if (warning) s.Label("warning",new(18,18,24,32),"!",20,Colors.Accent);
        int total=Math.Max(page,(int)s.Height(message,w,14)+6);
        maximum=total-page;
        s.Group("message",new(x,18,w,page),()=>
            s.Label("text",new(0,-offset,w,total),message,wrap:true),new(offset,page,total),title);
        s.Button("yes",new(width-178,height-52,76,34),"Да");
        s.Button("no",new(width-94,height-52,76,34),"Нет");
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

// The workspace clock is the only timer. A redraw or opening another
// window must never start a second interval or count break time as work.
internal sealed class BreakSheet(FormColors colors,Action minimize,Action finish)
    : CommandForm("Пора сделать перерыв",colors)
{
    internal string Countdown { get; set; }="";
    internal override void Invoke(string action)
    {
        if(action=="minimize") minimize();
        else if(action=="finish") finish();
    }

    // Only the explicit button can end a strict break early.
    internal override bool Key(string? focused,UiKey key,bool shift) => key==UiKey.Escape;

    internal override void Draw(FormSurface s,double width,double height)
    {
        double top=(height-154)/2;
        Center(s,"title",new(0,top,width,40),Title,28);
        double x=(width-s.Measure(Countdown,22))/2;
        s.Label("countdown",new(x,top+56,width-x,34),Countdown,22,status:true);
        s.Button("minimize",new(width/2-168,top+114,162,40),"Свернуть окно");
        s.Button("finish",new(width/2+6,top+114,162,40),"Снять досрочно");
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed class PluginLanguageSheet(FormColors colors,Action<string> choose,bool visual=false) : FormSheet
{
    internal override FormColors Colors => colors;
    internal override string Title => "Создать плагин";
    internal override void Invoke(string action) => choose(action);
    internal override bool Key(string? focused,UiKey key,bool shift)
    {
        if (key != UiKey.Escape) return false;
        choose("cancel");
        return true;
    }

    internal override void Draw(FormSurface s,double width,double height)
    {
        double w = visual ? (width-60)/3 : (width-52)/2;
        s.Button(".cs",new(22,22,w,height-44),"C#");
        s.Button(".lua",new(w+30,22,w,height-44),"Lua");
        if (visual) s.Button(".vlua",new(2*w+38,22,w,height-44),"Visual Lua");
    }
}

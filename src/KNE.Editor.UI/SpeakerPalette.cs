// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


using System.Globalization;
using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed class SpeakerPalette
{
    internal readonly UiEditor[] Channels=[new(),new(),new(),new()];
    internal readonly Action<string> Apply;
    internal double Hue, Saturation, Brightness;
    internal uint Color;
    internal bool Rgb, ChoosingFormat;
    internal string? Error;
    internal string Result=>Rgb?$"rgb({Red}, {Green}, {Blue})":$"#{Color&0xffffff:X6}";
    private int Red=>(int)(Color>>16)&255;
    private int Green=>(int)(Color>>8)&255;
    private int Blue=>(int)Color&255;

    internal SpeakerPalette(string? value,bool? format,Action<string> apply)
    {
        Apply=apply;
        Rgb=format??value?.StartsWith("rgb",StringComparison.OrdinalIgnoreCase)==true;
        Channels[0]=new(InlineText.TryParseRgbColor(value??"",out var hex)?hex:"#FFFFFF",singleLine:true);
        Edit(0);
    }

    internal void Edit(int source)
    {
        if (source==0)
        {
            string text=Channels[0].Value;
            if (text.Length!=7 || text[0]!='#' || !uint.TryParse(text.AsSpan(1),NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture,out var color))
            { Error="Укажите цвет в формате #RRGGBB."; return; }
            Color=0xff000000|color;
        }
        else
        {
            uint color=0xff;
            for (int i=1;i<=3;i++)
            {
                if (!byte.TryParse(Channels[i].Value,NumberStyles.None,CultureInfo.InvariantCulture,out var c))
                { Error="Каналы RGB должны быть от 0 до 255."; return; }
                color=color<<8|c;
            }
            Color=color;
        }
        double maximum=Math.Max(Red,Math.Max(Green,Blue)),delta=maximum-Math.Min(Red,Math.Min(Green,Blue));
        Brightness=maximum/255;
        Saturation=maximum>0?delta/maximum:0;
        // Grey has no hue. Keep the last slider position so increasing
        // saturation returns to the color the user actually chose.
        if (delta>0)
            Hue=(360+60*(maximum==Red?(Green-Blue)/delta:maximum==Green?2+(Blue-Red)/delta:4+(Red-Green)/delta))%360;
        Sync(source);
    }

    internal void Set(double hue,double saturation,double brightness)
    {
        Hue=Math.Clamp(hue,0,360);
        Saturation=Math.Clamp(saturation,0,1);
        Brightness=Math.Clamp(brightness,0,1);
        uint Channel(int n)
        {
            double k=(n+Hue/60)%6;
            return (uint)Math.Round(255*Brightness*(1-Saturation*Math.Clamp(Math.Min(k,4-k),0,1)));
        }
        Color=0xff000000|Channel(5)<<16|Channel(3)<<8|Channel(1);
        Sync(-1);
    }

    private void Sync(int source)
    {
        Error=null;
        if (source!=0) Channels[0]=new($"#{Color&0xffffff:X6}",singleLine:true);
        // Keep the text editor under the caret, including incomplete edits.
        if (source<=0)
        {
            Channels[1]=new(Red.ToString(CultureInfo.InvariantCulture),singleLine:true);
            Channels[2]=new(Green.ToString(CultureInfo.InvariantCulture),singleLine:true);
            Channels[3]=new(Blue.ToString(CultureInfo.InvariantCulture),singleLine:true);
        }
    }
}

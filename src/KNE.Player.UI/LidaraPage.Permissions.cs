// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using KNE.Graphics.Abstractions;
using KNE.Rendering;

namespace KNE.Player.UI;

public sealed partial class LidaraPage
{
    // Use the surface's actual font metrics. Long paths must be readable
    // before granting access, even if they contain no spaces or surrogate pairs.
    public PageItem[][] ExtensionPrompts(string title,string text,string allow,SceneTheme theme)
    {
        var starts=StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToArray();
        var pages=new List<string>();
        for (int first=0;first<starts.Length-1;)
        {
            int low=first,high=Math.Min(first+2048,starts.Length-1);
            while (low<high)
            {
                int mid=(low+high+1)/2;
                var body=text[starts[first]..starts[mid]];
                var lines=metrics.Measure(new(0,0,714,0),new Text(body,theme.Font,language,16,400,theme.Foreground,[])).Lines;
                if (lines.Sum(l=>l.Height)<=290 && lines.All(l=>l.Advance<=718)) low=mid;
                else high=mid-1;
            }
            if (low==first) throw new InvalidDataException("Текст разрешения не помещается на странице.");
            pages.Add(text[starts[first]..starts[low]]);
            first=low;
        }
        return pages.Select((body,i)=>new PageItem[]
        {
            new("box","panel","","",260,140,760,440,16){PromptPanel=true,FixedPrompt=true},
            new("title","text","",pages.Count>1?$"{title} · {i+1}/{pages.Count}":title,281,161,718,36,21),
            new("question","text","",body,281,209,718,294,16),
            new("yes","button","yes",i==pages.Count-1?allow:"Далее",711,523,140,36,16),
            new("no","button","no","Отклонить",859,523,140,36,16)
        }).ToArray();
    }
}

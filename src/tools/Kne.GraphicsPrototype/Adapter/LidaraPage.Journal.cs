// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Rendering;
using Lidara.UI.Core;

namespace Kne.GraphicsPrototype.Adapter;

public sealed partial class LidaraPage
{
    // Match HistoryEntries in the player. Keep one row per journal entry:
    // neither explicit line breaks nor rollback labels create new records.
    private void AddJournal(PageItem item, SceneTheme theme, List<UiElement> children, bool opening)
    {
        var entries = item.Journal!;
        double column = Math.Max(0,item.Width-12)/5;
        double size = item.FontSize;
        double Height(string value,double width) => metrics.Measure(new(0,0,Math.Max(width,1),0),
            new Text(value,theme.Font,language,size,400,theme.Foreground,[])).Lines.Sum(l => l.Height);
        static string Caption(KNE.DialogueHistoryEntry entry) => entry.Text +
            (entry.Choice ? "\nВыбранный ответ" : "") + (entry.RolledBack ? "\nОтменено откатом" : "");
        double Row(int index)
        {
            var entry = entries[index];
            return 16 + Math.Max(Height(entry.Speaker,column-12),Height(Caption(entry),4*column));
        }

        // Measure the tail first, then just the visible rows. Opening history
        // follows the most recent line, scrolling and resizing preserve position.
        int last = entries.Count;
        double occupied = 0;
        while (last > 0)
        {
            double height = Row(last-1);
            if (occupied > 0 && occupied+height > item.Height) break;
            occupied += height;
            last--;
        }
        first = opening ? last : Math.Min(first,last);
        var visible = new List<UiElement>();
        if (entries.Count == 0)
            visible.Add(Node(item.Id+"/empty",new(new(Width:item.Width, Height:2*size),
                new(0,Math.Max(0,item.Height/2-size)),Text:new(item.Text,size,theme.Foreground))));
        double top = 0;
        for (int i=first;i<entries.Count && top<item.Height;i++)
        {
            var entry = entries[i];
            string key = item.Id+"/"+entry.Id;
            double height = Row(i);
            visible.Add(Node(key,new(new(Width:item.Width,Height:height),new(0,top),
                    new("text",entry.Speaker+" "+Caption(entry))),
                Node(key+"/speaker",new(new(Width:Math.Max(0,column-12),Height:height-16),new(6,8),
                    Text:new(entry.Speaker,size,theme.Name,Wrap:true))),
                Node(key+"/line",new(new(Width:4*column,Height:height-16),new(6+column,8),
                    Text:new(Caption(entry),size,theme.Foreground,Wrap:true)))));
            top += height;
        }
        UiVisual view = new(new(Width:item.Width,Height:item.Height),new(item.X,item.Y),
            new("list","История",Action:"scroll",Scroll:new(first,Math.Max(1,entries.Count-last),entries.Count)),HitTest:true);
        children.Add(UiElement.Create<ScrollArea,(UiVisual,Action<int>)>(item.Id,
            (view,n => first=n),visible.ToArray()));
    }
}

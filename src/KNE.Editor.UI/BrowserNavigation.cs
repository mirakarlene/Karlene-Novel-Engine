// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed partial class BrowserPanel
{
    internal UiRect Map { get; private set; }
    internal double Zoom { get; private set; } = 1;
    internal double PanX { get; private set; }
    internal double PanY { get; private set; }
    private double sceneWidth,sceneHeight;
    private string? scene;
    private bool panning,zooming;
    private double pointerX,pointerY;

    internal void Present(BrowserScenes scenes)
    {
        if (Scenes == null)
        {
            Zoom = 1;
            PanX = PanY = 0;
            scene = null;
        }
        Code=null; Debug=null;
        Extension = null;
        ShowingAnalysis = false;
        Testing=null;
        Scenes = scenes;
        sceneWidth = scenes.Nodes.Select(n => n.X+340).DefaultIfEmpty(1).Max();
        sceneHeight = scenes.Nodes.Select(n => n.Y+120).DefaultIfEmpty(1).Max();
        if (!scenes.Nodes.Any(n => n.Id == scene)) scene = null;
        menu = null;
        Layout();
        Focus("map");
    }

    private void Navigation(UiRect r)
    {
        var index = Scenes!;
        Button("tab",new(228,r.Y-46,158,36),"Навигатор сцен",() => Focus("map"),true);
        Button("close",new(386,r.Y-46,36,36),"×",CloseTab,name:"Закрыть навигатор сцен");
        string title = "Только просмотр · двойной клик открывает сцену · серый: не используется · красный: ошибка";
        if (index.Dynamic > 0) title += "\nВычисляемых переходов без статической цели: "+index.Dynamic;
        if (index.Nodes.Length == 0) title += "\nВ проекте пока нет сценариев .krl или .knegraph.";
        double end = r.X+r.Width;
        double height = Math.Max(36,metrics.Shape(title,14,r.Width-270)?.Metrics.Height ?? 60);
        parts.Add(Node("legend",new(r.X+12,r.Y+8,r.Width-270,height),title,wrap:true));
        Button("refresh",new(end-110,r.Y+8,98,36),"Обновить",() => send(Model.Request(BrowserVerb.Refresh,"")));
        var slider = new UiRect(end-242,r.Y+8,120,36);
        parts.Add(Node("zoom",slider,role:"button",name:$"Масштаб схемы · {Zoom:P0}",click:() => {}));
        parts.Add(Node("track",new(slider.X,slider.Y+17,120,2),fill:Muted));
        parts.Add(Node("knob",new(slider.X+108*(Zoom-.4)/1.1,slider.Y+8,12,20),fill:Accent));

        Map = new(r.X,r.Y+height+20,r.Width,r.Height-height-20);
        ClampPan();
        var cards = new List<UiElement>();
        foreach (var n in index.Nodes)
        {
            var box = CardBox(n);
            if (box.Intersect(new(0,0,Map.Width,Map.Height)).IsEmpty) continue;
            bool error = n.Errors.Length > 0;
            string detail = n.Name+" · "+n.File+":"+n.Line;
            if (error) detail += " · "+string.Join(" · ",n.Errors);
            else if (!n.Reachable) detail += " · не используется";
            cards.Add(Node("scene/"+n.Id,new(box.X,box.Y,320,100),role:"row",name:detail,selected:n.Id == scene,
                fill:error ? 0xff852e2e : !n.Reachable ? 0xff696969 : Surface,
                stroke:n.Id == scene ? Foreground : error ? 0xffff2020 : n.Reachable ? Accent : 0xff888888,
                skip:true,scale:Zoom,click:() =>
                {
                    scene = n.Id;
                    Status = detail;
                    if (twice) send(Model.Request(BrowserVerb.Navigate,n.Id));
                    Layout();
                },children:[
                    Node("title",new(12,12,296,22),Fit(n.Name,296)),
                    Node("source",new(12,41,296,46),n.File,wrap:true)]));
        }
        parts.Add(Node("map",Map,role:"list",name:"Связи сценариев",click:() => {},children:cards.ToArray()));
    }

    private UiRect CardBox(SceneCard n) => new(20+PanX+n.X*Zoom,20+PanY+n.Y*Zoom,320*Zoom,100*Zoom);

    private void CloseTab()
    {
        Scenes = null;
        panning = zooming = false;
        Status = "";
        Layout(true);
        Focus("navigator");
    }

    private void ClampPan()
    {
        // Match the WPF viewport. A small graph can slide, but at least
        // one edge must remain reachable even at the minimum zoom.
        static double Limit(double pan,double extent,double size) => extent+40 > size ?
            Math.Clamp(pan,size-extent-40,0) : Math.Clamp(pan,-Math.Max(0,extent-44),Math.Max(0,size-44));
        PanX = Limit(PanX,sceneWidth*Zoom,Map.Width);
        PanY = Limit(PanY,sceneHeight*Zoom,Map.Height);
    }

    private void Scale(double value,double x,double y)
    {
        var next = Math.Clamp(Math.Round(value,1),.4,1.5);
        // Keep the logical point under the cursor fixed before clamping.
        PanX += (x-Map.X-20-PanX)*(1-next/Zoom);
        PanY += (y-Map.Y-20-PanY)*(1-next/Zoom);
        Zoom = next;
        Layout();
    }

    private void ZoomAt(double x)
    {
        double left = Map.X+Map.Width-242;
        Scale(.4+1.1*(x-left)/120,Map.X+Map.Width/2,Map.Y+Map.Height/2);
    }

    private void SceneKey(UiKey key)
    {
        var nodes = Scenes!.Nodes;
        if (nodes.Length == 0) return;
        int index = Array.FindIndex(nodes,n => n.Id == scene);
        if (key == UiKey.Enter && index >= 0) { send(Model.Request(BrowserVerb.Navigate,nodes[index].Id)); return; }
        index = key switch
        {
            UiKey.Left or UiKey.Up => Math.Max(0,index-1),
            UiKey.Right or UiKey.Down => Math.Min(nodes.Length-1,index+1),
            UiKey.Home => 0, UiKey.End => nodes.Length-1, _ => -1
        };
        if (index < 0) return;
        var card = nodes[index];
        scene = card.Id;
        var b = CardBox(card);
        PanX += Math.Clamp(b.X,0,Map.Width-b.Width)-b.X;
        PanY += Math.Clamp(b.Y,0,Map.Height-b.Height)-b.Y;
        Layout();
    }
}

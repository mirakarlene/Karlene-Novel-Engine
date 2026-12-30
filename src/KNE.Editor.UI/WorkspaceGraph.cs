// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Lidara.UI.Core;

namespace KNE.Editor.UI;

internal sealed record GraphStyle(bool Grid=false,bool Colored=false,double Width=158,string Corner="bottom_right",
    string Glow="Off",bool Smooth=true,bool Gradient=false,string Vision="normal",bool LuaMotion=false);

internal interface IGraphTab
{
    FlowCanvas Canvas { get; }
    CanvasGestures Gestures { get; }
    InspectorPanel Inspector { get; }
    UiEditor Function { get; }
    bool Script { get; }
    bool CanUndo { get; }
    bool CanRedo { get; }
    CanvasPanels? Overlay { get; }
    void ShowLibrary(bool search);
    void Delete();
    void Rename();
    bool OpenNested(string id);
    void Zoom(double change,double x,double y);
    void History(bool redo);
}

internal sealed partial class BrowserPanel
{
    internal string? TriggerPrompt { get; set; }
    internal UiRect TriggerBox { get; private set; }

    private void TriggerOverlay(double w,double h)
    {
        double height=Math.Max(30,metrics.Shape(TriggerPrompt!,20,390)?.Metrics.Height??60);
        TriggerBox=new((w-430)/2,(h-height-120)/2,430,height+120);
        parts.Add(Node("trigger-overlay",new(0,0,w,h),role:"dialog",name:TriggerPrompt,
            fill:0xb0101827,modal:true,children:[
                Node("trigger-card",TriggerBox,fill:Surface,children:[
                    Node("trigger-prompt",new(20,20,390,height+4),TriggerPrompt!,wrap:true,size:20),
                    Node("cancel-trigger",new(20,height+64,390,36),"Отмена","button",
                        ()=>Command?.Invoke("graph.cancelCapture",null),Background,Muted,padding:7)
                ])
            ]));
    }

    internal GraphStyle Style { get; set; }=new();
    internal IUiTextMetrics Metrics => metrics;
    internal IGraphTab? Graph => Sheet==null ? Code?.Graph : null;
    internal UiRect CanvasArea { get; private set; }

    private void GraphBody(IGraphTab graph,UiRect area)
    {
        double x=area.X,y=area.Y,w=area.Width-(LocalInspector==null ? 0 : 218);
        if (graph.Script)
        {
            parts.Add(Node("function-label",new(x,y+5,73,25),"Функция"));
            parts.Add(Node("function",new(x+73,y,130,30),role:"edit",fill:Background,
                stroke:Muted,name:"Функция",padding:4,field:graph.Function));
            x+=211;
        }
        parts.Add(Node("add-block",new(x,y,148,30),"+ Добавить блок","button",()=>graph.ShowLibrary(false),
            Surface,Muted,padding:5));
        x+=160;
        if (x+218>area.X+w) { x=area.X; y+=34; }
        parts.Add(Node("zoom-label",new(x,y+5,72,25),"Масштаб"));
        void Zoom(double change)=>graph.Zoom(change,CanvasArea.Width/2,CanvasArea.Height/2);
        Button("zoom-out",new(x+72,y,26,30),"−",()=>Zoom(-.1),name:"Уменьшить на один шаг");
        Button("zoom-in",new(x+181,y,26,30),"+",()=>Zoom(.1),name:"Увеличить на один шаг");
        double progress=(graph.Canvas.View.Camera.Scale-.4)/1.1;
        parts.Add(Node("graph-zoom",new(x+102,y,75,30),role:"slider",click:()=>Zoom(.1),name:"Масштаб",children:[
            Node("track",new(0,14,75,2),fill:Muted),
            Node("thumb",new(Math.Clamp(progress,0,1)*65,6,10,18),fill:Accent)]));
        y+=36;
        CanvasArea=new(area.X,y,w,area.Y+area.Height-y);
        var scale=View.Projection.Scale;
        var viewport=new UiViewport((int)Math.Round(w*scale),(int)Math.Round(CanvasArea.Height*scale),96*scale);
        if (graph.Canvas.View.Viewport!=viewport)
        {
            graph.Overlay?.Open(CanvasPanel.None);
            graph.Canvas.Update(new(viewport,graph.Canvas.View.Camera.Scale>0 ? graph.Canvas.View.Camera : new(0,0,1)));
        }
        var size=viewport.LogicalSize;
        double mw=Style.Width,mh=Math.Round(mw*96/158);
        graph.Gestures.UpdateMap(new(Style.Corner.EndsWith("left")?8:size.Width-mw-8,
            Style.Corner.StartsWith("top")?8:size.Height-mh-8,mw,mh));
        parts.Add(Node("canvas",CanvasArea,role:"group",name:"Блок-схема",fill:Background));
        if (LocalInspector is not {} inspector) return;
        double inset=AllowDetach ? 36 : 0;
        if (AllowDetach)
            Button("detach-inspector",new(area.X+w+8,area.Y,210,30),"Отобразить в новом окне",
                ()=>Command?.Invoke("graph.detach",Code?.Id));
        parts.Add(inspector.Embed(View,new(area.X+w+8,area.Y+inset,210,area.Height-inset)));
    }
}

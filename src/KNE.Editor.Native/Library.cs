// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editing;
using KNE.Editor.UI;
using Lidara.UI.Core;

namespace KNE;

internal sealed partial class GraphSession
{
    private static readonly CanvasEntry[] Groups=[
        new("terminals","Начало и конец",Color:0xff64748B),
        new("narrative","Нарратив",Color:0xffC65C16),
        new("logic","Логика",Color:0xff2563A6),
        new("visual","Визуал",Color:0xff8246B3),
        new("audio","Звук",Color:0xff228052),
        new("flows","Потоки",Color:0xffC44A88),
        new("calculations","Вычисления",Color:0xff83CFF0),
        new("async","Асинхронность",Color:0xffBA3846),
        new("triggers","Триггеры",Color:0xff8B5A35),
        new("configurations","Конфигурации",Color:0xff137C83),
        new("meta_system","Мета и система",Color:0xffE3B52D),
        new("shaders","Шейдеры",Color:0xffAF5CFF),
        new("plugins","Плагины",Color:0xff6B7280),
    ];
    internal IReadOnlyDictionary<string,string> ExtensionBlocks { get; set; }=new Dictionary<string,string>();
    private UiViewport librarySize;
    public CanvasPanels? Overlay { get; private set; }

    public void ShowLibrary(bool search)
    {
        if (librarySize!=Canvas.View.Viewport)
        {
            Overlay?.Dispose();
            librarySize=Canvas.View.Viewport;
            var groups=graph.IsVisualLua ? new CanvasEntry[]{new("lua","Visual Lua")} :
                graph.IsShader ? Groups.Where(g=>g.Id=="shaders").ToArray() : Groups;
            if (panel.Style.Vision!="normal")
                groups=groups.Select(g=>g with {Color=BlockAccessibility.Presentation(g.Id,panel.Style.Vision).Color.Argb}).ToArray();
            Overlay=new(librarySize,panel.Metrics,groups,Query,Pick,Script?"narrative":groups[0].Id);
        }
        panel.Root.Input.ClearFocus();
        Overlay!.Open(search?CanvasPanel.Search:CanvasPanel.Library);
        panel.Layout();
    }

    private CanvasEntry[] Query(string? group,string query)
    {
        bool Match(string title)=>title.Contains(query,StringComparison.OrdinalIgnoreCase);
        if (group==null)
            return graph.Nodes.Where(n=>Match(Title(n)) || Match(n.Lua?.Code??n.Text)).Select(n=>
                new CanvasEntry(n.Id,Title(n),n.Lua?.Code??n.Text,Color:Color(n))).ToArray();
        if (graph.IsVisualLua)
            return LuaCommands.Blocks.Values.Select(spec=>new CanvasEntry(spec.Id,
                LuaCaptions.Titles.GetValueOrDefault(spec.Id,spec.Id),spec.Code)).Where(e=>Match(e.Title)).ToArray();
        return Enum.GetValues<ScriptNodeKind>().Where(kind=>
            kind is not (ScriptNodeKind.Plugin or ScriptNodeKind.Condition or ScriptNodeKind.LuaBlock) &&
            (graph.IsShader ? ShaderCommands.IsShader(kind) : CommandCatalog.Category(kind)==group) &&
            ShaderCommands.CanPlace(kind,graph.IsShader)).Select(kind=>
            {
                var node=new GraphNode {Kind=kind};
                var reason=GraphEdits.Portable.UnavailableReason(graph,kind,Capacity,true);
                return new CanvasEntry(kind.ToString(),Title(node),reason??"",reason==null,Color(node));
            }).Concat(group=="plugins" ? ExtensionBlocks.Select(p=>new CanvasEntry("v2/"+p.Key,p.Value,p.Key,
                graph.Nodes.Count<Capacity,0xff6B7280)) : []).Where(e=>Match(e.Title)).ToArray();
    }

    internal void RevealNode(string id) => Pick(CanvasPanel.Search,id);

    private void Pick(CanvasPanel action,string id)
    {
        var world=Canvas.View.World;
        if (action==CanvasPanel.Library)
        {
            var node=graph.IsVisualLua ? VisualLuaCatalog.Create(id) :
                id.StartsWith("v2/") ? new GraphNode
                {
                    Kind=ScriptNodeKind.Plugin, Category="plugins",
                    Plugin=new(){BlockId=id[3..],Title=ExtensionBlocks[id[3..]]},
                    Options=[new(){Text="Далее"}]
                } : Create(Enum.Parse<ScriptNodeKind>(id));
            Change(()=>GraphEdits.Portable.Insert(graph,node,new(world.X+world.Width/2,world.Y+world.Height/2),
                Capacity,()=>{}));
            if (!graph.Nodes.Contains(node)) return;
            Select([node.Id]);
            if (node.Kind==ScriptNodeKind.Script) panel.Command?.Invoke("graph.script",node.Id);
        }
        else if (graph.Nodes.Find(n=>n.Id==id) is {} target)
        {
            Select([id]);
            double scale=Canvas.View.Camera.Scale;
            Camera(new((world.Width/2-target.X-target.Width/2)*scale,(world.Height/2-target.Y-68)*scale,scale));
        }
    }

    public void Delete()
    {
        if (Canvas.Selection.Count!=0)
            Change(()=>GraphEdits.Portable.Delete(graph,Canvas.Selection,()=>{}),true);
    }

    private static GraphNode Create(ScriptNodeKind kind)
    {
        var data=new CommandDefaults(kind);
        return new()
        {
            Kind=kind,Category=CommandCatalog.Category(kind)??"",Logic=data.Logic,Shader=data.Shader,
            Calculation=data.Calculation,Trigger=data.Trigger,Character=data.Character,TextEffect=data.TextEffect,
            Input=data.Input,ChoiceSettings=data.ChoiceSettings,ChoicePlacement=data.ChoicePlacement,Ui=data.Ui,
            SpeakerId=data.SpeakerId,Text=data.Text,Path=data.Path,Variable=data.Variable,Value=data.Value,
            ValueKind=data.ValueKind,Duration=data.Duration,Amount=data.Amount,Channel=data.Channel,
            Target=data.Target,EndAction=data.EndAction,UiTarget=data.UiTarget,
            Options=data.Options.Select(o=>new GraphOption {Text=o.Text,Weight=o.Weight}).ToList()
        };
    }
}

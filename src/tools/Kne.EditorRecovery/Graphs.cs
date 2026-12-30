// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Editor.UI;
using Lidara.UI.Core;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    private sealed class Clipboard : IUiClipboard
    {
        private string? text;
        public string? Read()=>text;
        public bool Write(string value) { text=value; return true; }
    }

    private static void GraphRoutes(BrowserPanel panel,string root,string source)
    {
        var large=GraphDocument.Parse(source);
        Check(large.Nodes.Count==203,"D");
        // Preserve the actual D prefix, add a disconnected tail for the
        // spatial index. Never write the synthetic graph over the fixture.
        for(int i=large.Nodes.Count;i<1000;i++)
            large.Nodes.Add(new(){Id="extra"+i,Kind=ScriptNodeKind.Dialogue,X=i*320,Y=450,Text="Текст"});
        foreach(string text in new[]{source,large.Serialize()})
        {
            using var graph=new GraphSession(panel,"main.knegraph",text,new(),root);
            var view=graph.Canvas;
            var input=graph.Gestures;
            view.Update(new(new(950,540,96),new(0,0,1)));
            string initial=graph.Source;
            int count=view.Index.Blocks.Length;
            input.Press(4,4);
            input.Move(630,260);
            Check(input.Marquee!=null,"Marquee");
            input.Release(630,260);
            Check(view.Selection.Contains("start") && view.Selection.Contains("answer"),"Group");
            input.Press(365,70);
            input.Move(445,120);
            input.LostCapture();
            input.Release(445,120);
            Check(!input.Captured && initial!=graph.Source && graph.CanUndo,"Lost capture");
            graph.History(false);
            Check(initial==graph.Source && !graph.CanUndo,"One commit on capture loss");
            input.Press(365,70);
            input.Move(445,120);
            input.Cancel();
            Check(initial==graph.Source && !graph.CanUndo,"Cancelled drag");
            graph.Select(["line1","line2"]);
            graph.Move(50,20);
            Check(graph.Source!=initial,"Group move");
            graph.History(false);
            Check(graph.Source==initial,"Undo move");
            var clipboard=new Clipboard();
            graph.Transfer("edit.copy",clipboard);
            if (count==1000)
            {
                graph.Configure(new(){ExtendedSceneBlockLimit=true});
                try { graph.Transfer("edit.paste",clipboard); throw new Exception("Exceeded 1000"); }
                catch (InvalidOperationException error) when(error.Message.Contains("1000")) { }
                Check(graph.Source==initial && !graph.CanUndo,"Overflow changed graph");
                graph.Select(["extra998","extra999"]);
                graph.Delete();
            }
            graph.Transfer("edit.paste",clipboard);
            Check(view.Index.Blocks.Length==Math.Min(count+2,1000),"Paste");
            graph.History(false);
            if (count==1000) graph.History(false);
            Check(graph.Source==initial,"Undo paste");
            graph.Connect(new("line1",0),new("line200",null));
            Check(GraphDocument.Parse(graph.Source).Nodes.Single(n=>n.Id=="line1").Next=="line200","Wire");
            graph.Camera(new(-220,-2000,1));
            Check(view.VisibleLinks.Any(i=>view.Link(i).Y<2000 && view.Link(i).Bottom>2540),"Crossing wire");
            graph.History(false);
            graph.Zoom(.2,400,320);
            Check(view.View.Camera.Scale>1,"Zoom");
            input.Press(20,320,true);
            input.Release(120,390,true);
            var camera=view.View.Camera;
            input.UpdateMap(new(710,370,200,130));
            input.Press(879,426);
            input.Release(879,426);
            Check(camera!=view.View.Camera && graph.Source==initial,"Minimap");
            graph.RevealNode("line101");
            Check(view.Selected=="line101","Search line101");
            Console.WriteLine($"R06 {count} nodes, zoom, minimap, marquee, move, wire, clipboard and undo");
        }

        foreach(bool timed in new[]{false,true})
        {
            var doc=GraphDocument.Parse(source);
            var choice=doc.Nodes.Single(n=>n.Id=="answer");
            if(timed) choice.Kind=ScriptNodeKind.TimedChoice;
            choice.Options.Add(new(){Text="Начало",Target="line200"});
            using var graph=new GraphSession(panel,"answers.knegraph",doc.Serialize(),new(),root);
            graph.Canvas.Update(new(new(950,540,96),new(0,0,1)));
            graph.Select(["answer"]);
            var inspector=graph.Inspector;
            var separate=new BrowserPanel(new(),panel.Metrics,_=>{}) { InspectorWindow=true, FloatingGraph=graph };
            using (separate)
            {
                separate.Resize(new(320,320,96));
                graph.HostInspector(separate);
                inspector=graph.Inspector;
                separate.Layout();
                GraphNode Current()=>GraphDocument.Parse(graph.Source).Nodes.Single(n=>n.Id=="answer");
                string Key(int index)=>inspector.Fields.Single(f=>f.Kind==InspectorKind.Answer && f.Index==index).Key;
                Check(Current().Options[0].Text==Current().Options[2].Text,"Duplicate labels");
                string third=Key(2);
                void Set(string key,string text)
                {
                    inspector.Focus(key);
                    inspector.Key(UiKey.SelectAll);
                    inspector.Text(text);
                }
                void Invoke(string key)=>inspector.Invoke(inspector.Frame.Nodes.Single(n=>n.Key==key).Id);
                if (timed)
                {
                    Set("timerSeconds","17");
                    Check(Current().ChoiceSettings?.Seconds==17,"Timer");
                }
                Invoke("settings/"+third);
                Invoke("lock");
                Set("variable","locked");
                Check(Current().Options[2].Lock?.Variable=="locked","Answer lock");
                inspector.Focus(third);
                long stale=inspector.Root.Input.Focused;
                inspector.Key(UiKey.Up,alt:true);
                inspector.Key(UiKey.Up,alt:true);
                Check(Current().Options[0].Target=="line200" && Current().Options[0].Lock?.Variable=="locked" &&
                    inspector.Focused==third,"Reorder");
                inspector.Key(UiKey.SelectAll);
                inspector.Text("К морю");
                Check(Current().Options[0].Text=="К морю","Edit answer");
                string second=Key(1);
                inspector.Focus(second);
                inspector.Key(UiKey.SelectAll);
                inspector.Text(" ");
                inspector.Key(UiKey.Backspace);
                Check(Current().Options[1].Text=="","Empty answer");
                var before=graph.Source;
                graph.Disconnect(new("answer",0));
                Check(Current().Options.Count==2 && Current().Options.Select(o=>o.Target).SequenceEqual(["line1","line101"]),"Detach");
                Check(!inspector.Root.Input.SetValue(stale,"stale"),"Deleted row provider");
                graph.History(false);
                Check(graph.Source==before && !inspector.Root.Input.SetValue(stale,"stale"),"Stale after undo");
                graph.History(true);
                Check(Current().Options.Count==2,"Redo");
                graph.History(false);
                graph.Select(["line1"]);
                Check(!inspector.Root.Input.SetValue(stale,"stale") && graph.Source==before,"Stale after select");
                graph.HostInspector(panel);
            }
            Console.WriteLine($"R09/R10 timed={timed}, duplicate labels, keys, empty answer, ports and stale provider");
        }
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Text.Json;
using KNE.Editor.UI;

namespace KNE;

internal sealed partial class Workspace
{
    private readonly List<DebugBreakpoint> points=[];
    private string[] nodeIds=[];
    private DebugPage? debugPage;
    private RemoteDebugConnection? endpoint;
    private PreviewLocation? location;

    private void BindDebugger(Document doc)
    {
        if (!ScriptPaths.IsVisualPath(doc.Path) && doc.Path.EndsWith(".krl",StringComparison.OrdinalIgnoreCase))
        {
            var relative=doc.Path.Replace('\\','/');
            doc.View.IsBreakpoint=line=>points.Contains(new(relative,line));
            doc.View.ToggleBreakpoint=line=>Queue(()=>
            {
                var point=new DebugBreakpoint(relative,line);
                ChangePointsAsync(point,points.Contains(point)).GetAwaiter().GetResult();
                Panel.Layout();
            });
        }
    }

    private void Attach(ProjectInfo project,ProcessStartInfo start)
    {
        CloseDebug();
        var files=project.Files.Where(f=>ScenePerformanceDocument.IsScenePath(f.FilePath))
            .Select(f=>Path.GetRelativePath(project.Path,f.FilePath).Replace('\\','/')).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var page=debugPage=new DebugPage("debug:"+Guid.NewGuid().ToString("N"),Colors,files,cmd=>Queue(()=>
        {
            if (debugPage!=null) DebugActionAsync(debugPage,cmd).GetAwaiter().GetResult();
            Panel.Layout();
        }));
        DebugActionAsync(page,"debug-file").GetAwaiter().GetResult();
        UpdatePoints();
        var connection=endpoint=new RemoteDebugConnection();
        start.Environment[RemoteDebugConnection.EnvironmentName]=connection.PipeName;
        connection.SetBreakpointsAsync(points.ToArray()).GetAwaiter().GetResult();
        // Ignore a final disconnect or delayed snapshot of a previous worker.
        connection.Changed+=snapshot=>post(()=>
        {
            if (endpoint!=connection) return;
            if (snapshot.Location is {} place) location=place;
            page.Status=snapshot.Status+(snapshot.Location is {} p ? $" · {p.File}:{p.Line} {p.NodeId}" : "");
            if (snapshot.Variables.ValueKind==JsonValueKind.Object)
                page.Update(JsonSerializer.Serialize(snapshot.Variables,new JsonSerializerOptions
                {WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
            foreach (var tab in session.Tabs)
                tab.Document!.View.Stopped=snapshot.Paused && location?.File==tab.Document.Path?location.Line:null;
            Panel.Layout();
        });
        session.Select(null);
        Mount();
        Panel.PresentDebug(page);
    }

    private void UpdatePoints()
    {
        if (debugPage is not {} page) return;
        page.Points=points.Select(p=>p.File+" · "+(p.NodeId ?? p.Line.ToString())).ToArray();
        page.Selected=-1;
    }

    private async Task ChangePointsAsync(DebugBreakpoint point,bool remove)
    {
        point.Validate();
        var next=remove ? points.Where(p=>p!=point).ToArray() : points.Append(point).Distinct().ToArray();
        if (next.Length>1000) throw new InvalidDataException("Не более 1000 точек останова.");
        if (endpoint!=null) await endpoint.SetBreakpointsAsync(next);
        points.Clear();
        points.AddRange(next);
        UpdatePoints();
    }

    private async Task DebugActionAsync(DebugPage page,string command)
    {
        try
        {
            string file=page.Files.Text;
            switch(command)
            {
                case "debug-file":
                    page.Nodes=null;
                    nodeIds=[];
                    if (ScriptDocument.IsVisualPath(file))
                    {
                        var graph=VisualScript.Parse(File.ReadAllText(PathSafety.ResolveRelative(Root,file)));
                        nodeIds=graph.Nodes.Select(n=>n.Id).ToArray();
                        page.Nodes=new("debug-node","Блок",graph.Nodes.Select(n=>n.Kind+" · "+n.Id).ToArray(),0);
                    }
                    break;
                case "debug-add":
                    if (file=="") throw new InvalidDataException("Выберите сцену.");
                    if (ScriptDocument.IsVisualPath(file))
                    {
                        if (page.Nodes is not {} nodes || (uint)nodes.Index>=nodeIds.Length)
                            throw new InvalidDataException("Выберите блок.");
                        await ChangePointsAsync(new(file,NodeId:nodeIds[nodes.Index]),false);
                    }
                    else
                    {
                        if (!int.TryParse(page.Line.Text,out int line) || line<1 ||
                            !File.ReadLines(PathSafety.ResolveRelative(Root,file)).Skip(line-1).Any())
                            throw new InvalidDataException("Укажите существующую строку .krl.");
                        await ChangePointsAsync(new(file,line),false);
                    }
                    break;
                case "debug-remove" when (uint)page.Selected<points.Count:
                    await ChangePointsAsync(points[page.Selected],true);
                    break;
                case "debug-source" when location!=null:
                    Jump(location.File,location.Line,location.NodeId,null);
                    break;
                case "debug-pause" or "debug-continue" or "debug-step":
                    await endpoint!.SendAsync(command[6..]);
                    break;
            }
        }
        catch(Exception e) { page.Status=e.Message; }
    }

    private void CloseDebug()
    {
        if (Panel.Debug!=null) Panel.ShowFiles();
        var previous=endpoint;
        endpoint=null;
        location=null;
        debugPage=null;
        foreach (var tab in session.Tabs) tab.Document!.View.Stopped=null;
        previous?.DisposeAsync().AsTask().GetAwaiter().GetResult();
    }
}

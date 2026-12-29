// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Text.Json;
using System.Windows;
using KNE.Editor.UI;

namespace KNE.Tests.Phase9;

internal sealed partial class WorkspaceHost
{
    // Old replay fixtures opt in separately so they can still measure WPF.
    private bool CodeEnabled => useCode ?? interactive;
    private bool CurrentCode => CodeEnabled && workspace.Session.ActiveDocument is {IsVisual:false};
    private readonly Dictionary<ScriptDocument,CodeView> views=[];
    private readonly List<DebugBreakpoint> points=[];
    private ProjectInfo? debugProject;
    private CancellationToken lifetime;
    private RemoteDebugConnection? endpoint;
    internal RemoteDebugConnection? DebugEndpoint => endpoint;
    private DebugPage? debugPage;
    private string[] nodeIds=[];
    private PreviewLocation? location;
    private bool stopped,showDebug;
    private bool ValidDebug => !disposed && debugProject!=null && !lifetime.IsCancellationRequested &&
        workspace.Session.IsCurrentProject(debugProject);

    private void SyncCode(BrowserPanel panel)
    {
        foreach (var old in views.Keys.Where(d=>!documents.ContainsValue(d)).ToArray())
            views.Remove(old);
        // Publishing a test build can refresh the file list after creating
        // the pipe. Select the new debug tab once, after that refresh.
        if (showDebug && debugPage is {} page && ValidDebug)
        {
            showDebug=false;
            LeaveCode();
            panel.PresentDebug(page);
            return;
        }
        if (!CurrentCode || workspace.Session.Project is not {} project)
        {
            if (panel.Code!=null || panel.Debug!=null && panel.Debug!=debugPage) panel.ShowFiles();
            return;
        }
        var editor=workspace.BrowserEditor;
        var document=workspace.Session.ActiveDocument!;
        if (editor.Document!=document) return;
        var id=documents.Single(p=>p.Value==document).Key;
        string file=Path.GetRelativePath(project.Path,document.FilePath).Replace('\\','/');
        bool lua=ScriptDocument.IsLuaPath(file);
        if (editor.Draft==null)
        {
            editor.NativeText=true;
            editor.SetDraft(new(document.Code));
        }
        if (!views.TryGetValue(document,out var view) || view.Buffer!=editor.Draft)
        {
            views[document]=view=new(editor.Draft!);
            view.Buffer.Changed+=()=>refreshRequested=true;
            if (!lua)
            {
                view.IsBreakpoint=line=>points.Contains(new(file,line));
                view.ToggleBreakpoint=line=>Dispatch("toggle",line.ToString());
            }
        }
        view.Light=(CreationColors.Background & 0xff)>128;
        view.Stopped=stopped && location?.File==file ? location.Line : null;
        if (editor.RequestedLine is {} line)
        {
            view.Go(line,message:view.Stopped==line ? null : workspace.OperationStatus.Text);
            editor.RequestedLine=null;
        }
        panel.PresentCode(new(id,editor.DocumentTitle.Text,view,lua,
            editor.ExternalEditorButton.Visibility==Visibility.Visible));
    }

    private void LeaveCode()
    {
        if (CurrentCode) workspace.ShellFilesView();
        returnRequested=false;
    }

    private async Task<bool> CodeActionAsync(string action,string? path)
    {
        var panel=Host.Panel;
        if (action=="toggle" && panel.Code is {Lua:false} tab && workspace.Session.Project is {} project &&
            workspace.Session.ActiveDocument is {} doc && documents.GetValueOrDefault(tab.Id)==doc)
        {
            debugProject=project;
            lifetime=workspace.Session.ProjectCancellation;
            var point=new DebugBreakpoint(Path.GetRelativePath(project.Path,doc.FilePath).Replace('\\','/'),int.Parse(path!));
            try { await ChangePointsAsync(point,points.Contains(point)); }
            catch(Exception e) { tab.View.Status=e.Message; }
            return true;
        }
        if (action.StartsWith("code.") || action=="file.close" && panel.Code!=null)
        {
            if (panel.Code is not {} code || path!=null && path!=code.Id ||
                documents.GetValueOrDefault(code.Id) is not {} target || target!=workspace.Session.ActiveDocument) return true;
            try
            {
                if (action is "code.close" or "file.close") await workspace.ShellDocumentAsync(target,true);
                else
                {
                    var editor=workspace.BrowserEditor;
                    code.View.Status="";
                    await editor.CodeCommandAsync(action[5..]);
                    if (action=="code.save" && editor.Document==target) code.View.Status=editor.EditorStatus.Text;
                }
            }
            catch(Exception e) { code.View.Status=e.Message; }
            return true;
        }
        if (debugPage is {} page && (action is "document" or "dismiss" && page.Id==path ||
            action=="file.close" && panel.Debug!=null || action=="debugging" && panel.Debug==page))
        {
            if (action=="document") { LeaveCode(); panel.PresentDebug(page); }
            else if (action=="debugging") await DebugActionAsync(page,path!);
            else await ResetDebugAsync();
            return true;
        }
        if (action is "navigation.files" or "navigation.scenes" or "debug.analyze" or "extensions" or "extension"
            || action=="document" && path!=null && !documents.ContainsKey(path)) LeaveCode();
        return false;
    }

    private async Task<RemoteDebugConnection> OpenDebugAsync(ProjectInfo project)
    {
        if (endpoint!=null) await CloseDebugAsync(endpoint);
        if (!workspace.Session.IsCurrentProject(project)) throw new OperationCanceledException();
        debugProject=project;
        lifetime=workspace.Session.ProjectCancellation;
        string[] files=project.Files.Where(f=>ScenePerformanceDocument.IsScenePath(f.FilePath))
            .Select(f=>Path.GetRelativePath(project.Path,f.FilePath).Replace('\\','/')).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        var page=new DebugPage("debug/"+(++serial),CreationColors,files,cmd=>Dispatch("debugging",cmd));
        debugPage=page;
        await DebugActionAsync(page,"debug-file");
        UpdatePoints();
        var connection=endpoint=new RemoteDebugConnection();
        await connection.SetBreakpointsAsync(points.ToArray());
        // Pipe callbacks can outlive a closed tab and arrive on a worker thread.
        connection.Changed+=snapshot=>
        {
            if (workspace.Dispatcher.HasShutdownStarted) return;
            workspace.Dispatcher.BeginInvoke(()=>
            {
                if (!ValidDebug || endpoint!=connection) return;
                stopped=snapshot.Paused;
                if (snapshot.Location is {} place) location=place;
                page.Status=snapshot.Status+(snapshot.Location is {} p ? $" · {p.File}:{p.Line} {p.NodeId}" : "");
                if (snapshot.Variables.ValueKind==JsonValueKind.Object)
                    page.Update(JsonSerializer.Serialize(snapshot.Variables,new JsonSerializerOptions
                    {WriteIndented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping}));
                refreshRequested=true;
            });
        };
        showDebug=true;
        return connection;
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
        if (!ValidDebug) return;
        points.Clear();
        points.AddRange(next);
        UpdatePoints();
    }

    private async Task DebugActionAsync(DebugPage page,string command)
    {
        if (!ValidDebug) return;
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
                        var graph=VisualScript.Parse(File.ReadAllText(PathSafety.ResolveRelative(debugProject!.Path,file)));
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
                            !File.ReadLines(PathSafety.ResolveRelative(debugProject!.Path,file)).Skip(line-1).Any())
                            throw new InvalidDataException("Укажите существующую строку .krl.");
                        await ChangePointsAsync(new(file,line),false);
                    }
                    break;
                case "debug-remove" when (uint)page.Selected<points.Count:
                    await ChangePointsAsync(points[page.Selected],true);
                    break;
                case "debug-source" when location!=null:
                    await workspace.ShellLocationAsync(debugProject!,location);
                    break;
                case "debug-pause" or "debug-continue" or "debug-step":
                    await endpoint!.SendAsync(command[6..]);
                    break;
            }
        }
        catch(Exception e) { page.Status=e.Message; }
    }

    private async Task CloseDebugAsync(RemoteDebugConnection connection)
    {
        if (endpoint!=connection) return;
        endpoint=null;
        debugPage=null;
        showDebug=false;
        location=null;
        stopped=false;
        await connection.DisposeAsync();
    }

    private async Task ResetDebugAsync()
    {
        points.Clear();
        debugProject=null;
        if (endpoint!=null) await CloseDebugAsync(endpoint);
    }
}
#endif

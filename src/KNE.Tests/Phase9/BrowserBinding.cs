// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using KNE.Editor.UI;
using Lidara.UI.Core;

namespace KNE.Tests.Phase9;

internal sealed class BrowserBinding : Editor.Sdl.IEditorBinding
{
    private readonly MainWindow workspace;
    private readonly CancellationTokenSource lifetime = new();
    private Dictionary<string,ProjectBrowserEntry> entries = [];
    private Dictionary<string,SceneNavigationNode> scenes = [];
    private long load;
    private bool running;
    internal BrowserModel Model { get; } = new();
    public BrowserPanel Panel { get; }
    internal Task Pending { get; private set; } = Task.CompletedTask;
    internal Func<BrowserDialogResult?>? Prompt { get; set; }
    internal bool Alive => !lifetime.IsCancellationRequested && ReferenceEquals(workspace.Session.Project,Model.Project);
    public bool Ready => Alive && !running;

    internal BrowserBinding(MainWindow workspace,IUiTextMetrics metrics)
    {
        this.workspace = workspace;
        Model.Table = workspace.BrowserTable;
        Panel = new(Model,metrics,Dispatch) { LongNames = workspace.BrowserLongNames };
    }

    internal async Task BindAsync(string? folder=null,string? selection=null)
    {
        var project = workspace.Session.Project!;
        long version = ++load;
        var files = project.Files.ToArray();
        var dirs = project.Directories.ToArray();
        var token = lifetime.Token;
        // Project collections belong to the dispatcher. Only copy paths and
        // immutable file descriptors across the background sorting boundary.
        var (snapshot,lookup) = await Task.Run(() =>
        {
            var result = new List<BrowserItem>();
            var map = new Dictionary<string,ProjectBrowserEntry>(StringComparer.OrdinalIgnoreCase);
            void Walk(IEnumerable<ProjectTreeNode> nodes,string parent,int depth)
            {
                foreach (var node in nodes)
                {
                    token.ThrowIfCancellationRequested();
                    var entry = new ProjectBrowserEntry(node.Name,node.RelativePath,node.File);
                    result.Add(new(entry.RelativePath,entry.Name,parent,entry.Kind,entry.IsDirectory,depth));
                    map.Add(entry.RelativePath,entry);
                    if (entry.IsDirectory) Walk(node.Children,node.RelativePath,depth+1);
                }
            }
            Walk(ProjectTree.Build(project.Path,files,directories:dirs),"",0);
            return (result.ToArray(),map);
        },token);
        if (version != load || token.IsCancellationRequested || workspace.Session.Project != project) return;
        entries = lookup;
        scenes.Clear();
        Model.Bind(project,project.Path,snapshot);
        if (folder != null) Model.Navigate(folder,selection);
        Panel.Rebind();
    }

    internal void Dispatch(BrowserRequest request)
    {
        if (Ready && Model.Current(request)) Pending = RunAsync(request);
    }

    private async Task RunAsync(BrowserRequest request)
    {
        running = true;
        try
        {
            var project = (ProjectInfo)request.Project;
            if (request.Verb == BrowserVerb.Refresh)
            {
                var sources = workspace.BrowserSources();
                var documents = workspace.Session.Tabs.Select(t => t.Document).OfType<ScriptDocument>().ToArray();
                var index = await SceneNavigationIndex.BuildAsync(project,sources,lifetime.Token);
                if (!Alive || !Model.Current(request)) return;
                var current = workspace.BrowserSources();
                if (!documents.SequenceEqual(workspace.Session.Tabs.Select(t => t.Document).OfType<ScriptDocument>()) ||
                    sources.Count != current.Count || sources.Any(p => current.GetValueOrDefault(p.Key) != p.Value))
                {
                    Panel.Status = "Сценарии изменились. Обновите навигатор сцен.";
                    return;
                }
                var positions = SceneNavigatorView.Layout(index);
                scenes = index.Nodes.ToDictionary(n => n.Id);
                Panel.Status = "";
                Panel.Present(new(index.Nodes.Select(n => new SceneCard(n.Id,n.Function,n.File,n.Line,
                    n.Reachable,n.Errors.ToArray(),positions[n.Id].X,positions[n.Id].Y)).ToArray(),
                    index.Links.Select(l => new SceneEdge(l.Source,l.Target,l.Kind)).ToArray(),index.DynamicReferences));
                return;
            }
            if (request.Verb == BrowserVerb.Navigate)
            {
                if (Panel.Scenes != null && scenes.TryGetValue(request.Path,out var node))
                    await workspace.BrowserSceneAsync(project,node);
                return;
            }

            // Resolve the command against the current snapshot, never against a label.
            if (!entries.TryGetValue(request.Path,out var entry)) return;
            string action = request.Verb switch
            {
                BrowserVerb.Open => entry.OpenAction, BrowserVerb.Rename => "Переименовать",
                BrowserVerb.Duplicate => "Дублировать", BrowserVerb.Move => "Переместить",
                BrowserVerb.Delete => "Удалить", _ => throw new ArgumentOutOfRangeException()
            };
            var folder = Model.Folder;
            var target = await workspace.BrowserFileAsync(project,entry,action,Prompt);
            if (lifetime.IsCancellationRequested) return;
            if (workspace.Session.Project is {} next && next != project &&
                StringComparer.OrdinalIgnoreCase.Equals(next.Path,project.Path))
            {
                // A successful operation reloads the project. Carry only the
                // confirmed destination across the object identity boundary.
                string? relative = target == null ? null : Path.GetRelativePath(next.Path,target);
                await BindAsync(relative == null ? folder : Path.GetDirectoryName(relative) ?? "",relative);
            }
            if (Alive) Panel.Status = workspace.OperationStatus.Text;
        }
        catch (OperationCanceledException) when (!Alive) { }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            if (Alive) Panel.Status = ex.Message;
        }
        finally
        {
            running = false;
            if (Alive) Panel.Layout();
        }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        lifetime.Dispose();
        Panel.Dispose();
    }
}
#endif

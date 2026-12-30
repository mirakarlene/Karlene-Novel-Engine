// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Editor.UI;
using KNE.Graphics.Sdl;

namespace KNE;

internal sealed partial class Workspace
{
    private CancellationTokenSource? operation;
    private ProjectAnalysisResult? report;
    private string Root=>session.Project!.Root;
    private ProjectInfo Current()=>ProjectLoader.LoadProjectAsync(Root,session.ProjectCancellation).GetAwaiter().GetResult();
    private Dictionary<string,string> Sources()=>session.Tabs.ToDictionary(t=>PathSafety.ResolveRelative(Root,t.Document!.Path),
        t=>t.Document!.Source,StringComparer.OrdinalIgnoreCase);

    // All snapshots are taken on the SDL thread. Only the data operation runs
    // on a worker. While it owns the project the sole interactive action is cancel.
    private T Run<T>(string message,Func<CancellationToken,Task<T>> work)
    {
        using var lifetime=CancellationTokenSource.CreateLinkedTokenSource(session.Project==null?CancellationToken.None:session.ProjectCancellation);
        operation=lifetime;
        Panel.Progress(true,message,true);
        try
        {
            var pendingTask=Task.Run(()=>work(lifetime.Token),lifetime.Token);
            long last=-1;
            while (!pendingTask.IsCompleted)
            {
                PumpBlockedWorkspace();
                if (lifetime.IsCancellationRequested) Panel.Progress(true,"Отмена…",false);
                if (window.Repaint || last!=Panel.Frame.Revision)
                {
                    window.Draw();
                    last=Panel.Frame.Revision;
                }
                Thread.Sleep(8);
            }
            return pendingTask.GetAwaiter().GetResult();
        }
        finally
        {
            operation=null;
            Panel.Progress(false,"",false);
            testing?.EnableInput(window.Enabled?.Invoke()!=false);
        }
    }

    private IEnumerable<Editor.UI.WorkspaceTab> ToolTabs()
    {
        foreach (var extension in pluginTabs.Values) yield return new(extension.Id,extension.Title);
        if (testing!=null) yield return new(testing.Id,"Тестирование");
        if (debugPage!=null) yield return new(debugPage.Id,"Remote Debug");
        if (Panel.Analysis is {} page) yield return new(page.Id,"Анализ проекта");
    }

    private void ResetTools()
    {
        points.Clear();
        CloseDebug();
        report=null;
        if (Panel.Analysis!=null) Panel.PresentAnalysis(null);
    }

    private bool HandleTool(string verb,string? id)
    {
        if (id!=null && pluginTabs.TryGetValue(id,out var extension))
        {
            if (verb=="dismiss")
            {
                pluginTabs.Remove(id);
                if (Panel.Extension==extension) Panel.ShowFiles();
                Mount();
            }
            else if (verb=="document")
            {
                if (id==ExtensionIndex) ExtensionCommand(null);
                else ShowExtension(extension);
            }
            return true;
        }
        if (testing!=null && id==testing.Id)
        {
            if (verb=="dismiss") { CloseTesting(); Mount(); }
            else if (verb=="document") { session.Select(null); Panel.PresentTesting(id); }
            return true;
        }
        if (debugPage!=null && id==debugPage.Id)
        {
            if (verb=="dismiss")
            {
                CloseDebug();
                Mount();
            }
            else if (verb=="document")
            {
                session.Select(null);
                Panel.PresentDebug(debugPage);
            }
            return true;
        }
        if (Panel.Analysis is not {} page) return false;
        if (verb=="finding" && id!=null)
        {
            var prefix="finding/"+page.Id+"/";
            if (id.StartsWith(prefix,StringComparison.Ordinal) && int.TryParse(id.AsSpan(prefix.Length),out int i) &&
                report?.Findings.ElementAtOrDefault(i) is {} issue)
                Jump(issue.File,issue.Line??1,issue.BlockId,issue.Message);
            return true;
        }
        if (id!=page.Id) return false;
        if (verb=="dismiss")
        {
            report=null;
            Panel.PresentAnalysis(null);
            Mount();
        }
        else if (verb=="document")
        {
            session.Select(null);
            Panel.PresentAnalysis(page);
        }
        return true;
    }

    private void Jump(string path,int line,string? node,string? message)
    {
        var file=PathSafety.ResolveRelative(Root,path);
        if (!File.Exists(file)) throw new FileNotFoundException("Файл не найден: "+path);
        Open(Path.GetRelativePath(Root,file).Replace('\\','/'));
        var doc=session.ActiveDocument!;
        if (doc.Graph!=null && node!=null) doc.Graph.RevealNode(node);
        else if (doc.Graph==null) doc.View.Go(Math.Max(1,line),message:message);
        Panel.Layout();
    }

    private ProjectAnalysisResult CheckProject()
    {
        SaveAll();
        var root=Root;
        return Run("Анализ проекта…",async token=>
        {
            var data=await ProjectAnalyzer.AnalyzeAsync(root,token);
            await ProjectAnalyzer.SaveReportAsync(root,data,token);
            return data;
        });
    }

    private void Analyze()
    {
        var result=CheckProject();
        report=result;
        session.Select(null);
        var summary = $"Ошибок: {result.ErrorCount}     Предупреждений: {result.WarningCount}     Сообщений: {result.InformationCount}";
        // Use a fresh identity on refresh so queued UIA requests cannot navigate
        // to an unrelated diagnostic which now occupies the same row.
        Panel.PresentAnalysis(new("analysis:"+Guid.NewGuid().ToString("N"),summary,result.Findings.Select(issue =>
        {
            string level = issue.Severity switch
            {
                ProjectDiagnosticSeverity.Error => "Ошибка",
                ProjectDiagnosticSeverity.Warning => "Предупреждение",
                _ => "Сообщение"
            };
            string position = issue.File + (issue.Line is {} line ? $":{line}" : "") +
                (issue.BlockId is {} id ? " · блок "+id : "");
            return new FindingRow(level,issue.Code,position,issue.Message);
        }).ToArray()));
        Mount();
    }

    private void MakeMain(Document doc)
    {
        RequireClosed(["project.json"]);
        SaveDocuments([doc]);
        var entries=SceneDefinition.Read(Current()).Where(s=>s.Function=="main").ToArray();
        if (entries.Length!=1 || !entries[0].Path.Equals(doc.Path.Replace('\\','/'),StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Игра всегда начинается с единственной main(). Назовите функцию выбранного сценария main, а прежнюю main переименуйте, затем повторите действие.");
        var path=PathSafety.ResolveRelative(Root,"project.json");
        var before=File.ReadAllBytes(path);
        var config=System.Text.Json.Nodes.JsonNode.Parse(before)!.AsObject();
        config["entry_points"]??=new System.Text.Json.Nodes.JsonObject();
        config["entry_points"]!["main_scene"]=entries[0].Path;
        var after=System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(config,ProjectConfiguration.JsonOptions);
        ProjectSettingsTransaction.CommitAsync(new Dictionary<string,byte[]>{{path,after}},
            new Dictionary<string,byte[]?>{{path,before}}).GetAwaiter().GetResult();
        AfterSave();
        doc.View.Status="Главная сцена: "+entries[0].Path;
        Panel.Layout();
    }

    private void Navigate()
    {
        var project=Current();
        var sources=Sources();
        var index=Run("Навигатор сцен…",token=>SceneNavigationIndex.BuildAsync(project,sources,token));
        var positions=Layout(index);
        session.Select(null);
        Panel.Present(new(index.Nodes.Select(n=>new SceneCard(n.Id,n.Function,n.File,n.Line,
            n.Reachable,n.Errors.ToArray(),positions[n.Id].X,positions[n.Id].Y)).ToArray(),
            index.Links.Select(l=>new SceneEdge(l.Source,l.Target,l.Kind)).ToArray(),index.DynamicReferences));
    }

    private static Dictionary<string, (int X,int Y)> Layout(SceneNavigationIndex index)
    {
        var ranks = new Dictionary<string, int>(StringComparer.Ordinal);
        var outgoing = index.Links.GroupBy(link => link.Source).ToDictionary(group => group.Key, group => group.Select(link => link.Target).ToArray());
        var pending = new Queue<string>();
        foreach (var entry in index.Nodes.Where(node => node.Function == "main")) { ranks[entry.Id] = 0; pending.Enqueue(entry.Id); }
        while (pending.TryDequeue(out string? id))
            foreach (string target in outgoing.GetValueOrDefault(id) ?? [])
                if (ranks.TryAdd(target, ranks[id] + 1)) pending.Enqueue(target);
        int unused = ranks.Count == 0 ? 0 : ranks.Values.Max() + 1;
        var rows = new Dictionary<int, int>(); var positions = new Dictionary<string, (int X,int Y)>(StringComparer.Ordinal);
        foreach (var node in index.Nodes.OrderBy(node => node.File, StringComparer.OrdinalIgnoreCase).ThenBy(node => node.Line))
        {
            int rank = ranks.GetValueOrDefault(node.Id, unused), row = rows.GetValueOrDefault(rank);
            positions[node.Id] = (rank * 400, row * 140); rows[rank] = row + 1;
        }
        return positions;
    }
}

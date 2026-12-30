// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Editor.Sdl;
using KNE.Editor.UI;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using Lidara.UI.Core;

namespace Kne.EditorRecovery;

internal static partial class Recovery
{
    private static void Check(bool success,string step)
    {
        if (!success) throw new InvalidOperationException(step);
    }

    private static void Routes(OutputMode api,string root,string fixtures,bool export,bool loseDevice)
    {
        // Use the same documents, presentation and graphics device as the
        // installed editor. No user preferences or clipboard are involved.
        var plan=new Losses(api);
        using var display=new SceneDisplay {Probe=plan};
        var queue=new System.Collections.Concurrent.ConcurrentQueue<Action>();
        using var host=new EditorSurface<Workspace,Artwork>(display,api,m=>new(m,queue.Enqueue),queue.Enqueue,new(1100,700,96));
        var app=host.Binding;
        var panel=host.Panel;
        string folder=Path.Combine(root,"project");
        string source=Path.Combine(fixtures,"C");
        foreach (var file in Directory.EnumerateFiles(source,"*",SearchOption.AllDirectories))
        {
            string target=Path.Combine(folder,Path.GetRelativePath(source,file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file,target);
        }
        const string chapter=@"game\scenes\chapter.knegraph",main=@"game\scenes\main.krl";
        File.Copy(Path.Combine(fixtures,"B",chapter),Path.Combine(folder,chapter));
        var settings=new UserSettings();
        settings.Editor.PlayerApi=api.ToString().ToLowerInvariant();
        app.Start(host,display,folder,settings,"");
        void Drain()
        {
            while (queue.TryDequeue(out var callback)) callback();
            host.Pump();
            host.Draw();
        }
        void Command(string verb,string? path=null)
        {
            panel.Command!(verb,path);
            Drain();
        }
        Drain();
        var project=Project.Read(folder);
        SaveConflicts(project,panel);
        var large=File.ReadAllText(Path.Combine(fixtures,"D","game","scenes","main.knegraph"));
        GraphRoutes(panel,folder,large);
        if (export) ShaderRevisions(app,panel,folder,Command);
        Layout(folder);
        Browser(panel,project);
        const string relative="game/scenes/main.krl";
        string scriptPath=Path.Combine(folder,relative);
        string script=File.ReadAllText(scriptPath);
        File.WriteAllText(scriptPath,script.Replace("game/bg.png","game/missing.png"));
        Command("debug.analyze");
        var report=panel.Analysis!;
        bool Missing(FindingRow row)=>row.Level=="Ошибка" && row.Location.Contains("main.krl") && row.Message.Contains("missing.png");
        int row=Array.FindIndex(report.Rows,Missing);
        Check(row>=0,string.Join(", ",report.Rows.Select(x=>x.Location+" "+x.Message)));
        string address=$"finding/{report.Id}/{row}";
        Command("finding",address);
        Check(panel.Code?.View.Row==2 && panel.Code.View.Buffer.Text.Contains("missing.png"),"Finding line");
        panel.Code!.View.Buffer.Replace(script,true);
        Command("debug.analyze");
        Check(panel.Analysis!.Id!=report.Id && !panel.Analysis.Rows.Any(Missing) && File.ReadAllText(scriptPath)==script,"Updated report");
        Command("finding",address);
        Check(panel.Code==null,"Stale finding");
        Command("dismiss",panel.Analysis!.Id);
        if (export)
        {
            Command("document",relative);
            DebugRoute(app,panel,folder,relative,api,Command,Drain);
            ImportAndBreak(app,panel,root,folder);
        }
        Command("dismiss",relative);
        Console.WriteLine("R13/R15 analysis, jump, save, refresh and stale result");
        Command("document",chapter);
        var graph=(GraphSession)panel.Graph!;
        graph.Select(["line"]);
        graph.Inspector.Focus("body");
        panel.Root.Input.Key(UiKey.SelectAll);
        panel.Root.Input.Text("После сбоя");
        Drain();
        string changed=graph.Source;
        Check(GraphDocument.Parse(changed).Nodes.Single(node=>node.Id=="line").Text=="После сбоя","Graph edit");
        Command("document",main);
        var code=panel.Code!.View.Buffer;
        string original=code.Text;
        Check(panel.InCode,"Code focus");
        panel.Root.Input.Compose("かな");
        Check(code.Text==original,"Provisional input");
        panel.Root.Input.Compose(null);
        panel.Root.Input.Text("仮名");
        Check(code.Text.Contains("仮名"),"Composition commit");
        code.History(false);
        Check(code.Text==original,"Undo composition");
        File.Copy(Path.Combine(folder,"game","actor.png"),Path.Combine(folder,"game","copy.png"));
        Check(code.Find("game/actor.png"),"Resource reference");
        code.Replace("game/copy.png");
        Check(code.Find("Инверсия"),"Find");
        code.Replace("После сбоя");
        int caret=code.Caret;
        if (export)
        {
            Preview(app,panel,main,Command,Drain);
            Check(panel.Code?.View.Buffer==code && code.Caret==caret,"Returned to draft");
        }
        // The two runs differ only in fault injection. Keep the same frame
        // request, script text and edits so we can compare the saved files.
        plan.Pending=loseDevice ? 1 : 0;
        Check(host.Draw(true) is {Length:>0} && plan.Pending==0 && code.Caret==caret,"Frame before saving");
        Check(File.ReadAllText(Path.Combine(folder,main))==original &&
            File.ReadAllBytes(Path.Combine(folder,chapter)).SequenceEqual(File.ReadAllBytes(Path.Combine(fixtures,"B",chapter))),
            "Premature save");
        Command("file.save_all");
        Check(File.ReadAllText(Path.Combine(folder,chapter))==changed &&
            File.ReadAllText(Path.Combine(folder,main))==code.Text && code.Text.Contains("После сбоя"),"Recovered save");
        Command("dismiss",main);
        Command("dismiss",chapter);
        Command("document",chapter);
        Check(((GraphSession)panel.Graph!).Source==changed,"Reload after recovery");
        Console.WriteLine($"R16 loss={loseDevice}, saved both tabs, reloaded graph");
        if (export)
        {
            Settings(panel,Command,Drain);
            Publish(root,folder);
        }
    }

    private static object? Field(object value,string name)=>
        (value.GetType().GetField(name,System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance)
            ?? throw new MissingFieldException(name)).GetValue(value);

    private static void Publish(string root,string folder)
    {
        var project=ProjectLoader.LoadProjectAsync(folder).GetAwaiter().GetResult();
        var options=ProjectBuildSettingsStore.Load(folder) with
        {
            BuildShell="lidara",ReleaseMode="framework_dependent",GameId=Guid.NewGuid().ToString("N"),
            ReleasePath=Path.Combine(root,"Release")
        };
        var exporter=new GameBuildExporter();
        var result=exporter.BuildReleaseAsync(project,options,root,null,default).GetAwaiter().GetResult();
        byte[] zip=File.ReadAllBytes(result.Package!);
        using (var archive=System.IO.Compression.ZipFile.OpenRead(result.Package!))
        {
            foreach (string key in new[]{"game/scenes/main.krl","game/scenes/chapter.knegraph","game/copy.png","engine/screens.json"})
            {
                using var input=archive.GetEntry("project/"+key)!.Open();
                using var output=new MemoryStream();
                input.CopyTo(output);
                Check(File.ReadAllBytes(Path.Combine(folder,key)).SequenceEqual(output.ToArray()),key);
            }
        }
        // Cancel only once the project has passed admission and staging.
        // An existing successful release must survive intact.
        using var cancel=new CancellationTokenSource();
        try
        {
            exporter.BuildReleaseAsync(project,options,root,message=>
            {
                if (message.StartsWith("Публикация Windows")) cancel.Cancel();
            },cancel.Token).GetAwaiter().GetResult();
            throw new Exception("Release cancellation expected");
        }
        catch (OperationCanceledException) when(cancel.IsCancellationRequested) { }
        Check(File.ReadAllBytes(result.Package!).SequenceEqual(zip),"Previous release");
        Console.WriteLine("R13/R16 verified ZIP contents and cancelled replacement "+result.Package);
    }

    private sealed class Delayed : SynchronizationContext
    {
        private Action? first;
        private int posted;
        // Hold only Task.Yield. The outer SaveAsync may post back here
        // after asynchronous file IO has completed on a pool thread.
        public override void Post(SendOrPostCallback d,object? state)
        {
            if (Interlocked.Increment(ref posted)==1) first=()=>d(state);
            else base.Post(d,state);
        }
        public void Resume()=>first?.Invoke();
    }

    private static void SaveConflicts(Project project,BrowserPanel panel)
    {
        string path=Path.Combine(project.Root,"notes.txt");
        File.WriteAllText(path,"A");
        using var doc=Document.Read(panel,project,"notes.txt",default,new()).GetAwaiter().GetResult();
        var code=doc.View.Buffer;
        // Hold the continuation at the real staging yield, then change
        // the live buffer. Never use sleeps to guess when the write starts.
        Task Stage(string text,CancellationToken token,Action whileStaged)
        {
            code.Replace(text,true);
            var prior=SynchronizationContext.Current;
            var gate=new Delayed();
            SynchronizationContext.SetSynchronizationContext(gate);
            try
            {
                var job=doc.Save(token);
                Check(!job.IsCompleted && Directory.EnumerateFiles(project.Root,"*.tmp").Any(),"Staging boundary");
                whileStaged();
                return job;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(prior);
                gate.Resume();
            }
        }
        Stage("B",default,()=>code.Replace("C",true)).GetAwaiter().GetResult();
        Check(File.ReadAllText(path)=="B" && doc.Dirty && doc.File.Saved.Content=="B","Revision");
        using var cancel=new CancellationTokenSource();
        try { Stage("D",cancel.Token,cancel.Cancel).GetAwaiter().GetResult(); throw new Exception("Cancellation"); }
        catch (OperationCanceledException) { }
        Check(File.ReadAllText(path)=="B","Cancelled write");
        foreach (string conflict in new[]{"replace","missing","locked"})
        {
            File.WriteAllText(path,"B");
            using var file=conflict=="locked"?File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read):null;
            try
            {
                Stage("E",default,()=>
                {
                    if (conflict=="replace") File.WriteAllText(path,"outside");
                    if (conflict=="missing") File.Delete(path);
                }).GetAwaiter().GetResult();
                throw new Exception("Unexpected save "+conflict);
            }
            catch (IOException) { }
            Check((conflict=="missing" ? !File.Exists(path) : File.ReadAllText(path)==(conflict=="replace"?"outside":"B"))
                && doc.Dirty && doc.File.Saved.Content=="B" && !Directory.EnumerateFiles(project.Root,"*.tmp").Any(),conflict);
        }
        try { using var other=Document.Read(panel,project,@"..\escaped.txt",default,new()).GetAwaiter().GetResult(); throw new Exception("Traversal"); }
        catch (ArgumentException) { }
        code.Replace("ё😀\r\nе\u0301",true);
        code.Select(1,3);
        Check(code.Selection=="😀","Unicode selection");
        code.Replace("К");
        code.History(false);
        Check(code.Text=="ё😀\r\nе\u0301" && code.Find("е\u0301"),"Unicode undo and search");
        try
        {
            LuaFileConversion.ConvertAsync(project.Root,path,doc.File,null,code.Text,(_,_)=>{},default).GetAwaiter().GetResult();
            throw new Exception("Accepted a non-Lua document");
        }
        catch (InvalidOperationException) { }
        Check(File.ReadAllText(path)=="B" && !File.Exists(Path.ChangeExtension(path,".vlua")),"Conversion wrote rejected draft");
        Console.WriteLine("R02 staged edits, cancellation, external change, deletion, lock and traversal. R15 Unicode and rejected conversion");
    }

    private static void Layout(string folder)
    {
        var project=ProjectLoader.LoadProjectAsync(folder).GetAwaiter().GetResult();
        AppearanceSession Open()=>new(project,AppearanceDocument.OpenAsync(project).GetAwaiter().GetResult());
        var s=Open();
        string before=s.Document.Layout.Serialize();
        Check(s.Begin(460,310),"Begin layout gesture");
        s.Gesture!.Move(700,430);
        s.Cancel();
        Check(before==s.Document.Layout.Serialize(),"Layout cancel");
        s.Edit("ElementX","bad");
        Check(!s.Choose("pause") && s["ElementX"]=="bad","Invalid draft");
        s.Edit("ElementX","490");
        s.Edit("ElementText","Проверка");
        s.Edit("PaletteChoice","forest");
        s.Edit("MotionDuration","1.25");
        Check(s.ApplyPending() && s.Command("raise") && s.Command("addScreen") && s.Command("addElement"),s.Status);
        s.Edit("ElementText","Новый элемент R08");
        s.MoveSelected(350,245);
        s.SaveAsync().GetAwaiter().GetResult();
        string saved=s.Document.Layout.Serialize();
        var restored=Open().Document.Layout;
        var elements=restored.Screens.SelectMany(screen=>screen.Elements).ToArray();
        Check(elements.Any(e=>e.Text=="Новый элемент R08" && e.X==350 && e.Y==245) &&
            elements.Any(e=>e.Text=="Проверка" && e.X==490 && e.Duration==1.25) &&
            restored.Theme?.Palette=="forest","Layout fields");
        Check(restored.Serialize()==saved,"Layout reload");
        Console.WriteLine("R08 layout edit, invalid draft, gesture cancel, new screen, save and reload");
    }

    private static void Browser(BrowserPanel panel,Project project)
    {
        var browser=panel.Model;
        var items=Enumerable.Range(0,10000).Select(i=>new BrowserItem($"{i:D5}.txt",$"{i:D5}.txt","","txt",false,0)).ToArray();
        browser.Bind(project,project.Root,items);
        foreach (bool table in new[]{true,false})
        {
            browser.Table=table;
            browser.Filter("");
            panel.Layout();
            Check(browser.Files.Length==10000 && panel.Frame.Nodes.Count(n=>n.Key.StartsWith("file/"))<200,"Virtualization");
            var first=panel.Frame.Nodes.First(n=>n.Key.StartsWith("file/")&&!n.Visible.IsEmpty);
            var rect=first.Visible;
            panel.Wheel(rect.X+1,rect.Y+1,-6);
            panel.Layout();
            Check(!panel.Frame.Nodes.Any(n=>n.Key==first.Key && !n.Visible.IsEmpty),"Scroll files");
            browser.Filter("09999");
            browser.Select("09999.txt");
            panel.Layout(true);
            Check(browser.Files.Length==1 && browser.Tree.Length==1 && panel.Frame.Nodes.Any(n=>n.Key=="file/09999.txt" && !n.Visible.IsEmpty),"Filtered item");
        }
        var old=browser.Request(BrowserVerb.Delete,"09999.txt");
        browser.Bind(project,project.Root,project.Items);
        browser.Filter("");
        panel.Layout();
        Check(!browser.Current(old),"Stale request");
        ProjectFiles Refresh()=>new(ProjectLoader.LoadProjectAsync(project.Root).GetAwaiter().GetResult());
        ProjectFile Item(string path)=>new(){FilePath=path};
        var source=Refresh().Create(Path.Combine(project.Root,"game","draft.txt"));
        File.WriteAllText(source,"draft");
        var renamed=Refresh().Rename(Item(source),"renamed.txt");
        var target=Refresh().Move(Item(renamed),Path.Combine(project.Root,"game","scenes","draft.txt"));
        var reserved=Refresh().Duplicate(Item(target),source);
        File.WriteAllText(reserved,"reserved");
        try { Refresh().Move(Item(target),reserved); throw new Exception("Conflict expected"); }
        catch (IOException) { }
        Check(File.ReadAllText(target)=="draft" && File.ReadAllText(reserved)=="reserved","Move conflict");
        var copy=Path.Combine(project.Root,"cancelled");
        try
        {
            ProjectDirectories.CopyAsync(project.Root,Path.GetDirectoryName(target)!,copy,new(true)).GetAwaiter().GetResult();
            throw new Exception("Cancellation expected");
        }
        catch (OperationCanceledException) { }
        Check(!Directory.Exists(copy) && !Directory.EnumerateDirectories(project.Root,".kne-folder-*").Any(),"Cancelled copy");
        Refresh().Delete(Item(target));
        Refresh().Delete(Item(reserved));
        Check(!File.Exists(target) && !File.Exists(source) && !File.Exists(renamed),"Delete");
        Console.WriteLine("R11 10000 rows, scrolling, filter, stale command, file operations and cancellation");
    }
}

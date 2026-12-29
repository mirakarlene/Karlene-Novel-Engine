// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using KNE.Editor.Sdl;
using KNE.Editor.UI;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Workspaces;
using Lidara.UI.Core;
using Host = KNE.Editor.Sdl.EditorSurface<KNE.Workspace,KNE.Artwork>;

namespace KNE;

internal sealed partial class Workspace : IEditorBinding
{
    private sealed class Scope : IWorkspaceScope
    {
        private readonly CancellationTokenSource source=new();
        public CancellationToken Token=>source.Token;
        public void Dispose() { source.Cancel(); source.Dispose(); }
    }

    private readonly WorkspaceSession<Project,Document> session=new(()=>new Scope(),p=>p.Root,d=>d.Path);
    private readonly Action<Action> post;
    private readonly List<RecentItem> recent=[];
    private readonly string history=Path.Combine(Environment.GetEnvironmentVariable("KNE_EDITOR_PROFILE") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"KNE","Lidara"),"recent.json");
    private readonly List<Process> games=[];
    private Host window=null!;
    private SceneDisplay display=null!;
    private bool pending;
    public BrowserPanel Panel { get; }
    public bool Ready=>!Done;
    internal bool Done { get; private set; }

    internal Workspace(IUiTextMetrics metrics,Action<Action> post)
    {
        this.post=post;
        Panel=new(new BrowserModel(),metrics,request=>Queue(()=>
        {
            if (!Panel!.Model.Current(request)) return;
            if (request.Verb==BrowserVerb.Open) Open(request.Path);
        }));
        Panel.Command=(verb,id)=>Queue(()=>Command(verb,id));
        Panel.Available=key=>key is not ("new" or "general.settings" or "project" or "scene" or
            "appearance" or "translations" or "file.new" or "import" or "navigator" or
            "debug.analyze" or "debug.build" or "mode-graph" or "code-main" or
            "menu/1" or "menu/2" or "menu/3" or "menu/4");
    }

    internal void Start(Host owner,SceneDisplay graphics,string? initial)
    {
        window=owner;
        display=graphics;
        try
        {
            if (File.Exists(history))
                foreach (var item in JsonSerializer.Deserialize<RecentItem[]>(File.ReadAllText(history))??[])
                    if (!string.IsNullOrEmpty(item?.Path)) recent.Add(item with {Available=Directory.Exists(item.Path),Image=null});
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Panel.Status=ex.Message;
        }
        Mount();
        if (initial!=null) Queue(()=>Load(File.Exists(initial) ? Path.GetDirectoryName(Path.GetFullPath(initial))! : initial));
    }

    private void Queue(Action task)
    {
        if (pending || Done) return;
        pending=true;
        post(()=>
        {
            try { task(); }
            catch(Exception ex) { Notify(ex.Message); }
            finally { pending=false; }
        });
    }

    internal bool Input(WindowInput input)
    {
        if (input.Action==WindowAction.Close)
        {
            Queue(()=>Done=Confirm(session.Tabs.Select(t=>t.Document!)));
            return true;
        }
        if (input.Action==WindowAction.Key && input.Control && input.Shortcut=='S')
        {
            if (!input.Repeat) Queue(()=>Command(input.Shift?"file.save_all":"code.save",session.ActiveDocument?.Path));
            return true;
        }
        return false;
    }

    private void Load(string root)
    {
        var next=Project.Read(root);
        if (session.Project!=null && !session.IsCurrentProject(next))
        {
            if (!Confirm(session.Tabs.Select(t=>t.Document!))) return;
            StopGames();
            Panel.ShowFiles();
            DisposeDocuments();
        }
        session.SetProject(next);
        Panel.Model.Bind(next,next.Root,next.Items);
        Panel.Rebind();
        Mount();
        recent.RemoveAll(i=>StringComparer.OrdinalIgnoreCase.Equals(i.Path,next.Root));
        recent.Insert(0,new(next.Root,next.Name,DateTime.Now.ToString("g"),true,null));
        WriteHistory();
    }

    private void WriteHistory()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(history)!);
        File.WriteAllText(history,JsonSerializer.Serialize(recent.Take(20)));
    }

    private void Mount()
    {
        Panel.Mount(new(session.Project==null,session.Project?.Name??"Добро пожаловать в Karlene Novel Engine!",
            recent.ToArray(),session.Tabs.Select(t=>new Editor.UI.WorkspaceTab(t.Document!.Path,t.Document.Title)).ToArray()));
    }

    private void Open(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".lua" or ".krl" or ".json" or ".txt" or ".md" or
            ".knegraph" or ".kneshader" or ".vlua" or ".cs" or ".js" or ".html" or ".css" or ".py"))
            throw new InvalidDataException("Просмотр этого типа файлов пока недоступен.");
        var tab=session.OpenDocumentAsync(path,(project,token)=>Document.Read(Panel,project,path,token)).GetAwaiter().GetResult();
        session.Select(tab);
        Mount();
        Panel.PresentCode(tab.Document!.Tab);
    }

    private void Command(string verb,string? id)
    {
        var tab=id==null ? null : session.FindDocument(id);
        switch(verb)
        {
            case "file.open":
                if (Choose(window.Handle) is {} folder) Load(folder);
                break;
            case "recent": Load(id!); break;
            case "forget": recent.RemoveAll(r=>r.Path==id); Mount(); WriteHistory(); break;
            case "general.help": Help(); break;
            case "home":
                if (!Confirm(session.Tabs.Select(t=>t.Document!))) return;
                StopGames();
                Panel.ShowFiles();
                DisposeDocuments();
                session.CloseProject();
                Panel.Status="";
                Mount();
                break;
            case "document": Open(id!); break;
            case "navigation.files": session.Select(null); Panel.ShowFiles(); break;
            case "navigation.refresh": Load(session.Project!.Root); break;
            case "file.save_all": SaveAll(); break;
            case "code.save" when tab!=null:
                tab.Document!.Save(tab.Cancellation).GetAwaiter().GetResult();
                tab.Document.View.Status="Сохранено";
                Panel.Layout();
                break;
            case "code.close" or "dismiss" when tab!=null:
                if (!Confirm([tab.Document!])) return;
                if (tab==session.ActiveTab) Panel.ShowFiles();
                session.Close(tab);
                tab.Document!.Dispose();
                Mount();
                break;
            case "debug.run": SaveAll(); Launch(null,false); break;
            case "code.preview" or "code.test" when tab!=null: Launch(tab.Document,verb=="code.test"); break;
        }
    }

    private void SaveAll()
    {
        session.CaptureDocuments().SaveAsync((tab,d)=>d.Save(tab.Cancellation)).GetAwaiter().GetResult();
        Panel.Status="Сохранено";
        Panel.Layout();
    }

    private bool Confirm(IEnumerable<Document> candidates)
    {
        var dirty=candidates.Where(d=>d.Dirty).ToArray();
        if (dirty.Length==0) return true;
        var answer=Dialog(new NoticeSheet(new("Сохранить изменения?",
            "Сохранить изменения в файлах?\n"+string.Join("\n",dirty.Select(d=>d.Path)),
            NoticeIcon.Question,NoticeButtons.YesNoCancel),Colors),500,300);
        if (answer=="yes")
            foreach (var doc in dirty) doc.Save(session.ProjectCancellation).GetAwaiter().GetResult();
        return answer is "yes" or "no";
    }

    private void Launch(Document? draft,bool scene)
    {
        // Resolve the entry before starting the process. A chapter may not
        // contain main, and a bad draft must not leave a child waiting on stdin.
        string? preview=null;
        if (draft!=null)
        {
            int line=draft.View.Row+1;
            var function=draft.Graph?.Function.Value ??
                LuaSource.Functions(draft.Source).LastOrDefault(f=>f.Line<=line)?.Name;
            preview=JsonSerializer.Serialize(new{File=draft.Path.Replace('\\','/'),draft.Source,
                Line=line,NodeId=draft.Graph?.Canvas.Selected,Function=function,Scene=scene});
        }
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"NativePlayer","KNE.Player.Native.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,
            RedirectStandardOutput=true,StandardInputEncoding=new UTF8Encoding(false),StandardErrorEncoding=Encoding.UTF8,
            ArgumentList={draft==null?"--editor":"--preview",session.Project!.Root,"Auto"}
        };
        var game=Process.Start(start)??throw new IOException("Не удалось запустить плеер.");
        games.Add(game);
        _=Observe(game,session.ProjectCancellation);
        if (preview!=null) game.StandardInput.WriteLine(preview);
    }

    private async Task Observe(Process game,CancellationToken token)
    {
        try
        {
            var error=game.StandardError.ReadToEndAsync();
            await Task.WhenAll(error,game.StandardOutput.BaseStream.CopyToAsync(Stream.Null),game.WaitForExitAsync());
            var failed=game.ExitCode!=0;
            post(()=>
            {
                games.Remove(game);
                game.Dispose();
                if (failed && !token.IsCancellationRequested) Notify(error.Result);
            });
        }
        catch(IOException ex) { post(()=> { if (!token.IsCancellationRequested) Notify(ex.Message); }); }
    }

    private void StopGames()
    {
        // EOF is also the player's owner-disconnect signal. Never kill a
        // process by a stale PID when closing a project.
        foreach (var game in games)
            try { game.StandardInput.Close(); } catch(IOException) { }
        games.Clear();
    }

    private static readonly FormColors Colors=new(0xff171322,0xff241e32,0xffffffff,0xff686079,0xffc7bed7,0xff453658,0xfff49a47);

    private void Notify(string message)=>Dialog(new NoticeSheet(new("Karlene Novel Engine",message,NoticeIcon.Error),Colors),520,300);

    private void Help()
    {
        const string url="https://github.com/mirakarlene/Karlene-Novel-Engine";
        string version=FileVersionInfo.GetVersionInfo(typeof(Workspace).Assembly.Location).ProductVersion??"Alpha-1.0.0 InDev";
        var guide=Path.Combine(AppContext.BaseDirectory,"docs","user-guide.md");
        var sheet=new HelpSheet(version,url,Colors){TutorialsAvailable=false,GuideAvailable=File.Exists(guide)};
        var action=Dialog(sheet,520,118);
        if (action=="guide") Process.Start(new ProcessStartInfo(guide){UseShellExecute=true});
        if (action=="repository") Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    }

    private string Dialog(CommandForm form,int width,int height)
    {
        var callbacks=new ConcurrentQueue<Action>();
        var scale=Panel.View.Projection.Scale;
        int Pixels(int dips)=>(int)Math.Round(dips*scale);
        string? result=null;
        form.Send=action=>result=action;
        window.Enabled=()=>false;
        try
        {
            using var child=new Host(display,window.Api,m=>new Workspace(m,callbacks.Enqueue),callbacks.Enqueue,
                new(Pixels(width),Pixels(height),96*scale),title:form.Title,minWidth:width,minHeight:height,parent:window,initial:form);
            child.Draw();
            child.Visible(true);
            long shown=-1;
            while(result==null && !child.Closed)
            {
                // The first window remains SDL's only queue reader. Keep
                // draining it with editor input disabled so Windows messages
                // and events addressed to the modal reach the child.
                window.Pump();
                child.Pump();
                while(callbacks.TryDequeue(out var callback)) callback();
                if (child.Closed || result!=null) break;
                if (form is HelpSheet help && height!=help.DesiredHeight)
                    child.FitHeight(Pixels(height=help.DesiredHeight));
                if (child.Repaint || shown!=child.Panel.Frame.Revision)
                {
                    child.Draw();
                    shown=child.Panel.Frame.Revision;
                }
                else Thread.Sleep(8);
            }
            return result??"cancel";
        }
        finally { window.Enabled=null; }
    }

    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct BrowseInfo
    {
        public nint Owner,Root,Name;
        public string Title;
        public uint Flags;
        public nint Callback,Data;
        public int Image;
    }
    [DllImport("shell32",CharSet=CharSet.Unicode)]
    private static extern nint SHBrowseForFolderW(ref BrowseInfo info);
    [DllImport("shell32",CharSet=CharSet.Unicode)]
    private static extern bool SHGetPathFromIDListW(nint item,StringBuilder path);
    private static string? Choose(nint owner)
    {
        var info=new BrowseInfo{Owner=owner,Title="Открыть проект",Flags=0x41};
        var item=SHBrowseForFolderW(ref info);
        if (item==0) return null;
        try
        {
            var path=new StringBuilder(260);
            return SHGetPathFromIDListW(item,path) ? path.ToString() : null;
        }
        finally { Marshal.FreeCoTaskMem(item); }
    }

    private void DisposeDocuments()
    {
        foreach (var tab in session.Tabs) tab.Document?.Dispose();
    }

    public void Dispose() { StopGames(); DisposeDocuments(); session.Dispose(); Panel.Dispose(); }
}

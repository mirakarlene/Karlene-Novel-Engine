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
    private readonly string history=Path.Combine(ProfileRoot,"recent.json");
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
        delivery=new(post);
        Panel=new(new BrowserModel(),metrics,request=>Queue(()=>
        {
            if (!Panel!.Model.Current(request)) return;
            if (request.Verb==BrowserVerb.Open) Open(request.Path);
            else if (request.Verb==BrowserVerb.Refresh) Navigate();
            else if (request.Verb==BrowserVerb.Navigate && Panel.Scenes?.Nodes.FirstOrDefault(n=>n.Id==request.Path) is {} target)
                Jump(target.File,target.Line,null,null);
            else FileAction(request);
        }));
        Panel.AllowDetach=true;
        Panel.AllowTesting=true;
        Panel.Command=(verb,id)=>
        {
            if (verb=="cancel") operation?.Cancel();
            else Queue(()=>Command(verb,id));
        };
    }

    internal void Start(Host owner,SceneDisplay graphics,string? initial,UserSettings startup,string problem)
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
        string preference=Path.Combine(ProfileRoot,"speaker-format");
        try
        {
            if (File.Exists(preference) && new FileInfo(preference).Length==3)
                Panel.RgbPreference=File.ReadAllText(preference) switch {"rgb"=>true,"hex"=>false,_=>null};
        }
        catch(Exception ex) when (ex is IOException or UnauthorizedAccessException) { Panel.Status=ex.Message; }
        Panel.RememberFormat=rgb=>
        {
            try { Directory.CreateDirectory(ProfileRoot); File.WriteAllText(preference,rgb?"rgb":"hex"); }
            catch(Exception ex) when (ex is IOException or UnauthorizedAccessException) { Panel.Status=ex.Message; }
        };
        ApplyPreferences(startup);
        if (problem!="") Panel.Status=problem;
        Mount();
        if (initial==null)
        {
            if (preferences.Editor.Startup=="settings") Queue(Settings);
            if (preferences.Editor.Startup=="last") initial=recent.FirstOrDefault()?.Path;
            if (preferences.Editor.Startup=="new_scene")
            {
                Queue(()=> { Load(preferences.Editor.StartupProject); if (session.Project!=null) StartupScene(); });
                return;
            }
            if (preferences.Editor.Startup=="project") initial=preferences.Editor.StartupProject;
        }
        if (initial!=null) Queue(()=>Load(File.Exists(initial) ? Path.GetDirectoryName(Path.GetFullPath(initial))! : initial));
    }

    private void Queue(Action task)
    {
        if (pending || Done) return;
        pending=true;
        post(()=>
        {
            try { task(); }
            catch(OperationCanceledException) { Panel.Status="Отменено"; Panel.Layout(); }
            catch(Exception ex) when (ex is not KNE.Graphics.Abstractions.OutputFault) { Notify(ex.Message); }
            finally { pending=false; }
        });
    }

    internal bool Input(WindowInput input)
    {
        if (recording!=null && CaptureInput(input)) return true;
        if (input.Action==WindowAction.KeyUp) return true;
        if (operation!=null)
        {
            if (input.Action==WindowAction.Key && !input.Repeat)
            {
                if (input.Key==WindowKey.Escape) operation.Cancel();
                if (input.Key==WindowKey.Tab) Panel.Focus("cancel");
                if (input.Key is WindowKey.Enter or WindowKey.Space && Panel.Focused=="cancel") operation.Cancel();
            }
            return input.Action is not (WindowAction.Blur or WindowAction.Focus or WindowAction.Press or WindowAction.Release);
        }
        if (Panel.Picking)
        {
            if (input.Action==WindowAction.Close) { Panel.ClosePicker(); return true; }
            return false;
        }
        if (input.Action==WindowAction.Close)
        {
            Queue(()=>Done=Confirm(session.Tabs.Select(t=>t.Document!)));
            return true;
        }
        if (Panel.Sheet is SettingsSheet && input.Action==WindowAction.Key && input.Key==WindowKey.Escape)
        {
            Queue(LeaveSettings);
            return true;
        }
        return input.Action==WindowAction.Key && Panel.Sheet==null && Shortcut(input);
    }

    private void Load(string root)
    {
        if (session.Project==null || !PathSafety.NormalizeDirectory(root).Equals(Root,StringComparison.OrdinalIgnoreCase))
        {
            if (!Compatible(root)) return;
        }
        var next=Project.Read(root);
        bool switching = !session.IsCurrentProject(next);
        if (session.Project!=null && switching && !Confirm(session.Tabs.Select(t=>t.Document!))) return;
        if (switching) ConnectExtensions(next.Root, preferences);
        if (session.Project!=null && switching)
        {
            ResetTools();
            StopGames();
            Panel.ShowFiles();
            DisposeDocuments();
        }
        if (session.Project==null || !session.IsCurrentProject(next)) schedule.Reset(clock.Elapsed);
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
        Panel.Mount(new(session.Project==null,session.Project?.Name??Greeting,
            recent.ToArray(),session.Tabs.Select(t=>new Editor.UI.WorkspaceTab(t.Document!.Path,t.Document.Title))
                .Concat(ToolTabs()).ToArray()));
    }

    private void Open(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".lua" or ".krl" or ".json" or ".txt" or ".md" or
            ".knegraph" or ".kneshader" or ".vlua" or ".cs" or ".js" or ".html" or ".css" or ".py"))
            throw new InvalidDataException("Просмотр этого типа файлов пока недоступен.");
        var tab=session.OpenDocumentAsync(path,(project,token)=>Document.Read(Panel,project,path,token,preferences.Editor)).GetAwaiter().GetResult();
        session.Select(tab);
        Mount();
        BindDebugger(tab.Document!);
        if (tab.Document!.Graph is {} graph) { lastGraph = tab.Document; graph.ExtensionBlocks=extensionBlocks; }
        Panel.PresentCode(tab.Document!.Tab);
    }

    private void Command(string verb,string? id)
    {
        if (verb.StartsWith("formula.") && id!=null) { FormulaCommand(verb,id); return; }
        if (verb=="graph.detach") { DetachInspector(id); return; }
        if (verb=="graph.capture" && id!=null) { StartCapture(id); return; }
        if (verb=="graph.cancelCapture") { StopCapture(); return; }
        if (verb is "graph.resource" or "graph.nested" or "graph.script" && id!=null) { BrowseResource(id,verb); return; }
        if (verb=="graph.raw" && id!=null) { ExternalLua(id); return; }
        if (verb=="graph.characters" && id!=null) { Characters(id); return; }
        if (HandleTool(verb,id)) return;
        var tab=id==null ? null : session.FindDocument(id);
        switch(verb)
        {
            case "extensions": case "extension": ExtensionCommand(verb=="extensions"?null:id); break;
            case "new": Create(); break;
            case "general.settings": Settings(); break;
            case "debug.analyze": Analyze(); break;
            case "project" or "scene": Parameters(verb=="scene"); break;
            case "appearance": Design(); break;
            case "translations": Translate(); break;
            case "import": Import(); break;
            case "file.new": CreateFile(); break;
            case "file.open":
                if (Choose(window.Handle) is {} folder) Load(folder);
                break;
            case "recent": Load(id!); break;
            case "forget": recent.RemoveAll(r=>r.Path==id); Mount(); WriteHistory(); break;
            case "general.help": Help(); break;
            case "home":
                if (!Confirm(session.Tabs.Select(t=>t.Document!))) return;
                ResetTools();
                StopGames();
                Panel.ShowFiles();
                DisposeDocuments();
                StopExtensions();
                session.CloseProject();
                Panel.Status="";
                Mount();
                break;
            case "document": Open(id!); break;
            case "navigation.files": session.Select(null); Panel.ShowFiles(); break;
            case "navigation.refresh": Load(session.Project!.Root); break;
            case "file.save_all": SaveAll(); break;
            case "code.main" when tab!=null: MakeMain(tab.Document!); break;
            case "code.convert" when tab!=null:
                var document=tab.Document!;
                RequireClosed(["project.json",Path.ChangeExtension(document.Path,document.Graph==null?".vlua":".lua")]);
                var target=LuaFileConversion.ConvertAsync(Root,PathSafety.ResolveRelative(Root,document.Path),
                    document.File,document.Graph==null?null:GraphDocument.Parse(document.Source),document.View.Buffer.Text,
                    (title,message)=>Trace.WriteLine(title+" "+message),tab.Cancellation).GetAwaiter().GetResult();
                Panel.ShowFiles();
                session.Close(tab);
                document.Dispose();
                RefreshFiles(target);
                Open(Path.GetRelativePath(Root,target).Replace('\\','/'));
                break;
            case "code.external" when tab!=null:
                SaveDocuments([tab.Document!]);
                Process.Start(EditorLauncher.CreateStartInfo(preferences.EditorPath,PathSafety.ResolveRelative(Root,id!)))?.Dispose();
                break;
            case "code.export" when tab!=null:
                if (PickFile(window.Handle,"Копия как KRL","Сценарий KRL|*.krl",Path.ChangeExtension(tab.Document!.Title,".krl")) is {} destination)
                {
                    RequireClosed([destination]);
                    var text=tab.Document.Graph==null?tab.Document.Source:GraphDocument.Parse(tab.Document.Source).Compile();
                    File.WriteAllText(destination,text);
                }
                break;
            case "code.save" when tab!=null:
                SaveDocuments([tab.Document!]);
                tab.Document!.View.Status="Сохранено";
                Panel.Layout();
                break;
            case "code.close" or "dismiss" when tab!=null:
                if (!Confirm([tab.Document!])) return;
                if (tab==session.ActiveTab) Panel.ShowFiles();
                session.Close(tab);
                tab.Document!.Dispose();
                Mount();
                break;
            case "code.shader" when tab?.Document?.Graph!=null && ScriptPaths.IsShaderPath(tab.Document.Path): PreviewShader(tab.Document); break;
            case "code.check" when tab?.Document?.Graph!=null && ScriptPaths.IsVisualLuaPath(tab.Document.Path): CheckLua(tab.Document); break;
            case "debug.build": Export(); break;
            case "debug.run": RunProject(); break;
            case "code.embed" when tab!=null: Launch(tab.Document,true,embedded:true); break;
            case "code.preview" or "code.test" when tab!=null: Launch(tab.Document,verb=="code.test"); break;
        }
    }

    private void SaveAll()
    {
        SaveDocuments(session.Tabs.Select(t=>t.Document!));
        Panel.Status="Сохранено";
        Panel.Layout();
    }

    private bool Confirm(IEnumerable<Document> candidates,Host? owner=null)
    {
        var dirty=candidates.Where(d=>d.Dirty).ToArray();
        if (dirty.Length==0) return true;
        var answer=Dialog(new NoticeSheet(new("Сохранить изменения?",
            "Сохранить изменения в файлах?\n"+string.Join("\n",dirty.Select(d=>d.Path)),
            NoticeIcon.Question,NoticeButtons.YesNoCancel),Colors),500,300,owner:owner);
        if (answer=="yes")
            SaveDocuments(dirty);
        return answer is "yes" or "no";
    }

    private void Launch(Document? draft,bool scene,bool embedded=false)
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
                Line=line,NodeId=draft.Graph?.Canvas.Selected,Function=function,Scene=scene,InTab=embedded,
                WaitForEditor=!embedded});
        }
        var start=new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory,"NativePlayer","KNE.Player.Native.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,
            RedirectStandardOutput=true,StandardInputEncoding=new UTF8Encoding(false),StandardErrorEncoding=Encoding.UTF8,
            ArgumentList={draft==null?"--editor":"--preview",session.Project!.Root,preferences.Editor.PlayerApi??"auto"}
        };
        GrantGame(start);
        var game=Process.Start(start)??throw new IOException("Не удалось запустить плеер.");
        games.Add(game);
        TrackGame(game,standalone:false);
        if (embedded)
        {
            CloseTesting();
            testing=new(game);
            session.Select(null);
            Mount();
            Panel.PresentTesting(testing.Id);
        }
        else if (draft!=null) awaitingPreview.Add(game,draft);
        _=Observe(game,session.ProjectCancellation,embedded,draft!=null);
        if (preview!=null) game.StandardInput.WriteLine(preview);
    }

    private async Task Observe(Process game,CancellationToken token,bool embedded,bool preview)
    {
        string? failure=null;
        try
        {
            // Reading the redirected streams directly gives this observer
            // ownership of both readers. Process.Dispose alone leaves their
            // pipe handles open. Drain both concurrently through EOF, even if
            // the tab has already closed, then release them before posting.
            using var output=game.StandardOutput;
            using var errors=game.StandardError;
            var error=errors.ReadToEndAsync();
            var drain=preview ? ReadPreview(game,output) : output.BaseStream.CopyToAsync(Stream.Null);
            await Task.WhenAll(error,drain,game.WaitForExitAsync()).ConfigureAwait(false);
            if (game.ExitCode!=0) failure=await error.ConfigureAwait(false);
        }
        catch(IOException ex) { failure=ex.Message; }

        // Even a broken pipe must retire the matching process. A cancelled
        // request cannot close its successor or report an obsolete failure.
        post(()=>
        {
            bool current=testing?.Process==game;
            if (current) { CloseTesting(); Mount(); }
            awaitingPreview.Remove(game);
            bool owned=games.Remove(game);
            // The player can also exit on its own, without a prior UI close.
            CloseGameInput(game);
            game.Dispose();
            if (failure!=null && owned && (!embedded || current) && !token.IsCancellationRequested) Notify(failure);
        });
    }

    // The UI thread owns stdin: closing it requests an orderly shutdown.
    // Repeated closes are safe if cancellation races with the process exit.
    private static void CloseGameInput(Process game)
    {
        try { game.StandardInput.Close(); } catch(IOException) { }
    }

    private void StopGames()
    {
        CloseTesting();
        // EOF is also the player's owner-disconnect signal. Never kill a
        // process by a stale PID when closing a project.
        foreach (var game in games) CloseGameInput(game);
        games.Clear();
        awaitingPreview.Clear();
    }

    private FormColors Colors=>Panel.Palette??new FormColors(0xff171322,0xff241e32,0xffffffff,0xff686079,0xffc7bed7,0xff453658,0xfff49a47);

    private void Notify(string message)=>Dialog(new NoticeSheet(new("Karlene Novel Engine",message,NoticeIcon.Error),Colors),520,300);

    private void Help()
    {
        const string url="https://github.com/mirakarlene/Karlene-Novel-Engine";
        string version=FileVersionInfo.GetVersionInfo(typeof(Workspace).Assembly.Location).ProductVersion??"Alpha-1.0.0 InDev";
        var guide=Path.Combine(AppContext.BaseDirectory,"docs","user-guide.md");
        var sheet=new HelpSheet(version,url,Colors){GuideAvailable=File.Exists(guide)};
        var action=Dialog(sheet,520,118);
        if (action=="tutorials") Tutorials();
        if (action=="guide") Process.Start(new ProcessStartInfo(guide){UseShellExecute=true});
        if (action=="repository") Process.Start(new ProcessStartInfo(url){UseShellExecute=true});
    }

    private string Dialog(FormSheet form,int width,int height,int minWidth=0,int minHeight=0,
        Func<string,Host,bool>? apply=null,Func<WindowInput,bool>? input=null,Func<string?>? response=null,Host? owner=null)
    {
        var callbacks=new ConcurrentQueue<Action>();
        var scale=Panel.View.Projection.Scale;
        int Pixels(int dips)=>(int)Math.Round(dips*scale);
        string? result=null;
        void Receive(string action)=>result??=action;
        if (form is CommandForm command) command.Send=Receive;
        if (form is ParameterSheet parameters) parameters.Command=Receive;
        var parent=owner??window;
        var opener=parent.Panel.Focused;
        var enabled=parent.Enabled;
        var limit=DialogArea.AvailableHeight(window.Handle,scale);
        if (minHeight>0) height=Math.Min(height,Math.Max(limit,minHeight));
        parent.Enabled=()=>false;
        try
        {
            using var child=new Host(display,window.Api,m=>new Workspace(m,callbacks.Enqueue),callbacks.Enqueue,
                new(Pixels(width),Pixels(height),96*scale),title:form.Title,minWidth:minWidth==0?width:minWidth,minHeight:minHeight==0?height:minHeight,parent:parent,initial:form);
            child.FrameRate=preferences.Graphics.MaxFps;
            child.Cache(preferences.Graphics.CacheBudgetBytes);
            // Once Tab moves to a command, Enter and Space activate that
            // command even if the previous binding is still being edited.
            child.ShellInput=form is HotkeySheet && input!=null
                ? e=>child.Panel.Focused?.StartsWith("bind/")==true && input(e)
                : input;
            DialogArea.Place(parent.Handle,child.Handle);
            child.Draw();
            child.Visible(true);
            long shown=-1;
            while(result==null && !child.Closed)
            {
                // The first window remains SDL's only queue reader. Keep
                // draining it with editor input disabled so Windows messages
                // and events addressed to the modal reach the child.
                if (form is BreakSheet pause)
                {
                    AdvanceClock();
                    if (!work.IsOnBreak) break;
                    if (pause.Countdown!=work.Countdown)
                    {
                        pause.Countdown=work.Countdown;
                        child.Panel.Layout();
                    }
                }
                else CheckBreak(child);
                PumpBlockedWorkspace();
                if (parent!=window) parent.Pump();
                child.Pump();
                while(callbacks.TryDequeue(out var callback)) callback();
                if (child.Closed) break;
                result??=response?.Invoke();
                if (result!=null)
                {
                    if (result=="cancel" || apply==null) break;
                    child.Enabled=()=>false;
                    try
                    {
                        if (apply(result,child)) break;
                    }
                    catch(Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
                    {
                        if (form is ParameterSheet parameter) parameter.Status=ex.Message;
                        else if (form is CommandForm transfer) transfer.Error=ex.Message;
                        else throw;
                    }
                    finally { child.Enabled=null; }
                    result=null;
                    child.Panel.Layout();
                }
                int desired=form switch
                {
                    HelpSheet help=>help.DesiredHeight,
                    TemplateSheet template=>Math.Clamp(template.DesiredHeight,478,Math.Max(478,limit)),
                    _=>height
                };
                if (desired!=height)
                {
                    child.FitHeight(Pixels(height=desired));
                    DialogArea.Place(window.Handle,child.Handle);
                }
                if (child.Repaint || shown!=child.Panel.Frame.Revision)
                {
                    child.Draw();
                    shown=child.Panel.Frame.Revision;
                }
                else Thread.Sleep(8);
            }
            return result??"cancel";
        }
        finally
        {
            parent.Enabled=enabled;
            testing?.EnableInput(window.Enabled?.Invoke()!=false && !Panel.Running);
            if (opener!=null) parent.Panel.Focus(opener);
        }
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
    private static string? Choose(nint owner,string title="Открыть проект")
    {
        var info=new BrowseInfo{Owner=owner,Title=title,Flags=0x41};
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

    public void Dispose() { StopExtensions(); StopNotifications(); backups.GetAwaiter().GetResult(); shader?.Dispose(); CloseDebug(); StopGames(); DisposeDocuments(); propertiesWindow?.Dispose(); session.Dispose(); Panel.Dispose(); }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using KNE.Editor.UI;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase8;
using Lidara.UI.Core;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    [CanvasTheory]
    [InlineData(1100,700,96)]
    [InlineData(1500,950,144)]
    public Task CreationRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var storage = new TempProject();
            string root=storage.ProjectPath;
            string target=Path.Combine(storage.Root,"Весна");
            string source=Path.Combine(storage.Root,"review.rpy");
            const string sourceText="label example:\n    \"Hello\"\n    return";
            File.WriteAllText(source,sourceText);
            string old=storage.Write("old.knegraph",ProjectCompatibilityTests.Legacy("logic"));
            var store=new UserSettingsStore(Path.Combine(storage.Root,"profile","settings.json"));
            await store.SaveAsync(new UserSettings { ProjectsStoragePath=storage.Root, RecentProjects=[root],Theme=width==1500?"light":"kne",
                Editor=new() { Startup="project",StartupProject=root,AutosaveMinutes=0, BackupMinutes=0, Toasts=false } });
            var factory = new EditorWindowFactory { Settings=store };
            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var role = new EditorRole(factory);
            MainWindow workspace = null!;
            WorkspaceHost shell = null!;
            try
            {
                var starting=role.OpenShellAsync(w => workspace=w,_ => Assert.Fail(),w =>
                {
                    shell = new(w,false,useCreation:true,transfers:TransferScreens.All,useBreaks:true)
                    {
                        MinimumDialog=width==1100,PickStorageParent=()=>storage.Root,
                        ImportSource=_=>source,ImportFolder=folder=>folder
                    };
                    return shell.StartAsync(() => new(display,api,w,view));
                });
                for(int i=0;i<500 && shell?.Modal==null && !starting.IsCompleted;i++) await Task.Delay(10);
                if(starting.IsCompleted) await starting;
                var startup=Assert.IsType<BrowserHost>(shell!.Modal);
                Assert.IsType<CompatibilitySheet>(startup.Panel.Sheet);
                Assert.False(shell.Enabled);
                startup.Input(new(WindowAction.Key,WindowKey.Escape));
                Assert.True(await starting.WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.Null(shell.Fallback);
                Assert.True(shell.Enabled);
                var host = shell.Host;
                void Click(string key,BrowserHost? target=null)
                {
                    target ??= host;
                    var r = Assert.Single(target.Panel.Frame.Nodes,n=>n.Key==key).Visible;
                    var view=target.Panel.View;
                    Assert.False(r.IsEmpty,key);
                    Assert.True(r.X>=0 && r.Y>=0 && r.X+r.Width<=view.PixelWidth+1 && r.Y+r.Height<=view.PixelHeight+1,key);
                    Assert.Equal(dpi,view.Dpi);
                    double x = r.X+r.Width/2, y = r.Y+r.Height/2;
                    Assert.Equal(key,target.Panel.Frame.Hit(x,y)?.Key);
                    target.Input(new(WindowAction.Press,X:x,Y:y));
                    target.Input(new(WindowAction.Release,X:x,Y:y));
                }
                void Capture(string stage,BrowserHost? target=null)
                {
                    target ??= host;
                    var v = target.Panel.View;
                    var pixels = target.Draw(true)!;
                    Save($"creation-{api}-{width}-{stage}",BitmapSource.Create(v.PixelWidth,v.PixelHeight,
                        dpi,dpi,PixelFormats.Bgra32,null,pixels,4*v.PixelWidth));
                }
                Task pending=Task.CompletedTask;
                void Begin(string command)
                {
                    Assert.True(shell.Enabled,shell.Fallback);
                    Click(command);
                    pending=shell.SyncAsync();
                }
                async Task Until(Func<bool> done,string reason)
                {
                    for(int i=0;i<500 && !done() && !pending.IsCompleted;i++) await Task.Delay(10);
                    if(pending.IsCompleted) await pending;
                    Assert.True(done(),reason+" / "+shell.Modal?.Panel.Sheet?.Title+" / "+workspace.OperationStatus.Text);
                }
                async Task<BrowserHost> Page<T>(BrowserHost? previous=null) where T:CommandForm
                {
                    await Until(()=>shell.Modal!=previous && shell.Modal?.Panel.Sheet is T,typeof(T).Name);
                    Assert.False(shell.Enabled);
                    return shell.Modal!;
                }
                void Type(BrowserHost child,string key,string text)
                {
                    Click(key,child);
                    child.Input(new(WindowAction.Key){Control=true,Shortcut='A'});
                    child.Input(new(WindowAction.Text,Text:text));
                }
                async Task Finish() => await pending.WaitAsync(TimeSpan.FromSeconds(10));
                var before=File.ReadAllText(old);
                try
                {
                    Begin("recent/"+root);
                    var compatibility=await Page<CompatibilitySheet>();
                    Capture("compatibility",compatibility);
                    Click("replace",compatibility);
                    var prompt=await Page<CreationPrompt>();
                    Assert.Equal("name",prompt.Panel.Focused);
                    prompt.Input(new(WindowAction.Key,WindowKey.Escape));
                    await Finish();
                    Assert.Equal(before,File.ReadAllText(old));
                    Assert.False(Directory.Exists(Path.Combine(root,".kne-backups")));

                    // Reject a newer format before migration and preserve its bytes.
                    var projectFile=Path.Combine(root,"project.json");
                    var original=File.ReadAllBytes(projectFile);
                    byte[] future="""{"metadata":{"name":"Будущий проект"},"kne_format_version":99}"""u8.ToArray();
                    File.WriteAllBytes(projectFile,future);
                    Begin("recent/"+root);
                    compatibility=await Page<CompatibilitySheet>();
                    var disabled=Assert.Single(compatibility.Panel.Frame.Nodes,n=>n.Key=="migrate").Visible;
                    Assert.NotEqual("migrate",compatibility.Panel.Frame.Hit(disabled.X+2,disabled.Y+2)?.Key);
                    Capture("newer",compatibility);
                    Click("cancel",compatibility);
                    await Finish();
                    Assert.Equal(future,File.ReadAllBytes(projectFile));
                    File.WriteAllBytes(projectFile,original);

                    // Force a real backup failure and retry after removing the
                    // obstruction in this temporary copy only.
                    var backups=storage.Write(".kne-backups","blocked");
                    Begin("recent/"+root);
                    compatibility=await Page<CompatibilitySheet>();
                    Click("migrate",compatibility);
                    await Finish();
                    Assert.Equal(before,File.ReadAllText(old));
                    Assert.True(workspace.ShellHome);
                    File.Delete(backups);
                    for(int i=1;i<=5;i++) storage.Write($"old{i}.knegraph",before);
                    Begin("recent/"+root);
                    compatibility=await Page<CompatibilitySheet>();
                    compatibility.Input(new(WindowAction.Key,WindowKey.End));
                    Assert.True(Assert.IsType<CompatibilitySheet>(compatibility.Panel.Sheet).Offset>0);
                    Capture("issues",compatibility);
                    Click("migrate",compatibility);
                    await Finish();
                    Assert.True(workspace.ShellFiles,workspace.OperationStatus.Text);
                    Assert.Equal(before,File.ReadAllText(Assert.Single(Directory.GetFiles(backups,"old.knegraph.original",SearchOption.AllDirectories))));
                    Assert.Empty(await ProjectCompatibility.InspectAsync(await storage.LoadAsync()));
                    before=File.ReadAllText(old);
                    Begin("home");
                    await Finish();

                    Begin("new");
                    prompt=await Page<CreationPrompt>();
                    Type(prompt,"name","Весна");
                    Click("ok",prompt);
                    Click("continue",await Page<AuthoringSheet>());
                    Click("cancel",await Page<TemplateSheet>());
                    await Finish();
                    Assert.False(Directory.Exists(target));
                    Assert.Equal("new",host.Panel.Focused);
                    Begin("new");
                    prompt=await Page<CreationPrompt>();
                    Type(prompt,"name","bad/name");
                    Click("ok",prompt);
                    prompt=await Page<CreationPrompt>(prompt);
                    Assert.NotEmpty(Assert.IsType<CreationPrompt>(prompt.Panel.Sheet).Error);
                    Capture("name",prompt);
                    Type(prompt,"name",Path.GetFileName(root));
                    prompt.Input(new(WindowAction.Key,WindowKey.Enter));
                    var mode=await Page<AuthoringSheet>();
                    Capture("mode",mode);
                    mode.Input(new(WindowAction.Key,WindowKey.Right));
                    Assert.True(Assert.IsType<AuthoringSheet>(mode.Panel.Sheet).Visual);
                    Click("continue",mode);
                    var templates=await Page<TemplateSheet>();
                    var t=Assert.IsType<TemplateSheet>(templates.Panel.Sheet);
                    Assert.Null(t.Default);
                    Click("slot/1",templates);
                    var notice=await Page<CreationPrompt>();
                    Click("ok",notice);
                    await Until(()=>shell.Modal==templates,"Возврат к шаблонам");
                    Assert.Equal("slot/1",templates.Panel.Focused);
                    Click("empty",templates);
                    Capture("preview",templates);
                    Assert.True(t.Visual);
                    Click("advanced",templates);
                    await Until(()=>templates.Panel.View.PixelHeight>478*dpi/96,"Раскрытие лицензий");
                    void Scroll(int steps)=>templates.Input(new(WindowAction.Wheel,X:140,Y:120,Steps:steps));
                    Scroll(-20);
                    Capture("licenses",templates);
                    templates.Input(new(WindowAction.Key,WindowKey.Tab));
                    Assert.Equal("license/0",templates.Panel.Focused);
                    templates.Input(new(WindowAction.Key,WindowKey.Tab,Shift:true));
                    Assert.Equal("advanced",templates.Panel.Focused);
                    for(int i=8;i>=0;i--)
                    {
                        Click("license/"+i,templates);
                        Assert.Equal(i,t.License);
                        Assert.Equal(ProjectLicenses.Cards[i].RequiresHolder,t.RequiresHolder);
                        Assert.Equal(t.RequiresHolder,t.Default==null);
                    }
                    await Until(()=>templates.Panel.View.PixelHeight==(width==1100 ? 520 : t.DesiredHeight)*dpi/96,"Высота шаблонов");
                    Scroll(-20);
                    Assert.Equal(width==1100,t.Offset>0);
                    Type(templates,"holder","Мира");
                    Assert.NotNull(t.Default);
                    var handle=templates.Handle;
                    await Task.Run(()=>
                    {
                        var window=AutomationElement.FromHandle(handle);
                        var item=window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"holder"));
                        Assert.Equal("Мира",((ValuePattern)item.GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
                    });
                    Capture("holder",templates);
                    Click("confirm",templates);
                    var config=await Page<SetupSheet>();
                    var draft=Assert.IsType<SetupSheet>(config.Panel.Sheet);
                    Click("size/7",config);
                    Type(config,"width","0");
                    Click("palette/1",config);
                    Click("create",config);
                    await Until(()=>draft.Error!="","Размер");
                    Assert.Same(config,shell.Modal);
                    Capture("invalid",config);
                    Type(config,"width","1366");
                    Type(config,"height","768");
                    Click("back",config);
                    templates=await Page<TemplateSheet>();
                    Assert.Equal("Мира",t.Holder.Text);
                    Assert.True(t.Expanded);
                    Click("back",templates);
                    mode=await Page<AuthoringSheet>();
                    if(width==1100) Click("code",mode);
                    Click("continue",mode);
                    templates=await Page<TemplateSheet>();
                    Click("empty",templates);
                    Click("confirm",templates);
                    config=await Page<SetupSheet>();
                    Assert.Same(draft,config.Panel.Sheet);
                    Assert.Equal("1366",draft.Width.Text);
                    Click("api",config);
                    config.Input(new(WindowAction.Key,WindowKey.End));
                    config.Input(new(WindowAction.Key,WindowKey.Enter));
                    Click("fps",config);
                    config.Input(new(WindowAction.Key,WindowKey.Home));
                    config.Input(new(WindowAction.Key,WindowKey.Enter));
                    Capture("setup",config);
                    Click("create",config);
                    prompt=await Page<CreationPrompt>();
                    Capture("collision",prompt);
                    Assert.Equal(before,File.ReadAllText(old));
                    Type(prompt,"name","Весна");
                    Click("ok",prompt);
                    config=await Page<SetupSheet>();
                    Assert.Same(draft,config.Panel.Sheet);
                    string blocked=storage.Write("blocked.txt","x");
                    workspace.ShellProfile.ProjectsStoragePath=blocked;
                    Click("create",config);
                    await Until(()=>draft.Error!="","Отказ записи");
                    Assert.Same(config,shell.Modal);
                    Assert.False(Directory.Exists(target));
                    workspace.ShellProfile.ProjectsStoragePath=width==1500?"":storage.Root;
                    Click("create",config);
                    if(width==1500)
                    {
                        var folder=await Page<CreationPrompt>();
                        Assert.Equal("Хранилище проектов",folder.Panel.Sheet!.Title);
                        Type(folder,"name","Проекты");
                        Capture("storage",folder);
                        Click("ok",folder);
                        target=Path.Combine(storage.Root,"Проекты","Весна");
                    }
                    await Finish();
                    Assert.Equal(target,workspace.Session.Project?.Path);
                    Assert.Equal(GraphicsSettings.Apis.Last().Value,workspace.Session.Project!.Engine.Performance.Graphics.Api);
                    Assert.Equal(GraphicsSettings.FrameRates.First().Value,workspace.Session.Project.Engine.Performance.Graphics.MaxFps);
                    Assert.Equal(1366,workspace.Session.Project.Engine.Window.Width);
                    Assert.Equal("ocean",workspace.Session.Project.Engine.Theme.Palette);
                    Assert.True(File.Exists(Path.Combine(target,"game","scenes",width==1100?"main.krl":"main.knegraph")));
                    var readme=File.ReadAllText(Path.Combine(target,"README.txt"));
                    Assert.Contains("Мира",readme);
                    Assert.Contains("Permission is hereby granted",readme);
                    Assert.Equal(before,File.ReadAllText(old));

                    // Continue R13 on the newly created project. A fresh host would
                    // lose the editor selection and hide stale report identities.
                    async Task Files()
                    {
                        if(!shell.Active) await workspace.ShellCommandAsync("navigation.files");
                        await shell.SyncAsync();
                        Assert.True(shell.Enabled,shell.Fallback);
                        Assert.Equal(target,workspace.Session.Project?.Path);
                    }
                    await Files();
                    string destination=Path.Combine(target,"game","scenes","review.krl");
                    async Task<BrowserHost> Import()
                    {
                        Begin("import");
                        Click("format/7",await Page<ImportPicker>());
                        return await Page<ScriptReviewSheet>();
                    }
                    Click("cancel",await Import());
                    await Finish();
                    Assert.False(File.Exists(destination));
                    var review=await Import();
                    Type(review,"code","function review()\n show_character('absent.png')\nend");
                    Click("save",review);
                    Click("ok",await Page<CreationPrompt>());
                    await Finish();
                    Assert.Equal(sourceText,File.ReadAllText(source));
                    Assert.Equal(destination,workspace.Session.ActiveDocument?.FilePath);
                    await Files();
                    Begin("debug.analyze");
                    await Finish();
                    var report=Assert.IsType<AnalysisPage>(host.Panel.Analysis);
                    int issue=Array.FindIndex(report.Rows,r=>r.Code=="KNE302" && r.Location.EndsWith("review.krl:2"));
                    Assert.True(issue>=0,string.Join(", ",report.Rows.Select(r=>r.Code+" "+r.Location)));
                    Capture("analysis");
                    Begin($"finding/{report.Id}/{issue}");
                    await Finish();
                    Assert.Equal(destination,workspace.Session.ActiveDocument?.FilePath);
                    var editor=workspace.BrowserEditor.CodeEditor;
                    Assert.Equal(editor.Document.GetLineByNumber(2).Offset,editor.CaretIndex);
                    editor.Text="function review()\n d(nil,'"+new string('я',510)+"')\nend";
                    await Files();
                    Begin("debug.analyze");
                    await Finish();
                    var updated=Assert.IsType<AnalysisPage>(host.Panel.Analysis);
                    Assert.NotEqual(report.Id,updated.Id);
                    Assert.DoesNotContain(updated.Rows,r=>r.Code=="KNE302");
                    Begin("dismiss/"+updated.Id);
                    await Finish();
                    var options=new ProjectBuildSettings { GameId=Guid.NewGuid().ToString("N"),
                        ReleasePath=Path.Combine(storage.Root,"release"),TestPath=Path.Combine(storage.Root,"test"),
                        ReleaseMode="framework_dependent",SaveLocation="local" };
                    await ProjectBuildSettingsStore.SaveAsync(target,options);
                    Begin("debug.build");
                    var check=await Page<ReleaseSheet>();
                    Assert.True(((ReleaseSheet)check.Panel.Sheet!).CanBuild,workspace.OperationStatus.Text);
                    Click("continue",check);
                    await Until(()=>shell.Modal==null && Directory.Exists(options.ReleasePath) &&
                        Directory.EnumerateDirectories(options.ReleasePath,".kne-build-*").Any(),"export started");
                    Click("cancel");
                    await Finish();
                    Assert.Empty(Directory.GetFileSystemEntries(options.ReleasePath));
                    Assert.Contains("отменена",workspace.OperationStatus.Text);
                    Assert.DoesNotContain("absent.png",File.ReadAllText(destination));
                    Assert.Equal(before,File.ReadAllText(old));
                }
                finally
                {
                    for(int i=0;i<80 && !pending.IsCompleted;i++)
                    {
                        shell.Modal?.Input(new(WindowAction.Close));
                        await Task.Delay(15);
                    }
                    await Finish();
                }
            }
            finally
            {
                shell?.Dispose();
                if (workspace is { ShellClosed:false }) await WorkspaceTabsTests.Cleanup(workspace);
            }
        }
    });
}
#endif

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
    public Task ServiceRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var storage = new TempProject();
            string root=storage.ProjectPath;
            string? link=null;
            string? document=null;
            bool failLink=true;
            var store=new UserSettingsStore(Path.Combine(storage.Root,"profile","settings.json"));
            await store.SaveAsync(new UserSettings { ProjectsStoragePath=storage.Root, RecentProjects=[root],Hotkeys=new(){["general.help"]="F1"},Theme=width==1500?"light":"kne",
                Editor=new() { Startup="home",StartupProject=root,AutosaveMinutes=0, BackupMinutes=0, Toasts=false } });
            string plugin=Path.Combine(storage.Root,"sample.lua");
            string csharp=Path.Combine(storage.Root,"extra.cs");
            string? opened=null;
            string[]? pick=null;
            var factory = new EditorWindowFactory { Settings=store,
                OpenScript=start=>opened=start.FileName+" "+start.Arguments+" "+string.Join(" ",start.ArgumentList) };
            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var role = new EditorRole(factory);
            MainWindow workspace = null!;
            WorkspaceHost shell = null!;
            try
            {
                var starting=role.OpenShellAsync(w => workspace=w,_ => Assert.Fail(),w =>
                {
                    w.HelpDocumentDirectory=Path.Combine(storage.Root,"guide");
                    w.OpenHelpDocument=path=>document=path;
                    // Exercise the combined composition: opening one family
                    // of forms must not change the owner of the next family.
                    shell = new(w,false,useHelp:true,useSettings:true,useBreaks:true,useCreation:true,
                        useProjectParameters:true,useSceneParameters:true,transfers:TransferScreens.All)
                    {
                        MinimumDialog=width==1100,
                        PickPlugins=()=>pick,NewPluginPath=ext=>ext==".lua"?plugin:csharp,
                        OpenRepository=url=>
                        {
                            if(failLink) throw new System.ComponentModel.Win32Exception("Ошибка открытия ссылки");
                            link=url;
                        }
                    };
                    return shell.StartAsync(() => new(display,api,w,view){SimulationDpi=dpi});
                });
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
                    Save($"service-{api}-{width}-{stage}",BitmapSource.Create(v.PixelWidth,v.PixelHeight,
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
                async Task<BrowserHost> Page<T>(BrowserHost? previous=null) where T:FormSheet
                {
                    await Until(()=>shell.Modal!=previous && shell.Modal?.Panel.Sheet is T,typeof(T).Name);
                    Assert.False(shell.Enabled);
                    return shell.Modal!;
                }

                async Task Finish() => await pending.WaitAsync(TimeSpan.FromSeconds(15));
                async Task Command(string name)
                {
                    Begin(name);
                    await Finish();
                }
                try
                {
                    async Task Accessible(BrowserHost target,string key,string title,bool enabled=true,ControlType? role=null)
                    {
                        var handle=target.Handle;
                        await Task.Run(()=>
                        {
                            var element=AutomationElement.FromHandle(handle).FindFirst(TreeScope.Descendants,
                                new PropertyCondition(AutomationElement.AutomationIdProperty,key));
                            Assert.NotNull(element);
                            Assert.Equal(title,element.Current.Name);
                            Assert.Equal(enabled,element.Current.IsEnabled);
                            if(role!=null) Assert.Equal(role,element.Current.ControlType);
                        });
                    }
                    var clock=workspace.SessionClock;
                    var strict=new EditorPreferences { BreakReminders=true,StrictBreak=true,BreakDuration=10 };
                    async Task ModalBreak(BrowserHost owner,bool expire=false)
                    {
                        var sheet=owner.Panel.Sheet;
                        var focus=owner.Panel.Focused;
                        Assert.True(clock.Advance(TimeSpan.FromHours(1),strict));
                        var pause=await Page<BreakSheet>(owner);
                        var timer=Assert.IsType<BreakSheet>(pause.Panel.Sheet);
                        Assert.Equal("minimize",pause.Panel.Focused);
                        Assert.False(owner.Enabled!());
                        Assert.False(host.Enabled!());
                        owner.Input(new(WindowAction.Close));
                        owner.Input(new(WindowAction.Text,Text:"лишний ввод"));
                        pause.Input(new(WindowAction.Close));
                        pause.Input(new(WindowAction.Key,WindowKey.Escape));
                        Assert.False(owner.Closed || pause.Closed);
                        Assert.True(clock.IsOnBreak);
                        if(expire)
                        {
                            Click("minimize",pause);
                            host.Restore();
                            host.Pump();
                            Assert.Same(pause,shell.Modal);
                            Assert.True(clock.IsOnBreak);
                        }
                        pause.Input(new(WindowAction.Key,WindowKey.Tab){Shift=true});
                        Assert.Equal("finish",pause.Panel.Focused);
                        await Accessible(pause,"finish","Снять досрочно",role:ControlType.Button);
                        var before=timer.Countdown;
                        clock.Advance(TimeSpan.FromMinutes(2),strict);
                        await Until(()=>timer.Countdown!=before,"countdown");
                        if(expire)
                        {
                            Capture("modal-break",pause);
                            clock.Advance(TimeSpan.FromMinutes(10),strict);
                        }
                        else pause.Input(new(WindowAction.Key,WindowKey.Enter));
                        await Until(()=>shell.Modal==owner,"restore dialog");
                        Assert.False(clock.IsOnBreak);
                        Assert.True(owner.Enabled!());
                        Assert.Same(sheet,owner.Panel.Sheet);
                        Assert.Equal(focus,owner.Panel.Focused);
                    }
                    void StartBreak()
                    {
                        Assert.True(clock.Advance(TimeSpan.FromHours(1),strict));
                        host.Pump();
                        Assert.False(shell.Enabled);
                        Assert.IsType<BreakSheet>(host.Panel.Sheet);
                        Assert.Equal("minimize",host.Panel.Focused);
                    }
                    host.Panel.Focus("general.help");
                    StartBreak();
                    Capture("break");
                    await Accessible(host,"finish","Снять досрочно",role:ControlType.Button);
                    Click("minimize");
                    host.Restore();
                    host.Pump();
                    Assert.IsType<BreakSheet>(host.Panel.Sheet);
                    host.Input(new(WindowAction.Key,WindowKey.Escape));
                    Assert.True(clock.IsOnBreak);
                    host.Input(new(WindowAction.Key,WindowKey.Tab));
                    Assert.Equal("finish",host.Panel.Focused);
                    host.Input(new(WindowAction.Key,WindowKey.Enter));
                    host.Pump();
                    Assert.False(clock.IsOnBreak);
                    Assert.Equal("general.help",host.Panel.Focused);
                    Begin("general.help");
                    var help=await Page<HelpSheet>();
                    Assert.Equal("guide",help.Panel.Focused);
                    Capture("help",help);
                    Click("about",help);
                    await Until(()=>help.Panel.View.PixelHeight>220*dpi/96,"about");
                    Assert.Equal("back",help.Panel.Focused);
                    Capture("about",help);
                    await Accessible(help,"version","Версия "+AboutKne.Version);
                    await Accessible(help,"repository",AboutKne.Repository[8..],role:ControlType.Hyperlink);
                    host.Input(new(WindowAction.Key,WindowKey.Escape));
                    Assert.Same(help,shell.Modal);
                    Click("repository",help);
                    var error=await Page<NoticeSheet>();
                    await ModalBreak(error);
                    Assert.False(help.Enabled!());
                    Click("ok",error);
                    await Until(()=>shell.Modal==help && help.Enabled?.Invoke()==true,"repository error");
                    Assert.Equal("repository",help.Panel.Focused);
                    failLink=false;
                    Click("repository",help);
                    await Until(()=>link==AboutKne.Repository,"repository");
                    Click("back",help);
                    await Until(()=>help.Panel.View.PixelHeight==118*dpi/96,"back");
                    Assert.Equal("about",help.Panel.Focused);
                    Click("tutorials",help);
                    await Finish();
                    var sheet=Assert.IsType<TutorialsSheet>(host.Panel.Sheet);
                    Assert.Null(sheet.Selected);
                    Assert.Null(workspace.Session.Project);
                    Capture("catalog");
                    Click("topic/0");
                    Assert.NotNull(sheet.Selected);
                    Click("mira");
                    Capture("lesson");
                    Assert.True(sheet.Mira);
                    Click("graph");
                    Assert.Equal("knegraph",sheet.Selected.Files[0].Title);
                    Assert.True(sheet.Mira);
                    await Accessible(host,"mira","Отображать Миру как гида",role:ControlType.CheckBox);
                    await Accessible(host,"graph","Визуальные ноды",role:ControlType.RadioButton);
                    Assert.True(Assert.Single(host.Panel.Frame.Nodes,n=>n.Key=="topic/1").Semantics.Disabled);
                    Capture("graph");
                    Begin("start");
                    var info=await Page<NoticeSheet>();
                    await Accessible(info,"message",TutorialCatalog.UnavailableMessage);
                    info.Input(new(WindowAction.Key,WindowKey.Escape));
                    await Finish();
                    Assert.Equal("start",host.Panel.Focused);
                    await Command("home");
                    Assert.Equal("general.help",host.Panel.Focused);
                    Begin("general.help");
                    help=await Page<HelpSheet>();
                    Click("tutorials",help);
                    await Finish();
                    Assert.Same(sheet,host.Panel.Sheet);
                    Assert.True(sheet.Mira && sheet.Graph);
                    Assert.Equal("graph",host.Panel.Focused);
                    host.Input(new(WindowAction.Key,WindowKey.Escape));
                    await shell.SyncAsync();
                    Assert.Null(host.Panel.Sheet);
                    Begin("general.help");
                    help=await Page<HelpSheet>();
                    help.Input(new(WindowAction.Key,WindowKey.Enter));
                    await Finish();
                    Assert.True(File.Exists(document),workspace.OperationStatus.Text);
                    await Command("general.settings");
                    var form=Assert.IsType<SettingsSheet>(host.Panel.Sheet);
                    Begin("keysOpen");
                    var keys=await Page<HotkeySheet>();
                    Click("filter",keys);
                    keys.Input(new(WindowAction.Text,Text:"Сохранить текущий"));
                    await ModalBreak(keys,true);
                    Assert.Equal("Сохранить текущий",((HotkeySheet)keys.Panel.Sheet!).Draft.Query);
                    Click("reject",keys);
                    await Finish();
                    Assert.Equal("keysOpen",host.Panel.Focused);
                    // Closing one modal must not leak its text or focus into
                    // the next copy of the same form.
                    Begin("keysOpen");
                    keys=await Page<HotkeySheet>();
                    Assert.Empty(((HotkeySheet)keys.Panel.Sheet!).Draft.Query);
                    Click("reject",keys);
                    await Finish();
                    for(int i=0;i<3;i++) Click("next");
                    Assert.Equal(3,form.Page);
                    async Task Create(string extension)
                    {
                        Begin("createPlugin");
                        await Until(()=>shell.Modal?.Panel.Sheet is PluginLanguageSheet,"language");
                        Assert.Equal(".cs",shell.Modal!.Panel.Focused);
                        Click(extension,shell.Modal);
                        await Finish();
                    }
                    await Command("addPlugin");
                    Assert.Empty(form.Plugins!.Rows);
                    Begin("createPlugin");
                    var language=await Page<PluginLanguageSheet>();
                    await ModalBreak(language);
                    language.Input(new(WindowAction.Key,WindowKey.Escape));
                    await Finish();
                    Assert.Empty(form.Plugins.Rows);
                    Assert.False(File.Exists(csharp));
                    await Create(".lua");
                    Assert.Contains(plugin,opened);
                    Assert.Single(form.Plugins.Rows);
                    var original=File.ReadAllBytes(plugin);
                    await Create(".lua");
                    Assert.Single(form.Plugins.Rows);
                    Assert.Equal(original,File.ReadAllBytes(plugin));
                    await Command("reload");
                    Assert.Contains("Сохраните",form.Status);
                    await Command("test");
                    Assert.Contains("успешно",form.Status);
                    Capture("test");
                    StartBreak();
                    var time=clock.WorkTime;
                    clock.Advance(TimeSpan.FromMinutes(3),strict);
                    host.Pump();
                    Assert.Equal(time,clock.WorkTime);
                    Assert.Equal(clock.Countdown,((BreakSheet)host.Panel.Sheet!).Countdown);
                    clock.Advance(TimeSpan.FromMinutes(10),strict);
                    host.Pump();
                    Assert.Same(form,host.Panel.Sheet);
                    Assert.Equal("test",host.Panel.Focused);
                    Assert.Single(form.Plugins.Rows);
                    await Command("toggle");
                    await Create(".cs");
                    Assert.Contains(csharp,opened);
                    Click("sandbox/1");
                    await Command("test");
                    Assert.Contains("доверенный",form.Status);
                    await Command("removeCard");
                    Assert.True(File.Exists(csharp));
                    pick=[csharp,Path.Combine(storage.Root,"missing.lua")];
                    await Command("addPlugin");
                    Assert.Single(form.Plugins.Rows);
                    pick=[csharp,csharp];
                    await Command("addPlugin");
                    Assert.Equal(2,form.Plugins.Rows.Length);
                    await Command("toggle");
                    using(File.Open(store.SettingsPath,FileMode.Open,FileAccess.Read,FileShare.None))
                        await Command("save");
                    Assert.Empty(workspace.ShellProfile.ApplicationPlugins);
                    Assert.Equal(2,form.Plugins.Rows.Length);
                    await Command("save");
                    Assert.True(shell.Enabled,shell.PluginReason);
                    Assert.Equal(2,workspace.ShellProfile.DisabledApplicationPlugins.Count);
                    await Command("reloadAll");
                    Assert.Empty(form.Status);
                    Capture("plugins");
                    await Command("removePlugin");
                    await Command("back");
                    await Command("general.settings");
                    form=Assert.IsType<SettingsSheet>(host.Panel.Sheet);
                    for(int i=0;i<3;i++) Click("next");
                    Assert.Equal(2,form.Plugins!.Rows.Length);
                    await Command("plugin/0");
                    opened=null;
                    await Command("source");
                    Assert.Contains(plugin,opened);
                    await Command("back");
                    Begin("new");
                    Click("cancel",await Page<CreationPrompt>());
                    await Finish();
                    Assert.Equal("new",host.Panel.Focused);
                    document=null;
                    await Command("recent/"+root);
                    async Task CancelDialog<T>(string action) where T:FormSheet
                    {
                        Begin(action);
                        var dialog=await Page<T>();
                        Click("cancel",dialog);
                        await Finish();
                        Assert.True(shell.Enabled,shell.Fallback);
                        Assert.Equal(action,host.Panel.Focused);
                    }
                    await CancelDialog<ProjectSheet>("project");
                    await CancelDialog<SceneSheet>("scene");
                    await CancelDialog<TranslationSheet>("translations");
                    host.Input(new(WindowAction.Key){ScanCode=58});
                    await shell.SyncAsync();
                    Assert.True(File.Exists(document));
                    await Command("home");
                    await Command("general.settings");
                    form=Assert.IsType<SettingsSheet>(host.Panel.Sheet);
                    for(int i=0;i<3;i++) Click("next");
                    await Command("plugin/0");
                    await Command("toggle");
                    await Command("save");
                    Assert.Equal([plugin],workspace.ShellProfile.ActiveApplicationPlugins);
                    Assert.Null(shell.Fallback);
                    Assert.False(shell.Active);
                    Assert.True(workspace.IsVisible);
                    Assert.StartsWith("unknown-v1:",shell.PluginReason);
                }
                finally
                {
                    workspace.SessionClock.EndBreak();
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

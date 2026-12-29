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
    public Task ParameterRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var storage = new TempProject();
            using var fixture = new CompatibilityProject("D");
            string root = Path.Combine(storage.Root,"D");
            foreach (string file in Directory.EnumerateFiles(fixture.Root,"*",SearchOption.AllDirectories))
            {
                string target = Path.Combine(root,Path.GetRelativePath(fixture.Root,file));
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(file,target);
            }
            var store = new UserSettingsStore(Path.Combine(storage.Root,"profile","settings.json"));
            string sample=Path.Combine(root,"game","scenes","extra.krl");
            File.WriteAllText(sample,"function extra() end");
            if (width==1500) File.WriteAllText(Path.Combine(root,"effect.kneshader"),ShaderGraphCompiler.Create().Serialize());
            string projectPath=Path.Combine(root,"project.json");
            string scenePath=Path.Combine(root,"engine","scene-performance.json");
            if (!File.Exists(scenePath)) File.WriteAllText(scenePath,"{}");
            await store.SaveAsync(new UserSettings { ProjectsStoragePath=storage.Root, RecentProjects=[root],
                Editor=new() { AutosaveMinutes=0, BackupMinutes=0, Toasts=false } });
            var factory = new EditorWindowFactory { Settings=store };
            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var role = new EditorRole(factory);
            MainWindow workspace = null!;
            WorkspaceHost shell = null!;
            try
            {
                Assert.True(await role.OpenShellAsync(w => workspace=w,_ => Assert.Fail(),w =>
                {
                    shell = new(w,false,useProjectParameters:true,useSceneParameters:true) { MinimumDialog=width==1100 };
                    return shell.StartAsync(() => new(display,api,w,view));
                }));
                Assert.Null(shell.Fallback);
                Assert.True(shell.Enabled);
                var host = shell.Host;
                void Click(string key,BrowserHost? target=null)
                {
                    target ??= host;
                    var r = Assert.Single(target.Panel.Frame.Nodes,n=>n.Key==key).Visible;
                    Assert.False(r.IsEmpty,key);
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
                    Save($"parameters-{api}-{(width==1100?740:780)}-{stage}",BitmapSource.Create(v.PixelWidth,v.PixelHeight,
                        dpi,dpi,PixelFormats.Bgra32,null,pixels,4*v.PixelWidth));
                }
                async Task Command(string name)
                {
                    Click(name);
                    await shell.SyncAsync();
                    Assert.True(shell.Enabled,shell.Fallback);
                }
                async Task Until(Func<bool> done,string reason)
                {
                    for(int i=0;i<400 && !done();i++) await Task.Delay(10);
                    Assert.True(done(),reason+" / "+shell.Fallback);
                }

                // Keep the dispatcher pumping while the workspace awaits a modal result.
                async Task Run<T>(string id,Func<BrowserHost,T,Task> edit) where T:ParameterSheet
                {
                    Click(id);
                    var pending=shell.SyncAsync();
                    try
                    {
                        await Until(()=>shell.Modal?.Panel.Sheet is T || pending.IsCompleted,id);
                        if(pending.IsCompleted) await pending;
                        var child=Assert.IsType<BrowserHost>(shell.Modal);
                        Assert.False(shell.Enabled);
                        await edit(child,Assert.IsType<T>(child.Panel.Sheet));
                        // Resume at the end of the command. Polling its result
                        // allowed an unrelated later watcher tick to run first.
                        await pending.WaitAsync(TimeSpan.FromSeconds(4));
                    }
                    finally
                    {
                        for(int i=0;i<100 && !pending.IsCompleted;i++)
                        {
                            shell.Modal?.Input(new(WindowAction.Close));
                            await Task.Delay(12);
                        }
                        await pending.WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    Assert.True(shell.Enabled,$"{id}: active={shell.Active} busy={workspace.ShellBusy} "+
                        $"refresh={workspace.ProjectRefresh.Status} ready={host.Binding.Ready} {shell.Fallback}");
                    Assert.Equal(id,host.Panel.Focused);
                }
                void Replace(BrowserHost child,string key,string text)
                {
                    Click(key,child);
                    child.Input(new(WindowAction.Key){Control=true,Shortcut='A'});
                    child.Input(new(WindowAction.Text,Text:text));
                    Assert.Equal(text,((ParameterSheet)child.Panel.Sheet!).Input(key));
                }
                void Select(BrowserHost child,string key,string match)
                {
                    var item=((ParameterSheet)child.Panel.Sheet!).Get<ChoiceValue>(key);
                    int index=match=="" ? item.Options.Length-1 : Array.FindIndex(item.Options,
                        label=>label.Contains(match,StringComparison.OrdinalIgnoreCase));
                    Assert.True(index>=0,string.Join(", ",item.Options));
                    Click(key,child);
                    child.Input(new(WindowAction.Key,WindowKey.Home));
                    for(int i=0;i<index;i++) child.Input(new(WindowAction.Key,WindowKey.Down));
                    child.Input(new(WindowAction.Key,WindowKey.Enter));
                }
                async Task Reject(BrowserHost child,ParameterSheet form,string? locked=null)
                {
                    Assert.Empty(form.Status);
                    using var file=locked==null ? null : File.Open(locked,FileMode.Open,FileAccess.Read,FileShare.None);
                    Click("save",child);
                    await Until(()=>form.Status!="","Ошибка записи "+locked);
                    Assert.Same(child,shell.Modal);
                }

                await Command("recent/"+root);
                var original=File.ReadAllBytes(projectPath);
                await Run<ProjectSheet>("project",async (child,s)=>
                {
                    Click("limitCache",child);
                    Assert.Equal(s.On("limitCache"),s.Fields["cache"].Enabled);
                    Click("next",child);
                    Click("danger",child);
                    await Until(()=>s.Danger,"Danger Zone");
                    foreach(string action in new[]{"reset","clear","reportsDelete","delete"})
                    {
                        Click(action,child);
                        await Until(()=>shell.Modal?.Panel.Sheet is ParameterQuestion,action);
                        var question=shell.Modal!;
                        Assert.Equal("no",question.Panel.Focused);
                        if(action=="delete")
                        {
                            Capture("confirm",question);
                            Click("yes",question);
                        }
                        else question.Input(new(WindowAction.Key,WindowKey.Escape));
                        await Until(()=>shell.Modal==child,action);
                        Assert.Equal(action,child.Panel.Focused);
                    }
                    await Until(()=>s.Remaining==72,"Подтверждение");
                    Click("delete",child);
                    await Until(()=>s.Remaining==71,"Счётчик");
                    Capture("danger",child);
                    Click("next",child);
                    Assert.Equal(0,s.Remaining);
                    Click("cancel",child);
                });
                Assert.Equal(original,File.ReadAllBytes(projectPath));
                await Run<ProjectSheet>("project",async (child,s)=>
                {
                    Select(child,"resolution","");
                    Assert.Equal("custom",s.Value("resolution"));
                    Replace(child,"width","1280");
                    Replace(child,"height","720");
                    Click("record",child);
                    await Until(()=>s.Recording,"Назначение клавиш");
                    child.Input(new(WindowAction.Key){ScanCode=61});
                    Assert.Equal("F4",s.Input("shortcut"));
                    Select(child,"start","Iris");
                    Select(child,"startDir","К центру");
                    Select(child,"proxy","SkiaSharp");
                    Assert.True(s.Fields["backend"].Enabled);
                    Capture("project1",child);
                    Click("next",child);
                    Select(child,"interval","");
                    Assert.True(s.Fields["actions"].Enabled);
                    Replace(child,"actions","7");
                    Replace(child,"music","game/missing.ogg");
                    await Reject(child,s);
                    Replace(child,"music","");
                    Capture("project2",child);
                    Click("next",child);
                    Assert.Equal("wpf",s.Value("buildShell"));
                    Assert.Equal("Оболочка сборки",s.Fields["buildShell"].Name);
                    Select(child,"buildShell","Lidara.UI");
                    Assert.Equal("lidara",s.Value("buildShell"));
                    var projectHandle = child.Handle;
                    await Task.Run(() =>
                    {
                        var window = AutomationElement.FromHandle(projectHandle);
                        var selector = window.FindFirst(TreeScope.Descendants,
                            new PropertyCondition(AutomationElement.AutomationIdProperty, "buildShell"));
                        Assert.NotNull(selector);
                        Assert.Equal("Оболочка сборки", selector.Current.Name);
                        Assert.Equal(ControlType.ComboBox, selector.Current.ControlType);
                        Assert.True(selector.Current.IsEnabled && selector.Current.IsKeyboardFocusable);
                        var selectedOption = (ValuePattern)selector.GetCurrentPattern(ValuePattern.Pattern);
                        Assert.Equal("Lidara.UI", selectedOption.Current.Value);
                        Assert.True(selectedOption.Current.IsReadOnly);
                    });
                    Select(child,"releaseMode","Framework-Dependent");
                    Assert.Contains(".NET Runtime 11 x64",s.ReleaseHint);
                    Assert.DoesNotContain("Desktop",s.ReleaseHint);
                    Select(child,"releaseMode","Portable");
                    Assert.Equal("local",s.Value("saveLocation"));
                    Select(child,"releaseMode","MSIX");
                    Assert.False(s.Fields["saveLocation"].Enabled);
                    Assert.Equal("appdata",s.Value("saveLocation"));
                    Capture("project3",child);
                    Click("next",child);
                    Replace(child,"metadata.name","Весна");
                    var handle=child.Handle;
                    await Task.Run(()=>
                    {
                        var window=AutomationElement.FromHandle(handle);
                        var item=window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"metadata.name"));
                        Assert.Equal("Весна",((ValuePattern)item.GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
                    });
                    string rest=s.Input("additional");
                    var json=s.Get<TextValue>("additional");
                    Assert.Equal(0,json.Offset);
                    if (width==1100)
                    {
                        var bounds=Assert.Single(child.Panel.Frame.Nodes,n=>n.Key=="additional").Visible;
                        child.Input(new(WindowAction.Wheel,X:bounds.X+4,Y:bounds.Y+4,Steps:-1));
                        Assert.True(json.Offset>0);
                    }
                    Replace(child,"game_info.description","Лето");
                    child.Input(new(WindowAction.Key,WindowKey.Enter));
                    child.Input(new(WindowAction.Text,Text:"и весна"));
                    Assert.Equal("Лето\nи весна",s.Input("game_info.description"));
                    Replace(child,"additional","{");
                    await Reject(child,s);
                    Capture("projectError",child);
                    Replace(child,"additional",rest);
                    await Reject(child,s,projectPath);
                    Assert.Equal("Весна",s.Input("metadata.name"));
                    Replace(child,"metadata.author","Мира");
                    Capture("project4",child);
                    Click("save",child);
                });
                await Run<ProjectSheet>("project",(child,s)=>
                {
                    Assert.Equal("Весна",s.Input("metadata.name"));
                    Assert.Equal("Лето\nи весна",s.Input("game_info.description"));
                    Assert.Equal("F4",s.Input("shortcut"));
                    Assert.Equal("out",s.Value("startDir"));
                    Assert.Equal("7",s.Input("actions"));
                    Assert.Equal("lidara",s.Value("buildShell"));
                    Assert.Equal("msix",s.Value("releaseMode"));
                    child.Input(new(WindowAction.Key,WindowKey.Escape));
                    return Task.CompletedTask;
                });
                original=File.ReadAllBytes(projectPath);
                var before=File.ReadAllBytes(scenePath);
                await Run<SceneSheet>("scene",(child,s)=>
                {
                    Assert.False(s.Ready);
                    Capture("empty",child);
                    Select(child,"scene","extra");
                    Replace(child,"name","Черновик");
                    Click("cancel",child);
                    return Task.CompletedTask;
                });
                Assert.Equal(original,File.ReadAllBytes(projectPath));
                Assert.Equal(before,File.ReadAllBytes(scenePath));
                await Run<SceneSheet>("scene",async (child,s)=>
                {
                    Select(child,"scene","extra");
                    Assert.True(s.Ready);
                    Assert.NotEqual("Черновик",s.Input("name"));
                    Replace(child,"name","Весеннее утро");
                    Replace(child,"function","spring");
                    child.Input(new(WindowAction.Key,WindowKey.Tab));
                    Assert.Equal("inherit",child.Panel.Focused);
                    child.Input(new(WindowAction.Key,WindowKey.Tab,Shift:true));
                    Assert.Equal("function",child.Panel.Focused);
                    Click("inherit",child);
                    Assert.True(s.Fields["width"].Enabled);
                    Capture("scene1",child);
                    Click("next",child);
                    Click("defaultVolume",child);
                    Assert.True(s.Fields["volume"].Enabled);
                    Click("volume",child);
                    child.Input(new(WindowAction.Key,WindowKey.Left));
                    Assert.Equal(49,s.Get<SliderValue>("volume").Value);
                    Select(child,"entry","Свой эффект");
                    Select(child,"exit","Свой эффект");
                    Capture("custom",child);
                    if (width==1500) Select(child,"entryShader","effect.kneshader");
                    else
                    {
                        Click("entryShader",child);
                        child.Input(new(WindowAction.Key,WindowKey.Down));
                        Select(child,"entry","fade");
                    }
                    Select(child,"exit","Нет");
                    Select(child,"entryDuration","1.5");
                    Assert.Equal("1.5",s.Input("entryTime"));
                    Assert.True(s.Fields["entryTime"].Enabled);
                    Capture("scene2",child);
                    Click("next",child);
                    Click("saves",child);
                    Assert.False(s.Fields["autosave"].Enabled);
                    Capture("scene3",child);
                    Click("next",child);
                    Replace(child,"state","{");
                    string selection=s.Value("scene");
                    Select(child,"scene","main");
                    Assert.Equal(selection,s.Value("scene"));
                    Assert.NotEmpty(s.Status);
                    Assert.Equal("{",s.Input("state"));
                    Capture("sceneError",child);
                    Replace(child,"state","{\"утро\":1}");
                    await Reject(child,s,scenePath);
                    Assert.Contains("function extra()",File.ReadAllText(sample));
                    Assert.Equal("Весеннее утро",s.Input("name"));
                    Replace(child,"state","{\"утро\":2}");
                    Capture("scene4",child);
                    Click("save",child);
                });
                await Run<SceneSheet>("scene",(child,s)=>
                {
                    Select(child,"scene","extra");
                    Assert.Equal("Весеннее утро",s.Input("name"));
                    Assert.Equal(original,File.ReadAllBytes(projectPath));
                    Assert.Contains("function spring()",File.ReadAllText(sample));
                    Assert.Equal("spring",s.Input("function"));
                    Assert.Equal(width==1500?"custom":"fade",s.Value("entry"));
                    Assert.Equal(49,s.Get<SliderValue>("volume").Value);
                    Assert.False(s.On("defaultVolume"));
                    Assert.False(s.On("saves"));
                    Assert.Contains("2",s.Input("state"));
                    Click("cancel",child);
                    return Task.CompletedTask;
                });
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

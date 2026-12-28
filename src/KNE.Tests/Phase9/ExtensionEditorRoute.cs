// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase8;
using Lidara.UI.Core;
using Xunit;
using System.Text;
using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using System.Runtime.Loader;
using KNE.Plugins.Sdk;
using KNE.Plugins.Sdk.Lidara;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private const string EditorSource=""""
        using System;
        using System.Collections.Immutable;
        using System.Threading;
        using System.Threading.Tasks;
        using System.Text.Json;
        using KNE.Plugins.Sdk;
        using KNE.Plugins.Sdk.Lidara;
        using Lidara.UI.Core;
        public sealed class Demo : ILidaraViewProvider, IDeclarativeViewProvider
        {
            private string value="";
            private bool disposed;
            public ImmutableArray<ViewItem> Describe(ExtensionEvent e)
            {
                var items=ImmutableArray.CreateBuilder<ViewItem>();
                items.Add(new("name",ViewItemKind.Input,value));
                items.Add(new("apply",ViewItemKind.Action,"Применить"));
                for(int i=1;i<=30;i++) items.Add(new("info"+i,ViewItemKind.Text,"Строка "+i));
                items.Add(new("end",ViewItemKind.Action,"Последняя команда"));
                return items.ToImmutable();
            }
            public UiElement CreateView(ExtensionEvent e) => UiElement.Create<Card,Demo>("card",this);
            public sealed class Card : UiComponent<Demo>
            {
                private Demo? owner;
                protected override void OnParametersChanged() => owner=Parameters;
                protected override UiVisual Describe() => new(new(Padding:12),Semantics:new("text","Компонент"),
                    Fill:0xff302940,Text:new("Компонент расширения",16,0xffffffff));
                protected override void OnDetached()
                {
                    if (owner!.disposed) throw new InvalidOperationException("Late detach");
                    owner=null;
                }
            }
            public async ValueTask<JsonElement> InvokeAsync(ExtensionEvent e,CancellationToken token)
            {
                if(e.Action=="theme") return JsonElement.Parse("""
                {"Id":"sky","Title":"Небо","Background":"#101010","Surface":"#202020","Text":"#ffffff","Accent":"#ffa040","Muted":"#404040"}
                """);
                if(e.Action=="invoke")
                {
                    value=e.Payload.GetProperty("values").GetProperty("name").GetString()!;
                    return JsonElement.Parse("{}");
                }
                if(e.Action=="validate") return JsonElement.Parse("""[{"Message":"Проверено","NodeId":"dialogue"}]""");
                if(e.ContributionId=="slow") await Task.Delay(150,token);
                return JsonElement.Parse(e.Payload.GetRawText().Replace("Original",e.Action=="translate" ? "Translated" : "Changed"));
            }
            public void Dispose() => disposed=true;
        }
        """";

    private static EditorExtensionProfile EditorFixture(TempProject project)
    {
        project.Write("game/demo.cs",EditorSource);
        var module=new ExtensionManifest(2,"demo","game/demo.cs",[
            new("change",ExtensionKind.EditorCommand){Title="Изменить реплику"},
            new("translate",ExtensionKind.Translation){Title="Перевести"},
            new("check",ExtensionKind.Validator){Title="Проверить"},
            new("slow",ExtensionKind.EditorCommand){Title="Отложенная правка"},
            new("form",ExtensionKind.EditorTab,ViewMode.Declarative){Title="Поля"},
            new("custom",ExtensionKind.EditorTab,ViewMode.Lidara){Title="Компонент"},
            new("sky",ExtensionKind.Theme)],LidaraViews.CoreVersion.ToString())
        {
            Roles=[ExtensionRole.Editor],
            Permissions=[ExtensionPermission.ExecuteCode,ExtensionPermission.UserInterface,
                ExtensionPermission.ReadGraph,ExtensionPermission.EditGraph]
        };
        var file=project.Write("plugins/demo.kneplugin.json",Encoding.UTF8.GetString(module.ToUtf8()));
        return new(project.ProjectPath,new EditorExtensionGrant(file,"demo",[..module.Permissions]));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference[] WatchComponent(UiRoot root)
    {
        UiComponent? item=null;
        root.Visit((node,_) => { if(node.Key=="card") item=node; });
        var type=Assert.IsAssignableFrom<UiComponent>(item).GetType();
        var context=AssemblyLoadContext.GetLoadContext(type.Assembly)!;
        Assert.True(context.IsCollectible);
        Compatibility.PluginTests.ResolveFrameworkType();
        return [new(context),new(type.Assembly),new(type),new(item)];
    }

    [Fact]
    public async Task ExtensionEditorProfilePinsPathIdentityAndGrants()
    {
        using var project=new TempProject();
        string file=project.Write("plugins/empty.kneplugin.json",
            """{"apiVersion":2,"id":"empty","roles":["Editor"],"source":"game/empty.lua","contributions":[]}""");
        project.Write("game/empty.lua","function kne_invoke() return '{}' end");
        project.Write("plugins/ignored.kneplugin.json","not a selected manifest");
        await using var host=new PluginHost(project.ProjectPath,true,new object(),PluginSandbox.Trusted);
        var wrong=new EditorExtensionProfile(project.ProjectPath,new EditorExtensionGrant(file,"other",[]));
        await Assert.ThrowsAsync<InvalidDataException>(() => wrong.OpenAsync(host,default));
        var correct=new EditorExtensionProfile(project.ProjectPath,new EditorExtensionGrant(file,"empty",[]));
        var session=await correct.OpenAsync(host,default);
        Assert.Empty(session.EditorRegistrations);
    }

    [Fact]
    public async Task ExtensionEditorLuaTabCannotBorrowGraphRights()
    {
        using var project=new TempProject();
        string file=project.Write("plugins/tools.kneplugin.json","""
            {"apiVersion":2,"id":"tools","roles":["Editor"],"source":"game/tools.lua",
             "permissions":["UserInterface","ReadGraph"],
             "contributions":[{"id":"review","kind":"Validator"},{"id":"items","kind":"EditorTab","view":"Declarative"}]}
            """);
        project.Write("game/tools.lua","""
            function kne_invoke(id,action,payload)
              if id=="items" and action=="describe" then
                return '[{"id":"action","kind":"Action","text":"Lua"}]'
              end
              return '[]'
            end
            """);
        await using var host=new PluginHost(project.ProjectPath,true,new object(),PluginSandbox.Trusted);
        EditorExtensionProfile Profile(params ExtensionPermission[] rights) =>
            new(project.ProjectPath,new EditorExtensionGrant(file,"tools",[..rights]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Profile(ExtensionPermission.UserInterface).OpenAsync(host,default));
        var session=await Profile(ExtensionPermission.UserInterface,ExtensionPermission.ReadGraph).OpenAsync(host,default);
        var row=Assert.Single(await session.DescribeAsync("items",default));
        Assert.Equal("Lua",row.Text);
        Assert.True(row.Enabled);
        Assert.Equal(ViewItemKind.Action,row.Kind);
        Assert.DoesNotContain(session.EditorRegistrations,c => c.Kind is ExtensionKind.EditorCommand or ExtensionKind.Translation);
    }

    [CanvasTheory]
    [InlineData(1100,700,96)]
    [InlineData(1500,950,144)]
    public Task ExtensionEditorRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var project=new TempProject();
            using var clean=new TempProject();
            var graph=VisualScript.Create();
            graph.Nodes[1].Text="Original";
            var file=project.Write("game/scenes/a.knegraph",graph.Serialize());
            var profile=EditorFixture(project);
            var store=new UserSettingsStore(Path.Combine(project.Root,"profile","settings.json"));
            await store.SaveAsync(new UserSettings {ProjectsStoragePath=project.Root,PluginSandboxMode=PluginSandbox.Trusted,
                Editor=new(){Startup="project",StartupProject=project.ProjectPath,AutosaveMinutes=0,BackupMinutes=0,Toasts=false}});
            using var display=new SceneDisplay {Probe=new PreviewCapture(api)};
            var view=new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var role=new EditorRole(new EditorWindowFactory {Settings=store});
            MainWindow window=null!;
            WorkspaceHost shell=null!;
            try
            {
                Assert.True(await role.OpenShellAsync(w => window=w,_ => Assert.Fail(),w =>
                {
                    shell=new(w,false){ExtensionProfile=profile};
                    return shell.StartAsync(() => new(display,api,w,view));
                }));
                Assert.True(shell.Extensions!=null,window.OperationStatus.Text);
                Assert.Contains(EditorTheme.Themes,t => t.Id=="sky");
                var host=shell.Host;
                var panel=host.Panel;
                UiNode Node(string key) => Assert.Single(panel.Frame.Nodes,n => n.Key==key);
                async Task Click(string key,bool twice=false)
                {
                    Assert.True(shell.Enabled,panel.Status);
                    var r=Node(key).Visible;
                    Assert.False(r.IsEmpty,key);
                    double x=r.X+r.Width/2,y=r.Y+r.Height/2;
                    Assert.Equal(key,panel.Frame.Hit(x,y)?.Key);
                    host.Input(new(WindowAction.Press,X:x,Y:y));
                    host.Input(new(WindowAction.Release,X:x,Y:y){DoubleClick=twice});
                    await shell.PendingCommand;
                    await shell.SyncAsync();
                }
                void Capture(string stage)
                {
                    var pixels=host.Draw(true)!;
                    Save($"sdk2-{api}-{width}-{stage}",BitmapSource.Create(view.PixelWidth,view.PixelHeight,
                        dpi,dpi,PixelFormats.Bgra32,null,pixels,4*view.PixelWidth));
                }
                const string command="extension/EditorCommand/change";
                await Click("extensions");
                Assert.True(Node(command).Semantics.Disabled);
                await Click("tree/game");
                await Click(@"tree/game\scenes");
                await Click(@"file/game\scenes\a.knegraph",true);
                Assert.Equal(file,window.ExtensionTarget?.Document?.FilePath);
                var editor=window.ExtensionTarget!;
                editor.ConfirmSave=_ => MessageBoxResult.No;
                await window.ShellCommandAsync("navigation.files");
                await shell.SyncAsync();
                await Click("extensions");
                Assert.False(Node(command).Semantics.Disabled);
                Assert.Contains("a.knegraph",Node("extension/target").Semantics.Name);
                Capture("index");
                var hwnd=host.Handle;
                await Task.Run(() =>
                {
                    var button=AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty,command));
                    Assert.Equal(ControlType.Button,button.Current.ControlType);
                    Assert.Equal("Команда · Изменить реплику",button.Current.Name);
                    Assert.True(button.Current.IsEnabled);
                });
                string Text() => editor.Document!.Graph!.Nodes[1].Text;
                void Undo() => editor.UndoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Click("extension/Validator/check");
                Assert.Contains("Проверено",panel.Status);
                Assert.Empty(editor.Document!.History.UndoSnapshots);
                panel.Focus("extension-list");
                host.Input(new(WindowAction.Key,WindowKey.Down));
                Assert.Equal(command,panel.Focused);
                host.Input(new(WindowAction.Key,WindowKey.Enter));
                await shell.PendingCommand;
                await shell.SyncAsync();
                Assert.Equal("Changed",Text());
                Assert.Single(editor.Document.History.UndoSnapshots);
                Undo();
                Assert.Equal("Original",Text());
                editor.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("Changed",Text());
                Undo();
                await Click("extension/Translation/translate");
                Assert.Equal("Translated",Text());
                Undo();
                Assert.Equal("Original",Text());
                Task Late() => window.ExecuteExtensionAsync(shell.Extensions!,ExtensionKind.EditorCommand,"slow",default);
                var delayed=Late();
                editor.RedoButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Undo();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => delayed);
                var selected=Late();
                window.Session.Select(window.Session.FindDocument(file));
                window.Session.Select(null);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => selected);
                Assert.Equal("Original",Text());

                await Click("extension/EditorTab/form");
                await Click("extension/name");
                host.Input(new(WindowAction.Text,Text:"Анна"));
                await Click("extension/apply");
                Assert.Equal("Анна",panel.Extension!.Fields["extension/name"].Value);
                Capture("form");
                panel.Focus("extension/apply");
                host.Input(new(WindowAction.Key,WindowKey.Tab));
                Assert.Equal("extension/end",panel.Focused);
                await Click("document/v2-index");
                await Click("extension/EditorTab/custom");
                var area=Node("extension-content").Visible;
                Assert.Equal(area,Node("card").Visible);
                Capture("component");
                await Click("dismiss/v2-tab/custom");
                Assert.DoesNotContain(panel.Frame.Nodes,n => n.Key=="card");
                await Click("document/v2-index");
                await Click("extension/EditorTab/custom");
                await Click("document/v2-index");
                await window.ShellDocumentAsync(editor.Document!,true);
                await shell.SyncAsync();
                Assert.Null(window.ExtensionTarget);
                Assert.True(Node(command).Semantics.Disabled);
                await WorkspaceTabsTests.Invoke(window,"OpenScriptAsync",file);
                await window.ShellCommandAsync("navigation.files");
                await shell.SyncAsync();
                await Click("document/v2-tab/custom");
                var stale=Late();
                await WorkspaceTabsTests.Invoke(window,"OpenProjectAsync",clean.ProjectPath,false);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => stale);
                await shell.SyncAsync();
                Assert.Null(shell.Extensions);
                Assert.Null(panel.Extension);
                Assert.DoesNotContain(EditorTheme.Themes,t => t.Id=="sky");
                Assert.DoesNotContain(panel.Frame.Nodes,n => n.Key=="extensions");
                Assert.Equal("Original",VisualScript.Parse(File.ReadAllText(file)).Nodes[1].Text);
                // Keep the original root, WPF owner and declarative data alive
                // while rotating projects. Force a late XAML query each time.
                if (width==1100 && api==OutputMode.Vulkan)
                {
                    var watched=new List<WeakReference>();
                    var retained=new List<ImmutableArray<ViewItem>>();
                    var rows=new List<string>{"cycle\tcontexts\tassemblies\ttypes\tcomponents"};
                    for(int cycle=1;cycle<=10;cycle++)
                    {
                        await WorkspaceTabsTests.Invoke(window,"OpenProjectAsync",project.ProjectPath,false);
                        await shell.SyncAsync();
                        await Click("extensions");
                        retained.Add(await shell.Extensions!.DescribeAsync("form",default));
                        await Click("extension/EditorTab/custom");
                        watched.AddRange(WatchComponent(panel.Root));
                        await WorkspaceTabsTests.Invoke(window,"OpenProjectAsync",clean.ProjectPath,false);
                        await shell.SyncAsync();
                        Compatibility.PluginTests.ResolveFrameworkType();
                        Assert.Empty(window.Session.Tabs);
                        if (cycle is not (1 or 5 or 10)) continue;
                        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                        for (int attempt=0;attempt<10 && watched.Any(r => r.IsAlive);attempt++)
                        {
                            GC.Collect();
                            GC.WaitForPendingFinalizers();
                        }
                        rows.Add(cycle+"\t"+string.Join("\t",Enumerable.Range(0,4)
                            .Select(i => watched.Where((_,index) => index%4==i).Count(r => r.IsAlive))));
                        if(Environment.GetEnvironmentVariable("KNE_EMBEDDING_REPORT") is {Length:>0} folder)
                            File.WriteAllLines(Path.Combine(folder,"sdk2.tsv"),rows);
                        Assert.All(watched,r => Assert.False(r.IsAlive,r.Target?.ToString()));
                    }
                    GC.KeepAlive(retained);
                }
            }
            finally
            {
                shell?.Dispose();
                if (window is {ShellClosed:false}) await WorkspaceTabsTests.Cleanup(window);
            }
        }
    },180);
}
#endif

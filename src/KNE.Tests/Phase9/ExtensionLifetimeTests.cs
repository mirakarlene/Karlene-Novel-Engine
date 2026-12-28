// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.WorkspaceTabsTests;

namespace KNE.Tests.Phase9;

public sealed class ExtensionLifetimeTests
{
    // E supplies a dynamically registered tab. Add a second source only to
    // the disposable copy, leaving both the fixture and its hashes intact.
    private const string Source = """
        using System;
        using System.Linq;
        using System.Threading;
        using KNE;
        public sealed class R12Extension : IKnePlugin, IDisposable
        {
            MainWindow window;
            CancellationToken token;
            public void Execute(IPluginContext context)
            {
                window = (MainWindow)context.Api.Engine;
                window.Dispatcher.VerifyAccess();
                token = context.CancellationToken;
                window.Resources["trace"] = "load";
                context.Api.RegisterBlock(new PluginBlock("r12.echo","Эхо","logic",
                    Outputs:new[]{"Да","Нет"}, Parameters:new[]{new PluginParameter("text","Строка",Default:"Привет")}),
                    (_,values) => 1);
                context.Api.RegisterCommand(new PluginEditorCommand("r12.add","Эхо", editor =>
                {
                    window.Resources["context"] = editor;
                    var graph = editor.GetGraph();
                    var node = BlockLibrary.Create(BlockLibrary.Definitions.Single(d => d.Plugin?.Id == "r12.echo"));
                    node.Id = "echo";
                    graph.Nodes.Add(node);
                    editor.ReplaceGraph(graph);
                    window.Resources["trace"] += "/add";
                }));
                context.Api.RegisterCommand(new PluginEditorCommand("r12.rename","Изменить эхо", editor =>
                {
                    var graph = editor.GetGraph();
                    graph.Nodes.Single(n => n.Id == "echo").Plugin.Parameters["text"] = "Ответ";
                    editor.ReplaceGraph(graph);
                    window.Resources["trace"] += "/edit";
                }, "context"));
            }
            public void Dispose() => window.Resources["trace"] += token.IsCancellationRequested ? "/stop" : "/bad";
        }
        """;

    [Theory]
    [InlineData(1100,700)]
    [InlineData(1500,950)]
    public Task CommandsTabsAndUnload(int width,int height) => Sta(async () =>
    {
        using var e = new CompatibilityProject("E");
        using var clean = new TempProject();
        string next = clean.Write("next.knegraph",VisualScript.Create().Serialize());
        string graph = Path.Combine(e.Root,"game","scenes","draft.knegraph");
        File.WriteAllText(graph,VisualScript.Create().Serialize());
        File.WriteAllText(Path.Combine(e.Root,"game","plugins","R12.cs"),Source);
        File.WriteAllText(Path.Combine(e.Root,"plugins","commands.kneplugin.json"),
            JsonSerializer.Serialize(new PluginManifest("commands","game/plugins/R12.cs")
                { Contributions=new() { ["commands"]=2,["blocks"]=1 } }));
        var store = new UserSettingsStore(Path.Combine(clean.Root,"profile","settings.json"));
        await store.SaveAsync(new UserSettings { ProjectsStoragePath=clean.Root,PluginSandboxMode=PluginSandbox.Trusted,
            Editor=new() { Startup="project",StartupProject=e.Root,BackupMinutes=0,AutosaveMinutes=0,Toasts=false } });
        var previous = PluginCatalog.Current;
        using var role = new EditorRole(new EditorWindowFactory { Settings=store });
        MainWindow window = null!;
        try
        {
            Assert.True(await role.OpenShellAsync(w => window=w,_ => Assert.Fail(),async w =>
            {
                w.Width=width;
                w.Height=height;
                w.WindowStartupLocation=WindowStartupLocation.Manual;
                w.Top=w.Left=-32000;
                w.ShowInTaskbar=w.ShowActivated=false;
                w.Show();
                await w.StartWorkspaceAsync();
            }));
            Assert.True(window.Resources["trace"] is "load",window.OperationStatus.Text);
            await Invoke(window,"OpenScriptAsync",graph);
            var held = Exercise(window);
            await Invoke(window,"OpenProjectAsync",clean.ProjectPath,false);
            await Invoke(window,"OpenScriptAsync",next);
            Assert.Equal(clean.ProjectPath,window.Project?.Path);
            Assert.Equal("load/add/edit/stop",window.Resources["trace"]);
            Assert.Null(window.EditorWorkspace.ContextMenu);
            Assert.DoesNotContain(BlockLibrary.Definitions,d => d.Plugin?.Id == "r12.echo");
            Assert.True(held.Cancelled.IsCancellationRequested);
            Assert.Null(held.Tab.Tag);
            Assert.Null(held.View.Tag);
            Click(held.Command);
            Click(held.Launch);
            Click(held.Close);
            held.Menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert.Single(window.Session.Tabs);
            Assert.Equal("load/add/edit/stop",window.Resources["trace"]);
            Assert.Throws<ObjectDisposedException>(() => held.Context.GetGraph());
            Assert.Throws<ObjectDisposedException>(() => held.Context.ReplaceGraph(VisualScript.Create()));
            Assert.False(window.SceneEditor.HasUnsavedChanges);
            // Keep the retired controls and SDK context rooted throughout the
            // collection. They must not keep either collectible assembly alive.
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            for (int i=0;i<10 && held.Weak.Any(r => r.IsAlive);i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            Assert.All(held.Weak,r => Assert.False(r.IsAlive,r.Target?.ToString()));
            GC.KeepAlive(held);
        }
        finally
        {
            if (window != null)
            {
                window.SceneEditor.ConfirmSave = _ => MessageBoxResult.No;
                window.Close();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            }
            PluginCatalog.Current = previous;
        }
    });

    private sealed record Held(Button Command,Button Launch,MenuItem Menu,TabItem Tab,TextBlock View,Button Close,
        PluginEditorContext Context,CancellationToken Cancelled,WeakReference[] Weak);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EditorViewRoots(bool derived) => Sta(async () =>
    {
        using var e = new CompatibilityProject("E");
        using var clean = new TempProject();
        string source = Path.Combine(e.Root,"game","plugins","Ui.cs");
        if (derived)
            File.WriteAllText(source,File.ReadAllText(source).Replace("new TextBlock","new R12View") +
                "\npublic sealed class R12View : TextBlock {}\n");
        var store = new UserSettingsStore(Path.Combine(clean.Root,"profile","settings.json"));
        await store.SaveAsync(new UserSettings { ProjectsStoragePath=clean.Root,PluginSandboxMode=PluginSandbox.Trusted,
            Editor=new() { BackupMinutes=0,AutosaveMinutes=0,Toasts=false } });
        var previous = PluginCatalog.Current;
        var window = new EditorWindowFactory { Settings=store }.Create();
        try
        {
            window.PrepareStartup(store.LoadAsync());
            await window.StartWorkspaceAsync();
            var owners = new List<WeakReference>();
            var views = new List<WeakReference>();
            var contexts = new List<WeakReference>();
            var types = new List<WeakReference>();
            var rows = new List<string> { "cycle\tcontexts\tviews\towners\tWpfTypeKeys" };
            for (int cycle=1;cycle<=10;cycle++)
            {
                await Invoke(window,"OpenProjectAsync",e.Root,false);
                OpenView(window,derived,owners,views,contexts,types);
                await Invoke(window,"OpenProjectAsync",clean.ProjectPath,false);
                Assert.Empty(window.Session.Tabs);
                // A later template can enumerate all previous assemblies again
                // before the next checkpoint, even across project generations.
                Compatibility.PluginTests.ResolveFrameworkType();
                if (cycle is not (1 or 5 or 10)) continue;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                for (int i=0;i<10;i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
                // A custom DependencyObject type can survive in a WPF cache
                // even after its instance and PluginApi have been collected.
                // Measure this separately. Never require a leak for success.
                rows.Add($"{cycle}\t{Live(contexts)}\t{Live(views)}\t{Live(owners)}\t{Phase4.ShellPluginTests.CountWpfKeys(types)}");
                Assert.Equal(0,Live(owners));
                Assert.Equal(0,Live(views));
                if (!derived) Assert.Equal(0,Live(contexts));
            }
            if (Environment.GetEnvironmentVariable("KNE_EMBEDDING_REPORT") is { Length:>0 } folder)
                File.WriteAllLines(Path.Combine(folder,derived ? "derived.tsv" : "stock.tsv"),rows);
        }
        finally { window.Close(); PluginCatalog.Current = previous; }

        static int Live(List<WeakReference> references) => references.Count(r => r.IsAlive);
    });

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void OpenView(MainWindow window,bool derived,List<WeakReference> owners,
        List<WeakReference> views,List<WeakReference> contexts,List<WeakReference> types)
    {
        var api = Assert.IsType<PluginApi>(PluginCatalog.Current);
        var assembly = Assert.Single(AssemblyLoadContext.All,c => c.IsCollectible &&
            c.Assemblies.Any(a => a.GetType("Ui") != null));
        Click(Assert.Single(window.PluginToolbar.Children.OfType<Button>(),b => Equals(b.Content,"Проверка")));
        var view = Assert.Single(window.EditorWorkspace.Children.OfType<TextBlock>(),t => t.Tag is PluginEditorTab);
        Assert.Equal(derived ? "R12View" : "TextBlock",view.GetType().Name);
        owners.Add(new(api));
        views.Add(new(view));
        contexts.Add(new(assembly));
        if (derived) types.Add(new(view.GetType()));
    }

    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static Held Exercise(MainWindow window)
    {
        var api = Assert.IsType<PluginApi>(PluginCatalog.Current);
        Assert.Same(window,api.Engine);
        Assert.Equal(2,api.commands.Count);
        Assert.Single(api.tabs);
        Assert.Single(api.Blocks);
        var contexts = AssemblyLoadContext.All.Where(c => c.IsCollectible &&
            c.Assemblies.Any(a => a.GetType("R12Extension") != null || a.GetType("Ui") != null)).ToArray();
        Assert.Equal(2,contexts.Length);
        Button Toolbar(string title) => Assert.Single(window.PluginToolbar.Children.OfType<Button>(),b => Equals(b.Content,title));
        var command = Toolbar("Эхо");
        var launch = Toolbar("Проверка");
        var menu = Assert.Single(window.EditorWorkspace.ContextMenu.Items.OfType<MenuItem>());
        Assert.Equal("Изменить эхо",menu.Header);
        var editor = window.SceneEditor;
        var before = editor.GetPluginGraph()!.Serialize();
        Click(command);
        ScriptNode Echo() => Assert.Single(editor.GetPluginGraph()!.Nodes,n => n.Plugin?.BlockId == "r12.echo");
        Assert.Equal(2,Echo().Options.Count);
        Assert.Equal("Привет",Echo().Plugin!.Parameters["text"]!.GetValue<string>());
        menu.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Assert.Equal("Ответ",Echo().Plugin!.Parameters["text"]!.GetValue<string>());
        Click(editor.UndoButton);
        Assert.Equal("Привет",Echo().Plugin!.Parameters["text"]!.GetValue<string>());
        Click(editor.UndoButton);
        Assert.Equal(before,editor.GetPluginGraph()!.Serialize());
        editor.ConfirmSave = _ => MessageBoxResult.No;
        TabItem Tab() => Assert.Single(window.DocumentTabs.Items.OfType<TabItem>(),t => t.Tag is PluginEditorTab);
        Button Close(TabItem t) => Assert.Single(((StackPanel)t.Header).Children.OfType<Button>());
        Click(launch);
        var original = Tab();
        var retired = window.Session.ActiveTab!;
        Click(launch);
        Assert.Same(original,Tab());
        Assert.Same(retired,window.Session.ActiveTab);
        Click(Close(original));
        Assert.Null(original.Tag);
        Assert.True(retired.Cancellation.IsCancellationRequested);
        Click(launch);
        var current = Tab();
        Assert.NotSame(original,current);
        window.UpdateLayout();
        var view = Assert.Single(window.EditorWorkspace.Children.OfType<TextBlock>(),t => t.Tag is PluginEditorTab);
        Assert.Equal("editor",view.Text);
        Assert.Same(window.Dispatcher,view.Dispatcher);
        foreach (FrameworkElement item in new FrameworkElement[] { command,launch,current,view })
        {
            Assert.True(item.IsVisible);
            Assert.True(item.ActualWidth > 0 && item.ActualHeight > 0);
            var start = item.TranslatePoint(new Point(),window);
            Assert.InRange(start.X+item.ActualWidth,0,window.ActualWidth+1);
            Assert.InRange(start.Y+item.ActualHeight,0,window.ActualHeight+1);
        }
        return new(command,launch,menu,current,view,Close(current),
            Assert.IsType<PluginEditorContext>(window.Resources["context"]),window.Session.ActiveTab!.Cancellation,
            [new(api),..contexts.Select(c => new WeakReference(c))]);
    }
}

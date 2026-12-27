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
using static KNE.Tests.Compatibility.PlayerTests;
using static KNE.Tests.PluginSdkPresentationTests;

namespace KNE.Tests.Phase4;

public sealed class PluginBindingTests
{
    private const string Code = """
        using System;
        using System.IO;
        using System.Runtime.Loader;
        using System.Threading;
        using System.Windows.Controls;
        using KNE;
        public sealed class CyclePlugin : IKnePlugin, IDisposable
        {
            string log = "";
            CancellationToken lifetime;
            public void Execute(IPluginContext context)
            {
                log = Path.Combine(context.ProjectDirectory, "cycle.txt");
                lifetime = context.CancellationToken;
                if (context.Api.Engine is not MainWindow || !context.Api.IsEditor)
                    throw new Exception("wrong engine");
                foreach (var type in new[] { typeof(IKnePlugin), typeof(PluginApi), typeof(PluginEditorTab),
                    typeof(PluginInput), typeof(PluginDescriptor), typeof(ScriptNodeKind) })
                    if (AssemblyLoadContext.GetLoadContext(type.Assembly) != AssemblyLoadContext.Default)
                        throw new Exception("duplicate contract: " + type.Name);
                context.Api.RegisterTab(new PluginEditorTab("cycle", "Cycle", () => new TextBlock { Text = "Stock" }));
                context.Api.RegisterCommand(new PluginEditorCommand("cmd", "Command", _ => File.AppendAllText(log, "late"), "context"));
            }
            public void Dispose() => File.AppendAllText(log, lifetime.IsCancellationRequested ? "D" : "!");
        }
        """;

    [Fact]
    public Task EditorReloadReleasesSourceAndStaleControls() => WorkspaceTabsTests.Sta(async () =>
    {
        using var fixture = new TempProject();
        fixture.Write("plugins/cycle.kneplugin.json", JsonSerializer.Serialize(new PluginManifest("cycle", "game/plugins/cycle.cs")));
        fixture.Write("game/plugins/cycle.cs", Code);
        var previous = PluginCatalog.Current;
        var window = new MainWindow();
        Settings(window).ApplicationPlugins = [];
        Settings(window).PluginSandboxMode = PluginSandbox.Trusted;
        try
        {
            var weak = new List<WeakReference>();
            for (int cycle = 1; cycle <= 10; cycle++)
            {
                Reload(window, fixture.ProjectPath, weak);
                if (cycle is not (1 or 5 or 10)) continue;
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                for (int i = 0; i < 10; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                }
                Assert.Equal(new string('D', cycle), File.ReadAllText(Path.Combine(fixture.ProjectPath, "cycle.txt")));
                Assert.All(weak, reference => Assert.False(reference.IsAlive, reference.Target?.GetType().FullName));
            }
        }
        finally { window.Close(); PluginCatalog.Current = previous; }
    });

    private static UserSettings Settings(MainWindow window)
    {
        var settings = (UserSettings)typeof(MainWindow).GetField("settings",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.GetValue(window)!;
        return settings;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void Reload(MainWindow window, string directory, List<WeakReference> weak)
    {
        Invoke(window, "LoadEditorPlugins", directory);
        var api = Assert.IsType<PluginApi>(PluginCatalog.Current);
        var context = Assert.Single(AssemblyLoadContext.All, candidate => candidate.IsCollectible &&
            candidate.Assemblies.Any(assembly => assembly.GetType("CyclePlugin") != null));
        weak.Add(new(context));
        weak.Add(new(api));
        var toolbar = WorkspaceTabsTests.Find<Panel>(window, "PluginToolbar");
        var workspace = WorkspaceTabsTests.Find<Grid>(window, "EditorWorkspace");
        var tabs = WorkspaceTabsTests.Find<TabControl>(window, "DocumentTabs");
        var button = Assert.Single(toolbar.Children.OfType<Button>(), b => Equals(b.Content, "Cycle"));
        var command = Assert.Single(workspace.ContextMenu.Items.OfType<MenuItem>());
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        var tab = Assert.Single(tabs.Items.OfType<TabItem>(), t => t.Tag is PluginEditorTab);
        var selected = Assert.Single(window.Session.Tabs);
        Assert.Same(selected, window.Session.ActiveTab);
        Assert.Equal(Workspaces.TabKind.Plugin, selected.Kind);
        var view = Assert.Single(workspace.Children.OfType<TextBlock>(), t => t.Tag is PluginEditorTab);
        weak.Add(new(view));
        var close = Assert.Single(((StackPanel)tab.Header).Children.OfType<Button>());
        Invoke(window, "UnloadEditorPlugins");
        Assert.Empty(window.Session.Tabs);
        Assert.True(selected.Cancellation.IsCancellationRequested);
        Assert.Null(tab.Tag);
        Assert.Null(view.Tag);
        Assert.Null(workspace.ContextMenu);
        Assert.Null(api.Engine);
        Assert.Empty(api.tabs);
        Assert.Empty(api.commands);
        Assert.Null(PluginCatalog.Current);
        // Keep detached controls alive deliberately and raise their events.
        // None may execute an old callback against the next document.
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        command.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        close.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Empty(tabs.Items);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FailedRegistrationCancelsAndDisposesOnce(bool cancel) => WorkspaceTabsTests.Sta(() =>
    {
        using var fixture = new TempProject();
        var window = new MainWindow();
        try
        {
            var source = fixture.Write("game/plugins/broken.cs", Code.Replace("log = Path.Combine",
                "context.Api.Own(this); log = Path.Combine").Replace("context.Api.RegisterTab",
                cancel ? "throw new OperationCanceledException(); context.Api.RegisterTab"
                       : "throw new Exception(\"plugin failed\"); context.Api.RegisterTab"));
            using var host = new PluginHost(fixture.ProjectPath, true, window);
            void Register() => host.LoadUi(default, [source]);
            if (cancel) Assert.Throws<OperationCanceledException>(Register);
            else Assert.Contains("plugin failed", Assert.Throws<PluginFailureException>(Register).Message);
            host.Dispose();
            host.Dispose();
            Assert.Equal("D", File.ReadAllText(Path.Combine(fixture.ProjectPath, "cycle.txt")));
            Assert.Throws<ObjectDisposedException>(Register);
        }
        finally { window.Close(); }
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData(1280, 720)]
    [InlineData(640, 480)]
    public Task OverlayReloadAndPendingInput(int width, int height) => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("E");
        var project = await copy.LoadAsync();
        var window = CreateWindow(project);
        var session = new ScreenSession(project.Engine.RuntimeDefaults(project.Title));
        await Field<IGameSession>(window, "runtime").DisposeAsync();
        SetField(window, "runtime", session);
        var sent = new List<string>();
        var tokens = new List<CancellationToken>();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        session.Notify = (input, token) =>
        {
            sent.Add("worker:" + input.Key);
            tokens.Add(token);
            return release.Task;
        };
        try
        {
            Invoke(window, "PreparePresentation");
            var overlay = Field<Grid>(window, "pluginOverlay");
            var api = Field<PluginHost>(window, "playerPlugins").Api;
            Assert.Same(window, api.Engine);
            api.InterceptInput(input => { sent.Add("first:" + input.Key); input.Handled = input.Key == "F3"; });
            api.InterceptInput(input => sent.Add("second:" + input.Key));
            bool Key(string key) => (bool)Invoke(window, "ProcessPluginInput", new PluginInput("key", key))!;
            SetField(window, "ready", false);
            Assert.True(Key("F3"));
            SetField(window, "ready", true);
            Assert.True(Key("F3"));
            Assert.False(Key("Space"));
            Assert.Equal(["first:F3", "first:F3", "worker:F3", "first:Space", "second:Space", "worker:Space"], sent);

            session.SetState(1, ["screen"]);
            Invoke(window, "RenderPluginScreens");
            overlay.Measure(new Size(width, height));
            overlay.Arrange(new Rect(0, 0, width, height));
            var text = Assert.IsType<TextBlock>(Assert.Single(overlay.Children.Cast<UIElement>()));
            Assert.Equal("player", text.Text);
            Assert.True(text.ActualWidth >= text.DesiredSize.Width && text.ActualHeight >= text.DesiredSize.Height);
            Assert.Same(window.Dispatcher, text.Dispatcher);
            Invoke(window, "DisposePlayerPlugins");
            Assert.Null(overlay.Parent);
            Assert.Empty(overlay.Children);
            Assert.All(tokens, token => Assert.True(token.IsCancellationRequested));
            Assert.False(Key("F3"));
            Assert.Null(api.Engine);

            Invoke(window, "InitializePlayerPlugins", new StartupTrace(_ => { }));
            Invoke(window, "RenderPluginScreens");
            Assert.NotSame(text, Assert.Single(overlay.Children.Cast<UIElement>()));
            var cleanup = window.CloseForProjectDeletionAsync();
            Assert.False(cleanup.IsCompleted);
            release.SetException(new IOException("old worker"));
            await cleanup.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.False(Field<bool>(window, "startupFailed"));
            Assert.Null(overlay.Parent);
        }
        finally
        {
            release.TrySetResult();
            await window.CloseForProjectDeletionAsync();
        }
    });
}

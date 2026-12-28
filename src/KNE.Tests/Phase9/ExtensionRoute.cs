// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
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
    public Task ExtensionRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        string? previous = Environment.GetEnvironmentVariable(EngineLaunch.PluginsEnvironment);
        var catalog = PluginCatalog.Current;
        try
        {
            foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
            {
                using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
                foreach (string mode in new[] { "dynamic","declared","disabled","strict","policy","unknown","failure" })
                {
                    Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment,mode == "disabled" ? "1" : "0");
                    await CheckExtensionAsync(display,api,mode,width,height,dpi);
                }
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable(EngineLaunch.PluginsEnvironment,previous);
            PluginCatalog.Current = catalog;
        }
    },180);

    private static async Task CheckExtensionAsync(SceneDisplay display,OutputMode api,string mode,int width,int height,int dpi)
    {
        using var e = new CompatibilityProject("E");
        using var clean = new TempProject();
        string manifest = Path.Combine(e.Root,"plugins","ui.kneplugin.json");
        if (mode == "policy")
            File.WriteAllText(Path.Combine(e.Root,"engine","security.json"),
                JsonSerializer.Serialize(new ProjectSecuritySettings { AllowPlugins=false },EngineSettings.JsonOptions));
        if (mode == "declared")
            File.WriteAllText(manifest,JsonSerializer.Serialize(PluginMetadata.ReadManifest(manifest) with
                { Contributions=new() { ["tabs"]=1 } }));
        if (mode == "unknown")
        {
            // No toolbar or tab. Empty v1 declarations still cannot promise
            // that a callback will never ask for a WPF owner.
            File.WriteAllText(Path.Combine(e.Root,"game","plugins","Ui.cs"),
                "using KNE; public sealed class Empty : IKnePlugin { public void Execute(IPluginContext c) {} }");
        }
        if (mode == "failure")
            File.WriteAllText(Path.Combine(e.Root,"game","plugins","Ui.cs"),
                "using KNE; public sealed class Broken : IKnePlugin { public void Execute(IPluginContext c) => throw new System.Exception(\"r12-error\"); }");

        var store = new UserSettingsStore(Path.Combine(clean.Root,"profile","settings.json"));
        await store.SaveAsync(new UserSettings { ProjectsStoragePath=clean.Root,
            PluginSandboxMode=mode == "strict" ? PluginSandbox.Strict : PluginSandbox.Trusted,
            Editor=new() { Startup="project",StartupProject=e.Root,AutosaveMinutes=0,BackupMinutes=0,Toasts=false } });
        var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
        var defaults = new EditorWindowFactory();
        int loads = 0, surfaces = 0;
        var factory = new EditorWindowFactory { Settings=store,Plugins=(path,window,settings) =>
        {
            if (path == e.Root) loads++;
            return defaults.Plugins(path,window,settings);
        } };
        using var role = new EditorRole(factory);
        MainWindow window = null!;
        WorkspaceHost shell = null!;
        try
        {
            Assert.True(await role.OpenShellAsync(w => window=w,_ => Assert.Fail(),w =>
            {
                w.Width=width;
                w.Height=height;
                shell = new(w,false);
                return shell.StartAsync(() => { surfaces++; return new(display,api,w,view); });
            }));
            Assert.Equal(e.Root,window.Session.Project?.Path);
            Assert.Equal(mode == "disabled" ? 0 : 1,loads);
            Assert.Null(shell.Fallback);
            bool portable = mode is "disabled" or "strict" or "policy";
            Assert.Equal(portable ? 1 : 0,surfaces);
            Assert.Equal(portable,shell.Enabled);
            Assert.Equal(!portable,window.IsVisible);
            Assert.Equal(mode switch
            {
                "failure" => "unknown-inventory",
                "declared" => "requires-wpf: compat",
                "disabled" or "strict" or "policy" => null,
                _ => "unknown-v1: compat"
            },shell.PluginReason);
            if (mode == "failure")
            {
                Assert.Null(PluginCatalog.Current);
                Assert.Contains("r12-error",window.OperationStatus.Text);
            }
            if (portable || mode is "unknown" or "failure")
                Assert.DoesNotContain(window.PluginToolbar.Children.OfType<Button>(),b => Equals(b.Content,"Проверка"));
            if (portable)
            {
                Assert.Empty(window.ShellRequirements!);
                if (mode == "disabled")
                {
                    var pixels = shell.Host.Draw(true)!;
                    Save($"extensions-{api}-{width}-disabled",BitmapSource.Create(view.PixelWidth,view.PixelHeight,
                        dpi,dpi,PixelFormats.Bgra32,null,pixels,4*view.PixelWidth));
                }
                return;
            }
            if (mode != "dynamic") return;

            // Opening a v1 view is an explicit action. Neither the preflight
            // nor the first display should have run a tab factory.
            Assert.Empty(window.Session.Tabs);
            var project = window.Session.Project;
            var button = Assert.Single(window.PluginToolbar.Children.OfType<Button>(),b => Equals(b.Content,"Проверка"));
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await shell.SyncAsync();
            Assert.Equal(Workspaces.TabKind.Plugin,window.Session.ActiveTab!.Kind);
            var cancellation = window.Session.ActiveTab.Cancellation;
            var tab = Assert.Single(window.EditorWorkspace.Children.OfType<TextBlock>(),v => v.Tag is PluginEditorTab);
            Assert.True(tab.IsVisible);
            Assert.Equal("editor",tab.Text);
            window.UpdateLayout();
            // The WPF frame includes native chrome. Capture only its actual
            // client content, with an explicit sampling DPI for this report.
            var content = (FrameworkElement)window.Content;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(content.ActualWidth*dpi/96),
                (int)Math.Ceiling(content.ActualHeight*dpi/96),dpi,dpi,PixelFormats.Pbgra32);
            bitmap.Render(content);
            Save($"extensions-{api}-{width}-wpf",bitmap);
            await window.ShellCommandAsync("navigation.files");
            await shell.SyncAsync();
            Assert.True(window.IsVisible);
            Assert.Equal(0,surfaces);
            Assert.Equal(1,loads);
            Assert.Same(project,window.Session.Project);

            Assert.True(await window.OpenBrowserProjectAsync(clean.ProjectPath));
            await shell.SyncAsync();
            Assert.True(cancellation.IsCancellationRequested);
            Assert.Null(tab.Tag);
            Assert.Empty(window.Session.Tabs);
            Assert.True(shell.Enabled);
            Assert.Equal(1,surfaces);
            var provider = await Provider(shell.Host.Handle,"search");
            Assert.True(await window.OpenBrowserProjectAsync(e.Root));
            await shell.SyncAsync();
            Assert.False(shell.Active);
            Assert.True(window.IsVisible);
            await SendStale(provider);
            Assert.Empty(shell.Host.Binding.Model.Query);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Empty(window.Session.Tabs);
            Assert.Equal(2,loads);
            Assert.Single(window.PluginToolbar.Children.OfType<Button>(),b => Equals(b.Content,"Проверка"));
            Assert.True(await window.OpenBrowserProjectAsync(clean.ProjectPath));
            await shell.SyncAsync();
            Assert.True(shell.Enabled);
            Assert.Equal(1,surfaces);
        }
        finally
        {
            shell?.Dispose();
            if (window is { ShellClosed:false }) window.Close();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        }
    }
}
#endif

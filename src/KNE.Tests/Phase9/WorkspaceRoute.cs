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

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    [CanvasTheory]
    [InlineData(1100,700,96)]
    [InlineData(1500,950,144)]
    public Task WorkspaceRoute(int width,int height,int dpi) =>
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
            // Keep the control graph intact and edit two additional KRL files.
            string first = Path.Combine(root,"game","scenes","a.krl");
            string second = Path.Combine(root,"game","scenes","b.krl");
            File.WriteAllText(first,"function a() end");
            File.WriteAllText(second,"function b() end");
            var store = new UserSettingsStore(Path.Combine(storage.Root,"profile","settings.json"));
            var profile = new UserSettings { ProjectsStoragePath=storage.Root,UserName="Анна",
                Editor=new() { AutosaveMinutes=0,BackupMinutes=0,Toasts=false },Hotkeys=new() { ["file.save_all"]="Ctrl+Shift+S",["navigation.files"]="Ctrl+L" } };
            await store.SaveAsync(profile);
            int workspaces = 0,plugins = 0;
            var basis = new EditorWindowFactory();
            var factory = new EditorWindowFactory { Settings=store,
                CreateWorkspace=() => { workspaces++; return new(); },
                Plugins=(path,window,settings) => { plugins++; return basis.Plugins(path,window,settings); } };
            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var role = new EditorRole(factory);
            MainWindow workspace = null!;
            WorkspaceHost shell = null!;
            try
            {
                Assert.True(await role.OpenShellAsync(w => workspace=w,_ => Assert.Fail(),w =>
                {
                    shell = new(w,false);
                    return shell.StartAsync(() => new(display,api,w,view));
                }));
                Assert.Null(shell.Fallback);
                Assert.True(shell.Enabled);
                var host = shell.Host;
                var panel = host.Panel;
                void Click(string key,bool twice=false)
                {
                    var r = Assert.Single(panel.Frame.Nodes,n => n.Key == key).Visible;
                    Assert.False(r.IsEmpty,key);
                    double x = r.X+r.Width/2, y = r.Y+r.Height/2;
                    Assert.Equal(key,panel.Frame.Hit(x,y)?.Key);
                    host.Input(new(WindowAction.Press,X:x,Y:y));
                    host.Input(new(WindowAction.Release,X:x,Y:y){DoubleClick=twice});
                }
                void Capture(string stage)
                {
                    Assert.True(shell.Enabled,$"{stage} {shell.Active} busy {workspace.ShellBusy} files {workspace.ShellFiles} alive {host.Binding.Alive} toolbar {workspace.PluginToolbar.Children.Count} {workspace.OperationStatus.Text}");
                    var pixels = host.Draw(true)!;
                    Save($"workspace-{api}-{width}-{stage}",
                        BitmapSource.Create(view.PixelWidth,view.PixelHeight,dpi,dpi,PixelFormats.Bgra32,null,pixels,4*view.PixelWidth));
                }
                async Task Files()
                {
                    Assert.True(workspace.IsVisible);
                    Assert.False(shell.Active);
                    await workspace.ShellCommandAsync(workspace.ShellShortcut(Key.L,ModifierKeys.Control)!);
                    await shell.SyncAsync();
                    Assert.True(shell.Enabled);
                    Assert.False(workspace.IsVisible);
                }
                using (var duplicate = new EditorRole(factory))
                {
                    bool blocked = false;
                    Assert.False(await duplicate.OpenShellAsync(_ => Assert.Fail(),_ => blocked=true,_ => throw new InvalidOperationException()));
                    Assert.True(blocked);
                    Assert.Equal(1,workspaces);
                }
                Capture("home");
                host.Input(new(WindowAction.Key,WindowKey.Tab));
                Assert.Equal("new",panel.Focused);
                var handle = host.Handle;
                await Task.Run(() =>
                {
                    var window = AutomationElement.FromHandle(handle);
                    var create = window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"new"));
                    Assert.Equal("Создать проект",create.Current.Name);
                    Assert.Equal(ControlType.Button,create.Current.ControlType);
                });
                // Exercise a nested dispatcher without touching a real user profile.
                var modal = new HelpChoicesWindow(workspace,"kne") { WindowStartupLocation=WindowStartupLocation.Manual,
                    Left=-32000,Top=-32000,ShowInTaskbar=false,ShowActivated=false };
                bool gated = false;
                modal.Loaded += (_,_) =>
                {
                    gated = !shell.Enabled;
                    host.Input(new(WindowAction.Close));
                    modal.Close();
                };
                modal.ShowDialog();
                Assert.True(gated);
                Assert.True(shell.Enabled);
                Click("general.settings");
                await shell.SyncAsync();
                Assert.True(workspace.IsVisible);
                Assert.False(shell.Active);
                workspace.BackFromSettingsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await shell.SyncAsync();
                Assert.True(shell.Enabled);
                Click("forget/"+storage.ProjectPath);
                await shell.SyncAsync();
                Assert.True(File.Exists(Path.Combine(storage.ProjectPath,"project.json")));
                Assert.DoesNotContain(panel.Frame.Nodes,n => n.Key == "recent/"+storage.ProjectPath);
                Click("recent/"+root);
                await shell.SyncAsync();
                var project = Assert.IsType<ProjectInfo>(workspace.Session.Project);
                int registered = plugins;
                Assert.Equal(EngineLaunch.PluginsEnabled ? 1 : 0,registered);
                Assert.Equal(root,project.Path);
                var snapshot = await workspace.ShellHistory.CreateAsync(root,"history",3);
                Assert.NotNull(snapshot);
                Capture("project");
                Click("navigator");
                await shell.SyncAsync();
                Assert.NotNull(panel.Scenes);
                Click("navigation.files");
                await shell.SyncAsync();
                Assert.Null(panel.Scenes);
                Click("tree/game");
                Click(@"tree/game\scenes");
                Click(@"file/game\scenes\a.krl",true);
                await shell.SyncAsync();
                var original = workspace.BrowserEditor;
                Assert.Equal(first,original.Document?.FilePath);
                original.CodeEditor.Text += " -- first";
                int prompts = 0;
                original.ConfirmSave = _ => { prompts++; return MessageBoxResult.Cancel; };
                await Files();
                Click(@"file/game\scenes\b.krl",true);
                await shell.SyncAsync();
                Assert.Equal(second,workspace.Session.ActiveDocument?.FilePath);
                workspace.BrowserEditor.CodeEditor.Text += " -- second";
                workspace.BrowserEditor.ConfirmSave = _ => MessageBoxResult.Cancel;
                await Files();
                Click(@"file/game\scenes\a.krl",true);
                await shell.SyncAsync();
                Assert.Same(original,workspace.BrowserEditor);
                Assert.Contains("first",original.CodeEditor.Text);
                await Files();
                Assert.Equal(2,workspace.ShellDocuments.Count());
                Capture("tabs");
                var searchProvider = await Provider(host.Handle,"search");
                Click("document/2");
                await shell.SyncAsync();
                Assert.Equal(second,workspace.Session.ActiveDocument?.FilePath);
                await SendStale(searchProvider);
                Assert.Empty(host.Binding.Model.Query);
                await Files();
                Click("dismiss/1");
                await shell.SyncAsync();
                Assert.Equal(1,prompts);
                Assert.True(shell.Enabled);
                host.Input(new(WindowAction.Close));
                await shell.SyncAsync();
                Assert.False(workspace.ShellClosed);
                Assert.True(shell.Enabled);
                Assert.Equal(2,workspace.ShellDocuments.Count());
                Assert.Equal(1,workspaces);
                Assert.Equal(registered,plugins);
                Assert.Same(project,workspace.Session.Project);
                Assert.DoesNotContain("first",File.ReadAllText(first));
                host.Input(new(WindowAction.Key,Shift:true){ Control=true,ScanCode=22,Shortcut='S' });
                await shell.SyncAsync();
                Assert.Contains("first",File.ReadAllText(first));
                Assert.Contains("second",File.ReadAllText(second));
                Click("dismiss/1");
                await shell.SyncAsync();
                Assert.Single(workspace.ShellDocuments);
                Assert.True(shell.Enabled);
                Click(@"file/game\scenes\a.krl",true);
                await shell.SyncAsync();
                Assert.Equal(first,workspace.Session.ActiveDocument?.FilePath);
                Assert.Contains("first",workspace.BrowserEditor.CodeEditor.Text);
                await Files();
                Click("dismiss/3");
                await shell.SyncAsync();
                Assert.Single(workspace.ShellDocuments);
                Assert.True(await workspace.RestoreWorkspaceAsync(root,snapshot));
                await shell.SyncAsync();
                Assert.DoesNotContain("first",File.ReadAllText(first));
                Assert.DoesNotContain("second",File.ReadAllText(second));
                Assert.Equal(second,workspace.Session.ActiveDocument?.FilePath);
                await Files();
                Click("home");
                await shell.SyncAsync();
                Assert.True(workspace.ShellHome);
                Assert.True(shell.Enabled);
                await workspace.CreateWorkspaceProjectAsync("Новый проект",ProjectAuthoringMode.Code,
                    new ProjectCreationOptions { Width=1280,Height=720 });
                await shell.SyncAsync();
                Assert.True(workspace.Session.ActiveDocument != null,workspace.OperationStatus.Text);
                await Files();
                Assert.NotEqual(project,workspace.Session.Project);
                Capture("created");
                host.Input(new(WindowAction.Close));
                await shell.SyncAsync();
                Assert.True(workspace.ShellClosed);
                Assert.False(shell.Enabled);
            }
            finally
            {
                shell?.Dispose();
                if (workspace is { ShellClosed:false }) await WorkspaceTabsTests.Cleanup(workspace);
            }
            role.Dispose();
            await CheckStartupAsync(store,profile,root,display,api,view);
        }
    },180);

    private static async Task CheckStartupAsync(UserSettingsStore store,UserSettings profile,string root,
        SceneDisplay display,OutputMode api,UiViewport view)
    {
        profile.Editor.AllowMultipleInstances = true;
        profile.Editor.Startup = "project";
        profile.Editor.StartupProject = root;
        await store.SaveAsync(profile);
        var factory = new EditorWindowFactory { Settings=store };
        using (var first = new EditorRole(factory))
        using (var second = new EditorRole(factory))
        {
            MainWindow one = null!, two = null!;
            WorkspaceHost launcher = null!, failed = null!;
            try
            {
                Assert.True(await first.OpenShellAsync(w => one=w,_ => Assert.Fail(),w =>
                {
                    launcher = new(w,Inspection != 0);
                    return launcher.StartAsync(() => new(display,api,w,view));
                }));
                Assert.True(launcher.Enabled);
                Assert.Equal(root,one.Session.Project?.Path);
                Assert.True(await second.OpenShellAsync(w => two=w,_ => Assert.Fail(),w =>
                {
                    failed = new(w,false);
                    return failed.StartAsync(() => throw new OutputFault("initialize","SDL unavailable"));
                }));
                Assert.Contains("SDL unavailable",failed.Fallback);
                Assert.True(two.IsVisible);
                Assert.Equal(root,two.Session.Project?.Path);
                Assert.NotSame(one.Session,two.Session);
                Assert.True(launcher.Enabled);
                if (Inspection != 0) await launcher.InspectAsync(Inspection);
            }
            finally
            {
                failed?.Dispose();
                launcher?.Dispose();
                if (two is { ShellClosed:false }) await WorkspaceTabsTests.Cleanup(two);
                if (one is { ShellClosed:false }) await WorkspaceTabsTests.Cleanup(one);
            }
        }

        // A corrupt profile must not silently enable multiple instances or
        // overwrite the original bytes with a synthesized default profile.
        File.WriteAllText(store.SettingsPath,"{broken");
        using var recovery = new EditorRole(factory);
        using var duplicate = new EditorRole(factory);
        Assert.True(await recovery.OpenShellAsync(_ => {},_ => Assert.Fail(),async w =>
        {
            using var shell = new WorkspaceHost(w,false);
            try
            {
                await shell.StartAsync(() => new(display,api,w,view));
                Assert.True(shell.Enabled);
                Assert.Contains("повреждён",shell.Host.Panel.Status);
                Assert.False(await duplicate.OpenShellAsync(_ => Assert.Fail(),_ => {},_ => throw new InvalidOperationException()));
                Assert.Equal("{broken",File.ReadAllText(store.SettingsPath));
            }
            finally { if (!w.ShellClosed) w.Close(); }
        }));
    }
}
#endif

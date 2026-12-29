// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Phase8;
using Lidara.UI.Core;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    [CanvasTheory]
    [InlineData(1100,700,96)]
    [InlineData(1500,950,144)]
    public Task CodeRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var storage = new TempProject();
            const string text="function main()\r\n    state.value = 4\r\n    d(nil, 'first')\r\n    d(nil, 'second')\r\nend";
            string first=storage.Write("game/scenes/main.krl",text);
            string lua=storage.Write("game/scripts/module.lua","local x = 1\r\nreturn x");
            storage.Write("game/scenes/broken.krl","function broken()\n show_character('absent.png')\nend");
            string root=storage.ProjectPath;
            var options=new ProjectBuildSettings
            {
                GameId=Guid.NewGuid().ToString("N"), TestMode="remote_debug",
                TestPath=Path.Combine(storage.Root,"test"), ReleasePath=Path.Combine(storage.Root,"release"),
                ReleaseMode="framework_dependent", SaveLocation="local"
            };
            await ProjectBuildSettingsStore.SaveAsync(root,options);
            var store = new UserSettingsStore(Path.Combine(storage.Root,"profile","settings.json"));
            var profile = new UserSettings { ProjectsStoragePath=storage.Root,UserName="Анна",
                Editor=new() { AutosaveMinutes=0,BackupMinutes=0,Toasts=false },Hotkeys=new() { ["file.save_all"]="Ctrl+Shift+S",["navigation.files"]="Ctrl+L" } };
            await store.SaveAsync(profile);
            System.Diagnostics.ProcessStartInfo? launch=null;
            var factory = new EditorWindowFactory { Settings=store,StartTestBuild=start=>launch=start };
            using var display = new SceneDisplay { Probe = new PreviewCapture(api) };
            var view = new UiViewport(width*dpi/96,height*dpi/96,dpi);
            using var role = new EditorRole(factory);
            MainWindow workspace = null!;
            WorkspaceHost shell = null!;
            try
            {
                Assert.True(await role.OpenShellAsync(w => workspace=w,_ => Assert.Fail(),w =>
                {
                    shell = new(w,false,useCode:true);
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
                    Save($"code-{api}-{width}-{stage}",
                        BitmapSource.Create(view.PixelWidth,view.PixelHeight,dpi,dpi,PixelFormats.Bgra32,null,pixels,4*view.PixelWidth));
                }
                Click("recent/"+root);
                await shell.SyncAsync();
                var project=Assert.IsType<ProjectInfo>(workspace.Session.Project);
                Click("tree/game");
                Click(@"tree/game\scenes");
                Click(@"file/game\scenes\main.krl",true);
                await shell.SyncAsync();
                Assert.True(shell.Active);
                var editor=workspace.BrowserEditor;
                Assert.Equal(first,editor.Document?.FilePath);
                Assert.Empty(editor.CodeEditor.Text);
                var code=panel.Code!;
                Assert.True(panel.InCode);
                Capture("start");
                void Key(WindowKey key)=>host.Input(new(WindowAction.Key,key));
                void Ctrl(char key)=>host.Input(new(WindowAction.Key){Control=true,Shortcut=key,ScanCode=4+key-'A'});
                var bounds=Assert.Single(panel.Frame.Nodes,n=>n.Key=="code/"+code.Id).Bounds;
                double x=bounds.X+3,y=bounds.Y+code.View.LineHeight*2.5*dpi/96;
                for (int i=0;i<2;i++)
                {
                    host.Input(new(WindowAction.Press,X:x,Y:y));
                    host.Input(new(WindowAction.Release,X:x,Y:y));
                    await shell.SyncAsync();
                    Assert.Equal(i==0,code.View.IsBreakpoint!(3));
                }
                Key(WindowKey.Down);
                Key(WindowKey.Down);
                host.Input(new(WindowAction.Key){ScanCode=66});
                await shell.SyncAsync();
                Assert.True(code.View.IsBreakpoint!(3));
                Key(WindowKey.End);
                host.Input(new(WindowAction.Composition,Text:"仮"));
                Assert.Equal(text,editor.Document!.Code);
                host.Input(new(WindowAction.Text,Text:" -- 終"));
                Assert.Contains(" -- 終",editor.Document.Code);
                Assert.True(editor.HasUnsavedChanges);
                Ctrl('F');
                host.Input(new(WindowAction.Text,Text:"first"));
                Key(WindowKey.Enter);
                Assert.Equal("first",code.View.Buffer.Selection);
                Capture("find");
                Key(WindowKey.Escape);
                Assert.True(panel.InCode);
                Ctrl('L');
                await shell.SyncAsync();
                Assert.Null(panel.Code);
                Click("document/"+code.Id);
                await shell.SyncAsync();
                Assert.Same(code.View,panel.Code!.View);
                Assert.Equal("first",code.View.Buffer.Selection);
                Ctrl('Z');
                Assert.Equal(text,editor.Document.Code);
                Ctrl('Y');
                Ctrl('S');
                await shell.SyncAsync();
                Assert.False(editor.HasUnsavedChanges);
                Assert.Equal(text.Replace("'first')","'first') -- 終"),File.ReadAllText(first));
                Assert.DoesNotContain("*",Assert.Single(panel.Frame.Nodes,n=>n.Key=="code-title").Semantics.Name!);
                host.Input(new(WindowAction.Key,WindowKey.Tab){Control=true});
                Assert.False(panel.InCode);
                host.Input(new(WindowAction.Key,WindowKey.Tab,Shift:true));
                Assert.True(panel.InCode);
                Capture("saved");
                var handle=host.Handle;
                await Task.Run(() =>
                {
                    var window=AutomationElement.FromHandle(handle);
                    var field=window.FindFirst(TreeScope.Descendants,new PropertyCondition(AutomationElement.AutomationIdProperty,"code/"+code.Id));
                    var pattern=(ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern);
                    Assert.False(pattern.Current.IsReadOnly);
                    Assert.Equal(File.ReadAllText(first),pattern.Current.Value);
                });
                RemoteDebugConnection connection;
                if (width==1100 && api==OutputMode.Vulkan)
                {
                    // Exercise the real test export once, capturing the process
                    // boundary. Connect a worker below without opening a game.
                    Click("debug.run");
                    await shell.SyncAsync();
                    Assert.True(launch!=null && File.Exists(launch.FileName),workspace.OperationStatus.Text);
                    Assert.Empty(workspace.EditorWorkspace.Children.OfType<RemoteDebugView>());
                    connection=shell.DebugEndpoint!;
                    Assert.Equal(connection.PipeName,launch.Environment[RemoteDebugConnection.EnvironmentName]);
                }
                else
                {
                    connection=await workspace.ShellDebug!(project);
                    await shell.SyncAsync();
                }
                var debug=Assert.IsType<Editor.UI.DebugPage>(panel.Debug);
                Assert.Single(debug.Points);
                var events=System.Threading.Channels.Channel.CreateUnbounded<DebugSnapshot>();
                connection.Changed+=snapshot=>events.Writer.TryWrite(snapshot);
                await using var session=new ProcessGameSession(await storage.LoadAsync(),_=>{},TimeSpan.FromSeconds(5),debuggerPipe:connection.PipeName);
                async Task<DebugSnapshot> Pause()
                {
                    using var deadline=new CancellationTokenSource(TimeSpan.FromSeconds(10));
                    while (true)
                    {
                        var snapshot=await events.Reader.ReadAsync(deadline.Token);
                        if (!snapshot.Paused) continue;
                        await shell.SyncAsync();
                        return snapshot;
                    }
                }
                Task started=session.StartAsync();
                await Pause();
                Click("debug-continue");
                Assert.Equal(3,(await Pause()).Location?.Line);
                Assert.Contains("value",debug.Variables.Value);
                Capture("paused");
                Click("debug-source");
                await shell.SyncAsync();
                Assert.Equal(2,panel.Code!.View.Row);
                Assert.Equal(3,panel.Code.View.Stopped);
                Click("document/"+debug.Id);
                await shell.SyncAsync();
                Click("debug-point/0");
                Click("debug-remove");
                await shell.SyncAsync();
                Assert.Empty(debug.Points);
                Click("debug-step");
                await shell.SyncAsync();
                await started.WaitAsync(TimeSpan.FromSeconds(6));
                Assert.Equal("first",session.Story.Text);
                Click("dismiss/"+debug.Id);
                await shell.SyncAsync();
                Assert.Null(panel.Debug);

                Click("debug.analyze");
                await shell.SyncAsync();
                var report=panel.Analysis!;
                int issue=Array.FindIndex(report.Rows,r=>r.Code=="KNE302" && r.Location.EndsWith("broken.krl:2"));
                Assert.True(issue>=0);
                panel.Command!("finding",$"finding/{report.Id}/{issue}");
                await shell.SyncAsync();
                Assert.Equal(1,panel.Code!.View.Diagnostic);
                Assert.Contains("KNE302",panel.Code.View.Status);
                Click("code-close");
                await shell.SyncAsync();
                Click("navigation.files");
                await shell.SyncAsync();
                Click("tree/game");
                Click(@"tree/game\scripts");
                Click(@"file/game\scripts\module.lua",true);
                await shell.SyncAsync();
                Assert.True(panel.Code!.Lua);
                Assert.DoesNotContain(panel.Frame.Nodes,n=>n.Key=="code-preview");
                host.Input(new(WindowAction.Text,Text:"-- черновик\r\n"));
                string draft=panel.Code.View.Value;
                string graph=Path.ChangeExtension(lua,".vlua");
                File.WriteAllText(graph,"occupied");
                Click("mode-graph");
                await shell.SyncAsync();
                Assert.True(File.Exists(lua));
                Assert.Equal("occupied",File.ReadAllText(graph));
                Assert.Contains("уже существует",panel.Code!.View.Status);
                File.Delete(graph);
                Click("mode-graph");
                await shell.SyncAsync();
                // The conversion event reloads the project asynchronously.
                // Keep pumping the shell until ownership actually changes.
                for (int i=0;i<200 && shell.Active && workspace.ShellBusy;i++)
                {
                    await Task.Delay(20);
                    await shell.SyncAsync();
                }
                Assert.False(shell.Active,panel.Code?.View.Status+" "+workspace.OperationStatus.Text);
                Assert.Equal(draft,workspace.Session.ActiveDocument!.Graph!.Compile());
                workspace.BrowserEditor.CodeMode.IsChecked=true;
                for (int i=0;i<200 && (workspace.ShellBusy || workspace.Session.ActiveDocument?.IsVisual!=false);i++)
                    await Task.Delay(20);
                await shell.SyncAsync();
                Assert.True(shell.Active);
                Assert.Equal(draft,panel.Code!.View.Value);
                Assert.Equal(draft,File.ReadAllText(lua));
            }
            finally
            {
                shell?.Dispose();
                if (workspace is { ShellClosed:false }) await WorkspaceTabsTests.Cleanup(workspace);
            }
        }
    },180);
}
#endif

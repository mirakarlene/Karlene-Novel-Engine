// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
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
    public Task OperationRoute(int width,int height,int dpi) =>
        LidaraPumpTests.OnVideoThread(async () =>
    {
        foreach (var api in new[] { OutputMode.Vulkan,OutputMode.OpenGL })
        {
            using var fixture = new TempProject();
            string root = fixture.ProjectPath;
            fixture.Write("engine/game.json","""{"main_menu":false,"auto_save":false,"rollback_depth":4}""");
            const string clean = "function main()\n state.value = 4\n d(nil, 'first')\n d(nil, 'second')\nend";
            const string source = "game/scenes/main.krl";
            string broken = "function main()\n"+string.Concat(Enumerable.Range(1,18)
                .Select(i => $" show_character('absent{i}.png')\n"))+"end";
            string main = fixture.Write(source,broken);
            var graph = new VisualScript { FunctionName="extra",Nodes=[
                new() { Id="start",Kind=ScriptNodeKind.Start,Next="pause" },
                new() { Id="pause",Kind=ScriptNodeKind.TextPause,Duration=65,Next="end" },
                new() { Id="end",Kind=ScriptNodeKind.End }] };
            fixture.Write("game/scenes/extra.knegraph",graph.Serialize());
            string input = Path.Combine(fixture.Root,"input.rpy");
            string target = Path.Combine(root,"game","scenes","converted.krl");
            File.WriteAllText(input,"label example:\n    \"Hello\"\n    return");
            var options = new ProjectBuildSettings { GameId=Guid.NewGuid().ToString("N"),
                ReleasePath=Path.Combine(fixture.Root,"release"),TestPath=Path.Combine(fixture.Root,"test"),
                ReleaseMode="framework_dependent",SaveLocation="local",TestMode="remote_debug" };
            await ProjectBuildSettingsStore.SaveAsync(root,options);
            var store = new UserSettingsStore(Path.Combine(fixture.Root,"profile","settings.json"));
            await store.SaveAsync(new UserSettings { ProjectsStoragePath=fixture.Root,UserName="Анна",
                Editor=new() { Startup="project",StartupProject=root,AutosaveMinutes=0,BackupMinutes=0,Toasts=false } });
            System.Diagnostics.ProcessStartInfo? launch = null;
            var factory = new EditorWindowFactory { Settings=store,ScriptSource=(_,_) => input,
                ScriptTarget=(_,_) => target,StartTestBuild=start => launch=start };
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
                    Assert.True(shell.Enabled || panel.Running);
                    var pixels = host.Draw(true)!;
                    Save($"operation-{api}-{width}-{stage}",
                        BitmapSource.Create(view.PixelWidth,view.PixelHeight,dpi,dpi,PixelFormats.Bgra32,null,pixels,4*view.PixelWidth));
                }
                async Task Files()
                {
                    Assert.True(workspace.IsVisible);
                    Assert.False(shell.Active);
                    await workspace.ShellCommandAsync("navigation.files");
                    await shell.SyncAsync();
                    Assert.True(shell.Enabled);
                    Assert.False(workspace.IsVisible);
                }
                async Task Command(string name)
                {
                    if (!shell.Enabled) await shell.SyncAsync();
                    Assert.True(shell.Enabled,$"Before {name} active {shell.Active} busy {workspace.ShellBusy} status {panel.Status}");
                    Click(name);
                    await shell.SyncAsync();
                    Assert.Null(shell.Fallback);
                }
                var dialogs = new OperationDialogs(workspace);
                using var monitor = dialogs;
                await Command("debug.analyze");
                Assert.Contains(Directory.GetFiles(Path.Combine(root,"reports")),p => p.EndsWith(".txt"));
                var page = Assert.IsType<KNE.Editor.UI.AnalysisPage>(panel.Analysis);
                Assert.True(panel.ShowingAnalysis);
                Assert.True(page.Rows.Length >= 18);
                Capture("analysis");
                var handle = host.Handle;
                await Task.Run(() =>
                {
                    var window = AutomationElement.FromHandle(handle);
                    var list = window.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty,"findings"));
                    Assert.Equal("Диагностика проекта",list.Current.Name);
                    var row = window.FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty,$"finding/{page.Id}/0"));
                    Assert.NotNull(row);
                    Assert.Contains(page.Rows[0].Message,row.Current.Name);
                });
                panel.Focus("findings");
                host.Input(new(WindowAction.Key,WindowKey.End));
                Assert.Contains(panel.Frame.Nodes,n => n.Key == $"finding/{page.Id}/{page.Rows.Length-1}");
                host.Input(new(WindowAction.Key,WindowKey.Home));
                var issue = Array.FindIndex(page.Rows,r => r.Code == "KNE302" && r.Location.EndsWith(":2"));
                Assert.True(issue >= 0);
                string key = $"finding/{page.Id}/{issue}";
                // Same length and line count, different text. Do not select the old location.
                File.WriteAllText(main,broken.Replace("absent","edited"));
                await Command(key);
                Assert.True(shell.Active);
                Assert.Null(workspace.Session.ActiveDocument);
                Assert.Contains("Повторите",panel.Status);
                await Command("debug.analyze");
                Assert.NotEqual(page.Id,panel.Analysis!.Id);
                panel.Command!("finding",key);
                await shell.SyncAsync();
                Assert.Null(workspace.Session.ActiveDocument);
                host.Input(new(WindowAction.Key,WindowKey.Home));
                for (int i=0;i<issue;i++) host.Input(new(WindowAction.Key,WindowKey.Down));
                host.Input(new(WindowAction.Key,WindowKey.Enter));
                await shell.SyncAsync();
                Assert.True(main == workspace.Session.ActiveDocument?.FilePath,
                    $"Focus {panel.Focused}, status {panel.Status}, active {workspace.Session.ActiveDocument?.FilePath}");
                Assert.Equal(workspace.BrowserEditor.CodeEditor.Document.GetLineByNumber(2).Offset,
                    workspace.BrowserEditor.CodeEditor.CaretIndex);
                workspace.BrowserEditor.CodeEditor.Text = clean;
                await Files();
                await Command("document/"+panel.Analysis.Id);
                await Command($"finding/{panel.Analysis.Id}/{issue}");
                Assert.True(shell.Active);
                Assert.Contains("Повторите",panel.Status);
                await Command("debug.analyze");
                Assert.DoesNotContain(panel.Analysis!.Rows,r => r.Code == "KNE302");
                Assert.Single(panel.Frame.Nodes,n => n.Key.StartsWith("document/analysis-"));
                int block = Array.FindIndex(panel.Analysis.Rows,r => r.Location.EndsWith("блок pause"));
                Assert.True(block >= 0,string.Join(", ",panel.Analysis.Rows.Select(r=>r.Location)));
                Capture("fixed");
                await Command($"finding/{panel.Analysis.Id}/{block}");
                Assert.Contains("pause",workspace.BrowserEditor.EditorStatus.Text);
                await Files();
                await Command("dismiss/"+panel.Analysis.Id);
                Assert.Null(panel.Analysis);
                await Command("translations");
                Assert.True(dialogs.Translated,dialogs.Failure);
                await Command("import");
                Assert.Equal(1,dialogs.Reviews);
                Assert.False(File.Exists(target));
                Assert.True(shell.Active);
                dialogs.AcceptImport = true;
                await Command("import");
                Assert.True(File.Exists(target),$"{dialogs.Reviews} reviews, {dialogs.Failure} {workspace.OperationStatus.Text} {shell.Enabled} {panel.Status}");
                Assert.EndsWith("-- reviewed",File.ReadAllText(target));
                Assert.Equal(target,workspace.Session.ActiveDocument?.FilePath);
                await Files();
                await Command("debug.analyze");
                Capture("import");
                Assert.DoesNotContain(panel.Analysis!.Rows,r => r.Level == "Ошибка");
                Click("debug.build");
                var building = shell.SyncAsync();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                while (!building.IsCompleted && watch.Elapsed.TotalSeconds < 15 &&
                       !(Directory.Exists(options.ReleasePath) && Directory.EnumerateDirectories(options.ReleasePath,".kne-build-*").Any()))
                    await Task.Delay(5);
                Assert.True(!building.IsCompleted && Directory.Exists(options.ReleasePath) &&
                    Directory.EnumerateDirectories(options.ReleasePath,".kne-build-*").Any(),dialogs.Failure ?? workspace.OperationStatus.Text);
                Assert.True(panel.Running);
                Capture("busy");
                Assert.True(Assert.Single(panel.Frame.Nodes,n => n.Key == "debug.run").Semantics.Disabled);
                if (width == 1100) Click("cancel");
                else host.Input(new(WindowAction.Key,WindowKey.Escape));
                await building;
                Assert.Contains("отменена",panel.Status);
                Assert.Empty(Directory.GetFileSystemEntries(options.ReleasePath));
                Assert.Null(launch);
                Assert.True(shell.Enabled);
                Capture("cancel");
                Assert.Null(dialogs.Failure);

                Click("debug.run");
                var starting = shell.SyncAsync();
                watch.Restart();
                while (!starting.IsCompleted && watch.Elapsed.TotalSeconds < 15 &&
                       !(Directory.Exists(options.TestPath) && Directory.EnumerateDirectories(options.TestPath,".kne-build-*").Any()))
                    await Task.Delay(5);
                Assert.True(!starting.IsCompleted && Directory.Exists(options.TestPath) &&
                    Directory.EnumerateDirectories(options.TestPath,".kne-build-*").Any(),workspace.OperationStatus.Text);
                Click("cancel");
                await starting;
                Assert.Null(launch);
                Assert.Empty(workspace.EditorWorkspace.Children.OfType<RemoteDebugView>());
                Assert.Empty(Directory.GetFileSystemEntries(options.TestPath));
                Assert.True(shell.Enabled);

                // Do the expensive SDK publishes once. Rendering and cancellation
                // above exercise both APIs at both sizes without sharing projects.
                if (width == 1100 && api == OutputMode.Vulkan)
                {
                    await Command("debug.build");
                    var output = GameBuildExporter.OutputNames(workspace.Session.Project!.CreationName,options,false);
                    string release = Path.Combine(options.ReleasePath,output.Directory);
                    Assert.True(File.Exists(Path.Combine(release,"game",output.Executable)),workspace.OperationStatus.Text);
                    Assert.True(File.Exists(Path.Combine(release,"runtime-source","KNE-Runtime-Source.zip")));
                    // Cancel another publish after dotnet has produced output.
                    // The preceding successful export must stay intact.
                    string marker = Path.Combine(release,".kne-build.json");
                    var published = File.GetLastWriteTimeUtc(marker);
                    Click("debug.build");
                    var rebuild = shell.SyncAsync();
                    watch.Restart();
                    while (!rebuild.IsCompleted && watch.Elapsed.TotalSeconds < 30 &&
                           (!panel.Running || panel.Status == "Сборка релиза…" || panel.Status.StartsWith("Публикация Windows") ||
                            string.IsNullOrWhiteSpace(panel.Status)))
                        await Task.Delay(10);
                    Assert.False(rebuild.IsCompleted,workspace.OperationStatus.Text);
                    host.Input(new(WindowAction.Key,WindowKey.Tab));
                    Assert.Equal("cancel",panel.Focused);
                    host.Input(new(WindowAction.Key,WindowKey.Enter));
                    await rebuild;
                    Assert.Contains("отменена",panel.Status);
                    Assert.Equal(published,File.GetLastWriteTimeUtc(marker));
                    Assert.True(File.Exists(Path.Combine(release,"game",output.Executable)));
                    Assert.Empty(Directory.GetDirectories(options.ReleasePath,".kne-build-*"));
                    var failed = await Assert.ThrowsAsync<IOException>(() => GameBuildExporter.RunToolAsync(
                        "dotnet",["build","does-not-exist.csproj"],fixture.Root,null,CancellationToken.None));
                    Assert.Contains("с кодом 1.",failed.Message);
                    await Command("debug.run");
                    Assert.True(launch != null && File.Exists(launch.FileName),workspace.OperationStatus.Text);
                    Assert.False(shell.Active);
                    await CheckTestPlayerAsync(workspace,launch,main);
                    await Files();
                }
                workspace.Close();
                await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
                Assert.True(workspace.ShellClosed);
            }
            finally
            {
                shell?.Dispose();
                if (workspace is { ShellClosed:false })
                {
                    foreach (var debug in workspace.EditorWorkspace.Children.OfType<RemoteDebugView>().ToArray())
                        await WorkspaceTabsTests.Invoke(workspace,"CloseRemoteDebugAsync",debug);
                    await WorkspaceTabsTests.Cleanup(workspace);
                }
            }
        }
    },360);
}
#endif

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.IO;
using System.Runtime.Loader;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Tests.Phase8;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed class GameExtensionTests
{
    [GpuTheory]
    [InlineData(OutputMode.Vulkan,1280,720)]
    [InlineData(OutputMode.OpenGL,640,480)]
    public async Task PreviewScreens(OutputMode api,int width,int height)
    {
        List<WeakReference> contexts=[];
        await LidaraPumpTests.OnVideoThread(async () =>
        {
            using var copy=new CompatibilityProject("A");
            GameExtensionFixture.Prepare(copy);
            var project=await copy.LoadAsync();
            project.PluginSandboxMode=PluginSandbox.Trusted;
            project.Engine.Window.Width=width;
            project.Engine.Window.Height=height;
            var displays=new PreviewDisplays(()=>new SceneDisplay { Probe=new PreviewCapture(api) });
            string file=project.MainScenePath;
            var selection=new EditorSelection(file,File.ReadAllText(file),5,null,false,"main",false);
            foreach (bool scene in new[]{ true,false })
            {
                var output=new LidaraPreviewReceiver(displays,project,api,project.Title,
                    scene ? new(0,0,1920,1080) : null);
                if (scene) output.SetStatus("Тестировать сцену",true,true,false,false);
                await using var run=new EditorPreviewFactory().CreateRun(project,selection,scene,()=>output);
                List<Exception> errors=[];
                output.Failed=errors.Add;
                output.Command=_=>errors.Add(new Exception("Input escaped the modal"));
                await run.StartAsync(default);
                await run.PublishAsync(default);
                Assert.True(output.HasModal,run.Current?.Snapshot.Story.Text);
                var page=output.Modal!;
                void Key(WindowKey key)=>output.Input(new(WindowAction.Key,key));
                void Capture(string name)
                {
                    if (Environment.GetEnvironmentVariable("KNE_EMBEDDING_REPORT") is not {} folder) return;
                    byte[]? pixels=null;
                    var device=output.Window.Device;
                    device.Capture=bytes=>pixels=bytes.ToArray();
                    try { output.Input(new(WindowAction.Repaint)); }
                    finally { device.Capture=null; }
                    Assert.NotNull(pixels);
                    var (w,h)=SceneWindow.Size(output.Window.Metrics());
                    var image=BitmapSource.Create(w,h,96,96,PixelFormats.Bgra32,null,pixels,w*4);
                    var png=new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(image));
                    using var stream=File.Create(Path.Combine(folder,$"E-{api}-{(scene ? "scene" : "frame")}-{name}.png"));
                    png.Save(stream);
                }
                Capture("form");
                output.Input(new(WindowAction.Text, Text:"Мира"));
                Key(WindowKey.Tab);
                Assert.Equal("field/save",page.FocusedAction);
                Key(WindowKey.Tab);
                Assert.Equal("field/last",page.FocusedAction);
                Key(WindowKey.Tab);
                Assert.Equal("back",page.FocusedAction);
                Key(WindowKey.Tab);
                Assert.Contains(page.Frame.Nodes,n=>n.Id==page.Focus && n.Key=="field/name");
                Key(WindowKey.PageDown);
                Assert.Contains(page.Frame.Nodes,n=>n.Key=="field/last");
                Capture("last");
                Key(WindowKey.Escape);
                Assert.False(output.HasModal);
                await run.PublishAsync(default);
                Assert.False(output.HasModal);
                if (scene)
                {
                    await run.Scene!.AdvanceAsync();
                    await run.PublishAsync(default);
                    Assert.True(output.HasModal);
                    Assert.Contains(page.Frame.Nodes,n=>n.Key=="custom-card");
                    Capture("card");
                    contexts.Add(new(AssemblyLoadContext.All.Single(c=>c.IsCollectible &&
                        c.Assemblies.Any(a=>a.GetType("CardProvider")!=null))));
                    // Closing a preview with a mounted component must detach
                    // the UI before disposing the provider that created it.
                }
                Assert.Empty(errors);
            }
        },100);
        for(int i=0;i<8 && contexts.Any(c=>c.IsAlive);i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(20);
        }
        Assert.False(Assert.Single(contexts).IsAlive);
    }

    [Fact]
    public async Task ReviewedInventory()
    {
        using var copy=new CompatibilityProject("A");
        GameExtensionFixture.Prepare(copy);
        var project=await copy.LoadAsync();
        Assert.True(GameExtensionProfile.Matches(project,default),ReviewedGame.Inventory(project,default));
        project.PluginSandboxMode=PluginSandbox.Limited;
        Assert.Throws<InvalidOperationException>(() => PlayerCompatibility.Read(project,true,default));
        project.PluginSandboxMode=PluginSandbox.Trusted;
        var scan=PlayerCompatibility.Read(project,true,default);
        var plan=ShellPlan.Decide(PlayerShellRequest.Resolve(new("lidara","auto"),default,default),scan);
        Assert.True(plan.TryLidara);
        Assert.False(plan.AllowWpf);
        Assert.Throws<InvalidDataException>(() => PlayerCompatibility.Read(project,false,default));
#if KNE_LIDARA_EXPORT
        var performance=PerformanceSettingsStore.LoadProject(copy.Root);
        performance.SavesPath="saves";
        await PerformanceSettingsStore.SaveProjectAsync(copy.Root,performance,default);
        Assert.True(GameExtensionProfile.Matches(project,default),ReviewedGame.Inventory(project,default));
#endif
    }

    [Fact]
    public async Task DeferredSourceIsPinnedAndCancellationDoesNotMountAView()
    {
        using var copy = new CompatibilityProject("A");
        GameExtensionFixture.Prepare(copy);
        var project = await copy.LoadAsync();
        project.PluginSandboxMode = PluginSandbox.Trusted;
        await using var player = await GameScreenSession.StartAsync(project, default);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => player.ShowAsync("profile", new(true)));
        Assert.Null(player.View);
        File.AppendAllText(Path.Combine(copy.Root, "plugins", "form.lua"), "\nerror('changed')");
        await Assert.ThrowsAsync<InvalidDataException>(() => player.ShowAsync("profile", default));
        Assert.Null(player.View);
        Assert.False(GameExtensionProfile.Matches(project, default));
    }

    [Fact]
    public async Task RealWorkerExecutesBlockAndRestoresWithoutReopeningScreen()
    {
        using var copy=new CompatibilityProject("A");
        GameExtensionFixture.Prepare(copy);
        var project=await copy.LoadAsync();
        project.PluginSandboxMode=PluginSandbox.Trusted;
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(25));
        var token=timeout.Token;
        await using var worker=new ProcessGameSession(project,_=>{},pluginsEnabled:true);
        await worker.StartAsync(token);
        Assert.Equal("profile",Assert.Single(worker.PluginScreens));
        Assert.Contains("first|second:1",worker.Story.Text);
        var point=await worker.GetCheckpointAsync(token);
        Assert.Equal(1,ExtensionSnapshot.Read(point.State)["logic"].GetProperty("port").GetInt32());
        await worker.AdvanceAsync(token);
        Assert.Equal("card",Assert.Single(worker.PluginScreens));
        await worker.RestoreAsync(point,token);
        Assert.Empty(worker.PluginScreens);
        Assert.Equal(1,ExtensionSnapshot.Read((await worker.GetCheckpointAsync(token)).State)["logic"].GetProperty("port").GetInt32());
    }
}
#endif

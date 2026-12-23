// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.Text.Json;
using KNE.Graphics.Abstractions;
using KNE;
using KNE.Rendering;
using Kne.GraphicsPrototype.Adapter;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

public sealed class FullSceneTests
{
    private static JsonElement Read(string relative) => JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "inputs/full", relative)));

    // The host supplies screen primitives. Only the settings panel and title
    // are needed to distinguish the two layers. No WPF control is constructed.
    private static SceneResources Resources(int width)
    {
        var c = RecordTests.Resources(false);
        var files = new[] { "lines", "strong" }.ToImmutableDictionary(
            key => $"game/{key}.kneshader",key => Read($"{width}/{key}.kneshader").GetRawText());
        var batch = new ProjectShaderCache().Prepare(c, SceneSnapshot.Empty with { Shaders = [.. files.Keys] },files);
        Assert.Equal(2,batch.Kernels.Length);
        Assert.NotEqual(batch.Kernels[0].Key.Id,batch.Kernels[1].Key.Id);
        Rect panel = new(294,76,692,568);
        return c with
        {
            Project = "full", Images = c.Images.Add("game/night.png", new("night",4,3)),
            Programs = batch.Resources.Programs,
            Screens = c.Screens.Add("settings", [
                new(panel,panel,new Rectangle(0xFF21162F)),
                new(new(340,114,600,66),panel,new Text("Настройки","Segoe UI","ru",40,400,0xFFFFFFFF,[]))
            ])
        };
    }

    private static string Signature(DrawingFrame frame) => JsonSerializer.Serialize(new
    {
        frame.Time, frame.Plan.Passes, frame.Plan.Textures,
        list = frame.Commands.Select(d => new { d.Layer, d.Bounds, d.Clip, d.Opacity, d.GroupOpacity, d.Blend,
            kind = d.Paint.GetType().Name, paint = (object)d.Paint })
    });

    [Fact]
    public async Task PlayerAndPreviewMatchEveryFullFrameAtBothSizes()
    {
        // With Test-Frames.ps1 these are independent live results, one from
        // each role. The default test remains portable on a Core-only host.
        string? capture = Environment.GetEnvironmentVariable("KNE_FRAME_CAPTURE");
        JsonElement? live = capture == null ? null : JsonSerializer.Deserialize<JsonElement>(
            File.ReadAllText(Path.Combine(capture, "sessions.json")));
        if (live != null) Assert.Equal(10, live.Value.GetArrayLength());
        var expected = new List<string>();
        foreach (int width in new[] {1280,960})
        {
            var manifest = Read($"{width}/scene.json");
            var records = Read($"{width}/session.json");
            var size = manifest.GetProperty("clientDip");
            var dpi = manifest.GetProperty("dpi");
            var view = new GameViewport(size[0].GetDouble(),size[1].GetDouble(),dpi[0].GetDouble()/96,dpi[1].GetDouble()/96);
            var resources = Resources(width);
            foreach (var role in new[] {"record","player","preview"})
            {
                var stream = new SceneSession();
                var target = new Recorder();
                using var surface = new SceneSurface(stream,target);
                var theme = RecordTests.Theme();
                long generation = stream.BeginSession(resources.Project);
                int reads = 0;
                foreach (var sample in manifest.GetProperty("frames").EnumerateArray())
                {
                    int version = sample.GetProperty("version").GetInt32();
                    string name = sample.GetProperty("name").GetString()!;
                    if (name == "restore")
                    {
                        generation = stream.BeginSession(resources.Project);
                        theme = theme with { Footer = [.. theme.Footer.Select(c => c.Text == "Загрузить" ? c with { Enabled = true } : c)] };
                    }
                    var update = await stream.ConfirmAsync(generation,version,new("ru",1280,720), _ =>
                    {
                        reads++;
                        var snapshot = RecordedScene.Snapshot(records,version);
                        if (live != null && role != "record")
                        {
                            var row = live.Value[version-1];
                            Assert.Equal(version,row.GetProperty("version").GetInt32());
                            snapshot = row.GetProperty(role).Deserialize<RuntimeSnapshot>()!;
                        }
                        return Task.FromResult(snapshot);
                    });
                    var frame = surface.Prepare(view,RecordedScene.Time(sample),theme,resources)!;
                    int index = target.Frames.Count;
                    Assert.True(surface.TryPresent(frame));
                    Assert.Equal(sample.GetProperty("version").GetInt32(),frame.Id.Publication);
                    Assert.Equal(manifest.GetProperty("clientPixels")[0].GetInt32(),frame.Width);
                    Assert.Equal(manifest.GetProperty("clientPixels")[1].GetInt32(),frame.Height);
                    // Independent WPF bounds, including the overflowing portion
                    // of UniformToFill and the two different screen parents.
                    foreach (var item in sample.GetProperty("layers").EnumerateArray())
                    {
                        var id = item.GetProperty("id").GetString();
                        double[] rect = item.GetProperty("rect").Deserialize<double[]>()!;
                        if (rect[2] == 0) continue;
                        Rect actual;
                        if (id is "BackgroundImage" or "CharacterImage")
                            actual = frame.Commands.Single(c => c.Layer == (id == "BackgroundImage" ? "background" : "sprite")).Bounds;
                        else if (id is "MainScriptScreenViewbox" or "ScriptScreenViewbox")
                        {
                            var prefix = id == "MainScriptScreenViewbox" ? "main:" : "overlay:";
                            var panel = frame.Commands.First(c => c.Layer.StartsWith(prefix,StringComparison.Ordinal)).Bounds;
                            double scale = rect[2]/1280;
                            actual = new(panel.X-294*scale,panel.Y-76*scale,panel.Width/692*1280,panel.Height/568*720);
                        }
                        else continue;
                        Assert.Equal(rect[0],actual.X,id == "CharacterImage" ? 6 : 3);
                        Assert.Equal(rect[1],actual.Y,id == "CharacterImage" ? 6 : 3);
                        Assert.Equal(rect[2],actual.Width,id == "CharacterImage" ? 6 : 3);
                        Assert.Equal(rect[3],actual.Height,id == "CharacterImage" ? 6 : 3);
                    }
                    var signature = Signature(frame);
                    if (width == 1280 && role == "record") expected.Add(signature);
                    else Assert.True(expected[index] == signature, $"{role} {width} {name}");

                    if (name == "phase125")
                    {
                        Assert.Equal(PresentationEffects.None,update!.Value.Effects);
                        Assert.Same(target.Frames[index-1].Plan,frame.Plan);
                        Assert.Equal(125,frame.Time.TotalMilliseconds);
                    }
                    if (name == "choice")
                        Assert.Equal([1,2],surface.Content!.Answers.Select(x => x.Index).ToArray());
                    if (name is "main" or "overlay")
                    {
                        var settings = frame.Commands.Where(x => x.Layer == name+":settings").ToArray();
                        Assert.Equal(2,settings.Length);
                        Assert.All(settings,x => Assert.Equal(.4,x.GroupOpacity));
                        Assert.Equal(name == "main",frame.Commands.IndexOf(settings[0]) <
                            frame.Commands.IndexOf(frame.Commands.First(x=>x.Layer=="dialogue")));
                    }
                    if (version is 6 or 7 or 8)
                    {
                        Assert.Equal(2,frame.Plan.Passes.Length);
                        var fx = Assert.IsType<ApplyProgram>(frame.Commands[^1].Paint);
                        string key = version == 6 ? "game/lines.kneshader" : "game/strong.kneshader";
                        Assert.Equal(resources.Programs[key].Id,fx.Program.Id);
                        Assert.Equal(EffectKernel.Entry,fx.EntryPoint);
                        Assert.Empty(fx.Parameters); // scanline strength is a node constant
                        Assert.True(fx.UsesTime);
                    }
                    else Assert.DoesNotContain(frame.Commands,d => d.Paint is ApplyProgram);
                    if (version == 10)
                    {
                        Assert.True(surface.Content!.ReturnToMenu);
                        Assert.Empty(frame.Commands);
                        Assert.Empty(frame.Plan.Textures);
                    }
                }
                Assert.Equal(10,reads);
                Assert.Equal(11,target.Frames.Count);
            }
        }
    }
}

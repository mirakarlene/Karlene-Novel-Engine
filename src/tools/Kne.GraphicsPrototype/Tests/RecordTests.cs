// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Text.Json;
using KNE;
using Kne.GraphicsPrototype.Adapter;
using Graphics.Abstractions;
using KNE.Rendering;
using Xunit;

namespace Kne.GraphicsPrototype.Tests;

internal sealed class Recorder : IDrawingTarget
{
    internal List<DrawingFrame> Frames { get; } = [];
    public void Present(DrawingFrame frame) => Frames.Add(frame);
}

public class RecordTests
{
    private static readonly PresentationArea Area = new("ru", 1280, 720);
    private static readonly GameViewport Full = new(1280, 720, 1, 1);
    private static string PathOf(string name) => Path.Combine(AppContext.BaseDirectory, "inputs", name);
    private static JsonElement Json(string name) => JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(PathOf(name)));
    private static JsonElement Expected(string file, string action) =>
        Json("wpf/" + file + ".json").EnumerateArray().Single(r => r.GetProperty("Action").GetString() == action)
            .GetProperty("Observed");

    // Worker records contain requests, results and unrelated diagnostics.
    // Only confirmed gameplay publications feed the portable scene builder.
    private static RuntimeSnapshot Read(JsonElement trace, int step, string command)
    {
        var messages = trace[step - 1].GetProperty("Observation");
        Assert.Equal(command, messages[0].GetProperty("Command").GetString());
        var result = messages[messages.GetArrayLength() - 1];
        Assert.Equal("result", result.GetProperty("Type").GetString());
        return result.GetProperty("Snapshot").Deserialize<RuntimeSnapshot>()!;
    }

    private static DrawingFrame Paint(SceneSurface surface, string draft = "")
    {
        var frame = surface.Prepare(Full, TimeSpan.Zero, new(), SceneResources.Empty, draft)!;
        Assert.True(surface.TryPresent(frame));
        return frame;
    }

    [Fact]
    public async Task A_RestartAndMenuKeepOldPublicationsImmutable()
    {
        var trace = Json("worker/A.json");
        var session = new SceneSession();
        var recorder = new Recorder();
        using var surface = new SceneSurface(session, recorder);
        foreach (int start in new[] { 3, 6 })
        {
            long id = session.BeginSession();
            await session.ConfirmAsync(id, 1, Area, _ => Task.FromResult(Read(trace, start, "start")));
            var line = Paint(surface);
            Assert.Equal(id, line.Id.Session);
            var expected = Expected("A", start == 3 ? "start" : "restart");
            Assert.Equal(expected.GetProperty("Text").GetString(), Assert.IsType<Text>(line.Commands.Last().Paint).Value);
            var end = await session.ConfirmAsync(id, 2, Area, _ => Task.FromResult(Read(trace, start + 1, "advance")));
            Assert.Equal(PresentationEffects.Clear, end!.Value.Effects);
            Assert.Empty(Paint(surface).Commands);
            Assert.True(surface.Content!.ReturnToMenu);
        }
        Assert.Equal(4, recorder.Frames.Count);
        Assert.Equal(Expected("A", "return").GetProperty("Retained").GetString(),
            Assert.IsType<Text>(recorder.Frames[0].Commands.Last().Paint).Value);
    }

    [Fact]
    public async Task B_ChoiceClockAndDraftAreIndependentOfTheFrameClock()
    {
        var trace = Json("worker/B.json");
        var session = new SceneSession();
        long id = session.BeginSession();
        using var surface = new SceneSurface(session, new Recorder());
        int publication = 0;
        async Task<PresentationEffects> Step(int i, string kind)
        {
            var update = await session.ConfirmAsync(id, ++publication, Area, _ => Task.FromResult(Read(trace, i, kind)));
            Paint(surface);
            return update!.Value.Effects;
        }

        await Step(1, "restore");
        var choice = surface.Content!;
        var buttons = Expected("B", "choice").GetProperty("Applied");
        Assert.Equal(buttons.GetArrayLength(), choice.Answers.Length);
        foreach (var answer in choice.Answers)
        {
            var expected = buttons[answer.Index - 1];
            Assert.Equal(expected.GetProperty("Tag").GetInt32(), answer.Index);
            Assert.Equal(expected.GetProperty("Text").GetString(), answer.Option.Text);
            Assert.Equal(expected.GetProperty("IsEnabled").GetBoolean(), answer.Option.IsEnabled);
            Assert.Contains(choice.Commands, c => c.Bounds == answer.Bounds &&
                c.Paint is Text t && t.Value == answer.Option.Text && t.Alignment.ToString() == expected.GetProperty("Alignment").GetString());
        }
        Assert.Equal(1, session.Current!.Answers[0].Select()!.Option);
        Assert.Equal(Expected("timer", "restore").GetProperty("Remaining").GetDouble(), choice.Timer!.RemainingSeconds);
        await Step(3, "tick");
        surface.Prepare(Full, TimeSpan.FromSeconds(10), new(), SceneResources.Empty);
        Assert.Equal(Expected("timer", "tick 1.75").GetProperty("Remaining").GetDouble(), surface.Content!.Timer!.RemainingSeconds);
        Assert.Equal(2, choice.Timer.RemainingSeconds);

        Assert.True((await Step(5, "tick")).HasFlag(PresentationEffects.FocusInput));
        Assert.Null(surface.Content!.Timer);
        Assert.Equal("Мира", Assert.IsType<Text>(Paint(surface, "Мира").Commands.Last().Paint).Value);
        Assert.Equal("Имя", session.Current!.Snapshot.Story.Text);
        await Step(9, "input");
        Assert.Equal("Lua:2:Мира", Assert.IsType<Text>(surface.Content!.Commands.Last().Paint).Value);
        await Step(19, "restore");
        Assert.True(session.Current!.ShowInput);
        await Step(23, "restore");
        Assert.Equal("", surface.Content!.Answers[0].Option.Text);
        await Step(25, "choose");
        Assert.Equal(Expected("B", "choose").GetProperty("Kind").GetString(), session.Current!.Snapshot.Story.Kind);
        await Step(27, "input");
        Assert.Equal("Lua:1:Аня", Assert.IsType<Text>(surface.Content!.Commands.Last().Paint).Value);
    }

    // Use real remapped assets. Reading the PNG header is sufficient for
    // layout and avoids loading a windowing system or a native decoder.
    private static SceneResources Resources(bool motion)
    {
        var resources = SceneResources.Empty;
        var images = resources.Images.ToBuilder();
        foreach (string name in new[] { "actor", "bg" })
        {
            string key = $"game/{name}.png";
            var bytes = File.ReadAllBytes(PathOf("C/" + key));
            images.Add(key, new(name, BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)),
                BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20))));
        }
        const string shader = "game/negative.kneshader";
        string text = File.ReadAllText(PathOf("C/" + shader));
        if (motion) text = text.Replace("ShaderInvert", "ShaderScanlines");
        var nodes = JsonSerializer.Deserialize<JsonElement>(text).GetProperty("Nodes");
        var filter = nodes[1].GetProperty("Kind").GetString() switch
        {
            "ShaderInvert" => Filter.Invert,
            "ShaderScanlines" => Filter.Scanlines,
            _ => throw new InvalidDataException()
        };
        return new(1, images.ToImmutable(), resources.Programs.Add(shader, new("negative", filter)), resources.Screens);
    }

    private static SceneTheme Theme()
    {
        var theme = Json("C/engine/theme.json");
        var panel = theme.GetProperty("dialogue");
        return new(theme.GetProperty("character_width").GetInt32(), panel.GetProperty("height").GetInt32(),
            panel.GetProperty("margin").GetInt32(), FontSize: panel.GetProperty("font_size").GetInt32())
        {
            // Fixed Segoe UI 12 advances in DIP, measured with WPF FormattedText.
            Footer = [new("Назад", 32.646667, false), new("История", 46.546667, true),
                new("Авто", 26.05, true), new("Сохранить", 57.996667, true),
                new("Загрузить", 53.333333, false), new("Меню", 33.736667, true)]
        };
    }

    [Theory]
    [InlineData("C", 1280)]
    [InlineData("C", 960)]
    [InlineData("Cmotion", 1280)]
    [InlineData("Cmotion", 960)]
    public async Task C_CommandsMatchWpfLayout(string scene, int width)
    {
        string path = $"references/{scene}-{width}/";
        var manifest = Json(path + "scene.json");
        var snapshots = Json(path + "session.json");
        var size = manifest.GetProperty("clientDip");
        var dpi = manifest.GetProperty("dpi");
        var view = new GameViewport(size[0].GetDouble(), size[1].GetDouble(), dpi[0].GetDouble() / 96, dpi[1].GetDouble() / 96);
        var session = new SceneSession();
        var recorder = new Recorder();
        using var surface = new SceneSurface(session, recorder);
        var resources = Resources(scene == "Cmotion");
        var theme = Theme();
        long generation = session.BeginSession();
        int reads = 0;
        foreach (var sample in manifest.GetProperty("frames").EnumerateArray())
        {
            int version = sample.GetProperty("version").GetInt32();
            var update = await session.ConfirmAsync(generation, version, Area, _ =>
            {
                reads++;
                return Task.FromResult(snapshots[version - 1].GetProperty("snapshot").Deserialize<RuntimeSnapshot>()!);
            });
            var time = TimeSpan.FromMilliseconds(sample.GetProperty("shaderMs").Deserialize<int?>() ?? 0);
            var frame = surface.Prepare(view, time, theme, resources)!;
            Assert.True(surface.TryPresent(frame));
            Assert.Equal(time, frame.Time);
            if (version == 3)
            {
                Assert.True(surface.Content!.ReturnToMenu);
                Assert.Empty(frame.Commands);
                continue;
            }

            // A local preview may deserialize an equivalent but entirely
            // separate snapshot. Compare paint values, not array identities.
            var preview = new SceneSession();
            await preview.ConfirmAsync(preview.BeginSession(), version, Area, _ =>
                Task.FromResult(snapshots[version - 1].GetProperty("snapshot").Deserialize<RuntimeSnapshot>()!));
            using var other = new SceneSurface(preview, new Recorder());
            var independent = other.Prepare(view, time, Theme(), Resources(scene == "Cmotion"))!;
            Assert.Equal(frame.Projection, independent.Projection);
            Assert.Equal(frame.Commands.Length, independent.Commands.Length);
            for (int i = 0; i < frame.Commands.Length; i++)
            {
                var a = frame.Commands[i];
                var b = independent.Commands[i];
                if (a.Paint is Text original)
                {
                    var copy = Assert.IsType<Text>(b.Paint);
                    Assert.Equal(original.Spans.ToArray(), copy.Spans.ToArray());
                    b = b with { Paint = copy with { Spans = original.Spans } };
                }
                Assert.Equal(a, b);
            }

            var boxes = sample.GetProperty("bounds").EnumerateArray().ToDictionary(x => x.GetProperty("Name").GetString()!);
            var stage = sample.GetProperty("stageInClient");
            var list = frame.Commands;
            void Match(int index, string id)
            {
                var rect = frame.Projection.Pixels(list[index].Bounds);
                var b = boxes[id];
                // Independent projection from the measured WPF Viewbox edges.
                double sx = (stage[2].GetDouble() - stage[0].GetDouble()) / 1280;
                double sy = (stage[3].GetDouble() - stage[1].GetDouble()) / 720;
                Assert.InRange(Math.Abs(rect.X - (stage[0].GetDouble() + b.GetProperty("x").GetDouble() * sx) * view.DpiX), 0, 1);
                Assert.InRange(Math.Abs(rect.Y - (stage[1].GetDouble() + b.GetProperty("y").GetDouble() * sy) * view.DpiY), 0, 1);
                Assert.InRange(Math.Abs(rect.Width - b.GetProperty("width").GetDouble() * sx * view.DpiX), 0, 1);
                Assert.InRange(Math.Abs(rect.Height - b.GetProperty("height").GetDouble() * sy * view.DpiY), 0, 1);
                if (b.GetProperty("text").GetString() is { } value)
                    Assert.Equal(value.ReplaceLineEndings("\n"), Assert.IsType<Text>(list[index].Paint).Value);
            }
            Match(0, "DefaultBackground");
            Match(1, "BackgroundImage");
            Match(2, "CharacterImage");
            Match(3, "DialoguePanel");
            Match(4, "SpeakerText");
            Match(5, "DialogueText");
            Match(16, "PauseButton");
            Assert.Equal("bg", Assert.IsType<Image>(list[1].Paint).Texture.Id);
            Assert.Equal("actor", Assert.IsType<Image>(list[2].Paint).Texture.Id);
            Assert.Equal(new Rect(0, 0, 1280, 720), list[1].Clip);
            if (version == 1)
            {
                var line = Assert.IsType<Text>(list[5].Paint);
                Assert.Equal(28, line.Size);
                Assert.Equal(400, line.Weight);
                Assert.Contains(line.Spans, r => r.Start == 0 && r.Length == 6 && r.Weight == 700);
                Assert.DoesNotContain(list, c => c.Paint is ApplyFilter);
            }
            else
            {
                Assert.Equal(scene == "C" ? Filter.Invert : Filter.Scanlines, Assert.IsType<ApplyFilter>(list.Last().Paint).Operation);
                if (time > TimeSpan.Zero)
                {
                    Assert.Equal(PresentationEffects.None, update!.Value.Effects);
                    Assert.True(recorder.Frames[^2].Commands == frame.Commands);
                }
            }
        }
        Assert.Equal(3, reads);
        Assert.Equal(scene == "C" ? 3 : 4, recorder.Frames.Count);
    }
}

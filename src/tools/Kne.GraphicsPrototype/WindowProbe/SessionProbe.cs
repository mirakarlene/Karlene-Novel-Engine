// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.Text.Json;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Player.UI;
using Kne.GraphicsPrototype.Adapter;
using KNE.Rendering;

namespace Kne.GraphicsPrototype.WindowProbe;

internal static unsafe partial class SceneProbe
{
    // Only the Windows harness can execute a command. Keep diagnostics off
    // stdout so it can reject an unexpected or repeated request verbatim.
    internal static int Sessions(string[] args)
    {
        if (args is not [_, "vk" or "gl" or "auto" or "reserve", _, _])
            throw new ArgumentException("sessions vk|gl|auto|reserve shaders new-output");
        var protocol = Console.Out;
        Console.SetOut(Console.Error);
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        string mode = args[1], shaders = args[2], folder = args[3];
        if (Directory.Exists(folder)) throw new IOException("Use a fresh output directory");
        Directory.CreateDirectory(folder);
        if (File.ReadAllText(Path.Combine(shaders, "Scene.frag")) != ControlShaders.Source())
            throw new InvalidDataException("Stale shader");
        var video = new SdlVideo();
        try
        {
            RunPair(protocol, mode, shaders, folder);
            protocol.WriteLine("done");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally { video.Dispose(); }
    }

    private static void RunPair(TextWriter protocol, string mode, string shaders, string folder)
    {
        var (assets, baseResources, theme) = LoadScene();
        var resources = baseResources with { Programs = baseResources.Programs.Add("game/negative.kneshader",
            RecordedScene.Control("C")) };
        var records = Json("session.json");
        var log = new AllocationLog();
        var faults = new Queue<string>();
        var deliveries = new List<object>();
        var inputs = new List<JsonElement>();
        using var typography = new SceneTypography(folder);
        var player = new SceneSession();
        var preview = new SceneSession();
        var replay = new SceneSession();
        var choice = mode switch { "vk" => OutputMode.Vulkan, "gl" => OutputMode.OpenGL, _ => OutputMode.Auto };
        bool diagnostic = mode != "auto";
        using var previewDevice = new VulkanDeviceSlot();
        SurfaceHost Open(SceneSession stream, OutputMode route, Queue<string> failures, VulkanDeviceSlot? slot = null)
        {
            var buffer = new CaptureBuffer();
            var host = new SurfaceHost(stream, route, (api, token) => new RecoveryWindow(api,
                new(token, failures, api, log, buffer, true), typography, shaders, assets, 1280, 720, diagnostic, slot: slot));
            try { host.Open([]); return host; }
            catch { host.Dispose(); throw; }
        }

        if (mode == "reserve") faults.Enqueue("Vulkan/text");
        using var game = Open(player, choice, faults);
        var first = mode is "gl" or "reserve" ? OutputMode.OpenGL : OutputMode.Vulkan;
        CheckProbe(game.Active!.Api == first && faults.Count == 0, "Wrong initial API");
        using var draft = Open(preview, first, new(), previewDevice);
        CheckProbe(log.Created["window"] - log.Released.GetValueOrDefault("window") == 2, "Two windows");
        protocol.WriteLine("ready");
        long g = game.BeginSession(), p = draft.BeginSession(), r = replay.BeginSession();
        var full = new PresentationArea("ru", 1280, 720);
        var small = new PresentationArea("ru", 960, 540);
        for (int version = 1; version <= 3; version++)
        {
            Pump();
            var sample = records[version - 1];
            string command = version == 1 ? "start" : "advance";
            CheckProbe(sample.GetProperty("command").GetString() == command &&
                sample.GetProperty("version").GetInt32() == version, "Recording order");
            // Observe only the live transition. A later diagnostic replay or
            // an injected device loss must never count as a visible reply.
            using var observer = version == 2 && Environment.GetEnvironmentVariable("KNE_SESSION_OBSERVER") is { } path
                ? new LiveObserver((RecoveryWindow)game.Active!, path, folder) : null;
            long requested = Now();
            protocol.WriteLine(command);
            using var reply = JsonDocument.Parse(Console.ReadLine() ?? throw new EndOfStreamException());
            long received = Now();
            PresentationUpdate Accept(SceneSession stream, long generation, PresentationArea area, JsonElement json)
            {
                var snapshot = json.Deserialize<RuntimeSnapshot>()!;
                return stream.ConfirmAsync(generation, version, area, _ => Task.FromResult(snapshot))
                    .GetAwaiter().GetResult()!.Value;
            }

            var actual = Accept(player, g, full, reply.RootElement.GetProperty("player"));
            var local = Accept(preview, p, small, reply.RootElement.GetProperty("preview"));
            var expected = Accept(replay, r, full, sample.GetProperty("snapshot"));
            CheckProbe(expected.Effects == actual.Effects && expected.Effects == local.Effects, "Delivery effects");
            CheckProbe(actual.State.Snapshot.Story.Identity == expected.State.Snapshot.Story.Identity &&
                local.State.Snapshot.Story.Identity == expected.State.Snapshot.Story.Identity, "Frame identity");
            game.Elapsed = TimeSpan.FromMilliseconds(version == 2 ? 125 : 0);
            draft.Elapsed = TimeSpan.FromMilliseconds(version == 2 ? 375 : 0);
            if (version == 1)
            {
                var view = ((RecoveryWindow)draft.Active!).Resize(960, 540);
                CheckProbe(draft.Resize(1, view, theme, resources), "No preview");
            }
            else draft.Paint(theme, resources);
            long prepared = Now();
            game.Paint(theme, resources);
            observer?.Finish(requested, received, prepared, Now());
            var main = (RecoveryWindow)game.Active!;
            var other = (RecoveryWindow)draft.Active!;
            CheckProbe(main.Last!.Commands.Length == other.Last!.Commands.Length &&
                main.Last.Projection.ScaleX == 1 && other.Last.Projection.ScaleX == .75, "View scale");
            CheckProbe(main.Last.Time == game.Elapsed && other.Last.Time == draft.Elapsed, "Independent clocks");
            CheckProbe(actual.State.ReturnToMenu == (version == 3) && local.State.ReturnToMenu == (version == 3) &&
                main.Last.Commands.IsEmpty == (version == 3), "Menu transition");
            string commands = Signature(main.Last);
            inputs.Add(JsonSerializer.Deserialize<JsonElement>(commands));
            CheckProbe(commands == Signature(other.Last), "Preview display list");
            // Compare against a separately decoded recording at each actual
            // projection. Replaying a frame cannot issue another game command.
            foreach (var target in new[] { main, other })
            {
                var pixels = target.Pixels?.ToArray();
                var frame = target.Last!;
                using var comparison = new SceneSurface(replay, target);
                var reference = comparison.Prepare(target.View, frame.Time, theme, resources)!;
                CheckProbe(reference.Projection == frame.Projection && Signature(reference) == commands, "Recorded drawing");
                if (diagnostic)
                {
                    CheckProbe(comparison.TryPresent(reference), "Recorded present");
                    if (version < 3) RequirePixels(pixels!, target.Pixels!);
                    else CheckProbe(pixels!.AsSpan().SequenceEqual(target.Pixels!), "Menu pixels");
                    if (target == main) Save(folder, version switch { 1 => "dialogue", 2 => "effect", _ => "menu" }, pixels!);
                    else WritePng(folder, $"preview-{version}", pixels!, 960, 540);
                }
                else CheckProbe(pixels == null, "Normal frame readback");
            }
            if (version == 2)
            {
                // A missing screen must be rejected before the first draw,
                // without poisoning the confirmed player or preview state.
                var probe = new SceneSession();
                var unsupported = actual.State.Snapshot with { PluginScreens = ["missing"] };
                probe.ConfirmAsync(probe.BeginSession(), 1, full, _ => Task.FromResult(unsupported))
                    .GetAwaiter().GetResult();
                int draws = main.Draws;
                using var surface = new SceneSurface(probe, main);
                try
                {
                    surface.Prepare(main.View, game.Elapsed, theme, resources);
                    throw new InvalidDataException("Missing screen accepted");
                }
                catch (NotSupportedException ex) when (ex.Message.Contains("missing", StringComparison.Ordinal)) { }
                CheckProbe(main.Draws == draws && ReferenceEquals(player.Current, actual.State), "Partial screen");
            }
            if (version == 2 && mode == "auto")
            {
                faults.Enqueue("Vulkan/submitted");
                for (int i = 0; i < SurfaceHost.VulkanRecoveryLimit; i++) faults.Enqueue("Vulkan/text");
                game.Paint(theme, resources);
                main = (RecoveryWindow)game.Active!;
                CheckProbe(main.Api == OutputMode.OpenGL && main.Pixels == null &&
                    Signature(main.Last!) == commands && main.Last!.Time == game.Elapsed, "Live failover");
                draft.Paint(theme, resources);
                CheckProbe(other.Api == OutputMode.Vulkan && other.Last!.Time == draft.Elapsed, "Preview interrupted");
            }
            deliveries.Add(new { version, command, effects = actual.Effects.ToString(), player = main.Api.ToString(),
                preview = other.Api.ToString(), playerMs = game.Elapsed.TotalMilliseconds, previewMs = draft.Elapsed.TotalMilliseconds,
                commands = main.Last!.Commands.Length, menu = actual.State.ReturnToMenu });
        }

        // A request cancelled before publication cannot update a closed
        // preview. The other role must still be able to display its menu.
        var waiting = new TaskCompletionSource<RuntimeSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var late = preview.ConfirmAsync(p, 4, small, _ => waiting.Task);
        preview.BeginSession();
        ((RecoveryWindow)draft.Active!).ReuseOnClose();
        draft.RequestClose();
        draft.Dispose();
        waiting.SetResult(player.Current!.Snapshot);
        CheckProbe(late.GetAwaiter().GetResult() == null && preview.Current == null, "Late preview reply");
        CheckProbe(game.Paint(theme, resources) && player.Current!.ReturnToMenu, "Player stopped with preview");
        // Recreate the preview window from the confirmed recording without a
        // new worker call. The still-live player cannot lend us its device.
        int devices = log.Created.GetValueOrDefault("device");
        using (var reopened = Open(replay, first, new(), previewDevice))
        {
            CheckProbe(reopened.Paint(theme, resources) && replay.Current!.ReturnToMenu &&
                log.Created.GetValueOrDefault("device") == devices, "preview device churn");
        }
        game.Dispose();
        CheckProbe(log.Balanced && faults.Count == 0, "Outstanding device resources");
        File.WriteAllText(Path.Combine(folder, "input.json"), JsonSerializer.Serialize(inputs));
        File.WriteAllText(Path.Combine(folder, "session-report.json"), JsonSerializer.Serialize(new
        {
            mode, diagnostic, deliveries, game.Attempts, log.Created, log.Released, log.Lifetimes, log.Balanced
        }, new JsonSerializerOptions { WriteIndented = true, Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } }));
    }

    private static string Signature(DrawingFrame frame) => JsonSerializer.Serialize(
        frame.Commands.Select(d => new { d.Layer, d.Bounds, d.Clip, d.Opacity, d.Blend, Kind = d.Paint.GetType().Name, Paint = (object)d.Paint }));
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE;
using KNE.Graphics.Abstractions;
using KNE.Rendering;

namespace Kne.GraphicsPrototype.Adapter;

/// <summary>Prepare CPU-only dialogue code while the window thread opens the device.</summary>
public static class DialogueStartup
{
    // One isolated pass per process. Never capture the live session, typefaces,
    // a graphics context or an input handler on a pool thread. A preview or
    // surface recovery shares only compiled code, never the temporary tree.
    private static readonly Lazy<Task> preparation = new(() => Task.Run(Prepare));

    public static Task Begin() => Environment.ProcessorCount > 1 ? preparation.Value : Task.CompletedTask;

    private static void Prepare()
    {
        using var view = new LidaraDialogue(static () => null);
        var theme = new SceneTheme { Footer = [new("…", 16, false)] };
        var snapshot = new RuntimeSnapshot(new("", 1280, 720, "#000000"),
            new("dialogue", "", "…", []), SceneSnapshot.Empty);
        var state = new PresentedState(1, 1, snapshot, new("ru", 1280, 720), []);
        var body = new Text("…", theme.Font, "ru", theme.FontSize, 400, theme.Foreground, []);
        view.Compose(state, theme, new(new(28,452,1224,240),25,null,body,default,1), new Metrics());
    }

    private sealed class Metrics : ITextMetrics
    {
        public TextMetrics Measure(Rect bounds, Text text) =>
            new([new(0, text.Value.Length, text.Size, text.Size, text.Size)], []);
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#:property PublishAot=false
#:project ../../KNE.Graphics.Output/KNE.Graphics.Output.csproj
#:project ../../KNE.Player.UI/KNE.Player.UI.csproj

using System.Reflection;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Player.UI;
using KNE.Rendering;

// This executable deliberately has no references to WindowProbe or Adapter.
// Follow the managed closure, including game-side dependencies of the adapter.
var seen = new HashSet<string>();
void Inspect(Assembly root)
{
    var name = root.GetName().Name!;
    if (!seen.Add(name)) return;
    foreach (var reference in root.GetReferencedAssemblies())
    {
        var next = reference.Name!;
        if (next.Contains("Prototype", StringComparison.OrdinalIgnoreCase) || next.EndsWith(".Tests") ||
            name.StartsWith("Lidara.") && next.StartsWith("KNE."))
            throw new InvalidOperationException($"{name} -> {next}");
        if (next.StartsWith("KNE.") || next.StartsWith("Lidara.")) Inspect(Assembly.Load(reference));
    }
}

Inspect(typeof(SceneDisplay).Assembly);
Inspect(typeof(SurfaceHost).Assembly);
if (!seen.Contains("KNE.UI.Adapter") || !seen.Contains("Lidara.UI.Controls"))
    throw new InvalidOperationException("Incomplete reference check");

var mode = args switch
{
    ["vk"] => OutputMode.Vulkan,
    ["gl"] => OutputMode.OpenGL,
    _ => throw new ArgumentException("Expected vk or gl")
};
using var display = new SceneDisplay();
var session = new SceneSession();
using var host = new SurfaceHost(session, mode,
    (api, token) => display.Open(api, "KNE", 1280, 720, token));
host.Open([]);
using var ui = host.CreateDialogue();
var generation = host.BeginPlayback(display.Metrics, project: "boundary", dialogue: ui);
var snapshot = new RuntimeSnapshot(new("KNE", 1280, 720, "#123456"),
    new("choice", "", "Выберите ответ", ["Да", "Нет"]), SceneSnapshot.Empty);
var update = session.ConfirmAsync(generation, 1, new("ru", 1280, 720),
    _ => Task.FromResult(snapshot)).GetAwaiter().GetResult();
var resources = SceneResources.Empty with { Project = "boundary" };
var theme = new SceneTheme();
if (update == null || !host.Paint(theme, resources) || host.Dialogue == null ||
    host.Active is not SceneWindow window || window.Api != mode)
    throw new InvalidOperationException("Dialogue not submitted");
window.ReplaceImages([new(new("sample", 1, "boundary"), 1, 1, [255, 0, 0, 255])]);
window.ReplaceImages([]);
if (!host.Resize(1, window.Resize(960, 540), theme, resources) || host.Dialogue == null)
    throw new InvalidOperationException("Dialogue not restored");
Console.WriteLine($"{mode} modules={seen.Count} dialogue=ok resize=ok");

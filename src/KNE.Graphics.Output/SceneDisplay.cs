// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Graphics.Backends;
using KNE.Graphics.Sdl;
using KNE.Graphics.Vulkan;

namespace KNE.Graphics.Output;

public sealed record SceneImage(Asset Key, int Width, int Height, byte[] Rgba);

// A single owner on the video thread outlives all of its windows, including
// the brief overlap when the host verifies a replacement before swapping.
public sealed class SceneDisplay : IDisposable
{
    private readonly int thread = Environment.CurrentManagedThreadId;
    private readonly HashSet<SceneWindow> windows = [];
    private SdlVideo? video;
    private SceneFonts? fonts;
    private VulkanDeviceSlot? slot;
    private bool closed;
    internal OutputDiagnostics? Probe { get; init; }

    public bool VSync { get; init; }=true;

    // Editor surfaces and their embedded previews share the desktop SDR reference.
    // Keep diagnostic and ordinary game swapchains on their original profile.
    public bool MatchDesktopWhite { get; init; }

    public ITextMetrics Metrics => fonts?.Engine ?? throw new InvalidOperationException("Display not open");

    public void ClearTextCache()
    {
        CheckThread();
        ObjectDisposedException.ThrowIf(closed, this);
        fonts?.Engine.ClearCache();
    }

    private void CheckThread()
    {
        if (thread != Environment.CurrentManagedThreadId)
            throw new InvalidOperationException("Expected the display owner thread");
    }

    // Only the selector's concrete choice may reach native initialization.
    // Auto selection, retries and project compatibility belong to the caller.
    public SceneWindow Open(OutputMode api, string title, int width, int height,
        CancellationToken token, IReadOnlyList<SceneImage>? images = null, bool hidden = false, DisplayArea? area = null)
    {
        CheckThread();
        ObjectDisposedException.ThrowIf(closed, this);
        token.ThrowIfCancellationRequested();
        if (api is not (OutputMode.Vulkan or OutputMode.OpenGL)) throw new ArgumentOutOfRangeException(nameof(api));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        var assets = Prepare(images);
        try
        {
            video ??= new();
            fonts ??= new(new(Environment.GetFolderPath(Environment.SpecialFolder.Fonts)));
            var window = new SceneWindow(api, title, fonts, ScenePrograms.For(api), assets, width, height,
                plan: Probe, slot: api == OutputMode.Vulkan ? slot ??= new() : null, hidden: hidden, area: area,
                vSync: VSync, matchDesktopWhite: MatchDesktopWhite);
            windows.Add(window);
            window.Closed = released => windows.Remove(released);
            return window;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or SdlFailure)
        {
            throw new OutputFault("video", ex.Message, cause: ex);
        }
    }

    internal static Dictionary<Asset, Pixels> Prepare(IReadOnlyList<SceneImage>? images)
    {
        // Even a text-only frame needs one valid descriptor for the
        // untextured quad pipeline. No file or recording supplies it.
        if (images is not { Count: > 0 })
            return new() { [new("blank", 1, "KNE.Graphics.Output")] = new(1, 1, [0, 0, 0, 0]) };
        return images.ToDictionary(i => i.Key, i => new Pixels(checked((uint)i.Width), checked((uint)i.Height), i.Rgba));
    }

    public void Dispose()
    {
        CheckThread();
        if (closed) return;
        closed = true;
        try
        {
            foreach (var window in windows.ToArray()) window.Dispose();
        }
        finally
        {
            try { slot?.Dispose(); }
            finally
            {
                try { fonts?.Dispose(); }
                finally { video?.Dispose(); }
            }
        }
    }
}

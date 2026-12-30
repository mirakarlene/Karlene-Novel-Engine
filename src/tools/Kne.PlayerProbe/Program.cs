// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Runtime.InteropServices;
using KNE;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;
using Lidara.UI.Core;

namespace Kne.PlayerProbe;

// Run outside testhost. A WPF test process could satisfy missing references
// accidentally, even when the SDL window itself never touches a WPF control.
internal static partial class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        if (args is ["--mixed-images", var mixed]) { WriteImages(mixed, true); return; }
        if (args is ["--images", var dir]) { WriteImages(dir); return; }
        if (args is ["--movie", var file]) { WriteMovie(file); return; }
        if (args is ["--clipboard"])
        {
            try { ClipboardProbe.Verify(); }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5)
            {
                Console.Error.WriteLine("Private window station unavailable (access denied). Clipboard not accessed.");
                Environment.ExitCode = 77;
            }
            return;
        }
        if (args is not ([] or ["Vulkan"] or ["OpenGL"]))
            throw new ArgumentException("Kne.PlayerProbe [Vulkan|OpenGL]");
        int owner = Environment.CurrentManagedThreadId;
        VideoLoop.Run(async stop =>
        {
            var context = SynchronizationContext.Current!;
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int delivered = 0;
            await Task.Run(() =>
            {
                for (int i = 0; i < 256; i++)
                    context.Post(_ =>
                    {
                        Require(owner == Environment.CurrentManagedThreadId, "wrong thread");
                        if (++delivered == 256) done.SetResult();
                    }, null);
            }, stop);
            await done.Task.WaitAsync(TimeSpan.FromSeconds(3), stop);
            Require(delivered == 256 && SynchronizationContext.Current == context, "lost work");
            if (args.Length != 0) await Exercise(Enum.Parse<OutputMode>(args[0]), stop);
        });
        Require(SynchronizationContext.Current == null, "leaked context");
        VideoLoop.Run(token => Task.Delay(20, token));
        CheckShutdown();
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            Require(assembly.GetName().Name is not ("PresentationFramework" or "PresentationCore" or
                "WindowsBase" or "ICSharpCode.AvalonEdit" or "System.Windows.Forms" or "KNE"), assembly.FullName!);
        Console.WriteLine("OK STA, 256 callbacks, shutdown, restart, WM_QUIT, no desktop shell loaded");
    }

    private static void CheckShutdown()
    {
        SynchronizationContext? retired = null;
        bool drained = false;
        VideoLoop.Run(async stop =>
        {
            retired = SynchronizationContext.Current!;
            var canceled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var registration = stop.Register(() => canceled.TrySetResult());
            // Only the probe's owning thread receives WM_QUIT. The loop
            // must still dispatch the continuation that releases the window.
            PostQuitMessage(0);
            await canceled.Task.WaitAsync(TimeSpan.FromSeconds(3));
            await Task.Yield();
            drained = true;
        });
        Require(drained, "quit interrupted cleanup");
        retired!.Post(_ => throw new InvalidOperationException("stale callback"), null);
        var failure = new InvalidOperationException("probe");
        try { VideoLoop.Run(_ => Task.FromException(failure)); }
        catch (InvalidOperationException ex) when (ex == failure)
        {
            // Exception filters run before the loop's finally unwinds.
            Require(SynchronizationContext.Current == null, "failed startup retained context");
            return;
        }
        throw new InvalidOperationException("lost startup failure");
    }

    private static async Task Exercise(OutputMode api, CancellationToken stop)
    {
        using var display = new SceneDisplay();
        var stream = new SceneSession();
        using var host = new SurfaceHost(stream, api, (mode, token) =>
            display.Open(mode, "KNE · SDL", 1280, 720, token, hidden: true));
        host.Open([], singleAttempt: true);
        var window = (SceneWindow)host.Active!;
        var dialogue = host.CreateDialogue();
        var generation = host.BeginPlayback(display.Metrics, dialogue: dialogue);
        var snapshot = new RuntimeSnapshot(new("local", 1280, 720, "#123456"),
            new("input", "", "Имя?", []) { Input = new() { AutoFocus = true } }, SceneSnapshot.Empty);
        await stream.ConfirmAsync(generation, 1, new("ru", 1280, 720), _ => Task.FromResult(snapshot), stop);
        Require(host.Paint(new(), SceneResources.Empty) && window.Presented != null, "missing frame");
        var frame = host.Dialogue ?? throw new InvalidOperationException("missing dialogue");
        Require(dialogue.Insert(frame, "Мира") && dialogue.Key(frame, UiKey.Enter) is SessionCommand.Submit { Text: "Мира" },
            "text submission");

        var close = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pump = new WindowPump(window, input =>
        {
            if (input.Action == WindowAction.Repaint) wake.TrySetResult();
            if (input.Action == WindowAction.Close) close.TrySetResult();
        }, error => close.TrySetException(error));
        // Drain initial SDL exposure events before testing timer deadlines.
        await Task.Delay(50, stop);
        wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pump.Arm(null, TimeSpan.FromMilliseconds(1));
        Thread.Sleep(20);
        pump.Arm(null, TimeSpan.FromSeconds(10));
        await Task.Delay(50, stop);
        Require(!wake.Task.IsCompleted, "queued timeout consumed a later deadline");
        pump.Arm(null, TimeSpan.FromMilliseconds(20));
        await wake.Task.WaitAsync(TimeSpan.FromSeconds(3), stop);
        wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
        pump.Arm(TimeSpan.FromMilliseconds(20));
        await wake.Task.WaitAsync(TimeSpan.FromSeconds(3), stop);
        // Post only to this hidden SDL window. No foreground activation or
        // synthetic keyboard input may affect the user's active application.
        Require(PostMessageW(window.NativeHandle, 0x10, 0, 0) != 0, "WM_CLOSE");
        await close.Task.WaitAsync(TimeSpan.FromSeconds(3), stop);
        Console.WriteLine($"OK {api}, Lidara.UI input, timeout, animation, WM_CLOSE");
    }

    private static void Require(bool ok, string detail)
    {
        if (!ok) throw new InvalidOperationException(detail);
    }

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial int PostMessageW(nint window, uint message, nuint wParam, nint lParam);

    [LibraryImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static partial void PostQuitMessage(int exitCode);
}

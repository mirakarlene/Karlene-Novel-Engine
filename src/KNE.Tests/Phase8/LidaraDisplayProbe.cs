// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Runtime.InteropServices;

namespace KNE.Tests.Phase8;

// Optional read-only probe for the primary display on a single-screen rig.
// Use NVIDIA's public nvapi_interface.h IDs and NV_GET_VRR_INFO_V1 layout.
// An unavailable API is unknown, never evidence of fixed refresh.
internal sealed class DisplayProbe : IDisposable
{
    [DllImport("nvapi64.dll", EntryPoint = "nvapi_QueryInterface", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint Query(uint id);

    [StructLayout(LayoutKind.Sequential, Size = 24)]
    private struct Info
    {
        public uint Version;
        public uint Flags;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Lifecycle();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Primary(out uint display);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Read(uint display, ref Info info);

    private readonly Lifecycle? unload;
    private readonly Read? read;
    private readonly uint display;

    private static T? Get<T>(uint id) where T : Delegate
    {
        var address = Query(id);
        return address == 0 ? null : Marshal.GetDelegateForFunctionPointer<T>(address);
    }

    internal DisplayProbe()
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess) return;
        try
        {
            var release = Get<Lifecycle>(0xd22bdd7e);
            if (release == null || Get<Lifecycle>(0x0150e828)?.Invoke() != 0) return;
            unload = release;
            if (Get<Primary>(0x1e9d8a31)?.Invoke(out display) == 0)
                read = Get<Read>(0xdf8fda57);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException) { }
    }

    internal string Status()
    {
        var info = new Info { Version = 0x10018 };
        return read?.Invoke(display, ref info) == 0 ? (info.Flags & 31).ToString() : "unknown";
    }

    public void Dispose() => unload?.Invoke();

    [DllImport("user32.dll")]
    private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Rectangle bounds);
    [DllImport("user32.dll")]
    private static extern nint WindowFromPoint(Point point);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rectangle { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int X, Y; }

    internal readonly record struct Sample(long Begin, long End, string Flags, int Foreground, int Exposed);

    // Sample only the player's focus and five points in its window.
    // Do not store other window handles or identify foreground apps.
    private static int Exposed(nint hwnd)
    {
        if (!GetWindowRect(hwnd, out var r)) return -1;
        int x = (r.Left + r.Right) / 2, y = (r.Top + r.Bottom) / 2;
        int dx = (r.Right - r.Left) * 2 / 5, dy = (r.Bottom - r.Top) * 2 / 5;
        int Visible(int px, int py) => WindowFromPoint(new Point { X = px, Y = py }) == hwnd ? 1 : 0;
        return Visible(x, y) + Visible(x - dx, y - dy) + Visible(x + dx, y - dy) +
            Visible(x - dx, y + dy) + Visible(x + dx, y + dy);
    }

    // Cover our foreground player on an idle test desktop. Compare the same
    // popup with and without activation. Never force focus back if the user
    // switches away from the test, even between the two intervals.
    private static Task CoverAsync(nint hwnd, bool activate, CancellationToken token)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                var popup = new System.Windows.Window
                {
                    Title = "KNE · presentation probe", Width = 240, Height = 120,
                    ShowActivated = activate, ShowInTaskbar = false, Focusable = activate,
                    ResizeMode = System.Windows.ResizeMode.NoResize,
                    WindowStartupLocation = System.Windows.WindowStartupLocation.CenterOwner
                };
                var helper = new System.Windows.Interop.WindowInteropHelper(popup) { Owner = hwnd };
                var loop = new System.Windows.Threading.DispatcherFrame();
                var clock = Stopwatch.StartNew();
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
                timer.Tick += (_, _) =>
                {
                    var seconds = clock.Elapsed.TotalSeconds;
                    var foreground = GetForegroundWindow();
                    if (token.IsCancellationRequested || seconds >= 12 ||
                        (foreground != hwnd && (foreground == 0 || foreground != helper.Handle)))
                    {
                        loop.Continue = false;
                        return;
                    }
                    bool cover = seconds is >= 2 and < 5 or >= 9 and < 12;
                    if (cover && !popup.IsVisible) popup.Show();
                    else if (!cover && popup.IsVisible) popup.Hide();
                };
                popup.Closed += (_, _) => loop.Continue = false;
                try
                {
                    timer.Start();
                    System.Windows.Threading.Dispatcher.PushFrame(loop);
                }
                finally
                {
                    timer.Stop();
                    popup.Close();
                    popup.Dispatcher.InvokeShutdown();
                }
                done.SetResult();
            }
            catch (Exception error) { done.SetException(error); }
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    // Poll in the test host only. Keep both timestamps since the driver
    // query can itself block during a switch. Never infer a precise edge.
    internal async Task<List<Sample>> ObserveAsync(nint hwnd, long end, CancellationToken token)
    {
        var samples = new List<Sample>(4096);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var condition = Environment.GetEnvironmentVariable("KNE_COVER_PLAYER");
        var cover = condition switch
        {
            "1" => CoverAsync(hwnd, false, stop.Token),
            "focus" or "silent" => CoverAsync(hwnd, true, stop.Token),
            _ => Task.CompletedTask
        };
        try
        {
            while (true)
            {
                long begin = Stopwatch.GetTimestamp();
                // Repeat the focus experiment without NVAPI in the timed loop
                // to check whether the driver query induces the stalls.
                var flags = condition == "silent" ? "unknown" : Status();
                var foreground = GetForegroundWindow() == hwnd ? 1 : 0;
                int exposed = Exposed(hwnd);
                long at = Stopwatch.GetTimestamp();
                samples.Add(new(begin, at, flags, foreground, exposed));
                if (at >= end) break;
                await Task.Delay(20, token);
            }
        }
        finally
        {
            stop.Cancel();
            await cover;
        }
        return samples;
    }
}

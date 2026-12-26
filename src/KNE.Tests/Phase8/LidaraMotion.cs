// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase4;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed partial class LidaraLaunchTests
{
    private sealed class MotionAttribute : FactAttribute
    {
        public MotionAttribute()
        {
            if (Environment.GetEnvironmentVariable("KNE_MOTION") is not { Length: > 0 })
                Skip = "Run the isolated Vulkan motion series on an interactive desktop.";
        }
    }

    // Roslyn compiles the observer into the same isolated startup hook used
    // by the role tests. Keep all disk I/O outside the measured interval.
    private const string MotionHook = """
        using System;
        using System.Diagnostics.Tracing;
        using System.IO;
        using System.Runtime.InteropServices;
        internal sealed class Frames : EventListener
        {
            // dwmapi.h DWM_TIMING_INFO, pack(1). Since Windows 8.1 hwnd
            // must be NULL. These counters describe the whole compositor.
            [StructLayout(LayoutKind.Explicit, Size=292, Pack=1)]
            struct Dwm
            {
                [FieldOffset(0)] public uint Size;
                [FieldOffset(12)] public long Period;
                [FieldOffset(28)] public long Blank;
                [FieldOffset(36)] public long Refresh;
                [FieldOffset(48)] public long Compose;
                [FieldOffset(56)] public long Frame;
            }
            [DllImport("dwmapi.dll")]
            [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
            static extern int DwmGetCompositionTimingInfo(IntPtr hwnd, ref Dwm timing);
            static Frames listener;
            readonly long[,] rows = new long[16384,15];
            int count;
            [System.Runtime.CompilerServices.ModuleInitializer]
            internal static void Install()
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "--play-project") < 0) return;
                listener = new Frames();
                AppDomain.CurrentDomain.ProcessExit += (_, _) => listener.Flush();
            }
            protected override void OnEventSourceCreated(EventSource source)
            {
                if (source.Name == "KNE-Graphics-Vulkan") EnableEvents(source, EventLevel.Verbose);
            }
            protected override void OnEventWritten(EventWrittenEventArgs e)
            {
                if (e.EventId != 1 || count >= rows.GetLength(0)) return;
                Dwm d = new Dwm { Size = 292 };
                if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref d) != 0) d = default;
                for (int j=0; j<10; j++) rows[count,j] = Convert.ToInt64(e.Payload[j]);
                rows[count,10]=d.Period; rows[count,11]=d.Blank; rows[count,12]=d.Refresh;
                rows[count,13]=d.Compose; rows[count,14]=d.Frame;
                count++;
            }
            void Flush()
            {
                var file = Path.Combine(Environment.GetEnvironmentVariable("KNE_ROLE_TRACE"), "frames.csv");
                using var writer = new StreamWriter(file);
                writer.WriteLine("frame,publication,begin,wait,acquire,submitted,enter,returned,image,images,period,blank,refresh,compose,composed");
                for (int i=0; i<count; i++)
                {
                    for (int j=0; j<15; j++) { if (j>0) writer.Write(','); writer.Write(rows[i,j]); }
                    writer.WriteLine();
                }
            }
        }
        """;

    [Motion]
    public async Task LiveVulkanMotion()
    {
        int seconds = int.Parse(Environment.GetEnvironmentVariable("KNE_MOTION_SECONDS") ?? "10");
        Assert.InRange(seconds, 5, 90);
        var dir = Path.GetFullPath(Environment.GetEnvironmentVariable("KNE_MOTION")!);
        Assert.False(Directory.Exists(dir));
        Directory.CreateDirectory(dir);
        using var copy = new CompatibilityProject("A");
        FullRoute.Prepare(copy);
        using var observer = new TempProject();
        string root = observer.ProjectPath;
        string hook = Path.Combine(root, "LaunchHook.dll");
        LaunchTests.CompileHook(hook, MotionHook);
        var start = ProjectPlaytest.CreateStartInfo(copy.Root, new System.Windows.Rect(0, 0, 1280, 720));
        start.ArgumentList.Add("--player-shell=lidara");
        start.ArgumentList.Add("--player-api=vulkan");
        start.Environment["DOTNET_STARTUP_HOOKS"] = hook;
        start.Environment["KNE_ROLE_TRACE"] = root;
        start.Environment["SDL_WINDOW_ACTIVATE_WHEN_SHOWN"] = "0";
        start.Environment[EngineLaunch.PluginsEnvironment] = "1";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds + 45));
        var token = timeout.Token;
        using var child = Process.Start(start)!;
        Process? monitor = null;
        Task<string>? errors = null;
        Process? observerProcess = null;
        try
        {
            string journal = await WaitForJournalAsync(root, token);
            while (true)
            {
                await Task.Delay(50, token);
                child.Refresh();
                Assert.False(child.HasExited);
                if (child.MainWindowHandle != 0 && EngineDiagnostics.Read(journal).Trace.Any(
                    e => e.Detail.Contains("api=Vulkan stage=ready "))) break;
            }
            var hwnd = child.MainWindowHandle;
            Assert.True(GetClientRect(hwnd, out var size));
            var button = AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "start"));
            Assert.NotNull(button);
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            await Task.Delay(1000, token);
            Assert.Contains(EngineDiagnostics.Read(journal).Trace, e => e.Detail.Contains("stage=dialogue "));

            if (Environment.GetEnvironmentVariable("KNE_PRESENTMON") is { Length: > 0 } path)
            {
                var info = new ProcessStartInfo(path)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true,
                    ArgumentList = { "--process_id", child.Id.ToString(), "--session_name", "KNE-" + child.Id,
                        "--timed", (seconds+4).ToString(), "--terminate_after_timed", "--no_console_stats",
                        "--no_track_input", "--v1_metrics", "--qpc_time", "--output_file", Path.Combine(dir,"present.csv") }
                };
                monitor = Process.Start(info)!;
                errors = monitor.StandardError.ReadToEndAsync(token);
            }
            bool dialogue = Environment.GetEnvironmentVariable("KNE_MOTION_DIALOGUE") == "1";
            observerProcess = await ObserveWindowAsync(hwnd, child.Id, dir, token, dialogue);
            await Task.Delay(1800, token);
            if (monitor?.HasExited == true) throw new InvalidOperationException(await errors!);
            long begin = Stopwatch.GetTimestamp();
            long end = begin + seconds * Stopwatch.Frequency;
            await Task.Delay(TimeSpan.FromSeconds(seconds), token);
            await Task.Delay(300, token);
            Assert.False(child.HasExited);
            if (observerProcess != null)
            {
                File.WriteAllText(Path.Combine(dir,"observer.stop"),"");
                await observerProcess.WaitForExitAsync(token);
                Assert.Equal(0, observerProcess.ExitCode);
            }
            if (monitor != null)
            {
                await monitor.WaitForExitAsync(token);
                var diagnostics = await errors!;
                // PresentMon can warn about looking up unrelated processes
                // by name on an unelevated desktop. We target our child PID.
                output.WriteLine(diagnostics);
                Assert.True(monitor.ExitCode == 0 &&
                    !diagnostics.Contains("lost", StringComparison.OrdinalIgnoreCase) &&
                    !diagnostics.Contains("error:", StringComparison.OrdinalIgnoreCase), diagnostics);
            }
            await child.StandardInput.WriteLineAsync("close");
            await child.WaitForExitAsync(token);
            Assert.Equal(0, child.ExitCode);
            await LaunchTests.WaitForHelpersAsync(root, Path.Combine(root, child.Id + ".trace"), 3, token);
            File.Copy(Path.Combine(root,"frames.csv"), Path.Combine(dir,"frames.csv"));
            File.WriteAllLines(Path.Combine(dir,"range.csv"), ["begin,end,frequency,width,height,process",
                $"{begin},{end},{Stopwatch.Frequency},{size.Width},{size.Height},{child.Id}"]);
            var rows = File.ReadLines(Path.Combine(dir,"frames.csv")).Skip(1).Select(line=>line.Split(','))
                .Where(r=>long.Parse(r[6]) >= begin && long.Parse(r[6]) < end).ToArray();
            Assert.True(rows.Length > 2 * seconds, $"Only {rows.Length} frames during motion");
            Assert.All(rows, row=>Assert.Equal("2",row[1]));
        }
        finally
        {
            if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); }
            File.WriteAllText(Path.Combine(dir,"observer.stop"),"");
            if (observerProcess != null) { await observerProcess.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); observerProcess.Dispose(); }
            // Let the private, time-limited ETW session finish normally.
            if (monitor != null)
            {
                using (monitor) await monitor.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(seconds + 10));
            }
            // After a failed measurement the watchdog can still be releasing
            // the startup hook. Do not mask the original assertion on cleanup.
            for (int i = 0; i < 50; i++)
            {
                try { File.Delete(hook); break; }
                catch (UnauthorizedAccessException) { await Task.Delay(100); }
                catch (IOException) { await Task.Delay(100); }
            }
        }
    }
}

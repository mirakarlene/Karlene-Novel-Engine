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
            static string chain;
            static long[,] phases;
            static int phaseCount;
            static readonly string profile = Environment.GetEnvironmentVariable("KNE_WAKE_PROFILE");
            static readonly bool lean = profile == "lean" || profile == "alloc";
            static readonly bool allocations = profile == "alloc" || profile == "alloc-full";
            readonly long[][,] samples = new long[7][,];
            readonly int[] sizes = new int[7];
            static readonly string[] schemas = {
                "", "",
                "requests,generation,id,frame,enter",
                "feedback,generation,id,domain,domainId,queueEnd,firstPixel,properties,domains,received",
                "surfaces,generation,status,stages,domain,domainId,duration,interval,version,at",
                "clocks,generation,domains,domainId,qpc,queue,pixel,deviation,duration",
                "wake,armed,due,callback,sta,pause,gen0,gen1,gen2" + (allocations ? ",staBytes,processBytes" : "")
            };
            readonly long[,] rows = new long[lean ? 0 : 16384,15];
            int count;
            [System.Runtime.CompilerServices.ModuleInitializer]
            internal static void Install()
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "--play-project") < 0) return;
                listener = new Frames();
                if (Environment.GetEnvironmentVariable("KNE_CADENCE") is string mode)
                {
                    AppContext.SetSwitch("KNE.ProbeMailbox", mode.StartsWith("MAILBOX-"));
                    AppContext.SetSwitch("KNE.ProbeOwnDeadline", mode.EndsWith("-own"));
                    AppContext.SetData("KNE.ProbeRate", int.Parse(Environment.GetEnvironmentVariable("KNE_CADENCE_FPS")));
                    AppContext.SetData("KNE.ProbeChain", (Action<string,int>)((name, images) =>
                        chain = name + "," + images));
                    if (Environment.GetEnvironmentVariable("KNE_PHASE_TRACE") == "1")
                    {
                        AppContext.SetSwitch("KNE.ProbeHoldSample", Environment.GetEnvironmentVariable("KNE_HOLD_SAMPLE") == "1");
                        phases = new long[16384,5];
                        AppContext.SetData("KNE.ProbePhase", (Action<long,long,long,long,long>)RecordPhase);
                    }
                }
                if (profile == "timing") AppContext.SetSwitch("KNE.TracePresentTiming", true);
                if (lean || profile == "baseline")
                {
                    listener.samples[6] = new long[8192,profile == "alloc" ? 10 : 8];
                    AppContext.SetData("KNE.SampleWake", (Action<long>)listener.Sample);
                }
                AppDomain.CurrentDomain.ProcessExit += (_, _) => listener.Flush();
            }
            static void RecordPhase(long now, long deadline, long blank, long period, long target)
            {
                if (phaseCount >= phases.GetLength(0)) return;
                int i = phaseCount++;
                phases[i,0]=now; phases[i,1]=deadline; phases[i,2]=blank;
                phases[i,3]=period; phases[i,4]=target;
            }
            void Sample(long sta)
            {
                if (sizes[6] == 8192) return;
                int i = sizes[6]++;
                var data = samples[6];
                data[i,3] = sta;
                data[i,4] = GC.GetTotalPauseDuration().Ticks;
                for (int j=0; j<3; j++) data[i,5+j] = GC.CollectionCount(j);
                // Sample before repaint on the same STA. Process-wide
                // counters are approximate and only used over the full run.
                if (profile == "alloc")
                {
                    data[i,8] = GC.GetAllocatedBytesForCurrentThread();
                    data[i,9] = GC.GetTotalAllocatedBytes(false);
                }
            }
            protected override void OnEventSourceCreated(EventSource source)
            {
                if (lean) return;
                if (source.Name == "KNE-Graphics-Vulkan") EnableEvents(source, EventLevel.Verbose);
                if ((profile == "timing" || profile == "wake" || profile == "alloc-full") && source.Name == "KNE-Player-Timer")
                    EnableEvents(source, EventLevel.Verbose);
            }
            protected override void OnEventWritten(EventWrittenEventArgs e)
            {
                if (e.EventId < 1 || e.EventId > 5) return;
                int key = e.EventSource.Name == "KNE-Player-Timer" ? 6 : e.EventId;
                if (key != 1)
                {
                    // The timer and renderer publish on the same STA. Keep
                    // the earlier frames.csv format for 8.8b controls.
                    // The verbose profile takes its single sample in the
                    // synchronous timer event, never in both callbacks.
                    bool measure = key == 6 && allocations;
                    var buffer = samples[key] ??= new long[16384,e.Payload.Count + (measure ? 2 : 0)];
                    if (sizes[key] < buffer.GetLength(0))
                    {
                        for (int j=0; j<e.Payload.Count; ++j) buffer[sizes[key],j] = Convert.ToInt64(e.Payload[j]);
                        if (measure)
                        {
                            buffer[sizes[key],8] = GC.GetAllocatedBytesForCurrentThread();
                            buffer[sizes[key],9] = GC.GetTotalAllocatedBytes(false);
                        }
                        sizes[key]++;
                    }
                    return;
                }
                if (count >= rows.GetLength(0)) return;
                Dwm d = new Dwm { Size = 292 };
                if (DwmGetCompositionTimingInfo(IntPtr.Zero, ref d) != 0) d = default;
                for (int j=0; j<10; j++) rows[count,j] = Convert.ToInt64(e.Payload[j]);
                rows[count,10]=d.Period; rows[count,11]=d.Blank; rows[count,12]=d.Refresh;
                rows[count,13]=d.Compose; rows[count,14]=d.Frame;
                count++;
            }
            void Flush()
            {
                if (phases != null)
                {
                    using var phaseLog = new StreamWriter(Path.Combine(Environment.GetEnvironmentVariable("KNE_ROLE_TRACE"), "phase.csv"));
                    phaseLog.WriteLine("now,deadline,blank,period,target");
                    for (int i=0; i<phaseCount; ++i)
                        phaseLog.WriteLine($"{phases[i,0]},{phases[i,1]},{phases[i,2]},{phases[i,3]},{phases[i,4]}");
                }
                if (chain != null)
                    File.WriteAllText(Path.Combine(Environment.GetEnvironmentVariable("KNE_ROLE_TRACE"), "chain.txt"), chain);
                var file = Path.Combine(Environment.GetEnvironmentVariable("KNE_ROLE_TRACE"), "frames.csv");
                for (int key=2; key<samples.Length; ++key)
                {
                    if (sizes[key] == 0) continue;
                    string[] schema = schemas[key].Split(new[] { ',' }, 2);
                    using var output = new StreamWriter(Path.Combine(Path.GetDirectoryName(file),schema[0]+".csv"));
                    output.WriteLine(schema[1]);
                    for (int i=0; i<sizes[key]; ++i)
                    {
                        for (int j=0; j<samples[key].GetLength(1); ++j)
                        {
                            if (j>0) output.Write(',');
                            output.Write(samples[key][i,j]);
                        }
                        output.WriteLine();
                    }
                }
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
        var cadence = Environment.GetEnvironmentVariable("KNE_CADENCE");
        int fps = 60;
        if (cadence != null)
        {
            Assert.Matches("^(FIFO|MAILBOX)-(own|dwm)$", cadence);
            fps = int.Parse(Environment.GetEnvironmentVariable("KNE_CADENCE_FPS")!);
            Assert.Contains(fps, new[] { 30, 60, 144 });
        }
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
                var trace = EngineDiagnostics.Read(journal).Trace;
                Assert.DoesNotContain(trace, e => e.Detail.Contains("result=failed/"));
                if (child.MainWindowHandle != 0 && trace.Any(e => e.Detail.Contains("api=Vulkan stage=ready "))) break;
            }
            var hwnd = child.MainWindowHandle;
            Assert.True(GetClientRect(hwnd, out var size));
            var button = AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.AutomationIdProperty, "start"));
            Assert.NotNull(button);
            var action = (InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern);
            long invoked = Stopwatch.GetTimestamp();
            action.Invoke();
            await Task.Delay(1000, token);
            Assert.Contains(EngineDiagnostics.Read(journal).Trace, e => e.Detail.Contains("stage=dialogue "));
            if (Environment.GetEnvironmentVariable("KNE_WAKE_PROFILE") == "alloc")
                File.WriteAllText(Path.Combine(dir, "player.pid"), child.Id.ToString());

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
            // Read display state from the test process. Keep driver calls,
            // logging and CPU accounting out of the player's render thread.
            using var vrr = cadence == null ? null : new DisplayProbe();
            var firstStatus = vrr?.Status();
            var cpu = cadence == null ? default : child.TotalProcessorTime;
            long begin = Stopwatch.GetTimestamp();
            long end = begin + seconds * Stopwatch.Frequency;
            string middleStatus = null!, lastStatus = null!;
            if (cadence != null && Environment.GetEnvironmentVariable("KNE_TRACK_SWITCH") == "1")
            {
                var samples = await vrr!.ObserveAsync(hwnd, end, token);
                child.Refresh();
                cpu = child.TotalProcessorTime - cpu;
                middleStatus = samples[samples.Count / 2].Flags;
                lastStatus = samples[^1].Flags;
                File.WriteAllLines(Path.Combine(dir, "display-state.csv"),
                    samples.Select(s => $"{s.Begin},{s.End},{s.Flags},{s.Foreground},{s.Exposed}")
                        .Prepend("begin,end,flags,foreground,exposed"));
            }
            else if (cadence == null) await Task.Delay(TimeSpan.FromSeconds(seconds), token);
            else
            {
                await Task.Delay(TimeSpan.FromSeconds(seconds / 2d), token);
                middleStatus = vrr!.Status();
                var remaining = end - Stopwatch.GetTimestamp();
                if (remaining > 0) await Task.Delay(TimeSpan.FromSeconds((double)remaining / Stopwatch.Frequency), token);
                child.Refresh();
                cpu = child.TotalProcessorTime - cpu;
                lastStatus = vrr.Status();
            }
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
            if (cadence != null)
            {
                var actual = File.ReadAllText(Path.Combine(root, "chain.txt"));
                Assert.StartsWith(cadence.Split('-')[0] + ",", actual);
                if (Environment.GetEnvironmentVariable("KNE_PHASE_TRACE") == "1")
                    File.Copy(Path.Combine(root, "phase.csv"), Path.Combine(dir, "phase.csv"));
                File.WriteAllLines(Path.Combine(dir,"cadence.csv"),
                    ["mode,images,clock,fps,cpuTicks,vrrStart,vrrMiddle,vrrEnd,holdSample",
                     $"{actual},{cadence.Split('-')[1]},{fps},{cpu.Ticks},{firstStatus},{middleStatus},{lastStatus}," +
                     (Environment.GetEnvironmentVariable("KNE_HOLD_SAMPLE") == "1" ? "1" : "0")]);
            }
            if (Environment.GetEnvironmentVariable("KNE_WAKE_PROFILE") is { } profile)
            {
                foreach (var name in new[] { "requests", "feedback", "surfaces", "clocks", "wake" })
                {
                    var source = Path.Combine(root, name + ".csv");
                    if (File.Exists(source)) File.Copy(source, Path.Combine(dir, name + ".csv"));
                }
                Assert.True(File.Exists(Path.Combine(dir, "wake.csv")));
                if (profile == "timing") Assert.True(File.Exists(Path.Combine(dir, "surfaces.csv")));
                File.WriteAllLines(Path.Combine(dir, "action.csv"), ["invoked", invoked.ToString()]);
            }
            File.WriteAllLines(Path.Combine(dir,"range.csv"), ["begin,end,frequency,width,height,process",
                $"{begin},{end},{Stopwatch.Frequency},{size.Width},{size.Height},{child.Id}"]);
            var rows = File.ReadLines(Path.Combine(dir,"frames.csv")).Skip(1).Select(line=>line.Split(','))
                .Where(r=>long.Parse(r[6]) >= begin && long.Parse(r[6]) < end).ToArray();
            if (Environment.GetEnvironmentVariable("KNE_WAKE_PROFILE") is "lean" or "alloc")
            {
                Assert.Empty(rows);
                Assert.True(File.ReadLines(Path.Combine(dir, "wake.csv")).Count() > 2 * seconds);
                return;
            }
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

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;

// This assembly is injected only into the benchmark children. Reflection lets the
// same driver control KNE.dll and the independently compiled Game.dll in an export.
public static class StartupHook
{
    static string Env(string key) => Environment.GetEnvironmentVariable("KNE_PROBE" + key)!;
    static readonly string Dir = Env("");
    static readonly string Id = Env("_ID");
    static readonly string Role = Env("_ROLE");
    static readonly int Seconds = int.Parse(Env("_SECONDS"));
    static readonly int Pid = Environment.ProcessId;
    static readonly Process Self = Process.GetCurrentProcess();
    static readonly long Start = Now() - (DateTime.UtcNow - Self.StartTime.ToUniversalTime()).Ticks;
    static long Now() => (long)(Stopwatch.GetTimestamp() * (10_000_000d / Stopwatch.Frequency));
    static string FileAt(string name) => Path.Combine(Dir, name);
    static string Owner = "";
    static Events Listener = null!;
    static int Worker;
    static int Frames;
    static readonly List<long> Times = new();
    static readonly Dictionary<string, (long Count, long Bytes, double Ms)> Totals = new();
    static readonly object Gate = new();
    static readonly BindingFlags Flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static object Field(object obj, string name) => obj.GetType().GetField(name, Flags)!.GetValue(obj)!;
    static object Prop(object obj, string name) => obj.GetType().GetProperty(name, Flags)!.GetValue(obj)!;
    static object? Invoke(object obj, string name, params object[] args) =>
        obj.GetType().GetMethod(name, Flags)!.Invoke(obj, args);
    static Task Call(object obj, string name, params object[] args) => (Task)Invoke(obj, name, args)!;
    static void Write(string file, FormattableString line) =>
        File.AppendAllText(FileAt($"{Owner}-{Pid}-{file}.csv"), line.ToString(CultureInfo.InvariantCulture) + "\n");
    static void Mark(string name) => Write("marks", $"{name},{Now()},{Worker}");
    static void Sample(string phase, Process p)
    {
        p.Refresh();
        var managed = p.Id == Pid ? $"{GC.GetTotalAllocatedBytes()},{GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)}" : ",,,";
        Write("memory", $"{phase},{Now()},{p.Id},{p.WorkingSet64},{p.PrivateMemorySize64},{p.TotalProcessorTime.Ticks},{managed}");
    }
    static void Snapshot(string phase)
    {
        Sample(phase, Self);
        if (Worker > 0)
        {
            try { using var other = Process.GetProcessById(Worker); Sample(phase, other); }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException) { }
        }
        if (Owner == "vm")
        {
            using var editor = Process.GetProcessById(int.Parse(File.ReadAllText(FileAt("editor.pid"))));
            Sample(phase, editor);
        }
        // Avoid WDDM queries inside the timed intervals. Query the host, worker
        // and parent together, leaving absent counter instances empty.
        if (phase is "menu" or "effect" or "ten" or "line" or "motionEnd")
        {
            var dedicated = GpuMemory.Read("Dedicated");
            var shared = GpuMemory.Read("Shared");
            var ids = new List<int> { Pid, Worker };
            if (Owner == "vm") ids.Add(int.Parse(File.ReadAllText(FileAt("editor.pid"))));
            foreach (var pid in ids.Where(x => x > 0))
                Write("gpu", $"{phase},{pid},{(dedicated.TryGetValue(pid, out long d) ? d.ToString() : "")},{(shared.TryGetValue(pid, out long s) ? s.ToString() : "")}");
        }
    }

    sealed class Events : EventListener
    {
        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "KNE-Runtime") EnableEvents(source, EventLevel.Informational, (EventKeywords)1);
        }

        protected override void OnEventWritten(EventWrittenEventArgs ev)
        {
            if (ev.EventId != 1 || ev.Payload is not { Count: 6 } p) return;
            long time = Now();
            string phase = (string)p[0]!, detail = (string)p[1]!;
            if (phase == "player.worker.exchange" || phase == "worker.request")
            {
                if ((int)p[5]! > 0) Worker = (int)p[5]!;
                Write("ipc", $"{time},{phase},{detail},{p[2]},{p[4]},{p[5]},{GC.GetTotalAllocatedBytes()},{GC.CollectionCount(0)},{GC.CollectionCount(1)},{GC.CollectionCount(2)}");
                return;
            }
            if (!phase.StartsWith("gpu.") && !phase.StartsWith("shader.")) return;
            lock (Gate)
            {
                if (phase == "shader.frame.published") { Times.Add(time); Interlocked.Increment(ref Frames); }
                var key = phase + "," + detail;
                var prev = Totals.GetValueOrDefault(key);
                Totals[key] = (prev.Count + 1, prev.Bytes + (long)p[3]!, prev.Ms + (double)p[2]!);
            }
        }
    }

    public static void Initialize()
    {
        if (string.IsNullOrEmpty(Dir)) return;
        var args = Environment.GetCommandLineArgs().Skip(1).ToArray();
        Owner = args.FirstOrDefault() switch
        {
            "--lua-worker" => "worker",
            "--play-project" => "vm",
            null => Role == "export" ? "export" : "editor",
            _ => ""
        };
        if (Owner == "") return;
        Write("marks", $"process,{Start},0");
        Sample("hook", Self);
        Listener = new Events();
        if (Owner == "worker") return;
        new Thread(() =>
        {
            while (Application.Current == null) Thread.Sleep(2);
            Application.Current.Dispatcher.InvokeAsync(Run);
        })
        { IsBackground = true }.Start();
    }

    static async Task Wait(Func<bool> ready, string step, int delay = 2)
    {
        var clock = Stopwatch.StartNew();
        while (!ready())
        {
            if (clock.Elapsed.TotalSeconds > (step == "playtest" ? 90 + Seconds * 2 : 35)) throw new TimeoutException(step);
            await Task.Delay(delay);
        }
    }

    static async void Run()
    {
        try
        {
            var app = Application.Current;
            await Wait(() => app.MainWindow is { IsVisible: true } w &&
                w.GetType().Name == (Owner == "editor" ? "MainWindow" : "GameWindow"), "main window");
            Window w = app.MainWindow;
            if (Owner == "editor")
            {
                await Wait(() => !((FrameworkElement)w.FindName("StartupLoading")).IsVisible, "workspace");
                Mark("editorReady");
                File.WriteAllText(FileAt("editor.pid"), Pid.ToString());
                Mark("open");
                await Call(w, "OpenProjectAsync", Env("_PROJECT"), false);
                object project = Prop(w, "Project");
                Mark("opened");
                Snapshot("project");
                if (Role == "vm")
                {
                    Mark("launch");
                    await Call(w, "RunConfiguredProjectAsync", project);
                    await Wait(() => File.Exists(FileAt("done")) || File.Exists(FileAt("error")), "playtest", 100);
                    if (File.Exists(FileAt("error"))) throw new Exception("VM failed");
                }
                else
                {
                    Mark("script");
                    await Call(w, "OpenScriptAsync", Prop(project, "MainScenePath"));
                    Mark("scriptReady");
                    Snapshot("script");
                    Mark("preview");
                    Invoke(w, "OpenTestingWindow", Role == "scene");
                    Window? preview = null;
                    await Wait(() => (preview = app.Windows.Cast<Window>().FirstOrDefault(x =>
                        x.GetType().Name == "SceneTestingWindow" && x.IsVisible)) != null, "preview");
                    await Measure(preview!, true);
                    await Call(preview!, "CloseForProjectDeletionAsync");
                }
                if (Role != "vm") File.WriteAllText(FileAt("done"), "ok");
                w.Close();
            }
            else
            {
                await Measure(w, false);
                File.WriteAllText(FileAt("done"), "ok");
                await Call(w, "CloseForProjectDeletionAsync");
            }
        }
        catch (Exception ex)
        {
            File.AppendAllText(FileAt("error"), ex + "\n");
            Application.Current.Shutdown(3);
        }
    }

    static async Task Measure(Window w, bool preview)
    {
        FrameworkElement surface = preview ? (FrameworkElement)w.FindName("SceneSurface") : w;
        var dialogue = (TextBlock)surface.FindName("DialogueText");
        var button = (Button?)w.FindName("StartButton");
        bool Menu() => button is { IsEnabled: true, IsVisible: true };
        bool Ready() => preview ? !(bool)Field(w, "busy") && dialogue.Text.Length > 0 :
            (bool)Prop(w, "CanContinueDialogue");
        async Task Advance()
        {
            if (preview) ((Button)w.FindName("NextFrameButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else await Call(w, "ContinueDialogueAsync");
        }
        Mark("visible");
        if (!preview && (Id == "A" || Id.StartsWith("C")))
        {
            await Wait(Menu, "menu");
            Mark("menu");
            Snapshot("menu");
            Mark("start");
            button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        if (Id is "B" or "D")
            await Wait(() => (!preview || !(bool)Field(w, "busy")) &&
                // Compare pre-9.2 windows with the extracted owner on the same probe.
                (preview && w.GetType().GetProperty("Run", Flags)?.GetValue(w) is { } run
                    ? Prop(run, "Scene") : Field(w, preview ? "scene" : "runtime")) is { } session &&
                (string)Prop(Prop(session, "Story"), "Kind") == "choice", "choice");
        else await Wait(() => Ready() && (Id != "E" || dialogue.Text == "player-v1"), "line");
        Mark("line");
        Snapshot("line");
        var dpi = VisualTreeHelper.GetDpi(w);
        // The WPF frame includes non-client chrome. Compare the transformed
        // scene itself to SDL's drawable, never the outer window rectangle.
        if (Env("_PAIRED") == "1" && Id == "Cmotion" && Owner == "export")
        {
            var stage = (FrameworkElement)w.FindName("SceneArea");
            var rect = stage.TransformToAncestor(w).TransformBounds(new Rect(stage.RenderSize));
            Write("stage", $"{stage.ActualWidth},{stage.ActualHeight},{rect.Width * dpi.DpiScaleX},{rect.Height * dpi.DpiScaleY},{dpi.DpiScaleX},{dpi.DpiScaleY}");
        }
        Write("window", $"{w.ActualWidth},{w.ActualHeight},{dpi.DpiScaleX},{dpi.DpiScaleY},{Environment.Version},{Stopwatch.Frequency}");
        if (Id == "A" && !preview)
        {
            for (int i = 1; i <= 10; i++)
            {
                await Advance();
                await Wait(Menu, "return");
                Mark("return" + i);
                if (i == 10) break;
                button!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Wait(Ready, "restart");
            }
            await (Task)Field(w, "openingPreparation");
            Snapshot("ten");
        }
        if (!Id.StartsWith("C") || Role == "frame") return;
        using var observer = new Process
        {
            StartInfo = new ProcessStartInfo(Path.Combine(
            Path.GetDirectoryName(typeof(StartupHook).Assembly.Location)!, "Observe.exe"))
            { UseShellExecute = false, CreateNoWindow = true }
        };
        observer.StartInfo.ArgumentList.Add(new WindowInteropHelper(w).Handle.ToString());
        observer.StartInfo.ArgumentList.Add(Pid.ToString());
        observer.StartInfo.ArgumentList.Add(Dir);
        if (Id != "Cblind")
        {
            observer.Start();
            await Wait(() => observer.HasExited || File.Exists(FileAt("observer.ready")), "observer", 20);
            if (observer.HasExited) throw new Exception("Observer " + observer.ExitCode);
        }
        await Task.Delay(750);
        if (Seconds > 0 && Id == "Cmotion") await Segment("idle");
        Mark("shader");
        await Advance();
        await Wait(() => Volatile.Read(ref Frames) > 0, "effect");
        Mark("published");
        Snapshot("effect");
        if (Seconds > 0) { await Task.Delay(2000); await Segment("motion"); }
        await Task.Delay(400);
        if (Id != "Cblind")
        {
            File.WriteAllText(FileAt("observer.stop"), "");
            await observer.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            if (observer.ExitCode != 0) throw new Exception("Observer " + observer.ExitCode);
        }
        Dump("tail");
    }

    static async Task Segment(string phase)
    {
        // Bracket only the short VM controls. Enumerating all WDDM engine
        // instances is expensive and should stay outside the main frame sample.
        bool engines = Id is "Clive" or "Cflat" or "Cblind";
        if (engines) EngineTime("before");
        Dump("before" + phase);
        Snapshot(phase + "Start");
        Mark(phase + "Start");
        await Task.Delay(Seconds * 1000);
        Mark(phase + "End");
        if (engines) EngineTime("after");
        Snapshot(phase + "End");
        Dump(phase);
    }

    static void EngineTime(string point)
    {
        if (GpuMemory.EngineTicks().TryGetValue(Pid, out long ticks))
            Write("engines", $"{point},{Now()},{Pid},{ticks}");
    }

    static void Dump(string phase)
    {
        lock (Gate)
        {
            foreach (var (key, v) in Totals)
                Write("events", $"{phase},{key},{v.Count},{v.Bytes},{v.Ms}");
            File.AppendAllLines(FileAt("publish.csv"), Times.Select(t => t.ToString()));
            Times.Clear();
            Totals.Clear();
        }
    }
}

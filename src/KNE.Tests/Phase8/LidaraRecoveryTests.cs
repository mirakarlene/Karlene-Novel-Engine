// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics.Tracing;
using System.Windows.Automation;
using KNE.Graphics.Abstractions;
using KNE.Player.UI;
using KNE.Graphics.Sdl;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed class LidaraRecoveryTests
{
    private sealed class CadenceAttribute : FactAttribute
    {
        public CadenceAttribute()
        {
            if (Environment.GetEnvironmentVariable("KNE_TEST_CADENCE") != "1" ||
                Environment.GetEnvironmentVariable("KNE_GPU_TEST") != "1")
                Skip = "Isolated Vulkan run on a surface with MAILBOX support.";
        }
    }

    // Both switches belong to this isolated test process. Require the
    // requested mode after surface replacement and device recreation.
    [Cadence]
    public async Task PresentationModesSurviveRecovery()
    {
        var observed = new List<(string Mode, int Images)>();
        AppContext.SetData("KNE.ProbeChain", (Action<string, int>)((mode, count) => observed.Add((mode, count))));
        try
        {
            foreach (bool mailbox in new[] { true, false })
            {
                observed.Clear();
                AppContext.SetSwitch("KNE.ProbeMailbox", mailbox);
                AppContext.SetSwitch("KNE.ProbeOwnDeadline", mailbox);
                if (mailbox)
                {
                    var clock = new CompositorClock();
                    var frame = TimeSpan.FromMilliseconds(16);
                    Assert.Equal(frame, clock.Delay(frame, frame * 2));
                    Assert.Equal(frame / 2, clock.Delay(frame, frame / 2));
                }
                await ExerciseRecovery(false);
                Assert.True(observed.Count >= 3);
                Assert.All(observed, x =>
                {
                    Assert.Equal(mailbox ? "MAILBOX" : "FIFO", x.Mode);
                    Assert.True(x.Images > 0);
                });
            }
        }
        finally
        {
            AppContext.SetData("KNE.ProbeChain", null);
            AppContext.SetSwitch("KNE.ProbeOwnDeadline", false);
            AppContext.SetSwitch("KNE.ProbeMailbox", false);
        }
    }

    private sealed class TimingAttribute : FactAttribute
    {
        public TimingAttribute()
        {
            if (Environment.GetEnvironmentVariable("KNE_TEST_TIMING") != "1" ||
                Environment.GetEnvironmentVariable("KNE_GPU_TEST") != "1")
                Skip = "Run separately on a Vulkan desktop with presentation timing enabled.";
        }
    }

    private sealed class TimingListener : EventListener
    {
        internal readonly List<(long Generation, long Id)> Requests = [];
        internal readonly List<(long Generation, long Id)> Reports = [];
        internal readonly List<long> Status = [];

        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "KNE-Graphics-Vulkan") EnableEvents(source, EventLevel.Verbose);
        }

        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventId == 4) Status.Add((long)e.Payload![1]!);
            if (e.EventId is not (2 or 3)) return;
            var pair = ((long)e.Payload![0]!, (long)e.Payload[1]!);
            (e.EventId == 2 ? Requests : Reports).Add(pair);
        }
    }

    // Run in a separate test process because the opt-in switch is
    // process-wide. The normal recovery tests keep their original settings.
    [Timing]
    public async Task PresentationTimingSurvivesRecovery()
    {
        using var listener = new TimingListener();
        AppContext.SetSwitch("KNE.TracePresentTiming", true);
        try { await ExerciseRecovery(true); }
        finally { AppContext.SetSwitch("KNE.TracePresentTiming", false); }
        Assert.NotEmpty(listener.Status);
        Assert.All(listener.Status, code => Assert.Equal(0L, code));
        var chains = listener.Requests.GroupBy(r => r.Generation).ToArray();
        Assert.True(chains.Length >= 3);
        foreach (var chain in chains)
            Assert.Equal(Enumerable.Range(1, chain.Count()).Select(i => (long)i), chain.Select(r => r.Id));
        var requests = listener.Requests.ToHashSet();
        Assert.NotEmpty(listener.Reports);
        Assert.Equal(listener.Reports.Count, listener.Reports.Distinct().Count());
        Assert.All(listener.Reports, report => Assert.Contains(report, requests));
    }

    [GpuTheory]
    [InlineData(true)]
    [InlineData(false)]
    public Task RecoverOnLiveWorker(bool automatic) => ExerciseRecovery(automatic);

    private static Task ExerciseRecovery(bool automatic) => LidaraPumpTests.OnVideoThread(async () =>
    {
        using var copy = new CompatibilityProject("A");
        FullRoute.Prepare(copy);
        var project = await copy.LoadAsync();
        var host = new LidaraHost(new(project, "0,0,1280,720"), PlayerApi.Vulkan, automatic);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(42));
        var token = timeout.Token;
        try
        {
            host.Prepare(token);
            host.Commit(ReviewedGame.Identify(project, token)!);
            await host.ShowAsync(token);
            await Invoke("start");
            await Find("body");
            var first = host.Window;
            // A button-down from the old presentation must not advance the
            // restored dialogue on release, even when the HWND stays the same.
            host.Input(new(WindowAction.Press, X: 640, Y: 340));
            Recover(OutputLoss.Surface);
            host.Input(new(WindowAction.Release, X: 640, Y: 340));
            await Task.Delay(150, token);
            Assert.Equal(2, host.Window.Presented!.Id.Publication);
            host.Input(new(WindowAction.Press, X: 640, Y: 340));
            host.Input(new(WindowAction.Release, X: 640, Y: 340));
            // The advance is queued, its IPC reply has not arrived yet.
            host.ReportLoss(first, new("pending", "test", OutputLoss.Surface));
            await Find("answer-1");
            Recover(OutputLoss.Surface);
            Assert.Same(first, host.Window);
            Recover(OutputLoss.Device);
            Assert.NotSame(first, host.Window);
            Assert.Equal(OutputMode.Vulkan, host.Window.Api);
            var second = host.Window;
            host.ReportLoss(first, new("late", "obsolete"));
            host.ClearResourceCache();
            Assert.Same(second, host.Window);

            await Invoke("answer-1");
            // Wait until the second, timed choice has actually replaced the list.
            for (int i = 0; host.Window.Presented!.Id.Publication < 4 && i < 80; i++)
                await Task.Delay(20, token);
            Assert.Equal(4, host.Window.Presented!.Id.Publication);
            host.Window.Resize(0, 0);
            await Task.Delay(2200, token);
            Assert.False(host.WhenReleased.IsCompleted);
            Assert.Equal(4, host.Window.Presented!.Id.Publication);
            host.Window.Restore();
            await Task.Delay(180, token);
            Assert.Equal(4, host.Window.Presented!.Id.Publication);
            Recover(OutputLoss.Surface);
            await Find("field");
            await Value("Мира");
            await Task.Delay(100, token);
            Assert.Equal("Мира", await Value());
            host.Window.Resize(960, 540);
            await Task.Delay(180, token);
            Recover(OutputLoss.Device);
            Assert.Equal("Мира", await Value());
            Assert.Equal((960, 540), (host.Window.Presented!.Width, host.Window.Presented.Height));
            var settings = PerformanceSettingsStore.LoadProject(copy.Root);
            settings.Graphics.MaxFps = 30;
            settings.AudioBuffer = "stable";
            await PerformanceSettingsStore.SaveProjectAsync(copy.Root, settings, token);
            host.ReloadPerformanceSettings();
            Assert.Equal(30, project.Engine.Performance.Graphics.MaxFps);
            Assert.Equal("stable", project.Engine.Performance.AudioBuffer);
            Recover(OutputLoss.Device);
            Assert.Equal("Мира", await Value());
            if (!automatic)
            {
                host.ReportLoss(host.Window, new("device", "fourth"));
                host.ClearResourceCache();
                var error = await Assert.ThrowsAsync<OutputUnavailable>(() => host.WhenReleased.WaitAsync(token));
                Assert.Equal(4, error.Attempts.Count(a => a.Stage == "begin"));
                Assert.DoesNotContain(error.Attempts, a => a.Api == OutputMode.OpenGL);
                return;
            }

            Recover(OutputLoss.Device);
            Assert.Equal(OutputMode.OpenGL, host.Window.Api);
            Assert.Equal("Мира", await Value());
            await Invoke("submit");
            var result = await Find("body");
            Assert.Equal("1:2:Мира", await Task.Run(() => result.Current.Name, token));
            await Invoke("footer-3");
            var store = new GameSaveStore(copy.Root);
            while (!store.Exists("quick")) await Task.Delay(30, token);
            await Task.Delay(150, token);
            var stamp = System.IO.File.GetLastWriteTimeUtc(store.SlotPath("quick"));
            Recover(OutputLoss.Surface);
            Assert.Equal(stamp, System.IO.File.GetLastWriteTimeUtc(store.SlotPath("quick")));
            // A consent request suspends the worker in the middle of Advance.
            // Recreate the surface before answering, then again on the graph line.
            host.Input(new(WindowAction.Press, X: 480, Y: 255));
            host.Input(new(WindowAction.Release, X: 480, Y: 255));
            await Find("no");
            Recover(OutputLoss.Surface);
            await Invoke("no");
            var graph = await Find("body");
            Assert.Equal("Граф", await Task.Run(() => graph.Current.Name, token));
            Recover(OutputLoss.Surface);
            Assert.Equal(1, new PersistentGameStore(GameSystemServices.PersistentDirectories(copy.Root, store.DirectoryPath)
                .For(project.Engine.Performance.PersistentLocation)).LaunchCount);
        }
        finally
        {
            if (host.WhenReleased.IsFaulted && (automatic || host.WhenReleased.Exception?.InnerException is not OutputUnavailable))
                await host.WhenReleased;
            if (!host.WhenReleased.IsCompleted) await host.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }

        // Inject a classified native error at the publication boundary. Device,
        // surface, UIA provider and Lua-worker are real, no driver reset needed.
        void Recover(OutputLoss loss)
        {
            var id = host.Window.Presented!.Id;
            host.ReportLoss(host.Window, new("upload", "test", loss));
            host.Input(new(WindowAction.Repaint));
            if (host.WhenReleased.IsFaulted) throw host.WhenReleased.Exception!;
            var restored = host.Window.Presented!.Id;
            Assert.Equal((id.Session, id.Publication), (restored.Session, restored.Publication));
            Assert.NotEqual(id, restored);
        }

        async Task<AutomationElement> Find(string id)
        {
            var hwnd = host.Window.NativeHandle;
            for (int i = 0; i < 80; i++)
            {
                await Task.Delay(40, token);
                var element = await Task.Run(() => AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, id)), token);
                if (element != null) return element;
            }
            throw new InvalidOperationException($"Missing automation element {id} on {host.Window.Presented?.Id}");
        }

        async Task Invoke(string id)
        {
            var element = await Find(id);
            await Task.Run(() => ((InvokePattern)element.GetCurrentPattern(InvokePattern.Pattern)).Invoke(), token);
        }

        async Task<string> Value(string? value = null)
        {
            var element = await Find("field");
            return await Task.Run(() =>
            {
                var field = (ValuePattern)element.GetCurrentPattern(ValuePattern.Pattern);
                if (value != null) field.SetValue(value);
                return field.Current.Value;
            }, token);
        }
    });
}

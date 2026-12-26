// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Windows.Automation;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase4;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed partial class LidaraLaunchTests
{
    [GpuTheory]
    [InlineData("vulkan", 1280, 720)]
    [InlineData("opengl", 960, 540)]
    public async Task Full(string api, int width, int height)
    {
        using var copy = new CompatibilityProject("A");
        FullRoute.Prepare(copy);
        using var observer = new TempProject();
        string root = observer.ProjectPath;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(55));
        var token = timeout.Token;
        var startInfo = Launch(copy, root, api);
        startInfo.Environment["KNE_TEST_INPUT"] = "1";
        using var child = Process.Start(startInfo)!;
        string? journal = null;
        nint hwnd = 0;
        try
        {
            journal = await WaitForJournalAsync(root, token);
            await Stage("ready");
            do
            {
                await Task.Delay(50, token);
                child.Refresh();
                hwnd = child.MainWindowHandle;
            } while (!child.HasExited && hwnd == 0);
            Assert.True(IsWindowVisible(hwnd));
            Assert.True(GetClientRect(hwnd, out var client));
            Assert.True(GetWindowRect(hwnd, out var outer));
            Assert.True(SetWindowPos(hwnd, 0, 0, 0, width + outer.Width - outer.Left - client.Width,
                height + outer.Height - outer.Top - client.Height, 0x16));
            await Task.Delay(180, token);
            Assert.True(GetClientRect(hwnd, out client));
            Assert.Equal((width, height), (client.Width, client.Height));
            Click(640, 323);
            await Stage("dialogue");
            await Invoke("footer-1");
            await Stage("page-history");
            await Invoke("back");
            await Stage("resume");
            Click(640, 340);
            await Stage("choice");
            for (int i = 0; i < 4; i++) Key(9, 15);
            await Task.Delay(170, token);
            var fifth = Element("answer-5");
            Assert.False(fifth.Current.BoundingRectangle.IsEmpty);
            Assert.True(fifth.Current.HasKeyboardFocus);
            await Invoke("answer-5");
            await Stage("selected-5");
            await Stage("timeout");
            await Stage("input");
            var field = (ValuePattern)Element("field").GetCurrentPattern(ValuePattern.Pattern);
            Assert.Equal("", field.Current.Value);
            field.SetValue("Мира");
            await ExpectValue("Мира");
            Key(8, 14); // SDL backspace after the UIA edit, on the same field.
            await ExpectValue("Мир");
            field.SetValue("Мира");
            await ExpectValue("Мира");
            await Invoke("submit");
            await Stage("dialogue", 2);
            Assert.Equal("5:2:Мира", Element("body").Current.Name);
            await Invoke("footer-3");
            await Stage("saved");
            await Invoke("footer-0");
            await Stage("rewound");
            await Stage("choice", 3);
            await Invoke("footer-4");
            await Stage("loaded");
            Assert.Equal("5:2:Мира", Element("body").Current.Name);
            await Invoke("footer-5");
            await Stage("page-pause");
            Click(640, 405);
            await Stage("page-settings");
            Click(460, 330);
            await Stage("setting-music_volume");
            await Invoke("back");
            await Stage("page-pause", 2);
            Click(640, 347);
            await Stage("page-saves");
            await Stage("thumbnails");
            var editor = AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit));
            ((ValuePattern)editor.GetCurrentPattern(ValuePattern.Pattern)).SetValue("Тест");
            await Task.Delay(150, token);
            Click(435, 512);
            await Stage("saved", 2);
            await Stage("thumbnails", 2);
            var store = new GameSaveStore(copy.Root);
            Assert.True(store.Exists("Тест"));
            Assert.True(store.Exists("quick"));
            Assert.NotEmpty((await store.LoadAsync("Тест", token)).Rollback!);
            var previews = new SlotStore<GameCheckpoint>(copy.Root, store.DirectoryPath, GameSaveStore.Codec);
            Assert.NotNull(await previews.ReadPreviewAsync("Тест", token));
            Click(620, 250);
            await Stage("page-saves", 3);
            Click(840, 510);
            await Stage("page-delete");
            await Invoke("no");
            await Stage("page-saves", 4);
            Assert.True(store.Exists("Тест"));
            await Invoke("back");
            await Stage("page-pause", 3);
            await Invoke("resume");
            await Stage("resume", 3);
            Assert.Equal("5:2:Мира", Element("body").Current.Name);
            await Task.Delay(150, token);
            Click(640, 320);
            // The worker is blocked until the visible prompt gets a reply.
            // Observe its real provider directly, independent of trace I/O.
            await WaitForDenial();
            await Invoke("no");
            await Stage("permission-no");
            await Stage("audio-started");
            await Stage("audio-ended");
            Assert.Equal("Граф", Element("body").Current.Name);
            Click(640, 320);
            await Stage("menu", 2);
            var events = EngineDiagnostics.Read(journal).Trace;
            Assert.Single(events, e => e.Detail.Contains("stage=page-history "));
            Assert.Single(events, e => e.Detail.Contains("stage=selected-5 "));
            Assert.Single(events, e => e.Detail.Contains("stage=timeout "));
            Assert.Single(events, e => e.Detail.Contains("stage=audio-started "));
            Assert.Single(events, e => e.Detail.Contains("stage=audio-ended "));
            Assert.Equal(2, events.Count(e => e.Detail.Contains("stage=saved ")));
            Assert.True(Element("continue").Current.IsEnabled);
            await Invoke("continue");
            await Stage("loaded", 2);
            Assert.Equal("5:2:Мира", Element("body").Current.Name);
            await Invoke("footer-5");
            await Stage("page-pause", 4);
            var prefs = System.Text.Json.JsonSerializer.Deserialize<GamePreferences>(
                await File.ReadAllTextAsync(Path.Combine(store.DirectoryPath, "preferences.json"), token))!;
            Assert.InRange(prefs.MusicVolume, .42, .46);
            var locations = GameSystemServices.PersistentDirectories(copy.Root, store.DirectoryPath);
            var persistent = new PersistentGameStore(locations.For((await copy.LoadAsync()).Engine.Performance.PersistentLocation));
            Assert.Equal(1, persistent.LaunchCount);
            Assert.Equal("Мира", persistent.Get("last").GetString());
            // New game invalidates the old menu and all UIA providers.
            await Invoke("start");
            await Stage("dialogue", 6);
            // Confirm the replacement worker and provider are both serving
            // the new story before sending the next native mouse event.
            Assert.Contains("first|second", Element("body").Current.Name);
            Click(640, 340);
            await Stage("choice", 4);
            await Invoke("answer-1");
            await Stage("selected-1");
            await Stage("choice", 5);
            await Invoke("answer-1");
            await Stage("selected-1", 2);
            await Stage("input", 2);
            var replay = EngineDiagnostics.Read(journal).Trace;
            Assert.Equal(2, replay.Count(e => e.Detail.Contains("stage=selected-1 ")));
            Assert.Equal(2, replay.Count(e => e.Detail.Contains("stage=input ")));
            Assert.Equal("", ((ValuePattern)Element("field").GetCurrentPattern(ValuePattern.Pattern)).Current.Value);
            await Invoke("footer-5");
            await Stage("page-pause", 5);
            await Invoke("exit");
            await child.WaitForExitAsync(token);
            Assert.Equal(0, child.ExitCode);
            await LaunchTests.WaitForHelpersAsync(root, Path.Combine(root, child.Id + ".trace"), 5, token);
        }
        finally
        {
            if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); }
            string path = Path.Combine(root, "input.csv");
            if (File.Exists(path))
                foreach (string row in File.ReadLines(path)) output.WriteLine($"probe {api},{row}");
            // The watchdog may finish unloading the startup hook after the
            // main window closes, including on an assertion failure.
            for (int i = 0; i < 50; i++)
            {
                try { File.Delete(Path.Combine(root, "LaunchHook.dll")); break; }
                catch (UnauthorizedAccessException) { await Task.Delay(100); }
                catch (IOException) { await Task.Delay(100); }
            }
        }

        // UIA posts a command to the STA. Observe its result before sending
        // the next edit, without retrying the command or resetting the field.
        async Task ExpectValue(string expected)
        {
            long start = Stopwatch.GetTimestamp();
            var value = (ValuePattern)Element("field").GetCurrentPattern(ValuePattern.Pattern);
            while (value.Current.Value != expected && Stopwatch.GetElapsedTime(start).TotalSeconds < 2)
                await Task.Delay(20, token);
            Assert.Equal(expected, value.Current.Value);
        }

        void Click(int x, int y)
        {
            nint point = ((int)Math.Round(y * height / 720d) << 16) | (int)Math.Round(x * width / 1280d);
            Assert.True(LidaraPumpTests.Post(hwnd, 0x200, 0, point));
            Assert.True(LidaraPumpTests.Post(hwnd, 0x201, 1, point));
            Assert.True(LidaraPumpTests.Post(hwnd, 0x202, 0, point));
        }

        void Key(nuint key, int scan)
        {
            Assert.True(LidaraPumpTests.Post(hwnd, 0x100, key, (scan << 16) | 1));
            Assert.True(LidaraPumpTests.Post(hwnd, 0x101, key, unchecked((int)0xc0000001) | (scan << 16)));
        }

        AutomationElement Element(string id)
        {
            var tree = AutomationElement.FromHandle(hwnd);
            var found = tree.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));
            if (found == null) Assert.Fail(id + " missing: " + string.Join(", ", tree.FindAll(TreeScope.Descendants,
                Condition.TrueCondition).Cast<AutomationElement>().Select(e => e.Current.AutomationId)));
            return found;
        }

        async Task WaitForDenial()
        {
            for (int i = 0; i < 100 && !child.HasExited; i++)
            {
                await Task.Delay(70, token);
                try
                {
                    var no = AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                        new PropertyCondition(AutomationElement.AutomationIdProperty, "no"));
                    if (no == null) continue;
                    Assert.Equal("Нет", no.Current.Name);
                    Assert.True(no.Current.HasKeyboardFocus);
                    return;
                }
                catch (ElementNotAvailableException) { /* The gameplay provider was just retired. */ }
            }
            Assert.Fail("The in-game consent prompt did not become available.");
        }

        async Task Invoke(string id)
        {
            await Task.Delay(140, token);
            var control = Element(id);
            Assert.True(control.Current.IsEnabled, id);
            ((InvokePattern)control.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
        }

        async Task Stage(string name, int count = 1)
        {
            long start = Stopwatch.GetTimestamp();
            while (true)
            {
                await Task.Delay(30, token);
                EngineJournal state;
                try
                {
                    using var file = File.Open(journal!, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    state = System.Text.Json.JsonSerializer.Deserialize<EngineJournal>(file)!;
                }
                catch (IOException) when (!child.HasExited) { continue; }
                if (state.Trace.Count(e => e.Detail.Contains($"stage={name} ")) >= count)
                {
                    output.WriteLine($"{api} {name} #{count}");
                    return;
                }
                if (child.HasExited || state.Failure != null || Stopwatch.GetElapsedTime(start).TotalSeconds > 10)
                {
                    var detail = state.Failure == null
                        ? await PlayerJournalProbe.OnTimeout(child, journal, $"stage={name} ", count)
                        : state.Failure.ToString();
                    throw new InvalidOperationException(name + ": " + detail + " " +
                        string.Join(" / ",state.Trace.TakeLast(9).Select(e => e.Detail)));
                }
            }
        }
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Threading.Channels;
using System.Diagnostics;
using SDL;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;
using Lidara.UI.Core;

namespace KNE.Player.Native;

// One owner for SDL, the retained controls and the session. A pending turn
// blocks new commands, never the STA that must handle a close or a resize.
internal sealed partial class GameHost(GameProject project, OutputMode api, string? verification, bool controlled = false)
{
    private readonly SceneSession stream = new();
    private SceneTheme theme = project.Theme;
    private readonly Channel<SessionCommand> commands = Channel.CreateBounded<SessionCommand>(1);
    private SurfaceHost surface = null!;
    private SceneWindow Window => (SceneWindow)surface.Active!;
    private LidaraDialogue dialogue = null!;
    private LidaraPage menu = null!;
    private LidaraPage? overlay;
    private readonly bool diagnostics = project.Game.TryGetProperty("debug_enabled", out var debug) && debug.GetBoolean();
    private CancellationTokenSource lifetime = null!;
    private Exception? failure;
    private long resize;
    private WindowPump pump = null!;
    private readonly Stopwatch elapsed = new();
    private TimeSpan turnStart;
    private SceneResources resources = SceneResources.Empty with { Project = project.Root };
    private long fpsStart;
    private int frames, fps;
    private string lastInput = "";
    private bool readyForGame, outputAnnounced;

    private void AnnounceOutput()
    {
        if (verification!=null || outputAnnounced) return;
        ShowOutput();
        outputAnnounced=true;
        if (controlled) Console.WriteLine("ready " + status);
    }
    private bool ready, pressed, advance, closeReceived;
    private string? pressedButton;
    private bool InMenu => project.Draft == null && stream.Current!.Snapshot.Story is { Kind: "idle" } or { EndAction: "menu" };
    private PreviewPanel? panel;
    private string status = "";
    private bool frameLocked;
    private int ClientHeight => project.Window.Height + (project.Draft == null ? 0 :
        (int)Math.Round(project.Window.Width * PreviewPanel.Height / 1280d));

    // The editor owns the write end. EOF closes an orphaned game even while
    // the render loop is idle. No desktop input or global hooks are needed.
    private async Task WatchEditor(CancellationToken token)
    {
        try
        {
            while (await Console.In.ReadLineAsync(token) is { } line && line != "close")
            {
                if (line == "clear-cache") owner.Post(_ => { if (!token.IsCancellationRequested) ReleasePreviews(); }, null);
                // The native editor accepts a ready preview only while its
                // source tab still owns the request. Older hosts show directly.
                if (line == "show" && project.Draft is {WaitForEditor:true,InTab:false})
                    owner.Post(_ =>
                    {
                        if (token.IsCancellationRequested || previewAccepted || !previewOffered) return;
                        previewAccepted=true;
                        Window.Show();
                    },null);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (IOException) { }
        owner.Post(_ => { if (!token.IsCancellationRequested) lifetime.Cancel(); }, null);
    }

    internal async Task RunAsync(CancellationToken stop)
    {
        using var session = lifetime = CancellationTokenSource.CreateLinkedTokenSource(stop);
        var token = lifetime.Token;
        if (controlled) _ = Task.Run(() => WatchEditor(token));
        if (verification != null) lifetime.CancelAfter(TimeSpan.FromSeconds(verification == "--verify-endurance" ? 180 : 30));
        using var display = graphics = new SceneDisplay { MatchDesktopWhite = project.Draft?.InTab == true };
        // Leave an editor-owned pipe untouched. A local debugger starts in
        // run mode, including on each reconnect after an in-place restart.
        await using var local = localDebug = project.Full &&
            string.IsNullOrEmpty(Environment.GetEnvironmentVariable(RemoteDebugConnection.EnvironmentName)) &&
            (diagnostics || project.ScriptConsole) ? new RemoteDebugConnection(runOnConnect:true) : null;
        if (local != null) local.Changed += DebugChanged;
        var size = project.Window;
        using var output = surface = new(stream, api, (mode, ct) =>
        {
            BeforeDevice(mode);
            return display.Open(mode, project.Draft == null ? size.Title :
                (project.Draft.Scene ? "Тестировать сцену · " : "Предпросмотр фрейма · ") + size.Title,
                size.Width, ClientHeight, ct, resident, hidden: true);
        });
        var playerCatalog=project.Modules(Plugins.Sdk.ExtensionRole.Player);
        var workerCatalog=project.Modules(Plugins.Sdk.ExtensionRole.Worker);
        surface.Open(playerCatalog==null ? [] : playerCatalog.Entries.Concat(workerCatalog!.Entries)
            .Select(e=>e.Manifest).DistinctBy(m=>m.Id).ToArray());
        Console.WriteLine($"api {Window.Api}");
        using var view = dialogue = surface.CreateDialogue();
        dialogue.EditorLayout = true;
        using var panelLifetime = panel = project.Draft != null ?
            new(display.Metrics, theme, project.Language, () => Window.Presented) : null;
        if (panel != null) panel.Invoke = action =>
        {
            if (!ready) return;
            if (action == "next") Send(new SessionCommand.Advance(), userAction: false);
            if (action == "restart") Send(new SessionCommand.Start());
            if (action == "back" && rollback.Count > 0) Queue("rewind");
            if (action == "close") lifetime.Cancel();
        };
        using var menuLifetime = menu = new(display.Metrics, theme.Font, project.Language, () => Window.Presented);
        using var overlayLifetime = overlay = project.Full ? new(display.Metrics, theme.Font, project.Language, () => Window.Presented) : null;
        long generation = surface.BeginPlayback(display.Metrics, project: project.Root, dialogue: dialogue);
        var area = new PresentationArea(project.Language, size.Width, size.Height);
        long version = 0;
        WorkerSession StartWorker() => new(project,local?.PipeName) { SystemRequest = RequestAsync };
        var worker = StartWorker();
        // Module approval precedes prepare_opening and all script execution.
        if (project.Full) dialogue.FooterInvoked += index => footer = index;
        surface.Retiring += RetireWindow;
        try
        {
            Attach();
            OpenProfile();
            OpenStorage();
            if (project.Draft is { Scene: false }) theme = theme with { Animate = false };
            if (verification == "--verify-scene") preferences.Language = "en";
            area = new PresentationArea(preferences.Language ?? project.Language, size.Width, size.Height);
            worker.PlayerSpeed = preferences.TextSpeed;
            worker.Language = preferences.Language;
            if (project.HasExtensions)
            {
                // A real retained frame for permission prompts before the first
                // script or extension runs. The preview stays hidden until ready.
                await stream.ConfirmAsync(generation,1,area,_=>Task.FromResult(
                    new RuntimeSnapshot(size,StorySnapshot.Empty,SceneSnapshot.Empty)),token);
            }
            var admission=playerCatalog==null ? null : await PrepareModules(playerCatalog,workerCatalog!,token);
            if (project.HasExtensions) generation=surface.BeginPlayback(display.Metrics,project:project.Root,dialogue:dialogue);
            readyForGame=true;
            var preparing = worker.PrepareAsync(token,admission);
            if (verification == "--verify-close") ControlRoute.Close();
            await preparing;
            if (project.Draft != null)
            {
                if (project.HasExtensions)
                    await stream.ConfirmAsync(generation,++version,area,_=>Task.FromResult(worker.Display),token);
                await worker.ExecuteAsync(new SessionCommand.Start(), token);
                if (project.HasExtensions)
                {
                    generation=surface.BeginPlayback(display.Metrics,project:project.Root,dialogue:dialogue);
                    version=0;
                }
            }
            token.ThrowIfCancellationRequested();
            await stream.ConfirmAsync(generation, ++version, area, _ => Task.FromResult(worker.Display), token);
            bool newTurn = true;
            while (!token.IsCancellationRequested)
            {
                if (verification == "--verify") ControlRoute.CheckSize(Window, version, minimum);
                if (verification == "--verify-full" && version == 8) Window.Resize(minimum.Width, minimum.Height);
                UpdateBounds();
                if (newTurn)
                {
                    if (InMenu) { StopSound(); automatic = false; }
                    ReleasePreviews();
                    await PrepareSceneAsync(stream.Current!.Snapshot.Visuals, token);
                    page = null;
                    focus = InMenu ? "start" : null;
                    notice = null;
                    gameFrame = null;
                    turnStart = elapsed.Elapsed - (continueTurn ?? TimeSpan.Zero);
                    continueTurn = null;
                }
                if (project.Full && scriptError == null)
                {
                    // Decoding starts in the player after the worker confirms a
                    // turn. Bad media must leave restart/report controls usable.
                    try { SyncAudio(worker.Snapshot.Visuals); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or
                        FormatException or NotSupportedException or System.Runtime.InteropServices.COMException)
                    {
                        StopSound();
                        automatic = false;
                        scriptError = "Ошибка звуковой дорожки. " + ex.Message;
                        page = "error";
                        focus = "restart";
                    }
                }
                frameLocked = project.Draft is { Scene: false } && (worker.Status != null || worker.Snapshot.Story.Completed);
                if (project.Draft is { } draft)
                    status = draft.Scene ? "Изолированный тест сцены · " + (draft.Function ?? "сценарий") :
                        !frameLocked && worker.Snapshot.Story.Kind == "wait" ? "Ожидание события триггера." :
                        !frameLocked && worker.Snapshot.Story.Kind is "choice" or "input" ? "Выберите ветку или введите ответ, чтобы построить снимок фрейма." :
                        worker.Snapshot.Story.Completed ? "После выделенного сегмента нет текстового фрейма." :
                        "Снимок фрейма · " + worker.Status;
                RefreshFooter();
                // Playback time is monotonic across turns, the choice deadline
                // starts when this particular turn becomes interactive.
                if (!HasPage) elapsed.Start();
                pump.BeginInputScope();
                ready = true;
                UpdateTriggers();
                Paint();
                DispatchPending();
                if (newTurn && version == 1) AnnounceOutput();
                if (verification != null)
                {
                    while (automationFocus is { } pending) await pending.Task.WaitAsync(token);
                    CheckTurn(worker, version, newTurn);
                }

                // Losing the worker in an idle scene must not leave the
                // player waiting forever for input to discover the failure.
                var input = commands.Reader.ReadAsync(token).AsTask();
                if (await Task.WhenAny(input, worker.Exit) == worker.Exit)
                    throw new IOException("Lua-worker stopped while waiting for input.");
                var command = await input;
                if (command is SessionCommand.Process { Command: "restart" } && scriptError != null)
                {
                    await RestartAsync();
                    scriptError = null;
                    newTurn = true;
                    await stream.ConfirmAsync(generation, ++version, area, _ => Task.FromResult(worker.Snapshot), token);
                    continue;
                }
                if (command is SessionCommand.Process operation)
                {
                    newTurn = await StorageAsync(worker, operation.Command, token);
                    if (newTurn)
                    {
                        generation = surface.BeginPlayback(display.Metrics, project: project.Root, dialogue: dialogue);
                        await stream.ConfirmAsync(generation, ++version, area, _ => Task.FromResult(worker.Display), token);
                    }
                    continue;
                }

                newTurn = true;
                if (worker.PlayerSpeed != preferences.TextSpeed)
                {
                    worker.PlayerSpeed = preferences.TextSpeed;
                    if (command is not SessionCommand.Start) await worker.ChangeSpeedAsync(preferences.TextSpeed, token);
                }
                beforeScreen=null;
                var previous = worker.Snapshot.Story;
                if (command is SessionCommand.Start)
                {
                    if (!InMenu) await RestartAsync();
                    rollback.Clear();
                    autosave.Reset();
                }

                try
                {
                    await stream.ConfirmAsync(generation, ++version, area, async ct =>
                    {
                        await worker.ExecuteAsync(command, ct);
                        return worker.Display;
                    }, token);
                }
                catch (ScenarioFailure ex)
                {
                    // Keep the last confirmed picture behind the modal. Never
                    // resume a failed coroutine, even when the user retries.
                    StopSound();
                    automatic = false;
                    newTurn = false;
                    scriptError = ex.Message;
                    page = "error";
                    focus = "restart";
                    continue;
                }
                RememberTurn(command, previous, worker.Snapshot.Story);
                if (worker.Previous is { } before)
                    rollback.Push(beforeScreen is { } saved
                        ? before with {State=ExtensionSnapshot.Merge(before.State,ExtensionSnapshot.Read(saved))}
                        : await CapturePlayer(before,token));
                if (project.Draft != null) continue;
                if (worker.Snapshot.Story.EndAction == "exit") break;
                if (worker.Snapshot.Story.EndAction is "restart" or "menu_reset")
                {
                    await RestartAsync();
                    await stream.ConfirmAsync(generation, ++version, area, _ => Task.FromResult(worker.Display), token);
                }
                else if (project.Full && !InMenu && command is not SessionCommand.Start &&
                    autosave.Completed(!project.Game.TryGetProperty("auto_save", out var enabled) || enabled.GetBoolean(),
                        project.Game.TryGetProperty("auto_save_interval", out var interval) ? interval.GetString()! : "dialogue",
                        project.Game.TryGetProperty("auto_save_actions", out var count) ? count.GetInt32() : 10, previous.Kind))
                {
                    try { await saves.SaveAsync("auto", (await CapturePlayer(await worker.GetCheckpointAsync(token),token)) with { Rollback = [.. rollback.Snapshot()] }, token); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(ex.Message); }
                }

                async Task RestartAsync()
                {
                    // Replace the worker only after its predecessor has exited.
                    // Keep the SDL window and GPU context across a restart.
                    await worker.DisposeAsync();
                    token.ThrowIfCancellationRequested();
                    StopSound();
                    rollback.Clear();
                    autosave.Reset();
                    worker = StartWorker();
                    worker.Language = preferences.Language;
                    worker.PlayerSpeed = preferences.TextSpeed;
                    await worker.PrepareAsync(token,admission);
                    generation = surface.BeginPlayback(display.Metrics, project: project.Root, dialogue: dialogue);
                }
            }
        }
        // Declining trust or permissions closes a standalone launch normally.
        catch (OperationCanceledException) when (token.IsCancellationRequested ||
            !controlled && !readyForGame && project.HasExtensions) { }
        finally
        {
            ready = false;
            lifetime.Cancel();
            prompt?.TrySetCanceled();
            CloseConsole();
            surface.Retiring -= RetireWindow;
            if (observed != null) RetireWindow(observed);
            try { await worker.DisposeAsync(); }
            finally
            {
                try { if (gameModules!=null) await gameModules.DisposeAsync(); }
                finally { CloseProfile(); }
            }
        }
        if (failure != null) throw failure;
        long expected = verification switch { "--verify-error" or "--verify-media-close" => 3, "--verify-console" => 2, "--verify-services" => 6, "--verify-endurance" => 402, "--verify-churn" => 82, "--verify-media" => 4, "--verify-pages" => 5, "--verify-scene" => SceneTurns, "--verify-restart" => 4, "--verify" => 7, "--verify-uia" => 8, "--verify-full" => 22, "--verify-prompt-close" => 7, _ => 0 };
        if (verification != null && (!closeReceived || version != expected))
            throw new InvalidOperationException("Unexpected termination of the control route");
        Console.WriteLine($"closed {version}");
    }

    private void Paint()
    {
        if ((!ready && !Embedded) || lifetime.IsCancellationRequested || stream.Current == null) return;
        if (events.Active && (HasPage || Embedded) ||
            !events.Active && !HasPage && !Embedded && !frameLocked && !stream.Current.Snapshot.Story.Triggers.IsEmpty)
            UpdateTriggers();
        surface.Elapsed = elapsed.Elapsed;
        var scene = resources;
        if (extensionView!=null) scene=scene with { Modal=menu.BuildExtension(extensionView,theme) };
        else if (prompt != null)
            scene = scene with { Modal = menu.Build("permission", question, theme,
                document != null && menu.FocusedAction == "yes" ? "yes" : "no") };
        else if (HasPage) scene = WithPage(scene);
        var hud = stream.Current!.Snapshot.Visuals;
        if (panel == null && overlay != null && prompt == null && extensionView==null && (diagnostics || hud.FpsVisible == true || hud.InputVisible || !HasPage && notice != null))
        {
            var visit = stream.Current!.Snapshot.Visuals.Scene;
            string status = diagnostics ? $"Lidara.UI · {Window.Api}\n{visit?.File} · {visit?.Function}\n{stream.Current.Snapshot.Story.Kind}" : "";
            if (hud.FpsVisible == true) status += $"\nFPS · {fps}";
            if (hud.InputVisible) status += $"\nВвод · {lastInput}";
            var items = !HasPage && notice != null ? GamePages.Notice(notice)
                : GamePages.Diagnostics(status.Trim());
            scene = scene with { Overlay = overlay.Build("diagnostics", items, theme, modal: false) };
        }
        surface.Invalidate();
        var metrics = Window.Metrics();
        if (metrics.Width <= 0 || metrics.Height <= 0)
        {
            elapsed.Stop();
            pump.Arm(null);
            ReleaseDocument();
            surface.Resize(++resize, default, theme, scene);
            return;
        }
        if (Embedded)
            scene = scene with { Modal = scene.Modal.AddRange(console!.Build(metrics,true,Status,string.Join("\n",lines),Variables)) };
        if (panel != null && !HasPage && !Embedded)
        {
            var current = stream.Current!.Snapshot.Story;
            scene = panel.Build(scene, status, project.Draft!.Scene, current.CanAdvance && !current.WaitForKey, rollback.Count > 0, current.Completed && project.Draft.Scene);
            panel.RefreshFocus(ref scene);
            resources = scene;
        }
        if (HasPage || Embedded) elapsed.Stop();
        else elapsed.Start();
        BeforeFrame(ref pendingLoss);
        if (pendingLoss is { } loss)
        {
            pendingLoss = null;
            surface.Recover(loss, metrics, theme, scene, () => Window.ReplaceImages(resident));
        }
        else if (!surface.Resize(++resize, metrics, theme, scene) && !surface.Paint(theme, scene)) return;
        if (observed != Window)
        {
            // Only replay the last confirmed snapshot. Asking the worker to
            // advance here would execute the turn and its side effects twice.
            Attach();
            if (fullscreen) { Window.Fullscreen(true); Window.Sync(); }
            if (verification == null) ShowOutput();
            Console.WriteLine($"recovered {Window.Api}");
        }
        AfterFrame();
        // Count completed submissions only, excluding idle time spent in menus.
        if (hud.FpsVisible == true && !HasPage && !Embedded)
        {
            long now = Stopwatch.GetTimestamp();
            if (fpsStart == 0) fpsStart = now;
            frames++;
            double delta = Stopwatch.GetElapsedTime(fpsStart,now).TotalSeconds;
            if (delta >= 1) { fps = (int)Math.Round(frames/delta); frames = 0; fpsStart = now; }
        }
        else { fpsStart = 0; frames = fps = 0; }
        if (Embedded)
        {
            PublishConsole(Window,metrics);
            pump.Arm(null);
            return;
        }
        if (detached != null) RedrawConsole();
        if (HasPage && !surface.InTransition) menu.Accept(Window.Presented!, scene.Modal);
        PublishDocument();
        if (awaitTransition && !surface.InTransition && surface.CanInteract)
        {
            awaitTransition = false;
            Console.WriteLine("transition-complete");
            ControlRoute.Enter();
        }
        if (frameLocked || HasPage) { pump.Arm(null); return; }
        var story = stream.Current!.Snapshot.Story;
        // The scene clock already accounts for work since the last frame.
        // Waiting another 16.67 ms *after* Present costs a third scan at
        // 120 Hz. Align only the time left until the absolute deadline.
        var playTime = elapsed.Elapsed;
        var next = surface.Deadline;
        if (next == null && (hud.FpsVisible == true || story.HasBackgroundTasks))
        {
            long tick = playTime.Ticks * 60 / TimeSpan.TicksPerSecond + 1;
            next = TimeSpan.FromTicks((tick * TimeSpan.TicksPerSecond + 59) / 60);
        }
        double? seconds = story.ChoiceTimer?.RemainingSeconds ?? story.RemainingSeconds;
        if (!seconds.HasValue && automatic && story.CanAdvance) seconds = 3;
        TimeSpan? timeout = seconds.HasValue ? turnStart + TimeSpan.FromSeconds(Math.Min(60, seconds.Value)) - playTime : null;
        if (events.Deadline is { } deadline && (timeout == null || deadline - playTime < timeout))
            timeout = deadline - playTime;
        pump.Arm(next - playTime, timeout);
    }

    private bool Expire()
    {
        if (HasPage || project.Draft is { Scene: false }) return false;
        var story = stream.Current!.Snapshot.Story;
        double? seconds = story.ChoiceTimer?.RemainingSeconds ?? story.RemainingSeconds;
        // Tick requests are capped at one minute. Long pauses resume in
        // bounded increments without making the player wait twice.
        if ((elapsed.Elapsed - turnStart).TotalSeconds < Math.Min(60, seconds ?? 3)) return false;
        if (seconds.HasValue) Send(new SessionCommand.Tick(Math.Min(60, seconds.Value)));
        else if (automatic && story.CanAdvance) Send(new SessionCommand.Advance(), userAction: false);
        else return false;
        return true;
    }

    private void Send(SessionCommand command, bool userAction = true)
    {
        if (command is SessionCommand.Start or SessionCommand.Process)
            interrupted.Clear();
        if (events.Active && command is not SessionCommand.Trigger)
        {
            if (userAction && ButtonTrigger(command switch
            {
                SessionCommand.Advance => "next",
                SessionCommand.Choose choice => "choice:" + choice.Option,
                SessionCommand.Submit submit => submit.Cancel ? "input_cancel" : "input_submit",
                _ => null
            })) return;
            if (command is SessionCommand.Start or SessionCommand.Process) events.Reset();
        }
        ready = false;
        pump.Arm(null);
        ReleaseDocument();
        if (!commands.Writer.TryWrite(command)) throw new InvalidOperationException("Duplicate session command");
    }

    private void PageAction(string? action)
    {
        if (extensionAction!=null)
        {
            if (action!=null) extensionAction.TrySetResult(action);
            else Paint();
            return;
        }
        if (prompt != null)
        {
            if (action is not ("yes" or "no")) { Paint(); return; }
            ready = false;
            ReleaseDocument();
            var pending = prompt;
            prompt = null;
            pending.TrySetResult(action == "yes");
            return;
        }
        Navigate(action);
    }

    private void Input(WindowInput input)
    {
        if (input.Action == WindowAction.Close) { closeReceived = true; lifetime.Cancel(); return; }
        if (resumePause != null && !input.Repeat && input.Action is WindowAction.Key or WindowAction.Release)
        {
            resumePause.TrySetResult();
            return;
        }
        if (movie != null)
        {
            if (input.Action == WindowAction.Resize)
            {
                var size = Window.Metrics();
                movie.Resize((int)Math.Round(size.Width * size.DpiX), (int)Math.Round(size.Height * size.DpiY));
            }
            movie.Key(input);
            return;
        }
        if (input.Action == WindowAction.Blur)
        {
            panel?.Cancel();
            blurred = true;
            pressed = advance = false;
            pressedButton = null;
            if (Embedded) console!.Input(input,Window.Metrics(),true,null);
            if (typing && surface.Dialogue is { } currentInput) dialogue.ComposeInput(currentInput, null);
            if (typing) Window.TextInput(typing = false);
            document?.Input.Activate(false);
            dialogue.AutomationRoot?.Input.CancelPress();
            menu.AutomationRoot?.Input.CancelPress();
            RestoreAutomationFocus();
            if (events.Active) { events.Blur(); DispatchPending(); }
            return;
        }
        if (input.Action == WindowAction.Focus)
        {
            blurred = false;
            document?.Input.Activate(true);
            automationFocus?.TrySetResult();
            automationFocus = null;
        }
        if (ready && !Embedded && input.Action == WindowAction.Key && (input.ScanCode == (int)SDL_Scancode.SDL_SCANCODE_F11 ||
            input.Alt && input.Key == WindowKey.Enter))
        {
            if (!input.Repeat) ToggleScreen();
            return;
        }
        if (events.Active && ready && !Embedded && input.Action != WindowAction.KeyUp && Expire()) return;
        if (TriggerInput(input) || !Embedded && (input.MiddleButton || input.RightButton)) return;
        if (extensionView==null && prompt == null && ((consoleEnabled ?? diagnostics) || ConsoleOpen) &&
            GameConsoleShortcut.Matches(input,project.ConsoleHotkey))
        {
            if (ConsoleOpen) CloseConsole(); else OpenConsole();
            return;
        }
        if (Embedded) { ConsoleInput(input); return; }
        if (!ready || lifetime.IsCancellationRequested || !events.Active && Expire()) return;
        if (input.Action == WindowAction.Focus) { Paint(); return; }
        if (input.Repeat && !typing) return;
        // Never echo text, password characters or a clipboard payload.
        if (!typing && input.Action is WindowAction.Key or WindowAction.Press)
            lastInput = input.Action == WindowAction.Press ? "ЛКМ" : input.Key.ToString();
        if (surface.InTransition && input.Action is WindowAction.Key or WindowAction.Press or WindowAction.Release)
        {
            if (input.Action != WindowAction.Press && surface.SkipTransition()) Paint();
            return;
        }
        if (input.Action is WindowAction.Repaint or WindowAction.Resize)
        {
            if (input.Action == WindowAction.Resize && !events.Active) UpdateBounds();
            Paint();
            return;
        }
        if (!surface.CanInteract || Window.Presented is not { } shown) return;
        if (panel != null && !HasPage)
        {
            if (panel.Handle(input)) { if (ready) Paint(); return; }
            if (input.Action == WindowAction.Key && input.Key == WindowKey.Escape) { lifetime.Cancel(); return; }
            if (frameLocked) return;
        }
        var key = input.Action == WindowAction.Key ? Key(input) : null;
        bool shift = input.Shift || input.Key == WindowKey.Up;
        SessionCommand? command = null;
        if (HasPage)
        {
            if (input.Action == WindowAction.Text && menu.Edit(shown, input.Text!)) { Paint(); return; }
            if (input.Action == WindowAction.Wheel && menu.Scroll(shown, input.X, input.Y, -input.Steps))
            {
                if (page == "saves") Queue("thumbnails");
                else Paint();
                return;
            }
            var point = shown.Projection.Logical(input.X, input.Y);
            if (input.Action == WindowAction.Press) { pressedButton = menu.Frame.Hit(point.X, point.Y)?.Key; return; }
            var action = key.HasValue ? menu.Key(shown, key.Value, shift) :
                input.Action == WindowAction.Release && pressedButton != null &&
                pressedButton == menu.Frame.Hit(point.X, point.Y)?.Key ? menu.Click(shown, input.X, input.Y) : null;
            if (input.Action == WindowAction.Release) pressedButton = null;
            PageAction(action);
        }
        else if (surface.Dialogue is { } current)
        {
            if (project.Full && input.Action == WindowAction.Key && !stream.Current!.Snapshot.Story.HasTextInput())
            {
                if (input.Key == WindowKey.Escape) { OpenPage("pause", "resume"); return; }
                if (input.Key == WindowKey.PageUp && rollback.Count > 0) { Queue("rewind"); return; }
            }
            if (input.Action == WindowAction.Composition)
            {
                if (typing && dialogue.ComposeInput(current, string.IsNullOrEmpty(input.Text) ? null : input.Text))
                {
                    if (verification != null) Console.WriteLine("preedit");
                    Paint();
                }
                return;
            }
            if (input.Action == WindowAction.Text)
            {
                if (typing && dialogue.Insert(current, input.Text!)) Paint();
                return;
            }
            if (typing && document?.Input.Composing == true && input.Action == WindowAction.Key)
            {
                if (input.Key == WindowKey.Escape) { dialogue.ComposeInput(current, null); Paint(); }
                return;
            }
            if (pressed && input.Action == WindowAction.Move && typing)
            {
                var point = shown.Projection.Logical(input.X, input.Y);
                document?.Input.Drag(point.X, point.Y);
                Paint();
                return;
            }
            var canAdvance = stream.Current!.Snapshot.Story.CanAdvance;
            if (input.Action == WindowAction.Press)
            {
                pressed = dialogue.Press(current, input.X, input.Y);
                advance = !pressed && canAdvance;
                return;
            }
            if (input.Action == WindowAction.Release)
            {
                command = pressed ? dialogue.ReleaseCommand(current, input.X, input.Y) : advance ? new SessionCommand.Advance() : null;
                pressed = advance = false;
            }
            if (key.HasValue)
                command = canAdvance && key is UiKey.Enter or UiKey.Space && dialogue.Focused == 0
                    ? new SessionCommand.Advance() : dialogue.Key(current, key.Value, shift, input.Repeat, bridge);
            if (input.Action == WindowAction.Wheel && dialogue.Scroll(current, input.X, input.Y, -input.Steps)) Paint();
        }
        if (footer != null) { HandleFooter(); if (ready) Paint(); return; }
        if (command != null) Send(command);
        else if (key.HasValue || input.Action == WindowAction.Release) Paint();
    }
}

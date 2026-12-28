// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;

namespace KNE;

// No session, project log or persistent writes until the selector rechecks
// the project and transfers the verified surface to the one game owner.
internal sealed class LidaraSurface(PlayerLaunch launch, PlayerApi api, bool automatic) : IPlayerSurfaceProbe
{
    private LidaraHost? candidate;

    public async ValueTask<PlayerApi> PrepareAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            // Only isolated CPU work may overlap device creation. No real
            // project or graphics object crosses the SDL owner thread.
            var warm = DialogueStartup.Begin();
            try
            {
                candidate = new(launch, api, automatic);
                candidate.Prepare(token);
            }
            finally { await warm; }
            token.ThrowIfCancellationRequested();
            return api;
        }
        catch (Exception ex) when (ex is OutputUnavailable or SdlFailure or OutputFault)
        {
            EngineDiagnostics.Trace("Lidara.UI", $"prepare={api} failed={ex.GetType().Name} {ex.Message}");
            throw new SurfaceUnavailableException(ex.Message);
        }
    }

    public ValueTask<IPlayerHost> CommitAsync(PlayerLaunch current, ReviewedGame admission, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (current != launch || candidate == null || admission.Version is not ("A-min" or "A-full" or "A-restart" or "E-v2"))
            throw new InvalidOperationException("Unexpected Lidara.UI project");
        var owner = candidate;
        owner.Commit(admission);
        candidate = null;
        return ValueTask.FromResult<IPlayerHost>(owner);
    }

    public async ValueTask DisposeAsync()
    {
        if (candidate != null) await candidate.CloseAsync();
    }
}

internal sealed partial class LidaraHost : IPlayerHost
{
    private readonly SceneDisplay display = new();
    private readonly SceneSession stream = new();
    private readonly SurfaceHost surface;
    private readonly PlayerLaunch launch;
    private SceneTheme theme;
    private readonly string language;
    private readonly CancellationTokenSource lifetime = new();
    private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private readonly Stopwatch playback = new();
    private ReviewedGame admission = null!;
    private PlayerSessions sessions = null!;
    private GameSessionOwner? owner;
    private IRuntimeSession? runtime;
    private WindowPump? pump;
    private SceneWindow? observed;
    internal SceneWindow Window => (SceneWindow)surface.Active!;
    private LidaraDialogue dialogue = null!;
    private LidaraPage menu = null!;
    private RuntimeStartupLog? log;
    private Task pending = Task.CompletedTask;
    private bool closing, visible, busy;
    private Exception? failure;

    internal LidaraHost(PlayerLaunch launch, PlayerApi api, bool automatic)
    {
        this.launch = launch;
        var project = launch.Project;
        language = ProjectTranslations.OriginalLanguage(project);
        layouts = ScreenLayouts.CreateDefaults(project.Engine.Theme);
        theme = new(Font: project.Engine.Theme.FontFamily);
        var size = project.Engine.Window;
        var bounds = launch.WorkArea == null ? System.Windows.SystemParameters.WorkArea : System.Windows.Rect.Parse(launch.WorkArea);
        var area = new DisplayArea(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        var mode = api switch
        {
            PlayerApi.Vulkan when automatic => OutputMode.Auto,
            PlayerApi.Vulkan => OutputMode.Vulkan,
            PlayerApi.OpenGL => OutputMode.OpenGL,
            _ => throw new ArgumentOutOfRangeException(nameof(api))
        };
        surface = new(stream, mode, (backend, ct) =>
            display.Open(backend, project.Title, size.Width, size.Height, ct, previewImages, hidden: true, area: area));
    }

    internal void Prepare(CancellationToken token)
    {
        // The outer selector owns startup fallback. Only a later device
        // loss can spend the surface's independent recovery budget.
        surface.Open([], singleAttempt: true);
        token.ThrowIfCancellationRequested();
        Trace("surface-opened");
        Observe();
        dialogue = surface.CreateDialogue();
        menu = new(display.Metrics, theme.Font, language, () => Window.Presented);
        Trace("verified");
    }

    internal void Commit(ReviewedGame game)
    {
        if (closing) throw new OperationCanceledException();
        admission = game;
        rollback = new(launch.Project.Engine.Game.RollbackDepth);
        if (Full) dialogue.FooterInvoked += index => footer = index;
        InitializeServices();
        sessions = PlayerComposition.CreateSessions();
    }

    private void Observe()
    {
        if (observed == Window) return;
        pump?.Dispose();
        DetachAutomation();
        CancelPointer();
        typing = false;
        if (observed != null && preferences.Fullscreen == true) Window.Fullscreen(true);
        observed = Window;
        pump = new WindowPump(Window, Input, Fail, new System.Windows.Threading.DispatcherSynchronizationContext(
            System.Windows.Threading.Dispatcher.CurrentDispatcher, System.Windows.Threading.DispatcherPriority.Background));
        if (visible) Window.Show();
    }

    private void Trace(string stage) => EngineDiagnostics.Trace("Lidara.UI",
        $"api={surface.Active?.Api} stage={stage} ms={clock.ElapsedMilliseconds}");

    public Task WhenReleased => released.Task;

    public Task ShowAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        pending = ShowCoreAsync(token);
        return pending;
    }

    private async Task ShowCoreAsync(CancellationToken token)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        log = RuntimeStartupLog.Start(launch.Project, StandalonePlayer.RuntimeManifest, false);
        try
        {
            var preparation = PrepareWorkerAsync(true, stop.Token);
            // Match the WPF opening policy without placing an empty window
            // on screen or publishing readiness before the menu accepts input.
            try
            {
                var timeout = Task.Delay(TimeSpan.FromSeconds(2), stop.Token);
                // Use the IPC wait for the first layout and GPU submission.
                // The verified window stays hidden, without input or UIA.
                // Rebuild only if the loading page actually replaced it.
                await PublishMenuAsync(stop.Token);
                Trace("hidden-menu");
                await Task.WhenAny(preparation, timeout);
                stop.Token.ThrowIfCancellationRequested();
                if (!preparation.IsCompleted)
                {
                    await PublishMenuAsync(stop.Token, splash: true);
                    visible = true;
                    Window.Show();
                    Paint(force: true);
                    Trace("loading");
                }
            }
            catch
            {
                stop.Cancel();
                try { await preparation; } catch (OperationCanceledException) { }
                throw;
            }
            await preparation;
            if (visible) await PublishMenuAsync(stop.Token);
            else Trace("menu");
            stop.Token.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException) when (closing) { return; }
        if (!visible) Window.Show();
        visible = true;
        Trace("shown");
        Paint(force: true);
        Trace("ready");
        log?.RecordUsedStack($"SDL / Lidara.UI / {Window.Api}", false, false,
            (owner?.Session as ProcessGameSession)?.WorkerWorkingSet);
        log?.Finish("Готово");
    }

    private async Task PrepareWorkerAsync(bool first, CancellationToken token)
    {
        var project = launch.Project;
        if (admission.Version==GameExtensionProfile.Version)
            screens=await GameScreenSession.StartAsync(project,token);
        owner = sessions.Create(new(project, line => System.Diagnostics.Trace.WriteLine(line),
            SystemHost: Full ? SystemRequest : null, DialogueSpeed: Full ? preferences.TextSpeed : null,
            Language: language, Log: first ? log : null, PluginsEnabled: screens!=null), token);
        await owner.RunAsync(async ct =>
        {
            var opening = (ISessionOpening)owner.Session;
            ProjectOpening inspection;
            using (first ? log?.Stage("Запуск Lua-worker и чтение точек входа") : null)
                inspection = await opening.InspectOpeningAsync(ct);
            if (inspection.UsesFiles) throw new PlayerShellException("Проект запрашивает доступ к файлам.");
            if (first && launch.CountSystemLaunch)
                using (log?.Stage("Регистрация запуска проекта"))
                    await Task.Run(() => services.RecordLaunch(), ct);
            using (first ? log?.Stage("Инициализация Lua и подготовка сценариев") : null)
                await opening.PrepareOpeningAsync(ct);
        }, token);
        runtime = owner.Session.AsRuntimeSession();
        Trace("prepared");
    }

    private void Fail(Exception error)
    {
        if (closing) return;
        failure = error;
        Trace("failed/" + error.GetType().Name + " " + error.Message);
        _ = CloseAsync();
    }

    public Task CloseAsync()
    {
        if (!closing)
        {
            closing = true;
            lifetime.Cancel();
            prompt?.TrySetCanceled();
            CancelPointer();
            DetachAutomation();
            pump?.Dispose();
            surface.RequestClose();
            _ = ReleaseAsync();
        }
        return released.Task;
    }

    private async Task ReleaseAsync()
    {
        try
        {
            // Let the pending turn leave the transport before closing its
            // scope. A late reply cannot reach a disposed window.
            try { await pending; }
            catch (Exception) when (lifetime.IsCancellationRequested) { /* ShowAsync reports its own failure. */ }
            try
            {
                try { await StopScreensAsync(); }
                finally { if (sessions != null) await sessions.DisposeAsync(); }
            }
            finally
            {
                previews.Dispose();
                StopAudio();
                menu?.Dispose();
                dialogue?.Dispose();
                try { surface.Dispose(); }
                finally { display.Dispose(); lifetime.Dispose(); }
            }
            if (failure != null) released.TrySetException(failure);
            else released.TrySetResult();
        }
        catch (Exception ex) { released.TrySetException(ex); }
    }

    private bool clearRequested, reloadRequested;
    // The startup hook exercises the scheduler without modifying a single
    // byte of the approved fixture. Normal launches use project settings.
    private int Rate => AppContext.GetData("KNE.ProbeRate") is int probe and (30 or 60 or 144)
        ? probe : launch.Project.Engine.Performance.Graphics.MaxFps switch { 0 => 1000, var fps => fps };

    public void ReloadPerformanceSettings()
    {
        if (closing) return;
        reloadRequested = true;
        ApplyEditorChanges();
    }

    public void ClearResourceCache()
    {
        if (closing) return;
        clearRequested = true;
        ApplyEditorChanges();
    }

    private void ApplyEditorChanges()
    {
        // Do not publish a half-committed turn. The same host receives
        // notifications before the menu and while workers change ownership.
        if (closing || busy || (!reloadRequested && !clearRequested)) return;
        try
        {
            if (reloadRequested)
            {
                reloadRequested = false;
                try
                {
                    var current = launch.Project.Engine.Performance;
                    var saved = PerformanceSettingsStore.LoadProject(launch.Project.Path);
                    current.Graphics.MaxFps = saved.Graphics.MaxFps;
                    current.AudioBuffer = saved.AudioBuffer;
                    current.AudioBackend = saved.AudioBackend;
                    surface.SetFrameRate(Rate);
                    Trace($"performance fps={current.Graphics.MaxFps} audio={current.AudioBuffer}");
                }
                catch (Exception ex) when (ex is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
                {
                    Trace("performance-rejected " + ex.Message);
                }
            }
            if (clearRequested)
            {
                clearRequested = false;
                display.ClearTextCache();
                if (page == "saves") LoadVisiblePreviews();
                Trace("clear-cache");
            }
            Paint(force: true, metrics: true);
        }
        catch (Exception error) { Fail(error); }
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_HOST
using System.Collections.Immutable;
using System.Diagnostics;
using System.IO;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;
using SkiaSharp;

namespace KNE;

// One display per editor composition. Sharing fonts does not share the
// sessions, native surfaces, input trees or currently bound GL contexts.
internal sealed class PreviewDisplays(Func<SceneDisplay>? create = null)
{
    private SceneDisplay? display;
    internal int Count { get; private set; }

    internal SceneDisplay Acquire()
    {
        display ??= create?.Invoke() ?? new();
        Count++;
        return display;
    }

    internal void Release()
    {
        if (--Count != 0) return;
        var last = display;
        display = null;
        last!.Dispose();
    }
}

internal sealed class LidaraPreviewReceiver : IPreviewReceiver
{
    private readonly PreviewDisplays displays;
    private readonly SceneDisplay display;
    private readonly SceneSession stream = new();
    private readonly SurfaceHost surface;
    private readonly ProjectInfo project;
    private readonly string language;
    private readonly Stopwatch clock = new();
    private readonly SceneTheme theme;
    private readonly LidaraDialogue dialogue;
    private WindowPump? pump;
    private SceneWindow? observed;
    private PreviewFrame? current;
    private long generation, version, resize;
    private bool closed, finished, typing, pressed, advance;
    private SceneResources resources;
    private SceneImage[] images = [];
    private (string? Background, string? Character) bound;
    private bool upload;
    internal PreviewPanel? Panel { get; }
    private OutputFault? loss;
    private GameScreenSession? screens;
    private LidaraPage? modal;
    private readonly CancellationTokenSource lifetime = new();
    private Task inputAction = Task.CompletedTask;
    private Task retiring = Task.CompletedTask;
    private string? modalPress;
    private (long Presentation, string Screen)? shown;
    internal bool HasModal => screens?.View != null;
    internal LidaraPage? Modal => modal;

    internal SceneWindow Window => (SceneWindow)surface.Active!;
    internal PresentedState? State => stream.Current;
    internal LidaraDialogue Dialogue => dialogue;
    internal Action<SessionCommand>? Command { get; set; }
    internal Action? CloseRequested { get; set; }
    internal Action<Exception>? Failed { get; set; }
    internal Action<SceneWindow>? WindowChanged { get; set; }
    internal Func<bool>? Busy { get; set; }

    internal LidaraPreviewReceiver(PreviewDisplays displays, ProjectInfo project, OutputMode mode, string title,
        DisplayArea? workArea = null)
    {
        this.project = project;
        this.displays = displays;
        language = ProjectTranslations.OriginalLanguage(project);
        var style = project.Engine.Theme;
        var panel = style.Dialogue;
        theme = new(style.CharacterWidth, panel.Height, panel.Margin, panel.Padding, panel.FontSize, style.FontFamily,
            SceneBuilder.Color(panel.BackgroundColor), SceneBuilder.Color(panel.BorderColor),
            SceneBuilder.Color(panel.SpeakerColor), SceneBuilder.Color(panel.TextColor))
        {
            Button = SceneBuilder.Color(style.ButtonColor),
            BackgroundImage = style.BackgroundImage, BackgroundColor = style.BackgroundColor,
            Backdrop = style.Pattern && Enum.TryParse<PatternKind>(style.PatternStyle, true, out var kind)
                ? new(kind, SceneBuilder.Color(style.PatternColor), style.WaveAmplitude, style.AnimationSpeed) : null
        };
        resources = SceneResources.Empty with { Project = project.Path };
        display = displays.Acquire();
        var size = project.Engine.Window;
        int height = size.Height + (workArea == null ? 0 : (int)Math.Round(size.Width * PreviewPanel.Height / 1280d));
        surface = new(stream, mode, (api, token) =>
            display.Open(api, title, size.Width, height, token, images, hidden: true, area: workArea));
        try
        {
            surface.Open([]);
            dialogue = surface.CreateDialogue();
            if (workArea != null) Panel = new(display.Metrics, theme, language, () => Window.Presented);
            BeginPlayback();
            Observe();
        }
        catch
        {
            try { pump?.Dispose(); Panel?.Dispose(); dialogue?.Dispose(); surface.Dispose(); }
            finally { displays.Release(); }
            throw;
        }
    }

    private void BeginPlayback()
    {
        generation = surface.BeginPlayback(display.Metrics, project: project.Path, dialogue: dialogue);
        version = 0;
        clock.Reset();
    }

    private void Observe()
    {
        if (observed == Window) return;
        CancelPointer();
        pump?.Dispose();
        observed = Window;
        if (Panel != null)
        {
            // The initial fit may be smaller than the normal editor minimum
            // on a small work area. Never enlarge it on first reveal.
            var view = Window.Metrics();
            Window.MinimumSize((int)Math.Round(Math.Min(640, view.Width) * view.DpiX),
                (int)Math.Round(Math.Min(480, view.Height) * view.DpiY));
        }
        typing = false;
        pump = new(Window, Input, error => Failed?.Invoke(error), new System.Windows.Threading.DispatcherSynchronizationContext(
            System.Windows.Threading.Dispatcher.CurrentDispatcher, System.Windows.Threading.DispatcherPriority.Background));
        WindowChanged?.Invoke(Window);
    }

    public async Task PrepareAsync(PreviewFrame frame, CancellationToken token)
    {
        ObjectDisposedException.ThrowIf(closed, this);
        token.ThrowIfCancellationRequested();
        var snapshot = frame.Snapshot;
        var scene = snapshot.Visuals;
        if (scene.OverlayScreen != null || snapshot.PluginScreens.Length > 1 || !scene.Shaders.IsEmpty)
            throw new NotSupportedException("Unsupported preview screen or shader");
        // A timer update republishes the same screen ID. Once dismissed,
        // reopen it only for a new presentation or a fresh worker.
        if (snapshot.PluginScreens is [var screen] && shown != (snapshot.Story.PresentationId, screen))
        {
            await retiring;
            screens ??= await GameScreenSession.StartAsync(project, token);
            modal ??= new(display.Metrics, theme.Font, language, () => Window.Presented);
            await screens.ShowAsync(screen, token);
            resources = resources with { Screens = screens.Screens };
            shown = (snapshot.Story.PresentationId, screen);
        }
        var paths = (scene.Background, scene.Character);
        if (paths != bound || resources.Revision == 0 && theme.BackgroundImage != null)
        {
            // Keep at most the visible image set. Decode off the dispatcher,
            // then install a complete revision on the video thread.
            long revision = resources.Revision + 1;
            var loaded = await Task.Run(() => Decode([theme.BackgroundImage, scene.Background, scene.Character],
                revision, token), token);
            token.ThrowIfCancellationRequested();
            images = loaded;
            resources = resources with
            {
                Revision = revision,
                Images = loaded.ToImmutableDictionary(i => i.Key.Id, i => new Texture(i.Key.Id, i.Width, i.Height))
            };
            bound = paths;
            upload = true;
        }

        var area = new PresentationArea(language, snapshot.Window.Width, snapshot.Window.Height);
        if (await stream.ConfirmAsync(generation, ++version, area, _ => Task.FromResult(snapshot), token) == null)
            throw new OperationCanceledException(token);
    }

    internal void SetStatus(string status, bool scene, bool next, bool back, bool end, bool error = false) =>
        resources = Panel!.Build(resources, status, scene, next, back, end, error);

    internal void ReportLoss(SceneWindow sender, OutputFault fault)
    {
        if (closed || sender != surface.Active || loss?.Loss == OutputLoss.Device) return;
        loss = fault;
        Paint(true);
    }

    private SceneImage[] Decode(string?[] paths, long revision, CancellationToken token)
    {
        List<SceneImage> result = [];
        foreach (var value in paths.OfType<string>().Distinct(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            string key = value.Replace('\\', '/');
            if (key.StartsWith("$PROJECT/", StringComparison.Ordinal)) key = key[9..];
            string relative = Path.IsPathFullyQualified(key) ? Path.GetRelativePath(project.Path, key) : key;
            var file = ResourcePaths.Resolve(project.Path, relative);
            using var codec = SKCodec.Create(file) ?? throw new InvalidDataException(relative);
            var info = codec.Info;
            using var bitmap = SKBitmap.Decode(codec, new SKImageInfo(info.Width, info.Height,
                SKColorType.Rgba8888, SKAlphaType.Premul)) ?? throw new InvalidDataException(relative);
            result.Add(new(new(key, revision, project.Path), info.Width, info.Height, bitmap.Bytes));
        }
        return [.. result];
    }

    public void Present(PreviewFrame frame)
    {
        if (current?.Snapshot.Story.PresentationId != frame.Snapshot.Story.PresentationId ||
            current?.Snapshot.Story.Kind != frame.Snapshot.Story.Kind)
        {
            CancelPointer();
            pump!.BeginInputScope();
        }
        current = frame;
        finished = false;
        if (HasModal) clock.Stop();
        else if (frame.Animate) clock.Start();
        Paint(true);
    }

    private void Paint(bool force = false)
    {
        if (current == null || closed) return;
        var view = Window.Metrics();
        var style = theme with { Animate = current.Animate && project.Engine.Theme.AnimationEnabled };
        surface.Elapsed = clock.Elapsed;
        if (view.Width <= 0 || view.Height <= 0)
        {
            CancelPointer();
            surface.Resize(++resize, default, style, resources);
            pump!.Arm(null);
            return;
        }

        var output = HasModal ? resources with { Modal = modal!.BuildExtension(screens!.View!, style) } : resources;
        if (upload && loss == null)
        {
            try { Window.ReplaceImages(images); }
            catch (OutputFault error)
            {
                loss = error;
            }
        }
        if (loss is { } fault)
        {
            loss = null;
            CancelPointer();
            surface.Recover(fault, view, style, output, upload ? () => Window.ReplaceImages(images) : null);
            pump!.BeginInputScope();
        }
        else
        {
            if (force) surface.Invalidate();
            if (!surface.Resize(++resize, view, style, output)) surface.Paint(style, output);
        }
        upload = false;
        Observe();
        if (HasModal) modal!.Accept(Window.Presented!, output.Modal);
        bool text = HasModal || !finished && current.AllowChoices && stream.Current!.ShowInput;
        if (typing != text) Window.TextInput(typing = text);
        pump!.Arm(!HasModal && current.Animate && !finished ? surface.Deadline - clock.Elapsed : null);
    }

    private void CancelPointer()
    {
        pressed = advance = false;
        modalPress = null;
        Panel?.Cancel();
        dialogue.AutomationRoot?.Input.CancelPress();
    }

    private async Task HandleModalAsync(WindowInput input)
    {
        if (Window.Presented is not { } frame || modal == null || screens == null) return;
        try
        {
            string? action = null;
            if (input.Action is WindowAction.Press or WindowAction.Release)
            {
                var point = frame.Projection.Logical(input.X, input.Y);
                var hit = modal.Frame.Hit(point.X, point.Y)?.Key;
                if (input.Action == WindowAction.Press) { modalPress = hit; return; }
                if (hit != null && modalPress == hit) action = modal.Click(frame, input.X, input.Y);
                modalPress = null;
            }
            else if (input.Action == WindowAction.Key && WindowPump.ExtensionKey(input.Key) is { } key)
                action = modal.Key(frame, key, input.Shift || input.Key == WindowKey.Up, input.Repeat);
            else if (input.Action == WindowAction.Text) modal.Edit(frame, input.Text!);
            else if (input.Action == WindowAction.Wheel) modal.Scroll(frame, input.X, input.Y, -input.Steps);
            else return;
            if (action == "back")
            {
                screens.Close(modal);
                CancelPointer();
                pump!.BeginInputScope();
                if (current?.Animate == true) clock.Start();
            }
            else if (action != null) await screens.InvokeAsync(action, lifetime.Token);
            if (!closed) Paint(true);
        }
        catch (OperationCanceledException) when (closed) { }
        catch (Exception error) { if (!closed) Failed?.Invoke(error); }
    }

    internal void Input(WindowInput input)
    {
        if (closed || observed != surface.Active) return;
        switch (input.Action)
        {
            case WindowAction.Close:
                CloseRequested?.Invoke();
                return;
            case WindowAction.Blur:
                CancelPointer();
                return;
            case WindowAction.Resize:
                CancelPointer();
                Paint(true);
                return;
            case WindowAction.Repaint:
                Paint(true);
                return;
        }
        if (Busy?.Invoke() == true || !surface.CanInteract) return;
        if (HasModal)
        {
            if (inputAction.IsCompleted) inputAction = HandleModalAsync(input);
            return;
        }
        if (Panel?.Handle(input) == true)
        {
            // Rebuilding the modal between press and release cancels its capture.
            if (input.Action == WindowAction.Key && Panel.RefreshFocus(ref resources)) Paint(true);
            return;
        }
        if (finished || current?.AllowChoices != true || surface.Dialogue is not { } lease) return;
        var story = current.Snapshot.Story;
        SessionCommand? command = null;
        long before = dialogue.LocalRevision;
        switch (input.Action)
        {
            case WindowAction.Text:
                dialogue.Insert(lease, input.Text!);
                break;
            case WindowAction.Move:
                if (story.Kind == "choice") dialogue.Hover(lease, input.X, input.Y);
                else dialogue.HoverInline(lease, surface.TargetAt(input.X, input.Y), input.X, input.Y);
                break;
            case WindowAction.Wheel:
                dialogue.Scroll(lease, input.X, input.Y, -input.Steps);
                break;
            case WindowAction.Press:
                pressed = dialogue.Press(lease, input.X, input.Y);
                advance = !pressed && story.CanAdvance && !story.WaitForKey;
                break;
            case WindowAction.Release:
                if (pressed) command = dialogue.ReleaseCommand(lease, input.X, input.Y);
                else if (advance && story.CanAdvance) command = new SessionCommand.Advance();
                pressed = advance = false;
                break;
            case WindowAction.Key when !input.Repeat:
                if (story.CanAdvance && (story.WaitForKey || input.Key == WindowKey.Space))
                    command = new SessionCommand.Advance();
                else if (WindowPump.Key(input.Key) is { } key)
                    command = dialogue.Key(lease, key, input.Shift || input.Key == WindowKey.Up);
                break;
        }
        if (command != null) Command?.Invoke(command);
        else if (dialogue.LocalRevision != before) Paint();
    }

    public void Complete()
    {
        if (HasModal) screens!.Close(modal!);
        finished = true;
        clock.Stop();
        CancelPointer();
        pump!.Arm(null);
        if (typing) Window.TextInput(typing = false);
        if (Panel != null) Paint(true);
    }

    public void Reset()
    {
        current = null;
        Complete();
        shown = null;
        if (screens != null)
        {
            retiring = screens.DisposeAsync().AsTask();
            screens = null;
            resources = resources with { Screens = SceneResources.Empty.Screens };
        }
        BeginPlayback();
    }

    public async ValueTask DisposeAsync()
    {
        if (closed) return;
        closed = true;
        pump?.Dispose();
        current = null;
        images = [];
        try
        {
            lifetime.Cancel();
            await inputAction;
            if (screens != null)
            {
                screens.Close(modal!);
                await screens.DisposeAsync();
            }
            await retiring;
        }
        finally
        {
            lifetime.Dispose();
            try { modal?.Dispose(); Panel?.Dispose(); dialogue.Dispose(); }
            finally
            {
                try { surface.Dispose(); }
                finally { displays.Release(); }
            }
        }
    }
}
#endif

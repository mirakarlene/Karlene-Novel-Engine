// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using KNE.Graphics.Abstractions;
using KNE.Graphics.Sdl;

namespace KNE.Player.Native;

// Hidden-window routes only. Use the same input pump, GPU output and
// active worker as the interactive host, with an isolated storage location.
internal sealed partial class GameHost
{
    private TaskCompletionSource? automationFocus;
    private bool awaitTransition;

    // A hidden HWND cannot reclaim the foreground on its own. Exercise
    // deactivation through SDL and wait for the real focus handler before
    // publishing the next step to the external UI Automation client.
    private void RestoreAutomationFocus()
    {
        if (verification != "--verify-uia" || automationFocus != null) return;
        automationFocus = new(TaskCreationOptions.RunContinuationsAsynchronously);
        ControlRoute.RestoreFocus();
    }

    private int consoleStops;
    private async Task PauseThenStart()
    {
        try
        {
            await localDebug!.SendAsync("pause");
            // Wait for input through the ordinary SDL loop after the resize.
            await Task.Delay(100,lifetime.Token);
            ControlRoute.Enter();
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception ex) { failure = ex; lifetime.Cancel(); }
    }

    private void VerifyConsoleSize()
    {
        var frame = console!.Root.LastPresented!.Value;
        foreach (var node in frame.Nodes.Where(n => n.Key is "close" or "stop" or "command" or "vars" or "log"))
            if (node.Visible.Width < node.Local.Width - 1 || node.Visible.Height < node.Local.Height - 1)
                throw new InvalidDataException("Clipped console " + node.Key);
        var area = (detached ?? Window).Metrics();
        Console.WriteLine($"console-size {area.Width} {area.Height}");
    }

    private const int SceneTurns = 41;

    // Compiled away outside the acceptance player. Stamp the actual SDL
    // input request, including the trip through the worker and the upload.
    partial void BeforeChurnInput(long version);

    private void CheckTurn(WorkerSession worker, long version, bool newTurn)
    {
        if (verification == "--verify-console")
        {
            if (version == 1)
            {
                Input(new(WindowAction.Key) { ScanCode = (int)SDL.SDL_Scancode.SDL_SCANCODE_F3 });
                if (terminal != null) return;
                if (console?.Editing != true || localDebug?.Connected != true) throw new InvalidDataException("Console disabled");
                VerifyConsoleSize();
                if (detached != null) detached.Resize(Projection.Physical(460,detached.View.DpiX), Projection.Physical(240,detached.View.DpiY));
                else
                {
                    if (console.Height != 260) throw new InvalidDataException("Initial height");
                    var v = Window.Metrics();
                    void Drag(WindowAction action, int y) => ConsoleInput(new(action,Y:(y+v.Top)*v.DpiY));
                    Drag(WindowAction.Press,257);
                    Drag(WindowAction.Move,297);
                    Drag(WindowAction.Release,297);
                    if (console.Height != 300) throw new InvalidDataException("Console resize");
                    Window.Resize(minimum.Width, minimum.Height);
                }
                RedrawConsole();
                VerifyConsoleSize();
                ConsoleInput(new(WindowAction.Text, Text:"state.test = 1"));
                ConsoleInput(new(WindowAction.Key,WindowKey.Enter));
                if (!lines.Last().StartsWith("Неизвестная")) throw new InvalidDataException("Lua command accepted");
                ConsoleInput(new(WindowAction.Text, Text:"vars"));
                ConsoleInput(new(WindowAction.Key,WindowKey.Enter));
                if (!lines.Last().Contains('{')) throw new InvalidDataException("Variables");
                ConsoleInput(new(WindowAction.Key,WindowKey.Escape));
                if (ConsoleOpen) throw new InvalidDataException("Console close");
                _ = PauseThenStart();
            }
            else if (version == 2 && consoleStops == 2 && ConsoleOpen)
            {
                CloseConsole();
                ControlRoute.Close();
            }
            else throw new InvalidDataException($"Console {version} {consoleStops} {scriptError}");
        }
        else if (verification == "--verify-services")
        {
            if (page == "error") throw new InvalidDataException(scriptError);
            switch (version)
            {
                case 1 when InMenu:
                case 2 when questions == 1 && saves.Exists("manual") && persistent.Contains("test") &&
                    worker.Snapshot.Visuals is { Watermark.Opacity: .75, FpsVisible: true, InputVisible: true, GlobalTimer.Visible: true, Fonts.Count: 1 }:
                    ControlRoute.Enter();
                    break;
                case 3 when saves.Exists("auto"):
                    Send(new SessionCommand.Process("continue"));
                    break;
                case 4 when worker.Snapshot.Story.Text == "Two":
                    selected = "manual";
                    Send(new SessionCommand.Process("load_slot"));
                    break;
                case 5 when InlineText.Parse(worker.Snapshot.Story.Text).Text == "One":
                    ControlRoute.Enter();
                    break;
                case 6 when questions == 2 && File.ReadAllText(Path.Combine(profile, "data", "nested", "text.txt")) == "ab":
                    using (var picture = SkiaSharp.SKBitmap.Decode(Path.Combine(profile,"data","test.png")))
                    {
                        if (picture == null || picture.Width != Window.Presented!.Width || picture.Height != Window.Presented.Height ||
                            picture.GetPixel(10,10) == picture.GetPixel(picture.Width/2,picture.Height-80))
                            throw new InvalidDataException("Пустой снимок.");
                    }
                    Console.WriteLine("services named auto replay");
                    ControlRoute.Close();
                    break;
                default: throw new InvalidDataException($"Services {version} {notice} {worker.Snapshot.Story.Text}");
            }
        }
        else if (verification is "--verify-churn" or "--verify-endurance")
        {
            if ((version == 1 || version == (verification == "--verify-churn" ? 82 : 402)) && InMenu)
            {
                BeforeChurnInput(version);
                if (version == 1) ControlRoute.Enter();
                else ControlRoute.Close();
                return;
            }
            int index = (int)(version - 2) % 20;
            if (worker.Snapshot.Visuals.Background != $"game/change{index}.png" ||
                !resources.Images.ContainsKey($"game/change{index}.png") || images.Count > 3)
                throw new InvalidDataException("Состав текстур на шаге " + version);
            if (index == 19)
            {
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                Console.WriteLine($"churn {version} images={images.Count} bytes={images.Values.Sum(i => i.Rgba.LongLength)} private={process.PrivateMemorySize64} handles={process.HandleCount}");
            }
            BeforeChurnInput(version);
            ControlRoute.Enter();
        }
        else if (verification == "--verify-error")
        {
            if (version == 1) ControlRoute.Enter();
            else if (page == "error" && menu.FocusedAction == "restart")
            {
                Navigate("report");
                if (!Directory.EnumerateFiles(profile,"error-*.md").Any(f => File.ReadAllText(f).Contains(scriptError!)))
                    throw new InvalidDataException("Нет отчёта.");
                Console.WriteLine("scenario-error");
                ControlRoute.Enter();
            }
            else if (version == 3 && InMenu) ControlRoute.Close();
            else throw new InvalidDataException("Нет экрана ошибки.");
        }
        else if (verification == "--verify-pages")
        {
            if (page == "saves" && slots.Length != 0 && !slots.Any(s => s.Thumbnail != null))
                throw new InvalidDataException("Нет миниатюры сохранения.");
            CheckPages(version);
        }
        else if (newTurn && verification != null)
        {
            if (verification == "--verify-scene" && version % 4 == 0)
            {
                if (!surface.InTransition) throw new InvalidDataException("Missing transition");
                if (version != 4)
                {
                    // After exercising skip, let the actual SDL animation
                    // timer render all nine remaining visits to completion.
                    awaitTransition = true;
                    return;
                }
                Console.WriteLine("transition-skip");
                surface.SkipTransition();
                Paint();
            }
            if (worker.Snapshot.Story.Input != null && document?.Input.Caret == null)
                throw new InvalidDataException($"Missing IME caret v{version}, blurred={blurred}, ready={ready}, typing={typing}, editing={dialogue.Editing}, focus={dialogue.Focused}, document={document != null}, live={surface.CanInteract}, page={page}, input={stream.Current!.Snapshot.Story.Kind}");
            if (Window.Presented == null || (InMenu ? menu.FocusedAction != "start" : surface.Dialogue == null))
                throw new InvalidOperationException("The frame is not interactive");
            if (verification == "--verify-disconnect") worker.CompleteRequests();
            else if (verification == "--verify-uia")
            {
                Console.WriteLine($"uia {version} {hwnd}");
                if (version is 2 or 6 or 7) ControlRoute.Enter();
                if (version == 4) ControlRoute.LoseFocus();
                if (version == 8) ControlRoute.Close();
            }
            else if (verification is "--verify-media" or "--verify-media-close")
            {
                if (version == 1 && InMenu || version == 2 && channels.Count == 2 ||
                    version == 3 && channels.Count == 0 && worker.Snapshot.Story.Text == "После видео")
                    ControlRoute.Enter();
                else if (version == 4 && InMenu) ControlRoute.Close();
                else throw new InvalidDataException("Media step " + version);
            }
            else if (verification == "--verify-scene")
            {
                switch ((version - 1) % 4 + 1)
                {
                    case 1 when InMenu && version == SceneTurns && images.Count is >= 1 and <= 3 && saves.Exists("auto"):
                        ControlRoute.Close(); break;
                    case 1 when InMenu && version < SceneTurns:
                    case 2 when images.Count >= 2 && worker.Snapshot.Visuals.Character != null:
                    case 3 when Window.Presented.Plan.Kernels.Count == 1 && diagnostics &&
                        worker.Snapshot.Story.Text == "Инверсия" && stream.Current!.Snapshot.Story.Text == "Inversion":
                    case 4 when worker.Snapshot.Story.Text == "После перехода":
                        ControlRoute.Enter(); break;
                    default: throw new InvalidDataException("Unexpected scene at " + version);
                }
            }
            else if (verification == "--verify-restart")
            {
                if (version == 4 && InMenu) ControlRoute.Close();
                else if (version == 1 && InMenu || version == 2 && worker.Snapshot.Story.Text == "first|second") ControlRoute.Enter();
                else throw new InvalidDataException("Unexpected restart route");
            }
            else if (project.Full) ControlRoute.Full(version, worker.Snapshot, questions, reads, profile);
            else ControlRoute.Next(version, worker.Snapshot);
        }
    }

    private int pageStep;
    private void CheckPages(long version)
    {
        if (notice != null) throw new InvalidDataException(notice);
        void Check(string? expected, string? action = null)
        {
            if (page != expected || action != null && menu.FocusedAction != action)
                throw new InvalidOperationException($"Page {pageStep}: {page} {menu.FocusedAction}");
            Console.WriteLine($"page {pageStep} {page} {action}");
        }
        void Escape() => Input(new(WindowAction.Key, WindowKey.Escape));
        switch (++pageStep)
        {
            case 1 when version == 1:
                Navigate("settings");
                Paint();
                Check("settings", "fullscreen");
                Escape();
                Check(null, "start");
                ControlRoute.Enter();
                break;
            case 2 when version == 2:
                footer = 1;
                HandleFooter();
                Check("history", "back");
                Escape();
                Check(null);
                Escape();
                Check("pause", "resume");
                Navigate("save");
                break;
            case 3 when version == 2 && saves.Exists("quick"):
                Check(null);
                ControlRoute.Enter();
                break;
            case 4 when version == 3 && rollback.Count == 1:
                Input(new(WindowAction.Key, WindowKey.PageUp));
                break;
            case 5 when version == 4 && rollback.Count == 0:
                Window.Resize(minimum.Width, minimum.Height);
                Escape();
                Check("pause", "resume");
                Navigate("saves");
                break;
            case 6 when version == 4:
                Check("saves", "edit_slot");
                if (!menu.EditSlot(Window.Presented!, "Проверка")) throw new InvalidDataException("Slot edit");
                Paint();
                Navigate("save_slot");
                break;
            case 7 when version == 4 && saves.Exists("Проверка"):
                Navigate("delete_slot");
                Check("delete", "no");
                Escape();
                break;
            case 8 when version == 4 && saves.Exists("Проверка"):
                Navigate("delete_slot");
                Navigate("yes");
                break;
            case 9 when version == 4 && !saves.Exists("Проверка"):
                Navigate("slot:quick");
                Paint();
                Navigate("load_slot");
                break;
            case 10 when version == 5 && stream.Current!.Snapshot.Story.Text.Contains("first|second"):
                Check(null);
                ControlRoute.Close();
                break;
            default: throw new InvalidDataException($"Page step {pageStep} turn {version}");
        }
    }
}

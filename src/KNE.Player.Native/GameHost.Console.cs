// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Graphics.Sdl;
using Lidara.UI.Platform.Windows;

namespace KNE.Player.Native;

internal sealed partial class GameHost
{
    private SceneDisplay graphics = null!;
    private RemoteDebugConnection? localDebug;
    private DebugSnapshot? paused;
    private GameTerminal? terminal;
    private ConsoleView? console;
    private SceneWindow? detached;
    private WindowPump? consolePump;
    private WindowsBridge? consoleBridge;
    private Subclass? consoleHook;
    private bool? consoleEnabled;
    private bool Embedded => console != null && detached == null && prompt == null;
    private bool ConsoleOpen => console != null || terminal != null;
    private long consoleFrame;
    private readonly Queue<string> lines = new();

    private string Status => paused?.Location is { } location
        ? $"Пауза · {location.File} · {location.NodeId ?? location.Line.ToString()}"
        : $"{Window.Api} · {stream.Current?.Snapshot.Story.Kind}";
    private string Variables
    {
        get
        {
            var value = paused?.Variables ?? stream.Current!.Snapshot.Variables;
            if (value.ValueKind == JsonValueKind.Undefined) return "{}";
            string text = JsonSerializer.Serialize(value, DisplayJson);
            return text.Length <= 32768 ? text : text[..32768] + "…";
        }
    }
    private static readonly JsonSerializerOptions DisplayJson = new()
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private void Log(string text)
    {
        if (lines.Count >= 128) lines.Dequeue();
        lines.Enqueue(text.Length <= 2048 ? text : text[..2048] + "…");
        terminal?.Write(text);
    }

    private void DebugChanged(DebugSnapshot snapshot) => owner.Post(_ =>
    {
        if (lifetime.IsCancellationRequested) return;
        try
        {
            paused = snapshot.Paused ? snapshot : null;
            if (snapshot.Paused && !ConsoleOpen) OpenConsole();
            Log(snapshot.Paused ? Status : snapshot.Status);
            if (verification == "--verify-console" && snapshot.Paused)
            {
                if (snapshot.Location == null || snapshot.Variables.ValueKind != JsonValueKind.Object)
                    throw new InvalidDataException("Нет снимка.");
                Console.WriteLine($"console-pause {snapshot.Location.Line}");
                Command(++consoleStops == 1 ? "step" : "continue");
            }
            RedrawConsole();
        }
        catch (Exception ex) { failure = ex; lifetime.Cancel(); }
    }, null);

    // Console commands are deliberately not passed to the Lua parser.
    // Debugging inspection uses immutable snapshots from the worker.
    private void Command(string? input)
    {
        if (input == null || !ConsoleOpen) return;
        string action = input.Trim().TrimStart(':').ToLowerInvariant();
        switch (action)
        {
            case "stop": lifetime.Cancel(); return;
            case "close": CloseConsole(); return;
            case "state": case "vars": Log(Variables); break;
            case "status": Log(Status); break;
            case "help": Log("status · vars · pause · step · continue · close · stop"); break;
            case "pause" when verification == "--verify-console" && terminal != null:
                Console.WriteLine("terminal-reply");
                _ = PauseThenStart();
                break;
            case "pause": case "step": case "continue":
                if (localDebug?.Connected != true) Log("Управление отладчиком недоступно.");
                else _ = ControlAsync(action);
                break;
            case "": return;
            default: Log("Неизвестная команда. Список команд — help."); break;
        }
    }

    private async Task ControlAsync(string action)
    {
        try { await localDebug!.SendAsync(action); }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            if (!lifetime.IsCancellationRequested) Log(ex.Message);
        }
    }

    private void OpenConsole()
    {
        if (ConsoleOpen || stream.Current == null || lifetime.IsCancellationRequested) return;
        if (project.ConsoleMode == "terminal")
        {
            GameTerminal? sessionRef = null;
            var session = sessionRef = terminal = new GameTerminal(project.ConsoleHotkey, input =>
            {
                owner.Post(_ => { if (!lifetime.IsCancellationRequested && terminal == sessionRef) Command(input); }, null);
                return Task.CompletedTask;
            }, verification != null ? name => EngineLaunch.CreateStartInfo("--terminal-probe",name) : null);
            _ = ObserveTerminal(session);
        }
        else
        {
            console = new(graphics.Metrics, project.Language);
            if (project.ConsoleMode == "window")
            {
                var view = Window.Metrics();
                detached = graphics.Open(Window.Api, "KNE · Консоль игры", Projection.Physical(780, view.DpiX),
                    Projection.Physical(320, view.DpiY), lifetime.Token, hidden:true);
                detached.MinimumSize(Projection.Physical(460,view.DpiX),Projection.Physical(240,view.DpiY));
                consolePump = new(detached, ConsoleInput, ex => { failure = ex; lifetime.Cancel(); }, playerInput:true);
                consolePump.PointerMotion = true;
                consoleHook = ConsoleMessage;
                if (!SetWindowSubclass(detached.NativeHandle, consoleHook, 2, 0)) throw new IOException("UI Automation");
                if (verification == null) detached.Show();
            }
            else
            {
                ReleaseDocument();
                pump.PointerMotion = true;
                elapsed.Stop();
                pump.BeginInputScope();
            }
            BindConsole();
        }
        Log(scriptError ?? Status);
        Command("help");
        RedrawConsole();
    }

    private void BindConsole()
    {
        var current = console!;
        consoleBridge = new((detached ?? Window).NativeHandle, current.Root,
            action => owner.Post(_ =>
            {
                if (console == current && !lifetime.IsCancellationRequested && prompt == null) action();
            }, null), () => { Command(current.TakeAction()); RedrawConsole(); });
    }

    private async Task ObserveTerminal(GameTerminal session)
    {
        try { await session.Completion; }
        catch (Exception ex) { if (terminal == session) notice = ex.Message; }
        finally { if (terminal == session) CloseConsole(); }
    }

    private void CloseConsole()
    {
        if (!ConsoleOpen) return;
        bool embedded = Embedded;
        if (localDebug != null && paused != null && !lifetime.IsCancellationRequested) _ = ControlAsync("continue");
        var helper = terminal;
        terminal = null;
        helper?.Dispose();
        consolePump?.Dispose();
        consolePump = null;
        consoleBridge?.Dispose();
        consoleBridge = null;
        if (detached != null)
        {
            RemoveWindowSubclass(detached.NativeHandle, consoleHook!, 2);
            detached.Dispose();
            detached = null;
        }
        console?.Dispose();
        console = null;
        if (embedded && observed != null)
        {
            pump.PointerMotion = false;
            Window.TextInput(false);
            pump.BeginInputScope();
            Paint();
        }
    }

    private nint ConsoleMessage(nint handle, uint message, nint w, nint l, nuint id, nuint data)
    {
        try
        {
            if (message == 0x3D && consoleBridge != null && consoleBridge.Handle((int)message,w,l,out var result))
                return result;
        }
        catch (Exception ex) { failure = ex; lifetime.Cancel(); }
        return DefSubclassProc(handle,message,w,l);
    }

    private void ConsoleInput(WindowInput input)
    {
        if (console == null || lifetime.IsCancellationRequested) return;
        if (GameConsoleShortcut.Matches(input,project.ConsoleHotkey)) { CloseConsole(); return; }
        if (input.Action == WindowAction.Close) { CloseConsole(); return; }
        if (input.Action == WindowAction.Move && input.LeftPressed == false) return;
        Command(console.Input(input,(detached ?? Window).Metrics(),detached == null,Key(input)));
        RedrawConsole();
    }

    private void RedrawConsole()
    {
        if (console == null || lifetime.IsCancellationRequested) return;
        if (detached == null) { Paint(); return; }
        var view = detached.Metrics();
        if (view.Width <= 0 || view.Height <= 0) return;
        if (view != detached.View)
        {
            detached.MinimumSize(Projection.Physical(460,view.DpiX),Projection.Physical(240,view.DpiY));
            detached.Rebuild(view,OutputLoss.Outdated);
        }
        var draws = console.Build(view,false,Status,string.Join("\n",lines),Variables);
        detached.Present(new(new(1,1,1,++consoleFrame), new(0,0,view.DpiX,view.DpiY), default,
            FramePlan.Compose(draws,ResourceTable.Empty))
        {
            Width=Projection.Physical(view.Width,view.DpiX),Height=Projection.Physical(view.Height,view.DpiY)
        });
        PublishConsole(detached, view);
    }

    private void PublishConsole(SceneWindow window, GameViewport view)
    {
        double left = window == detached ? 0 : view.Left * view.DpiX;
        double top = window == detached ? 0 : view.Top * view.DpiY;
        consoleBridge!.PublishAutomation(left,top,view.DpiX,view.DpiY);
        window.TextInput(console!.Editing);
        if (console.Root.Input.Caret is { } caret)
            window.InputArea((int)(left + caret.X*view.DpiX),(int)(top + caret.Y*view.DpiY),1,(int)Math.Ceiling(caret.Height*view.DpiY));
    }

    private void Report()
    {
        try
        {
            Directory.CreateDirectory(saves.DirectoryPath);
            string name = $"error-{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.md";
            using var output = new StreamWriter(File.Open(PathSafety.ResolveRelative(saves.DirectoryPath,name),FileMode.CreateNew));
            output.WriteLine($"# KNE · {Status}\n\n{scriptError}");
            notice = "Отчёт сохранён · " + name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notice = ex.Message; }
    }
}

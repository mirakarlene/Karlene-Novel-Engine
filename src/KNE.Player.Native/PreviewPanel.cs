// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using KNE.Graphics.Abstractions;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;

namespace KNE;

// These controls are composed after the game layers on the same target.
// They never become part of the author's scene, history or save data.
internal sealed class PreviewPanel(ITextMetrics metrics, SceneTheme theme, string language,
    Func<DrawingFrame?> displayed) : IDisposable
{
    internal const int Height = 64;
    private readonly LidaraPage page = new(metrics, theme.Font, language, displayed, 720 + Height);
    private bool captured, modal;
    private string? highlighted;
    private (string Text, bool Scene, bool Next, bool Back, bool End, bool Error)? last;
    internal LidaraPage? ModalPage => modal ? page : null;
    internal Action<string>? Invoke { get; set; }
    internal void Cancel()
    {
        captured = false;
        page.AutomationRoot.Input.CancelPress();
    }

    internal SceneResources Build(SceneResources resources, string text, bool scene, bool next,
        bool back, bool end, bool error = false, string? selected = null)
    {
        var key = (text, scene, next, back, end, error);
        if (last == key && (modal ? !resources.Modal.IsEmpty : !resources.Overlay.IsEmpty)) return resources;
        Cancel();
        modal = error || end;
        List<PageItem> items = [];
        string? focus = null;
        if (error)
        {
            items.Add(new("error", "text", "", text, 32, 32, 1216, 630, 21) { SourceId = "status" });
            items.Add(new("close", "button", "close", "Закрыть", 32, 694, 1216, 56, 22));
            focus = "close";
        }
        else if (end)
        {
            items.Add(new("title", "text", "", "Вы достигли конца сцены", 100, 310, 1080, 60, 32));
            items.Add(new("back", "button", "back", "Вернуться", 374, 400, 240, 56, 22, Enabled: back));
            items.Add(new("restart", "button", "restart", "Начать заново", 632, 400, 274, 56, 22));
            focus = selected ?? (back ? "back" : "restart");
        }
        else
        {
            items.Add(new("status", "text", "", text, 16, 728, scene ? 968 : 1248, 48, 18)
                { SourceId = "status" });
            if (scene)
                items.Add(new("next", "button", "next", "Следующий фрейм ›", 1000, 728, 264, 48, 20, Enabled: next));
        }

        var draws = page.Build(error ? "error" : end ? "end" : "preview", items, theme, focus, modal);
        last = key;
        highlighted = focus;
        return resources with { BottomInset = Height, Overlay = modal ? [] : draws, Modal = modal ? draws : [] };
    }

    internal bool RefreshFocus(ref SceneResources resources)
    {
        // Rebuilding on pointer down cancels capture, so the first click
        // on a non-focused button would never reach its release handler.
        if (captured || !modal || last is not { } state || page.FocusedAction is not { } action || action == highlighted)
            return false;
        last = null;
        resources = Build(resources, state.Text, state.Scene, state.Next, state.Back, state.End, state.Error, action);
        return true;
    }

    internal bool Handle(WindowInput input)
    {
        if (last == null || displayed() is not { } frame || frame.Transition != null) return false;
        var point = frame.Projection.Logical(input.X, input.Y);
        var root = page.AutomationRoot.Input;
        if (input.Action == WindowAction.Press && (modal || point.Y >= 720))
        {
            captured = root.Press(point.X, point.Y);
            return true;
        }
        if (input.Action == WindowAction.Release && captured)
        {
            captured = false;
            root.Release(point.X, point.Y);
        }
        else if (input.Action == WindowAction.Key && modal && !input.Repeat && WindowPump.Key(input.Key) is { } key)
            root.Key(key, input.Shift || input.Key == WindowKey.Up);
        else return modal;
        if (page.TakeAutomationAction() is { } action) Invoke?.Invoke(action);
        return true;
    }

    public void Dispose() => page.Dispose();
}

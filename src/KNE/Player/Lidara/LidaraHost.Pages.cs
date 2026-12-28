// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using KNE.Graphics.Abstractions;
using KNE.Graphics.Sdl;
using KNE.Player.UI;
using KNE.Rendering;
using Lidara.UI.Core;

namespace KNE;

internal sealed partial class LidaraHost
{
    private ScreenLayouts layouts = null!;
    private DrawingFrame? gameFrame;
    private long pageRevision;
    private string? selected;
    private PageSlot[] slots = [];

    private void OpenPage(string name, string focus)
    {
        if (page == null && !inMenu)
        {
            gameFrame = Window.Presented;
            playback.Stop();
            foreach (var channel in audio.Values) channel.Player.Pause();
        }
        if (page == "saves" && name != "saves") ReleasePreviews();
        page = name;
        pageRevision++;
        focused = focus;
        pressed = false;
        pressedButton = null;
        items = name switch
        {
            "extension" => [],
            "loading" => GamePages.Loading("Загрузка проекта"),
            "permission" => GamePages.Confirmation(Local("Разрешение игрока"),
                Local("Эта сцена будет запрашивать доступ к внешним функциям. Разрешить?\n\nБраузер, буфер обмена и снимок окна игры."),
                Local("Да"), Local("Нет")),
            "delete" => GamePages.Confirmation(Local("Сохранения"), $"Удалить слот «{selected}»?", Local("Да"), Local("Нет")),
            _ => layouts.Find(name)!.Elements.Select(Bind).ToArray()
        };
        Paint(force: true, metrics: true);
        if (visible || name != "main_menu")
            Trace(name == "main_menu" ? "menu" : "page-" + name);
    }

    private PageItem Bind(ScreenElement e)
    {
        var game = launch.Project.Engine.Game;
        string text = e.Text switch
        {
            "{{title}}" => launch.Project.Title,
            "{{subtitle}}" => game.Subtitle,
            "{{start_label}}" => game.StartLabel,
            "{{continue_label}}" => game.ContinueLabel,
            "{{exit_label}}" => game.ExitLabel,
            _ => e.Text
        };
        bool enabled = e.Action switch
        {
            "start" or "exit" => true,
            "continue" => Full && (saves.Exists("quick") || saves.Exists("auto")),
            "save" or "save_slot" => writable && !inMenu,
            "load_slot" => slots.Any(s => s.Name == selected && !s.Damaged),
            "delete_slot" => writable && selected != null,
            _ => Full || e.Type != "button"
        };
        return new(e.Id, e.Type, e.Action, e.Type == "save_name" ? selected ?? "" : Local(text),
            e.X, e.Y, e.Width, e.Height, e.FontSize, e.Opacity, enabled)
        {
            SourceId = e.Id,
            Value = e.Action switch
            {
                "animation" => preferences.Animate ? 1 : 0,
                "fullscreen" => preferences.Fullscreen == true ? 1 : 0,
                "music_volume" => preferences.MusicVolume,
                "sound_volume" => preferences.SoundVolume,
                "text_speed" => (double)preferences.TextSpeed / DialogueSpeed.Maximum,
                _ => null
            },
            Slots = e.Type == "save_list" ? slots : [],
            Journal = e.Type == "history_list" ? runtime?.Snapshot.DialogueJournal?.Entries : null
        };
    }

    private void PageInput(WindowInput input, DrawingFrame frame, UiKey? key, bool shift)
    {
        string? action = null;
        if (input.Action == WindowAction.Press)
        {
            var point = frame.Projection.Logical(input.X, input.Y);
            pressedButton = menu.Frame.Hit(point.X, point.Y)?.Key;
            return;
        }
        if (input.Action == WindowAction.Release)
        {
            var point = frame.Projection.Logical(input.X, input.Y);
            if (pressedButton != null && pressedButton == menu.Frame.Hit(point.X, point.Y)?.Key)
                action = menu.Click(frame, input.X, input.Y);
            pressedButton = null;
        }
        else if (key.HasValue) action = menu.Key(frame, key.Value, shift);
        else if (input.Action == WindowAction.Text && menu.Edit(frame, input.Text!)) { Paint(force: true); return; }
        else if (input.Action == WindowAction.Wheel && menu.Scroll(frame, input.X, input.Y, -input.Steps))
        {
            if (page == "saves") LoadVisiblePreviews();
            Paint(force: true);
            return;
        }
        else return;
        PageAction(action);
    }

    private void PageAction(string? action)
    {
        if (page=="extension")
        {
            if (action=="back")
            {
                screens!.Close(menu);
                Resume();
            }
            else if (action!=null)
                RunExclusive(async token =>
                {
                    await screens!.InvokeAsync(action,token);
                    token.ThrowIfCancellationRequested();
                    pageRevision++;
                    Paint(force:true,metrics:true);
                    Trace("extension-invoke");
                });
            else Paint(force:true);
            return;
        }
        if (prompt != null && action is "yes" or "no")
        {
            prompt.TrySetResult(action == "yes");
            Trace("permission-" + action);
            return;
        }
        switch (action)
        {
            case "exit": _ = CloseAsync(); break;
            case "start": Dispatch(new SessionCommand.Start()); break;
            case "continue": LoadSlot(saves.Exists("auto") ? "auto" : "quick"); break;
            case "settings": OpenPage("settings", "fullscreen"); break;
            case "saves": RunExclusive(ShowSlotsAsync); break;
            case "back" when page == "history":
            case "resume": Resume(); break;
            case "back": OpenPage(inMenu ? "main_menu" : "pause", inMenu ? "start" : "resume"); break;
            case "save": SaveSlot("quick", false); break;
            case "save_slot": SaveSlot(menu.SlotName.Trim(), true); break;
            case "load_slot": LoadSlot(selected!); break;
            case "delete_slot": OpenPage("delete", "no"); break;
            case "yes" when page == "delete":
                saves.Delete(selected!);
                RunExclusive(ShowSlotsAsync);
                break;
            case "no" when page == "delete": RunExclusive(ShowSlotsAsync); break;
            case "fullscreen" or "animation" or "music_volume" or "sound_volume" or "text_speed":
                SetPreference(action);
                break;
            case string slot when slot.StartsWith("slot:", StringComparison.Ordinal):
                selected = slot[5..];
                OpenPage("saves", slot);
                break;
            default:
                focused = menu.FocusedAction ?? focused;
                Paint(force: true);
                break;
        }
    }

    private void Resume()
    {
        page = null;
        gameFrame = null;
        playback.Start();
        foreach (var channel in audio.Values)
            if (channel.Player.Source != null) channel.Player.Play();
        RefreshFooter();
        Paint(force: true, metrics: true);
        Trace("resume");
    }

    private void RefreshFooter()
    {
        if (!Full) return;
        theme = theme with { Footer = [
            new(Local("Назад"), 40, rollback.Count > 0),
            new(Local("История"), 53, runtime!.Snapshot.DialogueJournal is { Limit: > 0 }),
            new(Local(autoAdvance ? GameTextCatalog.AutoDialogueOnLabel : GameTextCatalog.AutoDialogueLabel), 45, true),
            new(Local("Сохранить"), 68, writable),
            new(Local("Загрузить"), 67, saves.Exists("quick")),
            new(Local("Меню"), 40, true)] };
    }

    private void HandleFooter()
    {
        int? button = footer;
        footer = null;
        switch (button)
        {
            case 0: Rewind(); break;
            case 1: OpenPage("history", "back"); break;
            case 2:
                autoAdvance = !autoAdvance;
                var story = stream.Current!.Snapshot.Story;
                if (story.CanAdvance && !story.NeedsTick)
                    expires = autoAdvance ? playback.Elapsed + TimeSpan.FromSeconds(AutoDelay(story)) : null;
                RefreshFooter();
                Paint(force: true);
                break;
            case 3: SaveSlot("quick", false); break;
            case 4: LoadSlot("quick"); break;
            case 5: OpenPage("pause", "resume"); break;
        }
    }
}

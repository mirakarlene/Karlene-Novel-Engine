// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using SkiaSharp;
using KNE.Player.UI;
using KNE.Rendering;

namespace KNE.Player.Native;

internal sealed partial class GameHost
{
    private SlotStore<SessionCheckpoint> saves = null!;
    private readonly GameRollbackHistory<SessionCheckpoint> rollback =
        new(project.Depth, p => p with { Rollback = null, DialogueJournal = null });
    private readonly GameAutosavePolicy autosave = new();
    private PageSlot[] slots = [];
    private GamePreferences preferences = new();
    private string? page, focus, selected;
    private string? notice, scriptError;
    private DrawingFrame? gameFrame;
    private int? footer;
    private bool automatic;
    private string PreferenceFile => PathSafety.ResolveRelative(saves.DirectoryPath, "preferences.json");

    private void OpenStorage()
    {
        if (!project.Full) return;
        string directory = verification == null ? PathSafety.ResolveRelative(project.Root, "saves") : profile;
        saves = new(project.Root, directory, SlotCodec.Portable);
        persistent = new(directory);
        persistent.RecordLaunch();
        if (File.Exists(PreferenceFile))
        {
            PathSafety.RejectLinks(PreferenceFile);
            preferences = JsonSerializer.Deserialize<GamePreferences>(File.ReadAllText(PreferenceFile)) ?? new();
        }
        preferences.TextSpeed = Math.Clamp(preferences.TextSpeed, 0, CommandDefaults.MaximumDialogueSpeed);
        theme = theme with { Animate = preferences.Animate };
        if (preferences.Fullscreen == true) ToggleScreen();
    }

    // Translation is a display transform. The history, checkpoint signature
    // and Lua branching must always use the author's original values.
    private RuntimeSnapshot Localize(RuntimeSnapshot source)
    {
        if (preferences.Language is not { } language || language == project.Language) return source;
        string T(string value, string category = "Interface") => project.Translate(language, category, value);
        var story = source.Story;
        return source with
        {
            Story = story with
            {
                Speaker = T(story.Speaker, "Other"),
                Text = T(story.Text, story.Kind == "dialogue" ? "Dialogue" : "Interface"),
                Options = [.. story.Options.Select(value => T(value))],
                ChoiceOptions = story.ChoiceOptions is { } choices
                    ? [.. choices.Select(c => c with { Text = T(c.Text), Hint = T(c.Hint) })] : null,
                Input = story.Input is { } input ? input with
                {
                    Prompt = T(input.Prompt), Placeholder = T(input.Placeholder), FailureMessage = T(input.FailureMessage)
                } : null,
                InputFeedback = T(story.InputFeedback)
            },
            DialogueJournal = source.DialogueJournal is { } journal ? journal with
            {
                Entries = journal.Entries.Select(line => line with
                {
                    Speaker = T(line.Speaker, "Other"), Text = T(line.Text, line.Choice ? "Interface" : "Dialogue")
                }).ToArray()
            } : null
        };
    }

    private void ChangeSetting(string action)
    {
        switch (action)
        {
            case "animation":
                preferences.Animate = !preferences.Animate;
                theme = theme with { Animate = preferences.Animate };
                break;
            case "fullscreen": ToggleScreen(); preferences.Fullscreen = fullscreen; break;
            case "music_volume": preferences.MusicVolume = menu.SliderValue; break;
            case "sound_volume": preferences.SoundVolume = menu.SliderValue; break;
            case "text_speed": preferences.TextSpeed = (int)Math.Round(menu.SliderValue * CommandDefaults.MaximumDialogueSpeed); break;
        }
        focus = action;
        SyncAudio(stream.Current!.Snapshot.Visuals);
        try
        {
            Directory.CreateDirectory(saves.DirectoryPath);
            string file = PreferenceFile;
            string temporary = file + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temporary, JsonSerializer.Serialize(preferences));
                PathSafety.RejectLinks(file);
                File.Move(temporary, file, true);
            }
            finally { File.Delete(temporary); }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { notice = ex.Message; }
    }

    private PageItem Bind(ScreenElement e)
    {
        string Label(string key, string fallback) => project.Game.TryGetProperty(key, out var item) ? item.GetString() ?? fallback : fallback;
        var text = e.Text switch
        {
            "{{title}}" => project.Window.Title,
            "{{subtitle}}" => Label("subtitle", "Ваша история начинается здесь"),
            "{{start_label}}" => Label("start_label", "Начать игру"),
            "{{continue_label}}" => Label("continue_label", "Продолжить"),
            "{{exit_label}}" => Label("exit_label", "Выйти"),
            _ => e.Text
        };
        bool enabled = e.Action switch
        {
            "start" or "exit" => true,
            "continue" => project.Full && (saves.Exists("quick") || saves.Exists("auto")),
            "save" or "save_slot" or "resume" => !InMenu,
            "load_slot" => slots.Any(s => s.Name == selected && !s.Damaged),
            "delete_slot" => selected != null,
            _ => project.Full || e.Type != "button"
        };
        return new(e.Id, e.Type, e.Action == "navigate" ? "navigate:" + e.Target : e.Action,
            e.Type == "save_name" ? selected ?? "" : project.Translate(preferences.Language, InMenu && page == null ? "MainMenu" : "Interface", text), e.X, e.Y, e.Width, e.Height, e.FontSize, e.Opacity, enabled)
        {
            SourceId = e.Id, Image = e.Image,
            Value = e.Action switch
            {
                "animation" => preferences.Animate ? 1 : 0,
                "fullscreen" => fullscreen ? 1 : 0,
                "music_volume" => preferences.MusicVolume,
                "sound_volume" => preferences.SoundVolume,
                "text_speed" => (double)preferences.TextSpeed / CommandDefaults.MaximumDialogueSpeed,
                _ => null
            },
            Slots = e.Type == "save_list" ? slots : [],
            Journal = e.Type == "history_list" ? stream.Current!.Snapshot.DialogueJournal?.Entries : null
        };
    }

    private void OpenPage(string? name, string? action = null)
    {
        // Preserve the actual gameplay frame for thumbnails. A nested page
        // must never replace it with a screenshot of the save browser.
        if (page == null && !InMenu && name != null) gameFrame = Window.Presented;
        if (name == null) gameFrame = null;
        ReleaseDocument();
        pump.BeginInputScope();
        if (page == "saves" && name != "saves") ReleasePreviews();
        page = name;
        if (project.Full) SyncAudio(stream.Current!.Snapshot.Visuals);
        focus = action;
        notice = null;
        Paint();
    }

    private SceneResources WithPage(SceneResources scene)
    {
        string name = page ?? "main_menu";
        IEnumerable<PageItem> controls = scriptError != null
            ? GamePages.Error("Ошибка сценария", scriptError, false)
            : name == "delete"
            ? GamePages.Confirmation("Сохранения", $"Удалить слот «{selected}»?", "Да", "Нет")
            : project.Layouts.Screens.First(s => s.Id == name || s.Kind == name).Elements.Select(Bind);
        if (notice != null) controls = controls.Concat(GamePages.Notice(notice));
        if (page == "saves")
            foreach (var slot in slots)
                if (slot.Thumbnail is { } key)
                    scene = scene with { Images = scene.Images.Add(key.Id, new Texture(key.Id, 320, 180)) };
        var modal = menu.Build(name, controls, theme, focus ?? menu.FocusedAction, resources: scene);
        focus = null;
        return scene with { HideDialogue = true, Modal = modal };
    }

    private void RefreshFooter()
    {
        if (!project.Full) return;
        theme = theme with { Footer = InMenu ? [] : [
            new("Назад", 40, rollback.Count > 0),
            new("История", 53, true),
            new(automatic ? "Авто: вкл." : "Авто", 45, true),
            new("Сохранить", 68, true),
            new("Загрузить", 67, saves.Exists("quick")),
            new("Меню", 40, true)] };
    }

    private void HandleFooter()
    {
        var index = footer;
        footer = null;
        switch (index)
        {
            case 0: if (rollback.Count > 0) Queue("rewind"); break;
            case 1: OpenPage("history", "back"); break;
            case 2: automatic = !automatic; RefreshFooter(); break;
            case 3: Queue("save"); break;
            case 4: Queue("quick_load"); break;
            case 5: OpenPage("pause", "resume"); break;
        }
    }

    private void Queue(string action) => Send(new SessionCommand.Process(action));

    private void Navigate(string? action)
    {
        switch (action)
        {
            case "exit": lifetime.Cancel(); break;
            case "console" when scriptError != null: OpenConsole(); break;
            case "report" when scriptError != null: Report(); break;
            case "restart" when scriptError != null: Queue("restart"); break;
            case "start": Send(new SessionCommand.Start()); break;
            case "resume": case "back" when page == "history": OpenPage(null); break;
            case "back": OpenPage(InMenu ? null : "pause", InMenu ? "start" : "resume"); break;
            case "settings": OpenPage("settings", "fullscreen"); break;
            case "fullscreen" or "animation" or "music_volume" or "sound_volume" or "text_speed":
                ChangeSetting(action); break;
            case "delete_slot": OpenPage("delete", "no"); break;
            case "yes" when page == "delete": Queue("delete"); break;
            case "no" when page == "delete": Queue("saves"); break;
            case "save" or "saves" or "save_slot" or "load_slot" or "continue": Queue(action); break;
            case string slot when slot.StartsWith("slot:", StringComparison.Ordinal):
                selected = slot[5..]; focus = action; break;
            case string link when link.StartsWith("navigate:", StringComparison.Ordinal):
                OpenPage(link[9..]); break;
        }
    }

    private async Task SaveAsync(WorkerSession worker, string name, CancellationToken token)
    {
        if (InMenu) return;
        var point = await worker.GetCheckpointAsync(token);
        point = point with { Rollback = [.. rollback.Snapshot()] };
        var frame = gameFrame ?? Window.Presented;
        if (frame == null) await saves.SaveAsync(name, point, token);
        else await saves.SaveWithPreviewAsync(name, point, Window.DialogueThumbnail(frame), token);
    }

    private static string PlainPreview(string text)
    {
        try { return InlineText.Parse(text).Text; }
        catch (InvalidDataException) { return text; }
    }

    private long previewRevision;
    private void ReleasePreviews()
    {
        if (!slots.Any(s => s.Thumbnail != null)) return;
        Window.ReplaceImages([.. images.Values]);
        slots = slots.Select(s => s with { Thumbnail = null }).ToArray();
    }

    private async Task LoadPreviewsAsync(int first, CancellationToken token)
    {
        // Only visible rows occupy GPU memory. The command queue prevents a
        // late thumbnail from attaching to another page or playback session.
        var list = project.Layouts.Screens.First(s => s.Kind == "saves").Elements.FirstOrDefault(e => e.Type == "save_list");
        int count = list == null ? 0 : Math.Max(1, (int)list.Height / 100);
        long revision = ++previewRevision;
        Dictionary<string, SceneImage> previews = [];
        foreach (var slot in slots.Skip(first).Take(count))
        {
            var bytes = await saves.ReadPreviewAsync(slot.Name, token);
            if (bytes == null) continue;
            using var bitmap = await Task.Run(() => SKBitmap.Decode(bytes, new SKImageInfo(320,180,SKColorType.Rgba8888,SKAlphaType.Premul)), token);
            if (bitmap != null) previews.Add(slot.Name, new(new($"slot:{revision}:{slot.Name}", resources.Revision, project.Root), 320, 180, bitmap.Bytes));
        }
        token.ThrowIfCancellationRequested();
        if (previews.Count > 0 || slots.Any(s => s.Thumbnail != null)) Window.ReplaceImages([.. images.Values, .. previews.Values]);
        slots = slots.Select(slot => slot with { Thumbnail = previews.GetValueOrDefault(slot.Name)?.Key }).ToArray();
    }

    private async Task<bool> StorageAsync(WorkerSession worker, string action, CancellationToken token)
    {
        try
        {
            if (action == "thumbnails")
            {
                await LoadPreviewsAsync(menu.FirstRow, token);
                return false;
            }
            if (action is "quick_load" or "continue" or "load_slot" or "rewind")
            {
                bool rewind = action == "rewind";
                var name = action == "continue" && saves.Exists("auto") ? "auto" : action == "load_slot" ? selected! : "quick";
                var point = rewind ? rollback.Peek() : await saves.LoadAsync(name, token);
                SlotCodec.Portable.ValidateRollback(point);
                if (rewind && point.DialoguePosition is { } pos && worker.Snapshot.DialogueJournal is { } journal)
                    point = point with { DialogueJournal = journal.Rewind(pos) };
                await worker.RestoreAsync(point, token);
                if (rewind) rollback.Pop();
                else rollback.Restore(point.Rollback);
                StopSound();
                autosave.Reset();
                return true;
            }
            if (action is "save" or "save_slot")
            {
                var name = action == "save" ? "quick" : menu.SlotName.Trim();
                await SaveAsync(worker, name, token);
                if (action == "save") { OpenPage(null); return false; }
                selected = name;
            }
            if (action == "delete") { saves.Delete(selected!); selected = null; }
            ReleasePreviews();
            slots = (await saves.ListAsync(token)).Select(s => new PageSlot(s.Slot, PlainPreview(s.Preview), s.Damaged)).ToArray();
            if (!slots.Any(s => s.Name == selected)) selected = null;
            await LoadPreviewsAsync(page == "saves" ? menu.FirstRow : 0, token);
            OpenPage("saves", selected == null ? "edit_slot" : "slot:" + selected);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or UnauthorizedAccessException)
        {
            notice = ex.Message;
        }
        return false;
    }
}

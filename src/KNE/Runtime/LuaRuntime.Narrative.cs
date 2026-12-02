// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text.Json;
using NLua;

namespace KNE;

public sealed partial class LuaRuntime
{
    private int? playerDialogueSpeed, initialDialogueSpeed, currentDialogueSpeed;
    internal int? CurrentDialogueSpeed => currentDialogueSpeed;
    private DialogueJournal dialogueJournal = new();
    private long lastJournalPresentation;
    public DialogueJournalSnapshot DialogueJournal { get { lock (stateLock) return dialogueJournal.Snapshot; } }

    /// <summary>Changes how many displayed lines and answers the game retains.</summary>
    public string ApplyHistorySizeForLua(double size)
    {
        try
        {
            lock (stateLock)
            {
                dialogueJournal.SetLimit(KNE.DialogueJournal.ValidateLimit(size));
                if (size == 0) lastJournalPresentation = 0;
            }
            return "";
        }
        catch (InvalidDataException error) { return error.Message; }
    }

    /// <summary>Records the accepted response before its branch executes.</summary>
    public void RecordChoiceForLua(int option)
    {
        var frame = DisplayStory;
        if (frame.Kind != "choice" || option < 1 || option > frame.Options.Count) return;
        lock (stateLock) dialogueJournal.Record("", InlineText.Parse(frame.Options[option - 1]).Text, choice: true);
    }

    internal Task SetPlayerDialogueSpeedAsync(int? speed, CancellationToken token = default, bool confirmed = false)
    {
        if (speed == null || speed == playerDialogueSpeed && (!confirmed || speed == currentDialogueSpeed)) return Task.CompletedTask;
        DialogueSpeed.Validate(speed.Value);
        return RunAsync(() =>
        {
            playerDialogueSpeed = speed;
            if (initialized) ApplyPlayerDialogueSpeed(speed.Value);
        }, token);
    }

    private void ApplyPlayerDialogueSpeed(int speed)
    {
        history.Add(new StoryAction("text_speed", FrameSignature(Story), Option: speed));
        currentDialogueSpeed = speed;
    }

    public int ReadDialogueSpeedForLua() => currentDialogueSpeed ?? -1;

    public string ApplyDialogueSpeedForLua(double speed)
    {
        try { currentDialogueSpeed = DialogueSpeed.Validate(speed); return ""; }
        catch (InvalidDataException error) { return error.Message; }
    }

    private readonly Dictionary<string, CharacterProfile> characters = new(StringComparer.Ordinal);

    private void InitializeNarrative()
    {
        characters.Clear();
        Register(nameof(RegisterCharacterForLua), "kne_register_character");
        Register(nameof(UpdateCharacterForLua), "kne_update_character");
        Register(nameof(CheckCharacterForLua), "kne_check_character");
        Register(nameof(PrepareDialogueForLua), "kne_prepare_dialogue");
        Register(nameof(NormalizeSpeakerColorForLua), "kne_speaker_color");
        Register(nameof(ClearNarrativeText), "kne_clear_remembered_text");
        Register(nameof(ApplyHistorySizeForLua), "kne_set_history_size");
        Register(nameof(RecordChoiceForLua), "kne_record_history_choice");
        lua!.DoString(NarrativeRuntimeLua.Source, "KNE narrative");
    }

    /// <summary>Clears the displayed text without adding a user-input stop.</summary>
    public void ClearNarrativeText()
    {
        lock (stateLock) story = story with { Speaker = "", Text = "", Character = null, TextEffect = null, SpeakerColorOverride = null, RemainingSeconds = null, EraseProgress = 0, Localized = null };
    }

    /// <summary>Validates and registers a profile, returning failures as Lua-safe data.</summary>
    public string RegisterCharacterForLua(string json)
    {
        try
        {
            var character = ReadNarrative<CharacterProfile>(json);
            character.Validate();
            if (characters.TryGetValue(character.Id, out var previous) && previous != character)
                throw new ArgumentException("Персонаж с таким ID уже зарегистрирован: " + character.Id);
            characters[character.Id] = character;
            return "";
        }
        catch (Exception error) when (error is ArgumentException or JsonException) { return "register_character: " + error.Message; }
    }

    /// <summary>Replaces an existing character's presentation without changing its identity.</summary>
    public string UpdateCharacterForLua(string json)
    {
        try
        {
            var character = ReadNarrative<CharacterProfile>(json);
            character.Validate();
            if (!characters.ContainsKey(character.Id)) throw new ArgumentException("Персонаж не зарегистрирован: " + character.Id);
            characters[character.Id] = character;
            return "";
        }
        catch (Exception error) when (error is ArgumentException or JsonException) { return "update_character: " + error.Message; }
    }

    /// <summary>Checks that a default speaker references a registered character.</summary>
    public string CheckCharacterForLua(string id) => id is not null && characters.ContainsKey(id)
        ? "" : "Персонаж не зарегистрирован: " + id;

    public string[] NormalizeSpeakerColorForLua(string value) => string.IsNullOrWhiteSpace(value) ? ["", ""] :
        InlineText.TryParseRgbColor(value, out string color) ? [color, ""] :
        ["", "Цвет имени: укажите #RRGGBB или rgb(0–255,0–255,0–255)."];

    /// <summary>Returns resolved speaker, immutable profile JSON, effect JSON and an error string.</summary>
    public string[] PrepareDialogueForLua(string speaker, string? characterId, string? effectJson)
    {
        try
        {
            CharacterProfile? character = null;
            if (!string.IsNullOrEmpty(characterId) && !characters.TryGetValue(characterId, out character))
                throw new ArgumentException("Персонаж не зарегистрирован: " + characterId);
            TextEffectSettings? effect = null;
            if (!string.IsNullOrEmpty(effectJson)) { effect = ReadNarrative<TextEffectSettings>(effectJson); effect.Validate(); }
            return [character?.Name ?? speaker, character is null ? "" : JsonSerializer.Serialize(character, EngineSettings.JsonOptions),
                effect is null ? "" : JsonSerializer.Serialize(effect, EngineSettings.JsonOptions), ""];
        }
        catch (Exception error) when (error is ArgumentException or JsonException) { return ["", "", "", "kne_say: " + error.Message]; }
    }

    private static T ReadNarrative<T>(string json)
    {
        if (json is null || json.Length > 32768) throw new ArgumentException("Нужна JSON-конфигурация длиной до 32768 символов.");
        return JsonSerializer.Deserialize<T>(json, NarrativeValidation.JsonOptions) ?? throw new ArgumentException("Конфигурация не может быть null.");
    }

    private static StoryFrame ReadNarrativeFrame(StoryFrame frame, LuaTable value)
    {
        CharacterProfile? character = null;
        TextEffectSettings? effect = null;
        if (value["character"] is string characterJson && characterJson.Length > 0) character = ReadNarrative<CharacterProfile>(characterJson);
        if (value["effect"] is string effectJson && effectJson.Length > 0) effect = ReadNarrative<TextEffectSettings>(effectJson);
        var remaining = value["remaining"] is { } seconds ? Convert.ToDouble(seconds) : (double?)null;
        bool fromEnd = value["reveal_from_end"] as bool? != false;
        var reveal = value["reveal_count"] is { } count
            ? new DialogueReveal(Convert.ToInt32(value["reveal_from"]), Convert.ToInt32(count), Convert.ToDouble(value["seconds"]), fromEnd)
            : null;
        int? visible = reveal?.VisibleAt(remaining ?? reveal.Duration);
        if (visible == null && value["reveal_visible"] is { } revealed) visible = Convert.ToInt32(revealed);
        return frame with
        {
            Character = character, TextEffect = effect, SpeakerColorOverride = value["speaker_color"] as string,
            PresentationId = Convert.ToInt64(value["presentation_id"] ?? 0),
            RemainingSeconds = remaining,
            IsSkippable = value["skippable"] as bool? != false,
            EraseProgress = value["erase_progress"] is { } progress ? Convert.ToDouble(progress) : 0,
            Reveal = reveal,
            VisibleSuffix = fromEnd ? visible : null,
            VisiblePrefix = fromEnd ? null : visible
        };
    }

}

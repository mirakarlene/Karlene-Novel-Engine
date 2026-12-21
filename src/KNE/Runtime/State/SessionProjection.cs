// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;

namespace KNE;

// These are explicit boundaries, not a JSON round trip. In particular the display
// frame can be localized, while the checkpoint must keep the authored frame.
internal static class SessionProjection
{
    internal static JsonElement Own(JsonElement value) =>
        value.ValueKind == JsonValueKind.Undefined ? default : value.Clone();

    internal static DialogueJournalSnapshot? Own(DialogueJournalSnapshot? journal) =>
        journal == null ? null : journal with { Entries = journal.Entries.ToImmutableArray() };

    private static SystemReplayEntry Own(SystemReplayEntry entry) =>
        entry with { Arguments = Own(entry.Arguments), Value = Own(entry.Value) };

    internal static StorySnapshot ToPortable(StoryFrame value) => new(
        value.Kind, value.Speaker, value.Text, value.Options.ToImmutableArray())
    {
        Identity = value.Identity,
        Triggers = value.Triggers.Select(t => t.ToData()).ToImmutableArray(),
        PresentationId = value.PresentationId,
        HasBackgroundTasks = value.HasBackgroundTasks,
        ChoiceOptions = value.ChoiceOptions?.ToImmutableArray(),
        ChoiceTimer = value.ChoiceTimer,
        ChoicePlacement = value.ChoicePlacement,
        ChoiceTextAlignment = value.ChoiceTextAlignment,
        Character = value.Character?.ToData(),
        SpeakerColorOverride = value.SpeakerColorOverride,
        TextEffect = value.TextEffect?.ToData(),
        Input = value.Input,
        InputFeedback = value.InputFeedback,
        RemainingSeconds = value.RemainingSeconds,
        IsSkippable = value.IsSkippable,
        WaitForKey = value.WaitForKey,
        EraseProgress = value.EraseProgress,
        VisibleSuffix = value.VisibleSuffix,
        VisiblePrefix = value.VisiblePrefix,
        Reveal = value.Reveal,
        EndAction = value.EndAction,
        EndScreen = value.EndScreen
    };

    internal static SceneSnapshot ToPortable(SceneVisuals value) => new(
        value.Background, value.Character, value.Position, value.Music, value.LoopMusic,
        value.MusicVersion, value.Sound, value.SoundVersion)
    {
        Title = value.Title,
        BackgroundMotion = value.BackgroundMotion,
        CharacterMotion = value.CharacterMotion,
        BackgroundAnimation = value.BackgroundAnimation,
        CharacterAnimation = value.CharacterAnimation,
        Camera = value.Camera,
        Shake = value.Shake,
        Flash = value.Flash,
        OverlayScreen = value.OverlayScreen,
        ScreenVersion = value.ScreenVersion,
        MasterVolume = value.MasterVolume,
        FpsVisible = value.FpsVisible,
        Fonts = value.Fonts.ToImmutableDictionary(StringComparer.Ordinal),
        Watermark = value.Watermark,
        InputVisible = value.InputVisible,
        GlobalTimer = value.GlobalTimer,
        AudioChannels = value.AudioChannels.ToImmutableArray(),
        Shaders = value.Shaders.ToImmutableArray(),
        ShaderSuppressions = value.ShaderSuppressions.ToImmutableArray(),
        Scene = value.Scene is { } scene
            ? new(scene.File, scene.Function, scene.Visit, ToPortable(scene.Settings))
                { Exited = scene.Exited, LastVisit = scene.LastVisit }
            : null,
        UiConfigurations = value.UiConfigurations.Select(ui =>
            new UiConfigurationSnapshot(ui.Target, ui.Style.ToData())).ToImmutableArray(),
        UiVersion = value.UiVersion,
        BackgroundsCleared = value.BackgroundsCleared,
        ScreenOpacity = value.ScreenOpacity,
        ScreenLayer = value.ScreenLayer,
        ScreenTexts = value.ScreenTexts.ToImmutableDictionary(StringComparer.Ordinal)
    };

    private static SceneSettingsSnapshot ToPortable(ScenePerformanceSettings value) => new()
    {
        Name = value.Name,
        WindowWidth = value.WindowWidth,
        WindowHeight = value.WindowHeight,
        Music = value.Music,
        LoopMusic = value.LoopMusic,
        MusicVolume = value.MusicVolume,
        StopMusicOnExit = value.StopMusicOnExit,
        EntryTransition = new(value.EntryTransition.Kind, value.EntryTransition.Duration, value.EntryTransition.Shader),
        ExitTransition = new(value.ExitTransition.Kind, value.ExitTransition.Duration, value.ExitTransition.Shader),
        AllowSaves = value.AllowSaves,
        AllowAutosave = value.AllowAutosave,
        CheckpointOnEntry = value.CheckpointOnEntry,
        InitialState = Own(value.InitialState),
        MaxCallDepth = value.MaxCallDepth,
        AllowTriggers = value.AllowTriggers,
        EffectsQuality = value.EffectsQuality,
        PostProcessing = value.PostProcessing,
        HideShaders = value.HideShaders
    };

    internal static SessionCheckpoint ToPortable(GameCheckpoint value) => new(
        value.Version, value.ProjectPath, value.Fingerprint, value.Seed,
        value.History.ToImmutableArray(), ToPortable(value.Frame), Own(value.State))
    {
        Rollback = value.Rollback?.Select(ToPortable).ToImmutableArray(),
        Lists = value.Lists?.Clone(),
        SystemResults = value.SystemResults?.Select(Own).ToImmutableArray(),
        PlayedSeconds = value.PlayedSeconds,
        InitialDialogueSpeed = value.InitialDialogueSpeed,
        DialogueJournal = Own(value.DialogueJournal),
        DialoguePosition = value.DialoguePosition
    };

    internal static StoryFrame ToHost(StorySnapshot value) => new(
        value.Kind, value.Speaker, value.Text, value.Options)
    {
        Identity = value.Identity,
        Triggers = value.Triggers.Select(t => new TriggerSettings(t)).ToArray(),
        PresentationId = value.PresentationId,
        HasBackgroundTasks = value.HasBackgroundTasks,
        ChoiceOptions = value.ChoiceOptions?.ToArray(),
        ChoiceTimer = value.ChoiceTimer,
        ChoicePlacement = value.ChoicePlacement,
        ChoiceTextAlignment = value.ChoiceTextAlignment,
        Character = value.Character == null ? null : new CharacterProfile(value.Character),
        SpeakerColorOverride = value.SpeakerColorOverride,
        TextEffect = value.TextEffect == null ? null : new TextEffectSettings(value.TextEffect),
        Input = value.Input,
        InputFeedback = value.InputFeedback,
        RemainingSeconds = value.RemainingSeconds,
        IsSkippable = value.IsSkippable,
        WaitForKey = value.WaitForKey,
        EraseProgress = value.EraseProgress,
        VisibleSuffix = value.VisibleSuffix,
        VisiblePrefix = value.VisiblePrefix,
        Reveal = value.Reveal,
        EndAction = value.EndAction,
        EndScreen = value.EndScreen
    };

    internal static SceneVisuals ToHost(SceneSnapshot value) => new(
        value.Background, value.Character, value.Position, value.Music, value.LoopMusic,
        value.MusicVersion, value.Sound, value.SoundVersion)
    {
        Title = value.Title,
        BackgroundMotion = value.BackgroundMotion,
        CharacterMotion = value.CharacterMotion,
        BackgroundAnimation = value.BackgroundAnimation,
        CharacterAnimation = value.CharacterAnimation,
        Camera = value.Camera,
        Shake = value.Shake,
        Flash = value.Flash,
        OverlayScreen = value.OverlayScreen,
        ScreenVersion = value.ScreenVersion,
        MasterVolume = value.MasterVolume,
        FpsVisible = value.FpsVisible,
        Fonts = value.Fonts,
        Watermark = value.Watermark,
        InputVisible = value.InputVisible,
        GlobalTimer = value.GlobalTimer,
        AudioChannels = value.AudioChannels.ToArray(),
        Shaders = value.Shaders.ToArray(),
        ShaderSuppressions = value.ShaderSuppressions.ToArray(),
        Scene = value.Scene is { } scene
            ? new(scene.File, scene.Function, scene.Visit, ToHost(scene.Settings))
                { Exited = scene.Exited, LastVisit = scene.LastVisit }
            : null,
        UiConfigurations = value.UiConfigurations.Select(ui =>
            new GameplayUiConfiguration(ui.Target, new GameplayUiStyle(ui.Style))).ToArray(),
        UiVersion = value.UiVersion,
        BackgroundsCleared = value.BackgroundsCleared,
        ScreenOpacity = value.ScreenOpacity,
        ScreenLayer = value.ScreenLayer,
        ScreenTexts = value.ScreenTexts
    };

    private static ScenePerformanceSettings ToHost(SceneSettingsSnapshot value) => new()
    {
        Name = value.Name,
        WindowWidth = value.WindowWidth,
        WindowHeight = value.WindowHeight,
        Music = value.Music,
        LoopMusic = value.LoopMusic,
        MusicVolume = value.MusicVolume,
        StopMusicOnExit = value.StopMusicOnExit,
        EntryTransition = new()
        {
            Kind = value.EntryTransition.Kind,
            Duration = value.EntryTransition.Duration,
            Shader = value.EntryTransition.Shader
        },
        ExitTransition = new()
        {
            Kind = value.ExitTransition.Kind,
            Duration = value.ExitTransition.Duration,
            Shader = value.ExitTransition.Shader
        },
        AllowSaves = value.AllowSaves,
        AllowAutosave = value.AllowAutosave,
        CheckpointOnEntry = value.CheckpointOnEntry,
        InitialState = Own(value.InitialState),
        MaxCallDepth = value.MaxCallDepth,
        AllowTriggers = value.AllowTriggers,
        EffectsQuality = value.EffectsQuality,
        PostProcessing = value.PostProcessing,
        HideShaders = value.HideShaders
    };

    internal static GameCheckpoint ToHost(SessionCheckpoint value) => new(
        value.Version, value.ProjectPath, value.Fingerprint, value.Seed,
        value.History, ToHost(value.Frame), Own(value.State))
    {
        Rollback = value.Rollback?.Select(ToHost).ToArray(),
        Lists = value.Lists?.Clone(),
        SystemResults = value.SystemResults?.Select(Own).ToArray(),
        PlayedSeconds = value.PlayedSeconds,
        InitialDialogueSpeed = value.InitialDialogueSpeed,
        DialogueJournal = Own(value.DialogueJournal),
        DialoguePosition = value.DialoguePosition
    };
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;

namespace KNE;

/// <summary>One published view. Keep the same component instances until their contents change.</summary>
public sealed record RuntimeSnapshot(RuntimeWindowSettings Window, StorySnapshot Story, SceneSnapshot Visuals,
    DialogueJournalSnapshot? DialogueJournal = null, JsonElement Variables = default)
{
    public ImmutableArray<string> PluginScreens { get; init; } = [];
}

public sealed record StorySnapshot(string Kind, string Speaker, string Text, ImmutableArray<string> Options)
{
    public FrameIdentity? Identity { get; init; }
    /// <summary>Currently armed, scene-scoped input subscriptions.</summary>
    public ImmutableArray<TriggerData> Triggers { get; init; } = [];
    /// <summary>Deterministic occurrence of the displayed dialogue, independent of its source block identity.</summary>
    public long PresentationId { get; init; }
    public bool HasBackgroundTasks { get; init; }
    public bool NeedsTick => Kind == "wait" || HasBackgroundTasks || RemainingSeconds.HasValue || ChoiceTimer != null;
    /// <summary>Original-index resolved option states; null keeps the legacy enabled-choice behavior.</summary>
    public ImmutableArray<ChoiceOptionState>? ChoiceOptions { get; init; }
    /// <summary>Authoritative countdown of the visible timed choice.</summary>
    public ChoiceTimerState? ChoiceTimer { get; init; }
    /// <summary>Answer placement selected for this frame; null preserves the legacy layout.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChoicePlacement? ChoicePlacement { get; init; }
    /// <summary>Explicit answer text alignment for this frame; null preserves the existing style.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChoiceTextAlignment? ChoiceTextAlignment { get; init; }
    public CharacterData? Character { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? SpeakerColorOverride { get; init; }
    public TextEffectData? TextEffect { get; init; }
    /// <summary>Configuration of the currently pending player-input request.</summary>
    public TextInputSettings? Input { get; init; }
    /// <summary>Feedback for an invalid answer without an error continuation.</summary>
    public string InputFeedback { get; init; } = "";
    public double? RemainingSeconds { get; init; }
    public bool IsSkippable { get; init; } = true;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool WaitForKey { get; init; }
    public double EraseProgress { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? VisibleSuffix { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? VisiblePrefix { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DialogueReveal? Reveal { get; init; }
    public bool CanAdvance => Kind == "preview" || (Kind is "dialogue" or "text_pause" && IsSkippable);
    public string? EndAction { get; init; }
    public string? EndScreen { get; init; }
    public static StorySnapshot Empty { get; } = new("idle", "", "", []);
    public bool Completed => Kind == "completed";

    // Keep the Graph-owned input settings behind the contract. Methods add no JSON fields.
    public bool HasTextInput() => Kind == "input" && Input != null;

    public bool ShouldFocusInput(StorySnapshot? previous) =>
        HasTextInput() && Input!.AutoFocus && (previous?.Kind != "input" ||
            previous.PresentationId != PresentationId || previous.Identity != Identity || previous.Input != Input);
}

public sealed record SceneSnapshot(string? Background, string? Character, string Position,
    string? Music, bool LoopMusic, long MusicVersion, string? Sound, long SoundVersion)
{
    public static SceneSnapshot Empty { get; } = new(null, null, "center", null, false, 0, null, 0);
    public string Title { get; init; } = "";
    public VisualMotion BackgroundMotion { get; init; } = new();
    public VisualMotion CharacterMotion { get; init; } = new();
    public VisualAnimation BackgroundAnimation { get; init; } = new();
    public VisualAnimation CharacterAnimation { get; init; } = new();
    public SceneCamera Camera { get; init; } = new();
    public SceneShake Shake { get; init; } = new();
    public SceneFlash Flash { get; init; } = new();
    public string? OverlayScreen { get; init; }
    public long ScreenVersion { get; init; }
    public double MasterVolume { get; init; } = 1;
    /// <summary>Scene override of the project FPS display preference.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? FpsVisible { get; init; }
    public ImmutableDictionary<string, string> Fonts { get; init; } = ImmutableDictionary<string, string>.Empty;
    public SceneWatermark? Watermark { get; init; }
    public bool InputVisible { get; init; }
    public SceneTimer? GlobalTimer { get; init; }
    public ImmutableArray<AudioChannelState> AudioChannels { get; init; } = [];
    /// <summary>Explicitly invoked shader paths in application order; checkpoint replay reconstructs this state.</summary>
    public ImmutableArray<string> Shaders { get; init; } = [];
    /// <summary>Execution flows that hide effects until their next shader container.</summary>
    public ImmutableArray<string> ShaderSuppressions { get; init; } = [];
    /// <summary>The foreground scene policy; the visit identifies a new call/goto, not a return to its caller.</summary>
    public SceneVisit? Scene { get; init; }
    public ImmutableArray<UiConfigurationSnapshot> UiConfigurations { get; init; } = [];
    public long UiVersion { get; init; }
    /// <summary>When true, default and custom backgrounds are hidden until a background command restores them.</summary>
    public bool BackgroundsCleared { get; init; }
    /// <summary>Opacity of the explicitly shown screen.</summary>
    public double ScreenOpacity { get; init; } = 1;
    /// <summary>Main places the screen with scene visuals; overlay places it above gameplay UI.</summary>
    public string ScreenLayer { get; init; } = "overlay";
    /// <summary>Text resolved from state when a show-screen block executes; shared by game and preview.</summary>
    public ImmutableDictionary<string, string> ScreenTexts { get; init; } = ImmutableDictionary<string, string>.Empty;
}

public sealed record SceneVisit(string File, string Function, long Visit, SceneSettingsSnapshot Settings)
{
    public bool Exited { get; init; }
    public long LastVisit { get; init; }
}

public sealed record UiConfigurationSnapshot(string Target, GameplayStyleData Style);
public sealed record TransitionSnapshot(string Kind = "none", double Duration = 1, string? Shader = null);

public sealed record SceneSettingsSnapshot
{
    public string Name { get; init; } = "";
    public int? WindowWidth { get; init; }
    public int? WindowHeight { get; init; }
    public string? Music { get; init; }
    public bool LoopMusic { get; init; } = true;
    public int? MusicVolume { get; init; }
    public bool StopMusicOnExit { get; init; }
    public TransitionSnapshot EntryTransition { get; init; } = new();
    public TransitionSnapshot ExitTransition { get; init; } = new();
    public bool AllowSaves { get; init; } = true;
    public bool AllowAutosave { get; init; } = true;
    public bool CheckpointOnEntry { get; init; }
    public required JsonElement InitialState { get; init; }
    public int? MaxCallDepth { get; init; }
    public bool AllowTriggers { get; init; } = true;
    public string EffectsQuality { get; init; } = "high";
    public bool PostProcessing { get; init; } = true;
    /// <summary>Bypasses all project shaders for this scene without changing its authored files.</summary>
    public bool HideShaders { get; init; }
}

public sealed record SessionCheckpoint(int Version, string ProjectPath, string Fingerprint, int Seed,
    ImmutableArray<StoryAction> History, StorySnapshot Frame, JsonElement State)
{
    /// <summary>Optional bounded previous positions; each retains its full replay log.</summary>
    public ImmutableArray<SessionCheckpoint>? Rollback { get; init; }
    /// <summary>Independent named lists, including empty lists; absent in legacy checkpoints.</summary>
    public JsonElement? Lists { get; init; }
    /// <summary>Recorded results of system commands used during deterministic replay.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ImmutableArray<SystemReplayEntry>? SystemResults { get; init; }
    /// <summary>Active play time accumulated in this timeline.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double PlayedSeconds { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? InitialDialogueSpeed { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DialogueJournalSnapshot? DialogueJournal { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public DialogueJournalPosition? DialoguePosition { get; init; }
}

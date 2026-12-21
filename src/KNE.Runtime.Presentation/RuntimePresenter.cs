// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;

namespace KNE;

/// <summary>Logical dimensions and scale are supplied by the surface, never queried from an OS window.</summary>
public readonly record struct PresentationArea(string Language, double Width, double Height, double Scale = 1);

public sealed record PresentedAnswer(int Index, ChoiceOptionState Option)
{
    public SessionCommand.Choose? Select() => Option.IsEnabled ? new(Index) : null;
}

/// <summary>Durable data only. Placement, alignment and the authoritative timer stay on Snapshot.Story.</summary>
public sealed record PresentedState(long Generation, long Version, RuntimeSnapshot Snapshot,
    PresentationArea Area, ImmutableArray<PresentedAnswer> Answers)
{
    public bool ReturnToMenu => Snapshot.Story is { Completed: true, EndAction: "menu" };
    public bool ShowDialogue => Snapshot.Story.Kind is "dialogue" or "choice" or "input";
    public bool ShowInput => Snapshot.Story.HasTextInput();

    // Elapsed is measured from the confirmed reveal sample, not the previous paint.
    // The host can pause the clock and keep an unfinished draft without a game turn.
    public PresentationFrame Frame(TimeSpan elapsed, string draft = "", bool inTransition = false)
    {
        var story = Snapshot.Story;
        int? visible = story.VisibleSuffix ?? story.VisiblePrefix;
        if (visible is int count && story.Reveal is { } reveal && story.RemainingSeconds is double remaining)
            visible = Math.Max(count, reveal.VisibleAt(remaining - elapsed.TotalSeconds));
        return new(elapsed, visible, ShowInput ? draft : "", inTransition);
    }
}

public readonly record struct PresentationFrame(TimeSpan Elapsed, int? VisibleCharacters, string Draft, bool InTransition);

/// <summary>Apply these requests once, separately from repainting the durable state.</summary>
[Flags]
public enum PresentationEffects { None = 0, Clear = 1, SyncAudio = 2, SyncScreen = 4, FocusInput = 8 }

public readonly record struct PresentationUpdate(PresentedState State, PresentationEffects Effects);

/// <summary>
/// One receiver per surface, called serially by its owner. Capture the generation before awaiting a
/// command and read Snapshot only after it succeeds, before releasing the session's operation gate.
/// </summary>
public sealed class RuntimePresenter
{
    private long generation;
    public PresentedState? Current { get; private set; }

    /// <summary>Invalidate outstanding replies immediately, including while waiting for the first new state.</summary>
    public long BeginSession()
    {
        Current = null;
        return ++generation;
    }

    /// <summary>A version identifies one immutable publication. Null rejects an obsolete response.</summary>
    public PresentationUpdate? Apply(long session, long version, RuntimeSnapshot snapshot, PresentationArea area)
    {
        var previous = Current;
        if (session != generation || generation == 0 || previous?.Version > version) return null;
        if (previous?.Version == version)
        {
            // A resize or language change cannot re-deliver an event or replace game state.
            if (!ReferenceEquals(snapshot, previous.Snapshot))
                throw new ArgumentException("A version cannot identify two snapshots.", nameof(version));
            if (previous.Area != area) Current = previous with { Area = area };
            return new(Current!, PresentationEffects.None);
        }

        var prior = previous?.Snapshot;
        var story = snapshot.Story;
        var answers = prior != null && SameAnswers(prior.Story, story)
            ? previous!.Answers : ProjectAnswers(story);
        var next = new PresentedState(session, version, snapshot, area, answers);
        var effects = Changes(prior, next);
        Current = next;
        return new(next, effects);
    }

    private static bool SameAnswers(StorySnapshot previous, StorySnapshot story)
    {
        if (ReferenceEquals(previous, story)) return true;
        if (previous.Kind != story.Kind) return false;
        if (story.Kind != "choice") return true;
        // A timer tick can arrive with freshly decoded but otherwise identical arrays.
        return previous.Options.SequenceEqual(story.Options) &&
            (previous.ChoiceOptions == story.ChoiceOptions ||
             previous.ChoiceOptions is { } before && story.ChoiceOptions is { } after && before.SequenceEqual(after));
    }

    private static ImmutableArray<PresentedAnswer> ProjectAnswers(StorySnapshot story)
    {
        if (story.Kind != "choice") return [];
        var answers = ImmutableArray.CreateBuilder<PresentedAnswer>(story.Options.Length);
        for (int i = 0; i < story.Options.Length; i++)
        {
            // Empty and locked answers still occupy their original one-based command index.
            var option = story.ChoiceOptions is { } options && i < options.Length
                ? options[i] : new ChoiceOptionState(story.Options[i], true);
            answers.Add(new(i + 1, option));
        }
        return answers.MoveToImmutable();
    }

    private static PresentationEffects Changes(RuntimeSnapshot? prior, PresentedState next)
    {
        var effects = prior == null ? PresentationEffects.Clear : PresentationEffects.None;
        if (next.ReturnToMenu)
            return prior?.Story is { Completed: true, EndAction: "menu" } ? PresentationEffects.None : PresentationEffects.Clear;

        var story = next.Snapshot.Story;
        if (story.ShouldFocusInput(prior?.Story))
            effects |= PresentationEffects.FocusInput;

        // A worker may rehydrate identical records on every tick. Compare channel versions and
        // values, not the identity of the transport array. Sync reconciles channels, not a Play call.
        var old = prior?.Story is { Completed: true, EndAction: "menu" }
            ? SceneSnapshot.Empty : prior?.Visuals ?? SceneSnapshot.Empty;
        var scene = next.Snapshot.Visuals;
        if (!ReferenceEquals(old, scene))
        {
            if (old.MusicVersion != scene.MusicVersion || old.SoundVersion != scene.SoundVersion ||
                old.Music != scene.Music || old.LoopMusic != scene.LoopMusic || old.Sound != scene.Sound ||
                old.MasterVolume != scene.MasterVolume || !old.AudioChannels.SequenceEqual(scene.AudioChannels))
                effects |= PresentationEffects.SyncAudio;
            if (old.ScreenVersion != scene.ScreenVersion || old.OverlayScreen != scene.OverlayScreen)
                effects |= PresentationEffects.SyncScreen;
        }
        return effects;
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;

namespace KNE;

// Adapters own the wrapped session. The current player still uses its worker directly,
// so the transitional projections do not add a second copy to the normal IPC path.
internal static class SessionAdapters
{
    internal static IRuntimeSession AsRuntimeSession(this IGameSession source) => new Portable(source);
    internal static IGameSession AsGameSession(this IRuntimeSession source) => new Host(source);

    private sealed class Portable(IGameSession source) : IRuntimeSession, IRuntimePluginInput
    {
        private RuntimeSnapshot? published;
        private StoryFrame? story;
        private SceneVisuals? visuals;
        private DialogueJournalSnapshot? journal;
        private JsonElement variables;

        public RuntimeSnapshot Snapshot
        {
            get
            {
                // Publishers replace these records independently. A timer can change the
                // frame without touching the scene or the entire dialogue history.
                var frame = source.Story;
                var scene = source.Visuals;
                var log = source.DialogueJournal;
                var state = source.Variables;
                var screens = source.PluginScreens;
                var window = source.WindowSettings;
                var prior = published;
                bool sameStory = prior != null && ReferenceEquals(story, frame);
                bool sameScene = prior != null && ReferenceEquals(visuals, scene);
                bool sameLog = prior != null && ReferenceEquals(journal, log);
                bool sameState = prior != null && variables.Equals(state);
                bool sameScreens = prior != null && prior.PluginScreens.SequenceEqual(screens);
                if (sameStory && sameScene && sameLog && sameState && sameScreens && prior!.Window == window)
                    return prior;

                var next = new RuntimeSnapshot(window,
                    sameStory ? prior!.Story : SessionProjection.ToPortable(source is LuaRuntime lua ? lua.DisplayStory : frame),
                    sameScene ? prior!.Visuals : SessionProjection.ToPortable(scene),
                    sameLog ? prior!.DialogueJournal : SessionProjection.Own(log),
                    sameState ? prior!.Variables : SessionProjection.Own(state))
                {
                    PluginScreens = sameScreens ? prior!.PluginScreens : screens.ToImmutableArray()
                };
                (story, visuals, journal, variables) = (frame, scene, log, state);
                return published = next;
            }
        }

        public Task ExecuteAsync(SessionCommand command, CancellationToken token) => command switch
        {
            SessionCommand.Start => source.StartAsync(token),
            SessionCommand.Advance => source.AdvanceAsync(token),
            SessionCommand.Choose choice => source.ChooseAsync(choice.Option, token),
            SessionCommand.Submit input => source.SubmitInputAsync(input.Text, input.Cancel, token),
            SessionCommand.Tick tick => source.TickAsync(tick.Seconds, token),
            SessionCommand.Trigger signal => source.TriggerAsync(new(signal.Kind, signal.Keys, signal.Button,
                signal.X, signal.Y, signal.PreviousX, signal.PreviousY, signal.Elapsed), token),
            SessionCommand.Process process => source.ProcessCommandAsync(process.Command, token),
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };

        public async Task<SessionCheckpoint> GetCheckpointAsync(CancellationToken token) =>
            SessionProjection.ToPortable(await source.GetCheckpointAsync(token).ConfigureAwait(false));

        public async Task<SessionCheckpoint> CaptureCheckpointAsync(CancellationToken token) =>
            SessionProjection.ToPortable(await source.CaptureCheckpointAsync(token).ConfigureAwait(false));

        public Task RestoreAsync(SessionCheckpoint checkpoint, CancellationToken token) =>
            source.RestoreAsync(SessionProjection.ToHost(checkpoint), token);

        public Task<bool> InterceptInputAsync(PluginInput input, CancellationToken token) =>
            source.InterceptInputAsync(input, token);

        public Task NotifyPluginInputAsync(PluginInput input, CancellationToken token) =>
            source.NotifyPluginInputAsync(input, token);

        public ValueTask DisposeAsync() => source.DisposeAsync();
    }

    private sealed class Host(IRuntimeSession source) : IGameSession, ISessionOpening
    {
        private StorySnapshot? story;
        private StoryFrame? frame;
        private SceneSnapshot? scene;
        private SceneVisuals? visuals;

        public RuntimeWindowSettings WindowSettings => source.Snapshot.Window;
        public DialogueJournalSnapshot? DialogueJournal => source.Snapshot.DialogueJournal;
        public JsonElement Variables => source.Snapshot.Variables;
        public IReadOnlyList<string> PluginScreens => source.Snapshot.PluginScreens;

        public StoryFrame Story
        {
            get
            {
                var current = source.Snapshot.Story;
                if (!ReferenceEquals(current, story))
                    (story, frame) = (current, SessionProjection.ToHost(current));
                return frame!;
            }
        }

        public SceneVisuals Visuals
        {
            get
            {
                var current = source.Snapshot.Visuals;
                if (!ReferenceEquals(current, scene))
                    (scene, visuals) = (current, SessionProjection.ToHost(current));
                return visuals!;
            }
        }

        // A ready-to-run portable session has no worker bootstrap or file request.
        // Keep this window-specific handshake outside the command interface.
        public Task<ProjectOpening> InspectOpeningAsync(CancellationToken token) => Task.FromResult(new ProjectOpening("main", false));
        public Task PrepareOpeningAsync(CancellationToken token) => Task.CompletedTask;
        public void ConfigureDialogue(int speed, string? language) { }
        public Task StartPreMenuAsync(CancellationToken token) => StartAsync(token);

        public Task StartAsync(CancellationToken token) => source.ExecuteAsync(new SessionCommand.Start(), token);
        public Task AdvanceAsync(CancellationToken token) => source.ExecuteAsync(new SessionCommand.Advance(), token);
        public Task ChooseAsync(int option, CancellationToken token) => source.ExecuteAsync(new SessionCommand.Choose(option), token);
        public Task SubmitInputAsync(string text, bool cancel, CancellationToken token) =>
            source.ExecuteAsync(new SessionCommand.Submit(text, cancel), token);
        public Task TickAsync(double seconds, CancellationToken token) => source.ExecuteAsync(new SessionCommand.Tick(seconds), token);
        public Task TriggerAsync(TriggerSignal signal, CancellationToken token) =>
            source.ExecuteAsync(new SessionCommand.Trigger(signal.Kind, signal.Keys, signal.Button,
                signal.X, signal.Y, signal.PreviousX, signal.PreviousY, signal.Elapsed), token);
        public Task ProcessCommandAsync(string command, CancellationToken token) =>
            source.ExecuteAsync(new SessionCommand.Process(command), token);

        public async Task<GameCheckpoint> GetCheckpointAsync(CancellationToken token) =>
            SessionProjection.ToHost(await source.GetCheckpointAsync(token).ConfigureAwait(false));

        public async Task<GameCheckpoint> CaptureCheckpointAsync(CancellationToken token) =>
            SessionProjection.ToHost(await source.CaptureCheckpointAsync(token).ConfigureAwait(false));

        public Task RestoreAsync(GameCheckpoint checkpoint, CancellationToken token) =>
            source.RestoreAsync(SessionProjection.ToPortable(checkpoint), token);

        public Task<bool> InterceptInputAsync(PluginInput input, CancellationToken token) =>
            source is IRuntimePluginInput plugins ? plugins.InterceptInputAsync(input, token) : Task.FromResult(false);

        public Task NotifyPluginInputAsync(PluginInput input, CancellationToken token) =>
            source is IRuntimePluginInput plugins ? plugins.NotifyPluginInputAsync(input, token) : Task.CompletedTask;

        public ValueTask DisposeAsync() => source.DisposeAsync();
    }
}

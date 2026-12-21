// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace KNE;

public sealed record GameCheckpoint(int Version, string ProjectPath, string Fingerprint, int Seed,
    IReadOnlyList<StoryAction> History, StoryFrame Frame, JsonElement State)
{
    /// <summary>Optional bounded previous positions; each retains its full replay log.</summary>
    public IReadOnlyList<GameCheckpoint>? Rollback { get; init; }
    /// <summary>Independent named lists, including empty lists; absent in legacy checkpoints.</summary>
    public JsonElement? Lists { get; init; }
    /// <summary>Recorded results of system commands used during deterministic replay.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SystemReplayEntry>? SystemResults { get; init; }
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

public interface IGameSession : IAsyncDisposable
{
    IReadOnlyList<string> PluginScreens => [];
    DialogueJournalSnapshot? DialogueJournal => null;
    JsonElement Variables => default;
    Task<bool> InterceptInputAsync(PluginInput input, CancellationToken cancellationToken = default) => Task.FromResult(false);
    Task NotifyPluginInputAsync(PluginInput input, CancellationToken cancellationToken = default) => Task.CompletedTask;
    RuntimeWindowSettings WindowSettings { get; }
    StoryFrame Story { get; }
    SceneVisuals Visuals { get; }
    double LogicMilliseconds => 0;
    Task StartAsync(CancellationToken cancellationToken = default);
    Task AdvanceAsync(CancellationToken cancellationToken = default);
    Task ChooseAsync(int option, CancellationToken cancellationToken = default);
    Task SubmitInputAsync(string text, bool cancel = false, CancellationToken cancellationToken = default) =>
        Task.FromException(new InvalidOperationException("Сессия не поддерживает ввод текста."));
    Task TickAsync(double seconds, CancellationToken cancellationToken = default) => Task.CompletedTask;
    Task TriggerAsync(TriggerSignal signal, CancellationToken cancellationToken = default) => Task.CompletedTask;
    Task ProcessCommandAsync(string command, CancellationToken cancellationToken = default);
    Task<GameCheckpoint> GetCheckpointAsync(CancellationToken cancellationToken = default);
    /// <summary>Captures a rollback position without publishing save lifecycle events.</summary>
    Task<GameCheckpoint> CaptureCheckpointAsync(CancellationToken cancellationToken = default) => GetCheckpointAsync(cancellationToken);
    Task RestoreAsync(GameCheckpoint checkpoint, CancellationToken cancellationToken = default);
}

/// <summary>Atomic named save slots inside the project, with non-destructive import of legacy profile slots.</summary>
public sealed class GameSaveStore
{
    internal static SlotCodec<GameCheckpoint> Codec { get; } = new(static point => new(
        point.Version, point.ProjectPath, point.Fingerprint, point.History?.Count, point.Frame?.Speaker,
        point.Frame?.Text, point.Frame?.Options, point.State, point.Rollback, point.DialogueJournal, point.DialoguePosition));

    private readonly SlotStore<GameCheckpoint> slots;
    public string DirectoryPath => slots.DirectoryPath;
    internal string? LegacyImportError { get; }

    public GameSaveStore(string projectPath, string? storageDirectory = null, string? legacyDirectory = null)
    {
        string directory = storageDirectory ?? PerformanceSettingsStore.LoadProject(projectPath).ResolveSavesPath(projectPath);
        slots = new(projectPath, directory, Codec);
        if (legacyDirectory != null || storageDirectory == null)
        {
            try { slots.ImportIfNeeded(legacyDirectory ?? LegacyDirectory(projectPath)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                LegacyImportError = error.Message;
            }
        }
    }

    /// <summary>Locates save slots created by versions that stored progress in the user profile.</summary>
    public static string LegacyDirectory(string projectPath)
    {
        string identity = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(PathSafety.NormalizeDirectory(projectPath).ToUpperInvariant())))[..24];
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KNE", "saves", identity);
    }

    public void ImportLegacySlots(string source) => slots.ImportLegacySlots(source);
    public string SlotPath(string slot) => slots.SlotPath(slot);
    public bool Exists(string slot) => slots.Exists(slot);
    public void Delete(string slot) => slots.Delete(slot);
    public Task<int> DeleteAllProgressAsync(CancellationToken token = default) => slots.DeleteAllProgressAsync(token);

    public async Task<IReadOnlyList<GameSaveEntry>> ListAsync(CancellationToken token = default)
    {
        var entries = await slots.ListAsync(token).ConfigureAwait(false);
        return entries.Select(e => new GameSaveEntry(e.Slot, e.ModifiedUtc, e.Preview, e.Damaged)).ToArray();
    }

    public Task SaveAsync(string slot, GameCheckpoint checkpoint, CancellationToken cancellationToken = default) =>
        slots.SaveAsync(slot, checkpoint, cancellationToken);

    public Task<GameCheckpoint> LoadAsync(string slot, CancellationToken cancellationToken = default) =>
        slots.LoadAsync(slot, cancellationToken);
}

/// <summary>Metadata shown in the save selection screen.</summary>
public sealed record GameSaveEntry(string Slot, DateTime ModifiedUtc, string Preview, bool Damaged)
{
    public string ModifiedLabel => ModifiedUtc.ToLocalTime().ToString("g");
    public override string ToString() => $"{Slot} · {ModifiedUtc.ToLocalTime():g} · {Preview}";
}

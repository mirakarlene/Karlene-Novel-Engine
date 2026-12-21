// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;

namespace KNE;

public sealed record SystemCall(string Operation, JsonElement Arguments);
public sealed record SystemReply(JsonElement Value, string? Error = null)
{
    public static SystemReply From<T>(T value) => new(JsonSerializer.SerializeToElement(value));
    public static SystemReply Failure(string error) => new(JsonSerializer.SerializeToElement<object?>(null), error);
}

public sealed record ProjectOpening(string EntryPath, bool UsesFiles);

// Serialize the host's exact payload types directly. A second JSON envelope or
// a projection through JsonElement would duplicate large snapshots on every tick.
public static partial class WorkerProtocol<TCheckpoint, TDraft, TSnapshot, TReport, TTiming>
    where TCheckpoint : class where TDraft : class where TSnapshot : class where TReport : class where TTiming : class
{
    public sealed record WorkerRequest(long Id, string Command, int Option = 0, string? Text = null, TCheckpoint? Checkpoint = null,
        TDraft? EditorSource = null, double Seconds = 0, bool Cancel = false, string[]? ApplicationPlugins = null,
        SystemReply? SystemReply = null, double PlayedSeconds = 0, int? DialogueSpeed = null, bool ConfirmedDialogueSpeed = false, string? Language = null,
        string? PluginSandboxMode = null, string[]? DisabledApplicationPlugins = null, bool TraceStartup = false);

    public sealed record WorkerMessage(string Type, long Id = 0, string? Text = null, TSnapshot? Snapshot = null,
        TCheckpoint? Checkpoint = null, string? Error = null, string? ErrorType = null, TReport? Report = null, bool InputHandled = false,
        SystemCall? SystemCall = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        DialogueJournalSnapshot? DialogueJournal = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        ProjectOpening? Opening = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        TTiming[]? StartupTimings = null);

    public static string EncodeRequest(WorkerRequest request) => JsonSerializer.Serialize(request);
    public static string EncodeMessage(WorkerMessage message) => JsonSerializer.Serialize(message);
    public static WorkerRequest DecodeRequest(string line) => JsonSerializer.Deserialize<WorkerRequest>(line)
        ?? throw new InvalidDataException("Пустой запрос рабочего процесса.");
    public static WorkerMessage DecodeMessage(string line) => JsonSerializer.Deserialize<WorkerMessage>(line)
        ?? throw new InvalidDataException("Некорректный ответ Lua.");
}

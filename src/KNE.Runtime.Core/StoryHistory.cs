// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text.Json;

namespace KNE;

public enum StoryExecutionMode { Live, Replay }

/// <summary>One synchronous turn under the session owner's serialization and time budget.</summary>
public interface IStoryExecutor
{
    string FrameSignature { get; }
    bool TimedOut { get; }
    void Start();
    bool Execute(StoryAction action, StoryExecutionMode mode, PluginInput? liveInput);
    SystemReplayEntry CallSystem(string operation, JsonElement arguments);
}

/// <summary>Orders turns and owns the replay logs, without retaining a VM or a copy of the scene.</summary>
public sealed class StoryHistory(IStoryExecutor executor)
{
    public const int MaximumActions = SessionStateRules.MaximumActions;
    public const int MaximumSystemResults = 4096;
    private readonly List<StoryAction> actions = [];
    private readonly List<SystemReplayEntry> results = [];
    private int resultCharacters;
    private IReadOnlyList<SystemReplayEntry>? replay;
    private int nextResult;
    private bool mismatch;

    public bool IsReplaying => replay != null;
    public int Count => actions.Count;
    public StoryAction[] Snapshot() => actions.ToArray();
    public SystemReplayEntry[]? SystemResults() => results.Count == 0 ? null : results.ToArray();

    public void Start() => executor.Start();

    public bool Execute(string kind, int option = 0, string? command = null, bool cancel = false,
        PluginInput? input = null, bool record = true)
    {
        if (IsReplaying) throw new InvalidOperationException("Во время повтора нельзя выполнять новую команду.");
        var action = new StoryAction(kind, executor.FrameSignature, option, command, cancel);
        bool handled = executor.Execute(action, StoryExecutionMode.Live, input);
        // Only a completed turn enters history. Plugins can change Handled during the call.
        if (record)
            actions.Add(input == null ? action : action with { Command = JsonSerializer.Serialize(input) });
        return handled;
    }

    public SystemReplayEntry CallSystem(string operation, JsonElement arguments)
    {
        if (replay != null)
        {
            if (nextResult >= replay.Count || replay[nextResult] is not { } entry ||
                entry.Operation != operation || !JsonElement.DeepEquals(entry.Arguments, arguments))
            {
                // Script bindings can translate this exception to an error value. The
                // final consistency check must still fail, even after an extra call.
                mismatch = true;
                throw new InvalidDataException("Последовательность системных команд не совпадает с сохранением.");
            }
            nextResult++;
            return entry;
        }

        int length = arguments.GetRawText().Length;
        if (results.Count >= MaximumSystemResults || resultCharacters + length > 4_000_000)
            throw new InvalidDataException("Журнал системных команд заполнен.");
        var result = executor.CallSystem(operation, arguments);
        resultCharacters += length + result.Value.GetRawText().Length;
        results.Add(result);
        return result;
    }

    public int? Replay(IReadOnlyList<StoryAction> steps, IReadOnlyList<SystemReplayEntry>? savedResults,
        string finalSignature, int? initialSpeed, Action restoreState, CancellationToken token = default)
    {
        if (IsReplaying) throw new InvalidOperationException("Повтор уже выполняется.");
        if (steps.Count > MaximumActions || savedResults is { Count: > MaximumSystemResults })
            throw new InvalidDataException("История игры слишком длинная для сохранения.");
        token.ThrowIfCancellationRequested();
        actions.Clear();
        results.Clear();
        resultCharacters = nextResult = 0;
        mismatch = false;
        // Even an empty log switches system calls into replay mode before initialization.
        replay = savedResults ?? [];
        try
        {
            executor.Start();
            int? speed = initialSpeed;
            foreach (var action in steps)
            {
                token.ThrowIfCancellationRequested();
                if (executor.TimedOut) throw new TimeoutException("Превышено время восстановления игры.");
                if (action == null || action.ExpectedFrame != executor.FrameSignature)
                    throw new InvalidDataException("Сценарий изменился или недетерминирован: позиция сохранения не совпадает.");
                executor.Execute(action, StoryExecutionMode.Replay, null);
                if (action.Kind == "text_speed") speed = action.Option;
            }

            token.ThrowIfCancellationRequested();
            if (executor.FrameSignature != finalSignature)
                throw new InvalidDataException("Реплика сохранения не совпадает со сценарием.");
            if (mismatch || nextResult != replay.Count)
                throw new InvalidDataException("Журнал системных команд не совпадает с сохранением.");

            // Lua tables and the journal are restored only at a verified position.
            restoreState();
            actions.AddRange(steps);
            results.AddRange(replay);
            resultCharacters = results.Sum(item => item.Arguments.GetRawText().Length + item.Value.GetRawText().Length);
            return speed;
        }
        finally { replay = null; }
    }
}

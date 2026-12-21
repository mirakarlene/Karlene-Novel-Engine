// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

// v1 uses the host's GameCheckpoint. Retain its identity and payload without
// projecting an entire portable scene every time the player advances.
internal sealed class GameRollbackHistory(int depth)
{
    private readonly GameRollbackHistory<GameCheckpoint> positions =
        new(depth, static point => point with { Rollback = null, DialogueJournal = null });

    internal int Count => positions.Count;
    internal void Clear() => positions.Clear();
    internal void Push(GameCheckpoint previous) => positions.Push(previous);
    internal GameCheckpoint Peek() => positions.Peek();
    internal void Pop() => positions.Pop();
    internal GameCheckpoint Attach(GameCheckpoint current) => current with { Rollback = positions.Snapshot() };

    internal void Restore(GameCheckpoint current)
    {
        Validate(current);
        positions.Restore(current.Rollback);
    }

    internal static void Validate(GameCheckpoint current) => GameSaveStore.Codec.ValidateRollback(current);
}

// Read the current project settings at the time of the completed action.
internal static class ProjectAutosave
{
    internal static bool Completed(this GameAutosavePolicy policy, GameDefaults settings, string previousKind) =>
        policy.Completed(settings.AutoSave, settings.AutoSaveInterval, settings.AutoSaveActions, previousKind);
}

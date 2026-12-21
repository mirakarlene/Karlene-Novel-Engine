// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;

namespace KNE;

// One budget per serialized turn, including all its nested coroutines.
public sealed class LuaExecutionBudget
{
    private long deadline;
    public CancellationToken Token { get; private set; }

    public void Begin(TimeSpan limit, CancellationToken token)
    {
        Token = token;
        deadline = Stopwatch.GetTimestamp() + (long)(limit.TotalSeconds * Stopwatch.Frequency);
    }

    public void ExcludeWait(long ticks) => deadline += ticks;
    public bool ShouldStop() => Token.IsCancellationRequested || Stopwatch.GetTimestamp() >= deadline;

    public void Check()
    {
        Token.ThrowIfCancellationRequested();
        if (ShouldStop()) throw new TimeoutException("Превышено время выполнения сценария.");
    }

    public TimeoutException TranslateStop(Exception error)
    {
        if (Token.IsCancellationRequested)
            throw new OperationCanceledException("Выполнение остановлено.", error, Token);
        return new TimeoutException("Превышено время выполнения сценария.", error);
    }
}

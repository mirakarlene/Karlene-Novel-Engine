// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Commands issued by the player. StoryAction remains the recorded replay format.</summary>
public abstract record SessionCommand
{
    private SessionCommand() { }

    public sealed record Start : SessionCommand;
    public sealed record Advance : SessionCommand;
    public sealed record Choose(int Option) : SessionCommand;
    public sealed record Submit(string Text, bool Cancel = false) : SessionCommand;
    public sealed record Tick(double Seconds) : SessionCommand;
    public sealed record Trigger(string Kind, string Keys = "", string Button = "", double X = 0, double Y = 0,
        double? PreviousX = null, double? PreviousY = null, double? Elapsed = null) : SessionCommand;
    public sealed record Process(string Command) : SessionCommand;
}

/// <summary>
/// One owner serializes commands and reads the last completed state. Published values must
/// outlive the next command and any temporary JSON document used to receive them.
/// </summary>
public interface IRuntimeSession : IAsyncDisposable
{
    RuntimeSnapshot Snapshot { get; }
    Task ExecuteAsync(SessionCommand command, CancellationToken token = default);
    Task<SessionCheckpoint> GetCheckpointAsync(CancellationToken token = default);
    // Capture is for rollback. Sessions with save hooks must bypass them here.
    Task<SessionCheckpoint> CaptureCheckpointAsync(CancellationToken token = default) => GetCheckpointAsync(token);
    Task RestoreAsync(SessionCheckpoint checkpoint, CancellationToken token = default);
}

/// <summary>Optional plugin capability. The mutable event is never retained in a snapshot.</summary>
public interface IRuntimePluginInput
{
    Task<bool> InterceptInputAsync(PluginInput input, CancellationToken token = default);
    Task NotifyPluginInputAsync(PluginInput input, CancellationToken token = default);
}

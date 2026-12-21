// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using KNE;

namespace KNE.Tests.Phase3;

// Compiled verbatim by both the window test and the isolated net11.0 consumer.
internal sealed class DeterministicSession : IRuntimeSession
{
    internal int Disposals { get; private set; }
    internal int Saves { get; private set; }
    internal SessionCommand? LastCommand { get; private set; }
    public RuntimeSnapshot Snapshot { get; private set; } = new(
        new("Test", 1280, 720, "#000000"), StorySnapshot.Empty, SceneSnapshot.Empty);

    public Task ExecuteAsync(SessionCommand command, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        LastCommand = command;
        if (command is SessionCommand.Start or SessionCommand.Advance)
        {
            string text = command is SessionCommand.Start ? "First" : "Next";
            Snapshot = Snapshot with
            {
                Story = new StorySnapshot("dialogue", "Mira", text, []) { Character = new CharacterData { Name = "Mira" } }
            };
        }
        return Task.CompletedTask;
    }

    public Task<SessionCheckpoint> CaptureCheckpointAsync(CancellationToken token) =>
        Task.FromResult(new SessionCheckpoint(1, "test", "fixture", 42, [], Snapshot.Story, JsonSerializer.SerializeToElement(new { })));

    public Task<SessionCheckpoint> GetCheckpointAsync(CancellationToken token)
    {
        Saves++;
        return CaptureCheckpointAsync(token);
    }

    public Task RestoreAsync(SessionCheckpoint checkpoint, CancellationToken token)
    {
        Snapshot = Snapshot with { Story = checkpoint.Frame };
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        Disposals++;
        return ValueTask.CompletedTask;
    }
}

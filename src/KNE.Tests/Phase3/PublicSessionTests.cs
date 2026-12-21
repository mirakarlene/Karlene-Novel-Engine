// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase3;

public sealed class PublicSessionTests
{
    // Exercise the same route at the consumer boundary as well as over raw IPC.
    // The local VM supports restore but does not have a separate worker lifetime.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task B_ActionSequence(bool local, bool portable = false)
    {
        using var copy = new CompatibilityProject("B");
        var project = await copy.LoadAsync();
        var trace = new SessionTrace(local ? "B-local" : "B-client", copy.Root);
        var store = new GameSaveStore(copy.Root);
        var host = new GameSystemServices(project, store);
        var initial = await SessionTests.Initial(project);
        var history = new GameRollbackHistory(4);
        var effects = new List<SystemCall>();
        Task<SystemReply> Invoke(SystemCall call, CancellationToken token)
        {
            effects.Add(call);
            return host.InvokeAsync(call, token);
        }
        IGameSession Open() => portable ? Create().AsRuntimeSession().AsGameSession() : Create();
        IGameSession Create() => local
            ? new LuaRuntime(project, _ => { }, interactive: true) { SystemHost = Invoke }
            : new ProcessGameSession(project, _ => { }) { SystemHost = Invoke, PlayClock = () => 0 };

        IGameSession? session = null;
        GameCheckpoint? saved = null;
        try
        {
            foreach (string step in SessionTests.Actions("B"))
            {
                session ??= Open();
                var parts = step.Split(' ', 2);
                effects.Clear();
                GameCheckpoint? position = null;
                switch (parts[0])
                {
                    case "initial": await session.RestoreAsync(initial); break;
                    case "tick": await session.TickAsync(double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture)); break;
                    case "choose": await session.ChooseAsync(int.Parse(parts[1])); break;
                    case "capture": history.Push(position = await session.CaptureCheckpointAsync()); break;
                    case "input": await session.SubmitInputAsync(parts[1]); break;
                    case "checkpoint": saved = position = await session.GetCheckpointAsync(); break;
                    case "save": await store.SaveAsync("play", history.Attach(saved!)); break;
                    case "advance": await session.AdvanceAsync(); break;
                    case "close":
                        await session.DisposeAsync();
                        session = null;
                        trace.Record(step, null);
                        continue;
                    case "load":
                        position = await store.LoadAsync("play");
                        history.Restore(position);
                        await session.RestoreAsync(position);
                        break;
                    case "rollback":
                        await session.RestoreAsync(history.Peek());
                        history.Pop();
                        break;
                    default: throw new InvalidDataException(step);
                }
                if (parts[0] == "input") Assert.Equal("persistent_set", Assert.Single(effects).Operation);
                else Assert.Empty(effects);
                trace.Record(step, JsonSerializer.SerializeToNode(new
                {
                    session.Story, session.Visuals, session.WindowSettings, session.DialogueJournal,
                    position, effects, last = new PersistentGameStore(store.DirectoryPath).Get("last")
                }));
            }
        }
        finally
        {
            if (session != null) await session.DisposeAsync();
        }
        trace.Verify();
    }
}

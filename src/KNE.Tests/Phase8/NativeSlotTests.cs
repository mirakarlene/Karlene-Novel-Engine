// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;
using Protocol = KNE.WorkerProtocol<KNE.SessionCheckpoint, object, KNE.RuntimeSnapshot, object, object>;

namespace KNE.Tests.Phase8;

public sealed class NativeSlotTests
{
    private sealed class NativeFactAttribute : FactAttribute
    {
        public NativeFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("KNE_NATIVE_SLOT_PROBE")))
                Skip = "Run VerifyGame.ps1 with the native publication.";
        }
    }

    [NativeFact]
    public async Task ExchangeWithPublishedWorker()
    {
        string? exe = Environment.GetEnvironmentVariable("KNE_NATIVE_SLOT_PROBE");
        using var copy = new CompatibilityProject("A");
        FullRoute.Prepare(copy);
        var project = await copy.LoadAsync();
        var directory = Path.Combine(copy.Root, "saves");
        var old = new GameSaveStore(copy.Root, directory);
        var slots = new SlotStore<SessionCheckpoint>(copy.Root, directory, SlotCodec.Portable);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = timeout.Token;
        int calls = 0;
        Task<SystemReply> Invoke(SystemCall call, CancellationToken _)
        {
            calls++;
            return Task.FromResult(call.Operation == "clipboard_read" ? SystemReply.From("sample") : SystemReply.From<object?>(null));
        }
        await using var runtime = new LuaRuntime(project, _ => { }, interactive: true, pluginsEnabled: true) { SystemHost = Invoke };
        await runtime.StartAsync(token);
        var start = new ProcessStartInfo(exe!)
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            ArgumentList = { "--worker", copy.Root }
        };
        using var child = Process.Start(start)!;
        var errors = child.StandardError.ReadToEndAsync(token);
        var client = new Protocol.WorkerClient(child.StandardOutput, child.StandardInput);
        long id = 0;
        Task<Protocol.WorkerMessage> Call(string command, SessionCheckpoint? point = null, int option = 0, string? text = null) =>
            client.ExchangeAsync(new(++id, command, Option: option, Checkpoint: point, Text: text), _ => { }, Invoke, token);
        try
        {
            await Call("prepare_opening");
            await Call("start");
            foreach (var step in new[] { "advance", "choose", "choose", "input", "advance", "done" })
            {
                var before = calls;
                var native = (await Call("checkpoint")).Checkpoint!;
                var legacy = await runtime.GetCheckpointAsync(token);
                Assert.Equal(legacy.Fingerprint, native.Fingerprint);
                Assert.Equal(legacy.History, native.History.ToArray());
                await old.SaveAsync("legacy", legacy, token);
                var fromLegacy = await slots.LoadAsync("legacy", token);
                // Failed restoration must leave the previous VM alive and must
                // never repeat the write to persistent or the clipboard request.
                Assert.Equal("error", (await Call("restore", fromLegacy with { Fingerprint = "changed" })).Type);
                var restored = await Call("restore", fromLegacy);
                Assert.True(restored.Type == "result", step + " " + restored.Error + " " +
                    StorySignature.For(fromLegacy.Frame) + " vs " + StorySignature.For(native.Frame));
                Assert.Equal(legacy.Frame.Text, restored.Snapshot!.Story.Text);
                await slots.SaveAsync("native", native, token);
                await runtime.RestoreAsync(await old.LoadAsync("native", token), token);
                Assert.Equal(before, calls);
                Assert.Equal(native.Frame.Text, runtime.Story.Text);
                Assert.True(JsonElement.DeepEquals(native.State, (await runtime.CaptureCheckpointAsync(token)).State));
                if (step == "done") break;
                if (step == "advance") await runtime.AdvanceAsync(token);
                if (step == "choose") await runtime.ChooseAsync(1, token);
                if (step == "input") await runtime.SubmitInputAsync("Мира", false, token);
                var reply = await Call(step, option: step == "choose" ? 1 : 0, text: step == "input" ? "Мира" : null);
                Assert.True(reply.Type == "result", reply.Error);
            }
        }
        finally
        {
            child.StandardInput.Close();
            try { await child.WaitForExitAsync(token); }
            finally { if (!child.HasExited) child.Kill(); }
        }
        Assert.True(child.ExitCode == 0, await errors);
    }
}

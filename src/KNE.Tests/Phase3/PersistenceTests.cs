// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text;
using System.Text.Json;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase3;

public sealed class PersistenceTests
{
    private static GameCheckpoint Point(string path) => new(1, path, "fixture", 7, [],
        new StoryFrame("dialogue", "Mira", "line", []), JsonSerializer.SerializeToElement(new { }));

    [Fact]
    public async Task PreviewFollowsOnlyTheCommittedSlot()
    {
        using var copy = new CompatibilityProject("B");
        var host = new GameSaveStore(copy.Root);
        var slots = new SlotStore<GameCheckpoint>(copy.Root,host.DirectoryPath,GameSaveStore.Codec);
        var point = Point(copy.Root);
        // The store checks the signature and dimensions. Full image decoding
        // belongs to the graphics client and is exercised on both backends.
        byte[] header = [137,80,78,71,13,10,26,10,0,0,0,13,73,72,68,82,0,0,1,64,0,0,0,180];
        Assert.Throws<InvalidDataException>(() => { _ = slots.SaveWithPreviewAsync("slot",point,[1]); });
        await slots.SaveWithPreviewAsync("slot",point,header);
        Assert.Equal(header,await slots.ReadPreviewAsync("slot"));
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => slots.SaveAsync("slot",point,cancelled.Token));
        Assert.Equal(header,await slots.ReadPreviewAsync("slot"));
        await slots.SaveAsync("slot",point);
        Assert.Null(await slots.ReadPreviewAsync("slot"));
        await slots.SaveWithPreviewAsync("slot",point,header);
        slots.Delete("slot");
        Assert.False(File.Exists(slots.SlotPath("slot")+".kne-preview.png"));
        await slots.SaveWithPreviewAsync("slot",point,header);
        Assert.Equal(1,await slots.DeleteAllProgressAsync());
        var sibling = slots.SlotPath("slot")+".kne-preview.png";
        Assert.False(File.Exists(sibling));

        await File.WriteAllTextAsync(sibling,"unrelated");
        await slots.SaveWithPreviewAsync("slot",point,header);
        Assert.Null(await slots.ReadPreviewAsync("slot"));
        slots.Delete("slot");
        Assert.Equal("unrelated",await File.ReadAllTextAsync(sibling));
    }

    [Fact]
    public async Task HostAndPortableCodecRoundTripTheSameV1Slot()
    {
        using var copy = new CompatibilityProject("B");
        var host = new GameSaveStore(copy.Root);
        var portable = new SlotStore<SessionCheckpoint>(copy.Root, host.DirectoryPath, SlotCodec.Portable);
        string json = CompatibilityProject.Baseline("quick.json");
        var original = GameSaveStore.Codec.Decode(json);
        await host.SaveAsync("host", original);
        var saved = await portable.LoadAsync("host");
        Assert.Equal("input", Assert.Single(saved.Rollback!.Value).Frame.Kind);
        await portable.SaveAsync("portable", saved);
        var loaded = await host.LoadAsync("portable");
        Assert.True(JsonElement.DeepEquals(JsonSerializer.SerializeToElement(original), JsonSerializer.SerializeToElement(loaded)));
        Assert.Equal(JsonSerializer.SerializeToUtf8Bytes(original, ProjectConfiguration.JsonOptions),
            await File.ReadAllBytesAsync(host.SlotPath("host")));
        Assert.Equal(await File.ReadAllBytesAsync(host.SlotPath("host")), await File.ReadAllBytesAsync(host.SlotPath("portable")));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task SlotLimitCountsEncodedBytesAndKeepsTheOldFile(int offset)
    {
        using var copy = new CompatibilityProject("B");
        var store = new GameSaveStore(copy.Root);
        var point = Point(copy.Root);
        await store.SaveAsync("quick", point);
        string path = store.SlotPath("quick");
        var original = await File.ReadAllBytesAsync(path);
        string text = new('a', 8_000_000 + offset - original.Length);
        var large = point with { Frame = point.Frame with { Text = point.Frame.Text + text } };
        if (offset > 0)
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync("quick", large));
            Assert.Equal(original, await File.ReadAllBytesAsync(path));
            using (var file = File.OpenWrite(path)) file.SetLength(8_000_001);
            await Assert.ThrowsAsync<InvalidDataException>(() => store.LoadAsync("quick"));
            return;
        }

        await store.SaveAsync("quick", large);
        Assert.Equal(8_000_000L + offset, new FileInfo(path).Length);
        Assert.Equal(large.Frame.Text, (await store.LoadAsync("quick")).Frame.Text);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public void V1HasSeparateWriteAndReadLimits(int offset)
    {
        var codec = GameSaveStore.Codec;
        var point = Point("project");
        var many = point with { History = Enumerable.Repeat(new StoryAction("advance", "line"), 10_000 + offset).ToArray() };
        var options = point with { Frame = point.Frame with { Options = Enumerable.Repeat("x", 20 + offset).ToArray() } };
        var rollback = point with { Rollback = Enumerable.Repeat(point, 1000 + offset).ToArray() };
        foreach (var value in new[] { many, options })
        {
            string json = Encoding.UTF8.GetString(codec.Encode(value));
            if (offset > 0) Assert.Throws<InvalidDataException>(() => codec.Decode(json));
            else Assert.Equal(value.History.Count, codec.Decode(json).History.Count);
        }
        if (offset > 0) Assert.Throws<InvalidDataException>(() => codec.Encode(rollback));
        else Assert.Equal(1000 + offset, codec.Decode(Encoding.UTF8.GetString(codec.Encode(rollback))).Rollback!.Count);
    }

    [Fact]
    public void MalformedSlotsFailAtTheOriginalBoundary()
    {
        var point = Point("project");
        var codec = GameSaveStore.Codec;
        Assert.Throws<InvalidDataException>(() => codec.Decode("{"));
        foreach (var invalid in new[] { point with { Version = 2 }, point with { History = null! },
            point with { State = JsonSerializer.SerializeToElement(3) }, point with { Frame = null! } })
        {
            string json = Encoding.UTF8.GetString(codec.Encode(invalid));
            Assert.Throws<InvalidDataException>(() => codec.Decode(json));
            Assert.Throws<InvalidDataException>(() => SlotCodec.Portable.Decode(json));
        }
        foreach (var earlier in new[] { point with { ProjectPath = "other" }, point with { Fingerprint = "changed" },
            point with { Rollback = [point] }, point with { DialoguePosition = new(-1, 50) } })
            Assert.Throws<InvalidDataException>(() => codec.Encode(point with { Rollback = [earlier] }));
    }

    [Fact]
    public async Task BadListIsReadableButCannotBeRestored()
    {
        using var copy = new CompatibilityProject("B");
        var project = await copy.LoadAsync();
        var store = new GameSaveStore(copy.Root);
        var original = GameSaveStore.Codec.Decode(CompatibilityProject.Baseline("quick.json")
            .Replace("\"$PROJECT\"", JsonSerializer.Serialize(copy.Root)));
        await store.SaveAsync("bad", original with { Lists = JsonSerializer.SerializeToElement(new { items = 1 }) });
        var read = await store.LoadAsync("bad");
        await using var lua = new LuaRuntime(project, _ => { }, interactive: true);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => lua.RestoreAsync(read));
        Assert.Contains("JSON-массив", error.Message);
    }

    [Fact]
    public async Task FailedReplacementOrCancellationLeavesNoTemporaryFile()
    {
        using var copy = new CompatibilityProject("B");
        var store = new GameSaveStore(copy.Root);
        var point = Point(copy.Root);
        await store.SaveAsync("quick", point);
        string path = store.SlotPath("quick");
        byte[] before = await File.ReadAllBytesAsync(path);
        var changed = point with { Seed = 111 };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            store.SaveAsync("quick", changed, new CancellationToken(true)));
        // A Windows reader that disallows Delete prevents replacing the target after staging.
        using (File.OpenRead(path))
        {
            var error = await Record.ExceptionAsync(() => store.SaveAsync("quick", changed));
            Assert.True(error is IOException or UnauthorizedAccessException, error?.ToString());
        }
        Assert.Equal(before, await File.ReadAllBytesAsync(path));
        Assert.Empty(Directory.GetFiles(store.DirectoryPath, "*.tmp"));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task PersistentHasIndependentByteLimitAndNeverOverwritesDestination(int offset)
    {
        using var copy = new CompatibilityProject("B");
        string source = Path.Combine(copy.Root, "source");
        string target = Path.Combine(copy.Root, "target");
        var data = new PersistentGameStore(source);
        data.RecordLaunch();
        data.Set("text", JsonSerializer.SerializeToElement(""));
        var file = Path.Combine(source, "persistent");
        var bytes = await File.ReadAllBytesAsync(file);
        var value = JsonSerializer.SerializeToElement(new string('x', 1_048_576 + offset - bytes.Length));
        if (offset > 0)
        {
            Assert.Throws<InvalidDataException>(() => data.Set("text", value));
            Assert.Equal(bytes, await File.ReadAllBytesAsync(file));
            using (var output = File.OpenWrite(file)) output.SetLength(1_048_577);
            Assert.Throws<InvalidDataException>(() => data.Get("text"));
            await Assert.ThrowsAsync<InvalidDataException>(() => PersistentGameStore.CopyIfMissingAsync(source, target));
            Assert.False(File.Exists(Path.Combine(target, "persistent")));
            return;
        }
        data.Set("text", value);
        Assert.Equal(1_048_576L + offset, new FileInfo(file).Length);
        await PersistentGameStore.CopyIfMissingAsync(source, target);
        var imported = new PersistentGameStore(target);
        Assert.Equal(value.GetString(), imported.Get("text").GetString());
        imported.ClearValues();
        await PersistentGameStore.CopyIfMissingAsync(source, target);
        Assert.False(imported.Contains("text"));
        Assert.Equal(1, imported.LaunchCount);
        imported.Clear();
        Assert.Equal(0, imported.LaunchCount);
    }

    [Fact]
    public void PersistentRejectsBadKeysAndInvalidStateWithoutMutation()
    {
        using var copy = new CompatibilityProject("B");
        var data = new PersistentGameStore(copy.Root);
        data.Set(new string('k', 80), JsonSerializer.SerializeToElement("ok"));
        foreach (var key in new[] { "", "bad\n", new string('k', 81) })
            Assert.Throws<ArgumentException>(() => data.Remove(key));
        using var duplicate = JsonDocument.Parse("""{"k":1,"k":2}""");
        Assert.Throws<InvalidDataException>(() => data.Set("bad", duplicate.RootElement));
        Assert.True(data.Contains(new string('k', 80)));
        Assert.False(data.Contains("bad"));
    }
}

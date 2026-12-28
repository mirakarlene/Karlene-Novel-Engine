// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using KNE.Rendering;
using KNE.Graphics.Abstractions;
using KNE.Graphics.Output;
using KNE.Player.UI;
using SkiaSharp;

namespace KNE;

internal sealed partial class LidaraHost
{
    private readonly SlotPreviewRequests<SceneImage> previews = new();
    // Keep only the visible page's decoded bytes for replacement devices.
    private SceneImage[] previewImages = [];
    private bool uploadPreviews;
    private long imageVersion;
    private ImmutableDictionary<string,Texture> thumbnails = ImmutableDictionary<string,Texture>.Empty;
    private SlotStore<GameCheckpoint> CreateStore() => new(launch.Project.Path, saves.DirectoryPath, GameSaveStore.Codec);

    private async Task ShowSlotsAsync(CancellationToken token)
    {
        var entries = await saves.ListAsync(token);
        token.ThrowIfCancellationRequested();
        selected = null;
        slots = entries.Select(e => new PageSlot(e.Slot, e.Preview, e.Damaged)).ToArray();
        OpenPage("saves", inMenu ? "back" : "edit_slot");
        LoadVisiblePreviews();
    }

    private void ReleasePreviews()
    {
        previews.Reset();
        if (!thumbnails.IsEmpty)
        {
            thumbnails = thumbnails.Clear();
            previewImages = [];
            uploadPreviews = true;
            slots = slots.Select(s => s with { Thumbnail = null }).ToArray();
            items = layouts.Find("saves")!.Elements.Select(Bind).ToArray();
        }
    }

    private void LoadVisiblePreviews()
    {
        ReleasePreviews();
        var list = items.Single(e => e.Type == "save_list");
        var visible = slots.Skip(menu.FirstRow).Take(Math.Max(1, (int)list.Height / 100)).ToArray();
        long revision = ++imageVersion;
        var store = CreateStore();
        var reads = visible.Select(entry => previews.Start(entry.Name, async ct =>
        {
            var png = await store.ReadPreviewAsync(entry.Name, ct);
            if (png == null) return null;
            using var bitmap = SKBitmap.Decode(png, new SKImageInfo(320,180,SKColorType.Rgba8888,SKAlphaType.Premul));
            return bitmap == null ? null : new SceneImage(new(entry.Name, revision, launch.Project.Path), 320,180,bitmap.Bytes);
        })).ToArray();
        _ = ApplyAsync(generation, pageRevision);

        async Task ApplyAsync(long session, long screen)
        {
            try
            {
                await Task.Yield();
                await Task.WhenAll(reads);
                if (closing || generation != session || pageRevision != screen || revision != imageVersion || page != "saves") return;
                var images = visible.Select((slot, i) => previews.Take(slot.Name, reads[i])).OfType<SceneImage>().ToArray();
                if (images.Length == 0) return;
                previewImages = images;
                uploadPreviews = true;
                thumbnails = images.ToImmutableDictionary(i => i.Key.Id, i => new Texture(i.Key.Id, i.Width, i.Height));
                slots = slots.Select(s => s with
                    { Thumbnail = images.FirstOrDefault(image => image.Key.Id == s.Name)?.Key }).ToArray();
                items = layouts.Find("saves")!.Elements.Select(Bind).ToArray();
                Paint(force: true, metrics: true);
                Trace("thumbnails");
            }
            catch (Exception ex) { Fail(ex); }
        }
    }

    private void SaveSlot(string slot, bool browser)
    {
        try { _ = saves.SlotPath(slot); }
        catch (ArgumentException) { Trace("invalid-slot"); return; }
        var frame = page == null ? Window.Presented : gameFrame;
        if (!writable || inMenu || frame == null) return;
        RunExclusive(async ct =>
        {
            var saved = await owner!.Session.GetCheckpointAsync(ct);
            var point = rollback.Attach(screens==null ? saved : await screens.CaptureAsync(saved,ct));
            ct.ThrowIfCancellationRequested();
            await CreateStore().SaveWithPreviewAsync(slot, point, Window.DialogueThumbnail(frame), ct);
            ct.ThrowIfCancellationRequested();
            Trace("saved");
            if (browser) await ShowSlotsAsync(ct);
            else Resume();
        });
    }

    private void LoadSlot(string slot) => RunExclusive(async ct =>
    {
        var point = await saves.LoadAsync(slot, ct);
        GameRollbackHistory.Validate(point);
        if (owner == null) await PrepareWorkerAsync(false, ct);
        await RestoreAsync(point, false, ct);
    });

    private void Rewind()
    {
        if (rollback.Count == 0) return;
        var point = rollback.Peek();
        if (point.DialoguePosition is { } position && owner!.Session.DialogueJournal is { } journal)
            point = point with { DialogueJournal = journal.Rewind(position) };
        RunExclusive(ct => RestoreAsync(point, true, ct));
    }

    private async Task RestoreAsync(GameCheckpoint point, bool rewind, CancellationToken token)
    {
        await owner!.Session.RestoreAsync(point, token);
        if (screens!=null) await screens.RestoreAsync(point,token);
        token.ThrowIfCancellationRequested();
        // Revoke input, editor drafts and outstanding thumbnails, even if
        // restoring the same source frame in the same worker.
        ReleasePreviews();
        StopAudio();
        generation = surface.BeginPlayback(display.Metrics, Rate, project: launch.Project.Path, dialogue: dialogue);
        version = 1;
        playback.Restart();
        var result = await stream.ConfirmAsync(generation, version, Area, _ => Task.FromResult(runtime!.Snapshot), token);
        if (result is not { } update) return;
        if (rewind) rollback.Pop();
        else rollback.Restore(point);
        PresentStory(update.State);
        Trace(rewind ? "rewound" : "loaded");
    }
}

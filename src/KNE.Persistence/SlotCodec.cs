// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using System.Text.Json;

namespace KNE;

// Read only the fields needed by v1 checks. The host can serialize its original
// checkpoint directly, without copying actions or projecting a second rollback tree.
public readonly record struct SlotFields<T>(int Version, string ProjectPath, string Fingerprint,
    int? Actions, string? Speaker, string? Text, IReadOnlyList<string>? Options, JsonElement State,
    IReadOnlyList<T>? Rollback, DialogueJournalSnapshot? Journal, DialogueJournalPosition? Position);

public static class SlotCodec
{
    public const int MaximumBytes = 8_000_000;

    public static SlotCodec<SessionCheckpoint> Portable { get; } = new(static point => new(
        point.Version, point.ProjectPath, point.Fingerprint,
        point.History.IsDefault ? null : point.History.Length, point.Frame?.Speaker, point.Frame?.Text,
        point.Frame?.Options.IsDefault == false ? point.Frame.Options : null,
        point.State, point.Rollback, point.DialogueJournal, point.DialoguePosition));
}

public sealed class SlotCodec<T>(Func<T, SlotFields<T>> describe) where T : class
{
    internal SlotFields<T> Describe(T checkpoint) => describe(checkpoint);

    public byte[] Encode(T checkpoint)
    {
        // V1 checks only rollback and journal on write. In particular a current
        // empty answer can be saved but is rejected on read, as in older hosts.
        ValidateRollback(checkpoint);
        return EncodeValidated(checkpoint);
    }

    internal static byte[] EncodeValidated(T checkpoint)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(checkpoint, ProjectConfiguration.JsonOptions);
        if (bytes.Length > SlotCodec.MaximumBytes)
            throw new InvalidDataException("Состояние игры слишком большое для сохранения.");
        return bytes;
    }

    public T Decode(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > SlotCodec.MaximumBytes)
            throw new InvalidDataException("Файл сохранения слишком большой.");
        try
        {
            var checkpoint = JsonSerializer.Deserialize<T>(json);
            if (checkpoint == null || !Valid(describe(checkpoint)))
                throw new InvalidDataException("Некорректный формат сохранения.");
            ValidateRollback(checkpoint);
            return checkpoint;
        }
        catch (JsonException ex) { throw new InvalidDataException("Сохранение повреждено.", ex); }
    }

    private static bool Valid(SlotFields<T> point) =>
        point.Version == 1 && point.State.ValueKind == JsonValueKind.Object &&
        point.Actions is >= 0 and <= SessionStateRules.MaximumActions &&
        point.Speaker != null && point.Text != null &&
        point.Options is { Count: <= 20 } && !point.Options.Any(string.IsNullOrWhiteSpace);

    public void ValidateRollback(T checkpoint)
    {
        var current = describe(checkpoint);
        current.Journal?.Validate();
        current.Position?.Validate();
        if (current.Rollback is not { } rollback) return;
        if (rollback.Count > 1000) throw InvalidRollback();
        foreach (var item in rollback)
        {
            if (item == null) throw InvalidRollback();
            var earlier = describe(item);
            if (!Valid(earlier) || earlier.ProjectPath != current.ProjectPath ||
                earlier.Fingerprint != current.Fingerprint || earlier.Rollback is { Count: > 0 })
                throw InvalidRollback();
        }
        // Keep v1's failure order: validate all checkpoint shapes before positions.
        foreach (var item in rollback) describe(item).Position?.Validate();

        static InvalidDataException InvalidRollback() => new("Повреждена история отката сохранения.");
    }
}

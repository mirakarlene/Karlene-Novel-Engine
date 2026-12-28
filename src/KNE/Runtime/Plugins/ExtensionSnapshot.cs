// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text.Json;

namespace KNE;

// The session owns snapshots independently of the active module registry.
// Preserve the existing slot envelope alongside ordinary game variables.
internal static class ExtensionSnapshot
{
    internal const string Key = "__kne_extensions_v2";
    internal const int MaximumBytes = 256 * 1024;

    internal static JsonElement Copy(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Undefined)
            throw new InvalidDataException("Состояние расширения должно быть значением JSON.");
        // SlotCodec writes indented JSON. Measure the same compact form on
        // both sides so indentation cannot invalidate a previously valid save.
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value);
        if (bytes.Length > MaximumBytes)
            throw new InvalidDataException("Состояние расширения превышает 256 КиБ.");
        return JsonElement.Parse(bytes);
    }

    internal static Dictionary<string, JsonElement> Read(JsonElement state)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (state.ValueKind == JsonValueKind.Undefined) return result;
        if (state.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Ожидался объект состояния игры.");
        JsonElement saved = default;
        foreach (var field in state.EnumerateObject())
        {
            if (!field.NameEquals(Key)) continue;
            if (saved.ValueKind != JsonValueKind.Undefined)
                throw new InvalidDataException("Повторный раздел состояния SDK v2.");
            saved = field.Value;
        }
        if (saved.ValueKind == JsonValueKind.Undefined) return result;
        if (saved.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Некорректное состояние SDK v2.");
        foreach (var property in saved.EnumerateObject())
        {
            if (!result.TryAdd(property.Name, Copy(property.Value)))
                throw new InvalidDataException("Повторный ID расширения в сохранении.");
        }
        return result;
    }

    internal static JsonElement Merge(JsonElement state, IReadOnlyDictionary<string, JsonElement> snapshots)
    {
        if (state.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Ожидался объект состояния игры.");
        // A checkpoint can already carry snapshots from another role. Keep
        // its unclaimed IDs even when this host started without a checkpoint.
        if (state.TryGetProperty(Key, out _))
        {
            var combined = Read(state);
            foreach (var pair in snapshots) combined[pair.Key] = pair.Value;
            snapshots = combined;
        }
        if (snapshots.Count == 0) return state.Clone();
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in state.EnumerateObject())
                if (!property.NameEquals(Key)) property.WriteTo(writer);
            writer.WriteStartObject(Key);
            foreach (var (id, value) in snapshots)
            {
                writer.WritePropertyName(id);
                value.WriteTo(writer);
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        if (buffer.Length > SlotCodec.MaximumBytes)
            throw new InvalidDataException("Состояние игры превышает размер слота.");
        return JsonElement.Parse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }
}

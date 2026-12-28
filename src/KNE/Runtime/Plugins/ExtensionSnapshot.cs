// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text;
using System.Text.Json;

namespace KNE;

// Keep the existing slot envelope. A host explicitly packs the module
// snapshots alongside game variables, without exposing other modules' data.
internal static class ExtensionSnapshot
{
    internal const string Key = "__kne_extensions_v2";
    internal const int MaximumBytes = 256 * 1024;

    internal static JsonElement Copy(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Undefined ||
            Encoding.UTF8.GetByteCount(value.GetRawText()) > MaximumBytes)
            throw new InvalidDataException("Состояние расширения отсутствует или превышает 256 КиБ.");
        return value.Clone();
    }

    internal static Dictionary<string, JsonElement> Read(JsonElement state)
    {
        var result = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        if (state.ValueKind == JsonValueKind.Undefined) return result;
        if (state.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Ожидался объект состояния игры.");
        if (!state.TryGetProperty(Key, out var saved)) return result;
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
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in state.EnumerateObject())
                if (!property.NameEquals(Key)) property.WriteTo(writer);
            if (snapshots.Count > 0)
            {
                writer.WriteStartObject(Key);
                foreach (var (id, value) in snapshots)
                {
                    writer.WritePropertyName(id);
                    value.WriteTo(writer);
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
        if (buffer.Length > SlotCodec.MaximumBytes)
            throw new InvalidDataException("Состояние игры превышает размер слота.");
        return JsonElement.Parse(buffer.GetBuffer().AsSpan(0, (int)buffer.Length));
    }
}

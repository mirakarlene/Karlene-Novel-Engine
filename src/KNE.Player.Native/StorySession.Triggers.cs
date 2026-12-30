// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.Text.Json;
using NLua;

namespace KNE.Player.Native;

internal sealed partial class StorySession
{
    // Only compiled graph literals become subscriptions. A moving pointer
    // can otherwise cause the same specification to be parsed on every frame.
    private readonly Dictionary<string, TriggerSettings> subscriptions = new(StringComparer.Ordinal);

    private TriggerSettings Subscription(string json)
    {
        if (subscriptions.TryGetValue(json, out var item)) return item;
        item = JsonSerializer.Deserialize<TriggerSettings>(json, Settings)
            ?? throw new ArgumentException("Пустая конфигурация триггера.");
        item.Validate();
        return subscriptions[json] = item;
    }

    public string ValidateTrigger(string json)
    {
        try { Subscription(json); return ""; }
        catch (Exception ex) when (ex is ArgumentException or JsonException) { return ex.Message; }
    }

    public bool TriggerMatches(string specification, string json) =>
        Subscription(specification).Matches(JsonSerializer.Deserialize<TriggerSignal>(json, Settings)!);

    public bool TriggerOnce(string specification) => Subscription(specification).Once;

    private ImmutableArray<TriggerData> ReadTriggers(LuaTable? table)
    {
        using var entries = table?["triggers"] as LuaTable;
        if (entries?[1] is not string first) return [];
        var result = ImmutableArray.CreateBuilder<TriggerData>();
        result.Add(Subscription(first));
        for (int i = 2; entries[i] is string json; i++)
        {
            if (i > 512) throw new InvalidDataException("Слишком много активных триггеров.");
            result.Add(Subscription(json));
        }
        return result.ToImmutable();
    }

    // Replayed actions must still match a live subscription. Do not feed a
    // stale signal into the coroutine as a normal answer or a timer tick.
    private void DispatchTrigger(string json)
    {
        var signal = JsonSerializer.Deserialize<TriggerSignal>(json, Settings)
            ?? throw new InvalidDataException("Пустое событие.");
        signal.Validate();
        if (!story.Triggers.Any(data => new TriggerSettings(data).Matches(signal)))
            throw new InvalidDataException("Нет активного триггера для события.");
        Resume(null, signal: json);
    }

    internal static string Encode(SessionCommand.Trigger input) =>
        JsonSerializer.Serialize(new TriggerSignal(input.Kind, input.Keys, input.Button,
            input.X, input.Y, input.PreviousX, input.PreviousY, input.Elapsed), Settings);
}

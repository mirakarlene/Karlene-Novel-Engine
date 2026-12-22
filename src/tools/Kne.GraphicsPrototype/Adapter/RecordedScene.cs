// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Text.Json;
using KNE;
using KNE.Rendering;

namespace Kne.GraphicsPrototype.Adapter;

// Only the phase 5 host knows the two built-in programs and the old
// shaderMs spelling. The frame contract has no graph or recording schema.
public static class RecordedScene
{
    public static ProgramAsset Control(string scene) => scene switch
    {
        "C" => new("negative", "invertScene"),
        "Cmotion" => new("negative", "movingScene", UsesTime: true),
        _ => throw new InvalidDataException("Unknown control scene: " + scene)
    };

    public static RuntimeSnapshot Snapshot(JsonElement records, int version)
    {
        if (version <= 0 || version > records.GetArrayLength() ||
            records[version-1].GetProperty("version").GetInt32() != version)
            throw new InvalidDataException("Invalid publication: " + version);
        return records[version-1].GetProperty("snapshot").Deserialize<RuntimeSnapshot>()
            ?? throw new InvalidDataException("Missing snapshot: " + version);
    }

    public static TimeSpan Time(JsonElement sample)
    {
        var time = sample.TryGetProperty("timeMs", out var ms) ? ms : sample.GetProperty("shaderMs");
        return TimeSpan.FromMilliseconds(time.Deserialize<double?>() ?? 0);
    }
}

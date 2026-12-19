// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

internal static class ScriptNodeFactory
{
    // Keep host-specific validation facades on ScriptNode until the document split.
    internal static ScriptNode Create(ScriptNodeKind kind, string category)
    {
        var data = new CommandDefaults(kind);
        return new ScriptNode
        {
            Kind = kind,
            Category = category,
            Logic = data.Logic,
            Shader = data.Shader,
            Calculation = data.Calculation,
            Trigger = data.Trigger is null ? null : new(data.Trigger),
            Character = data.Character is null ? null : new(data.Character),
            TextEffect = data.TextEffect is null ? null : new(data.TextEffect),
            Input = data.Input,
            ChoiceSettings = data.ChoiceSettings,
            ChoicePlacement = data.ChoicePlacement,
            Ui = data.Ui is null ? null : new(data.Ui),
            SpeakerId = data.SpeakerId,
            Text = data.Text,
            Path = data.Path,
            Variable = data.Variable,
            Value = data.Value,
            ValueKind = data.ValueKind,
            Duration = data.Duration,
            Amount = data.Amount,
            Channel = data.Channel,
            Target = data.Target,
            EndAction = data.EndAction,
            UiTarget = data.UiTarget,
            Options = data.Options.Select(option => new ScriptOption { Text = option.Text, Weight = option.Weight }).ToList()
        };
    }

    internal static ScriptNode Create(ScriptNodeKind kind) =>
        Create(kind, CommandCatalog.Category(kind) ?? throw new ArgumentOutOfRangeException(nameof(kind)));
}

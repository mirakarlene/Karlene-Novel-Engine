// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Editing;

/// <summary>Indices are zero-based. The timer default stored in the graph is one-based.</summary>
public readonly record struct ChoiceEdit(bool Changed, bool Removed = false, int? OldDefault = null, int? NewDefault = null);

public static class ChoiceEdits
{
    public const int Minimum = 2;
    public const int Maximum = 20;

    public static bool Rename(GraphOption option, string text, Action remember)
    {
        if (option.Text == text) return false;
        remember();
        option.Text = text;
        return true;
    }

    public static bool Add<T>(List<T> answers, Action remember) where T : GraphOption, new()
    {
        if (answers.Count >= Maximum) return false;
        remember();
        answers.Add(new T());
        return true;
    }

    public static ChoiceEdit Reorder<T>(GraphNodeData node, List<T> answers, int from, int? to, Action remember)
        where T : GraphOption
    {
        if (!IsChoice(node) || (uint)from >= answers.Count ||
            (to is int index ? (uint)index >= answers.Count || from == index : answers.Count <= Minimum))
            return default;

        // Carry the actual answer, its lock and destination input together.
        // Neither the caption nor the destination is unique.
        var timer = node.ChoiceSettings ?? new ChoiceSettings();
        var originalDefault = answers.ElementAtOrDefault(timer.DefaultOption - 1);
        var inputs = answers.Select((answer, i) => (answer, input: node.TargetInput(i)))
            .ToDictionary(pair => pair.answer, pair => pair.input);
        remember();
        var moving = answers[from];
        answers.RemoveAt(from);
        if (to is int destination) answers.Insert(destination, moving);
        node.TargetInputs = null;
        for (int i = 0; i < answers.Count; ++i)
        {
            int input = inputs[answers[i]];
            if (input != 0) (node.TargetInputs ??= [])[i] = input;
        }

        if (node.Kind != ScriptNodeKind.TimedChoice) return new(true, to == null);
        int next = originalDefault == null ? -1 : answers.IndexOf(originalDefault);
        int fallback = next < 0 ? Math.Min(from + 1, answers.Count) : next + 1;
        if (fallback != timer.DefaultOption) node.ChoiceSettings = timer with { DefaultOption = fallback };
        return new(true, to == null, timer.DefaultOption, fallback);
    }

    public static ChoiceEdit Disconnect<T>(GraphNodeData node, List<T> answers, int index, Action remember)
        where T : GraphOption
    {
        if (index < 0 || node.Outputs().ElementAtOrDefault(index).Target == null) return default;
        if (IsChoice(node) && answers.Count > Minimum) return Reorder(node, answers, index, null, remember);
        remember();
        node.SetOutput(index, null);
        return new(true);
    }

    private static bool IsChoice(GraphNodeData node) =>
        node.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice;
}

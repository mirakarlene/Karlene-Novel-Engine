// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later


namespace KNE.Editing;

/// <summary>Preserve edges by meaning when an inspector changes the port list.</summary>
public static class PropertyPorts
{
    public static void SetInput(GraphNode node, TextInputSettings input)
    {
        if (node.Kind != ScriptNodeKind.TextInput) throw new ArgumentException(nameof(node));
        input.Validate();
        Rewire(node, () => node.Input = input);
    }

    public static void SetBranches(GraphNode node, IReadOnlyList<string> labels)
    {
        if (node.Kind is not (ScriptNodeKind.RandomBranch or ScriptNodeKind.Switch or
            ScriptNodeKind.Parallel or ScriptNodeKind.Async)) throw new ArgumentException(nameof(node));
        if (labels.Count is < 1 or > ChoiceEdits.Maximum)
            throw new ArgumentException("Укажите от 1 до 20 веток.");
        Rewire(node, () =>
        {
            while (node.Options.Count > labels.Count) node.Options.RemoveAt(node.Options.Count - 1);
            for (int i = 0; i < labels.Count; i++)
            {
                if (i == node.Options.Count) node.Options.Add(new());
                node.Options[i].Text = labels[i];
            }
        });
    }

    private static void Rewire(GraphNode node, Action edit)
    {
        // For example, enabling Error moves Cancel from index 1 to 2.
        // Capture the input index as well, even when both wires target one node.
        var ports = node.Ports();
        var edges = node.Outputs().Select((edge, i) =>
            (ports[i].Slot, ports[i].Index, edge.Target, Input: node.TargetInput(i)))
            .ToDictionary(e => (e.Slot, e.Index));
        for (int i = 0; i < ports.Count; i++) node.SetOutput(i, null);
        node.TargetInputs = null;
        edit();
        ports = node.Ports();
        for (int i = 0; i < ports.Count; i++)
            if (edges.TryGetValue((ports[i].Slot, ports[i].Index), out var edge))
                node.SetOutput(i, edge.Target, edge.Input);
    }
}

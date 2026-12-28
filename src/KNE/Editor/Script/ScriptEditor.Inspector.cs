// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_HOST
using System.Windows.Controls;

namespace KNE;

public partial class ScriptEditor
{
    internal long InspectorRevision { get; private set; }
    internal ScriptNode? InspectedNode => Selected;
    internal void EndInspectorTyping() => editingPropertyText = null;

    // These controls are the existing command and validation endpoints.
    // The SDL view never takes ownership of the WPF logical tree. A row is
    // stable through live graph copies, unlike ScriptOption or its index.
    internal IEnumerable<(TextBox Text, Button Settings, Button Remove, StackPanel Details,
        bool Numbered, bool Chevron)> InspectorRows =>
        choiceRows.Select(r => (r.NameInput, r.Expand, r.Delete, r.Details, numberChoiceBadges, choiceChevron));

    internal bool MoveInspectorRow(TextBox source, TextBox destination)
    {
        int from = choiceRows.FindIndex(row => row.NameInput == source);
        int to = choiceRows.FindIndex(row => row.NameInput == destination);
        return Selected is {} node && from >= 0 && to >= 0 && MoveChoiceOption(node,from,to);
    }

    // Selecting a card applies pending fields. Validation errors leave the
    // old block selected, so the SDL host can restore focus to the draft.
    internal bool TryInspectorCommand(Action action)
    {
        try { action(); return true; }
        catch (Exception error) when ((propertyDraft || invalidPropertyText != null) && IsInvalidPropertyDraft(error))
        {
            EditorStatus.Text = error.Message;
            return false;
        }
    }

    internal void ApplyInspectorCell(TextBox proxy)
    {
        TrackProperties();
        SyncPropertyText(proxy);
    }
}
#endif

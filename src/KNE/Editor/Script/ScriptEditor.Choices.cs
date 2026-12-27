// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using KNE.Editing;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KNE;

public partial class ScriptEditor
{
    private void AddChoiceFields(ScriptNode node)
    {
        if (node.Kind is not (ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice)) return;
        if (node.Kind == ScriptNodeKind.TimedChoice)
        {
            var settings = node.ChoiceSettings ?? new ChoiceSettings();
            var seconds = Text("ChoiceSeconds", "Время на ответ, секунды (0–3600, не включая 0)", settings.Seconds.ToString("R", CultureInfo.InvariantCulture), ExtendedProperties);
            var fallback = Text("ChoiceDefaultOption", "Вариант по умолчанию (номер от 1)", settings.DefaultOption.ToString(CultureInfo.InvariantCulture), ExtendedProperties);
            var display = Combo("ChoiceTimerDisplay", "Отображение таймера", new[] { "Полоса наверху экрана", "Числовой таймер" }, settings.TimerDisplay == "numeric" ? 1 : 0, ExtendedProperties);
            extendedEdits.Add(value =>
            {
                if (!double.TryParse(seconds.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double duration) ||
                    !int.TryParse(fallback.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int index))
                    throw new InvalidDataException("Таймер: укажите число секунд с точкой и целый номер варианта.");
                var result = new ChoiceSettings { Seconds = duration, DefaultOption = index, TimerDisplay = display.SelectedIndex == 1 ? "numeric" : "bar" };
                result.Validate(value.Options.Count); value.ChoiceSettings = result;
            });
            ExtendedProperties.Children.Add(new TextBlock { Text = "Если вариант по умолчанию заблокирован, движок выберет первый доступный ответ. Таймер приостанавливается вместе с игрой.", TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8) });
        }
        TextBox Text(string name, string label, string value, Panel panel)
        {
            var field = new TextBox { Name = name, Text = value, Margin = new Thickness(0, 3, 0, 8) };
            panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }); panel.Children.Add(field);
            field.TextChanged += (_, _) => TrackProperties(); return field;
        }
        ComboBox Combo(string name, string label, Array values, int selected, Panel panel)
        {
            var field = new ComboBox { Name = name, ItemsSource = values, SelectedIndex = Math.Max(0, selected), Margin = new Thickness(0, 3, 0, 8) };
            panel.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }); panel.Children.Add(field);
            field.SelectionChanged += (_, _) => TrackProperties(); return field;
        }
    }
    private const int MinimumChoiceOptions = ChoiceEdits.Minimum;
    private const int MaximumChoiceOptions = ChoiceEdits.Maximum;
    private const string MinimumChoiceOptionsHint = "Нужен минимум два варианта";
    private static readonly string[] ChoicePlacementLabels =
        ["Отображение чуть выше центра экрана", "Отображение в диалоговом окне"];
    private static readonly string[] ChoiceAlignmentLabels =
        ["По левому краю", "По правому краю", "По центру", "По ширине"];

    private static bool IsChoice(ScriptNode? node) => node?.Kind is ScriptNodeKind.Choice or ScriptNodeKind.TimedChoice;

    private void ChoicePlacement_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (updating || Selected is not { } node || !IsChoice(node) || ChoicePlacementInput.SelectedIndex < 0) return;
        var placement = ChoicePlacementInput.SelectedIndex == 0 ? ChoicePlacement.AboveCenter : ChoicePlacement.Dialogue;
        if (node.ChoicePlacement == placement) return;
        Remember();
        node.ChoicePlacement = placement;
        UpdateTitle();
    }

    private void ChoiceAlignment_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (updating || Selected is not { } node || !IsChoice(node) || ChoiceAlignmentInput.SelectedIndex < 0) return;
        var alignment = (ChoiceTextAlignment)ChoiceAlignmentInput.SelectedIndex;
        if (node.ChoiceTextAlignment == alignment) return;
        Remember();
        node.ChoiceTextAlignment = alignment;
        UpdateTitle();
    }

    private void AddChoiceOption_Click(object sender, RoutedEventArgs args) => Guard(() =>
    {
        if (Selected is not { } node || !IsChoice(node) || !ChoiceEdits.Add(node.Options, Remember)) return;
        pendingConnection = null;
        var row = AddChoiceRow(node, node.Options.Count - 1);
        CompleteChoiceStructureEdit();
        AnimateNewChoiceRow(row);
        FocusChoiceName(row);
    });

    private void RemoveChoiceOption(ScriptNode node, int index) =>
        ApplyChoiceOrder(node, index, null, ChoiceEdits.Reorder(node, node.Options, index, null, Remember));

    private bool MoveChoiceOption(ScriptNode node, int from, int to) =>
        ApplyChoiceOrder(node, from, to, ChoiceEdits.Reorder(node, node.Options, from, to, Remember));

    private bool ApplyChoiceOrder(ScriptNode node, int from, int? to, ChoiceEdit change)
    {
        if (!change.Changed) return false;
        if (Selected?.Id == node.Id)
        {
            // Keep a pending timer draft intact. Move existing controls so that
            // focus and selection survive reordering, even for equal captions.
            if (change.OldDefault is int previous && change.NewDefault is int next &&
                ExtendedProperties.Children.OfType<TextBox>().FirstOrDefault(input => input.Name == "ChoiceDefaultOption") is { } field &&
                field.Text == previous.ToString(CultureInfo.InvariantCulture))
            {
                updating = true;
                try { field.Text = next.ToString(CultureInfo.InvariantCulture); }
                finally { updating = false; }
            }
            MoveOrRemoveChoiceRow(from, to);
        }
        CompleteChoiceStructureEdit();
        return true;
    }

    internal void DisconnectGraphOutput(string nodeId, int index)
    {
        pendingConnection = null;
        if (Document?.Graph?.Nodes.FirstOrDefault(node => node.Id == nodeId) is not { } node) return;
        var change = ChoiceEdits.Disconnect(node, node.Options, index, Remember);
        if (change.Removed) ApplyChoiceOrder(node, index, null, change);
        else if (change.Changed) CompleteChoiceStructureEdit();
    }

    private void CompleteChoiceStructureEdit()
    {
        pendingConnection = null;
        RenderGraph();
        UpdateTitle();
    }
}

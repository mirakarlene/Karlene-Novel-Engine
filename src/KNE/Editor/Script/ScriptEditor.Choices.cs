// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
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
    private const int MinimumChoiceOptions = 2;
    private const int MaximumChoiceOptions = 20;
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
        if (Selected is not { } node || !IsChoice(node) || node.Options.Count >= MaximumChoiceOptions) return;
        Remember();
        pendingConnection = null;
        node.Options.Add(new ScriptOption());
        var row = AddChoiceRow(node, node.Options.Count - 1);
        CompleteChoiceStructureEdit();
        AnimateNewChoiceRow(row);
        FocusChoiceName(row);
    });

    private void RemoveChoiceOption(ScriptNode node, int index)
    {
        if (node.Options.Count > MinimumChoiceOptions) EditChoiceOrder(node, index, null);
    }

    private bool MoveChoiceOption(ScriptNode node, int from, int to)
    {
        if (!IsChoice(node) || from == to || (uint)from >= node.Options.Count || (uint)to >= node.Options.Count) return false;
        EditChoiceOrder(node, from, to);
        return true;
    }

    private void EditChoiceOrder(ScriptNode node, int from, int? to)
    {
        Remember();
        // Keep the destination input and the timer default attached to the answer, even when its index changes.
        var inputs = node.Options.Select((option, index) => (option, input: node.TargetInput(index)))
            .ToDictionary(item => item.option, item => item.input);
        var timer = node.ChoiceSettings ?? new ChoiceSettings();
        var defaultOption = node.Options.ElementAtOrDefault(timer.DefaultOption - 1);
        var moving = node.Options[from];
        node.Options.RemoveAt(from);
        if (to is { } destination) node.Options.Insert(destination, moving);
        node.TargetInputs = node.Options.Select((option, index) => (index, input: inputs[option]))
            .Where(item => item.input != 0).ToDictionary(item => item.index, item => item.input);
        if (node.TargetInputs.Count == 0) node.TargetInputs = null;
        if (node.Kind == ScriptNodeKind.TimedChoice)
        {
            int currentDefault = defaultOption == null ? -1 : node.Options.IndexOf(defaultOption);
            int fallback = currentDefault >= 0 ? currentDefault + 1 : Math.Min(from + 1, node.Options.Count);
            if (fallback != timer.DefaultOption) node.ChoiceSettings = timer with { DefaultOption = fallback };
            if (Selected?.Id == node.Id && ExtendedProperties.Children.OfType<TextBox>()
                    .FirstOrDefault(input => input.Name == "ChoiceDefaultOption") is { } field &&
                field.Text == timer.DefaultOption.ToString(CultureInfo.InvariantCulture))
            {
                updating = true;
                try { field.Text = fallback.ToString(CultureInfo.InvariantCulture); }
                finally { updating = false; }
            }
        }
        if (Selected?.Id == node.Id) MoveOrRemoveChoiceRow(from, to);
        CompleteChoiceStructureEdit();
    }

    internal void DisconnectGraphOutput(string nodeId, int index)
    {
        pendingConnection = null;
        if (Document?.Graph?.Nodes.FirstOrDefault(node => node.Id == nodeId) is not { } current ||
            current.Outputs().ElementAtOrDefault(index).Target == null) return;
        if (IsChoice(current) && current.Options.Count > MinimumChoiceOptions)
        {
            RemoveChoiceOption(current, index);
            return;
        }
        Remember();
        current.SetOutput(index, null);
        CompleteChoiceStructureEdit();
    }

    private void CompleteChoiceStructureEdit()
    {
        pendingConnection = null;
        RenderGraph();
        UpdateTitle();
    }
}

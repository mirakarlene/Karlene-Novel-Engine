// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace KNE;

public partial class ScriptEditor
{
    private sealed record ChoiceRow(Border View, TextBox NameInput, Button Badge, TextBlock Number,
        Border BadgeColor, Button Expand, Button Delete, StackPanel Details, Action<Brush> PaintEffects, Action Validate);

    private sealed record ChoiceDrag(ScriptEditor Editor, ChoiceRow Row);

    private readonly List<ChoiceRow> choiceRows = [];
    private ChoiceRow? expandedChoice;
    private bool numberChoiceBadges;
    private bool choiceChevron;

    internal void ApplyChoicePresentation(bool numbered, bool chevron)
    {
        numberChoiceBadges = numbered;
        choiceChevron = chevron;
        RefreshChoiceRows();
    }

    private void UpdateChoiceRows(ScriptNode? node)
    {
        choiceRows.Clear();
        ChoiceRows.Children.Clear();
        expandedChoice = null;
        Visible(ChoiceOptionsPanel, IsChoice(node));
        if (node == null || !IsChoice(node)) return;
        for (int index = 0; index < node.Options.Count; index++) AddChoiceRow(node, index);
        RefreshChoiceRows();
    }

    private ChoiceRow AddChoiceRow(ScriptNode node, int index)
    {
        var option = node.Options[index];
        var details = new StackPanel { Margin = new Thickness(0, 6, 0, 0), Visibility = Visibility.Collapsed };
        var name = new TextBox { Text = option.Text, MaxLength = 16000, TextWrapping = TextWrapping.Wrap, IsUndoEnabled = false };
        var number = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, FontSize = 11 };
        var badgeColor = new Border { CornerRadius = new CornerRadius(10), Child = number };
        var badge = ChoiceButton(badgeColor, "Настройки варианта", 28);
        badge.Cursor = Cursors.SizeNS;
        var indicator = new TextBlock { Text = "🔒", Margin = new Thickness(4, 3, 2, 0), FontSize = 12, VerticalAlignment = VerticalAlignment.Top, ToolTip = "Настроена блокировка" };
        Visible(indicator, option.Lock != null);
        var expand = ChoiceButton("⚙", "Настройки варианта", 24);
        var delete = ChoiceButton("×", "Удалить вариант", 24);
        ToolTipService.SetShowOnDisabled(delete, true);
        var header = new DockPanel();
        DockPanel.SetDock(expand, Dock.Right);
        DockPanel.SetDock(delete, Dock.Right);
        DockPanel.SetDock(indicator, Dock.Right);
        header.Children.Add(badge);
        header.Children.Add(delete);
        header.Children.Add(expand);
        header.Children.Add(indicator);
        header.Children.Add(name);
        // Visual docking puts the editable name in the middle. Tab follows the reading order.
        KeyboardNavigation.SetTabIndex(badge, 0);
        KeyboardNavigation.SetTabIndex(name, 1);
        KeyboardNavigation.SetTabIndex(expand, 2);
        KeyboardNavigation.SetTabIndex(delete, 3);
        var body = new StackPanel();
        body.Children.Add(header);
        body.Children.Add(details);
        var view = new Border { Child = body, Padding = new Thickness(4), CornerRadius = new CornerRadius(5), Margin = new Thickness(0, 0, 0, 4), AllowDrop = true };
        view.SetResourceReference(Border.BackgroundProperty, "Editor.Canvas");
        ChoiceRow row = null!;
        ScriptOption? ReadOption()
        {
            int current = choiceRows.IndexOf(row);
            return Selected?.Id == node.Id && current >= 0 ? Selected.Options.ElementAtOrDefault(current) : null;
        }
        var handlers = PopulateChoiceDetails(details, option.Lock, ReadOption, indicator);
        row = new ChoiceRow(view, name, badge, number, badgeColor, expand, delete, details, handlers.Paint, handlers.Validate);
        choiceRows.Add(row);
        ChoiceRows.Children.Add(view);

        name.TextChanged += (_, args) =>
        {
            args.Handled = true;
            if (ReadOption() is not { } current || current.Text == name.Text) return;
            RememberPropertyText(name);
            current.Text = name.Text;
            RefreshCardText(Selected!);
            UpdateTitle();
        };
        expand.Click += (_, _) => ToggleChoiceDetails(row);
        badge.Click += (_, _) => ToggleChoiceDetails(row);
        delete.Click += (_, _) => Guard(() =>
        {
            int current = choiceRows.IndexOf(row);
            if (Selected == null || current < 0 || choiceRows.Count <= MinimumChoiceOptions) return;
            RemoveChoiceOption(Selected, current);
            FocusChoiceName(choiceRows[Math.Min(current, choiceRows.Count - 1)]);
        });
        delete.Visibility = Visibility.Hidden;
        void ShowDelete() => delete.Visibility = view.IsMouseOver || view.IsKeyboardFocusWithin ? Visibility.Visible : Visibility.Hidden;
        view.MouseEnter += (_, _) => ShowDelete();
        view.MouseLeave += (_, _) => ShowDelete();
        view.IsKeyboardFocusWithinChanged += (_, _) => ShowDelete();
        view.PreviewKeyDown += (_, args) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control || args.Key is not (Key.Up or Key.Down) || Selected == null) return;
            int from = choiceRows.IndexOf(row);
            if (MoveChoiceOption(Selected, from, from + (args.Key == Key.Up ? -1 : 1))) FocusChoiceName(row);
            args.Handled = true;
        };
        HookChoiceRowDrag(row);
        return row;
    }

    private void HookChoiceRowDrag(ChoiceRow row)
    {
        Point? origin = null;
        row.Badge.PreviewMouseLeftButtonDown += (_, args) => origin = args.GetPosition(ChoiceRows);
        row.Badge.PreviewMouseLeftButtonUp += (_, _) => origin = null;
        row.Badge.PreviewMouseMove += (_, args) =>
        {
            if (origin is not { } start || args.LeftButton != MouseButtonState.Pressed) return;
            Vector delta = args.GetPosition(ChoiceRows) - start;
            if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            origin = null;
            DragDrop.DoDragDrop(row.Badge, new ChoiceDrag(this, row), DragDropEffects.Move);
            args.Handled = true;
        };
        row.View.PreviewDragOver += (_, args) =>
        {
            if (args.Data.GetData(typeof(ChoiceDrag)) is not ChoiceDrag drag || drag.Editor != this) return;
            args.Effects = drag.Row != row ? DragDropEffects.Move : DragDropEffects.None;
            args.Handled = true;
        };
        row.View.PreviewDrop += (_, args) => Guard(() =>
        {
            if (args.Data.GetData(typeof(ChoiceDrag)) is not ChoiceDrag drag || drag.Editor != this || Selected is not { } current) return;
            MoveChoiceOption(current, choiceRows.IndexOf(drag.Row), choiceRows.IndexOf(row));
            args.Handled = true;
        });
    }

    private void ToggleChoiceDetails(ChoiceRow row)
    {
        if (expandedChoice is { } previous)
        {
            Visible(previous.Details, false);
            previous.View.SetResourceReference(Border.BackgroundProperty, "Editor.Canvas");
        }
        expandedChoice = expandedChoice == row ? null : row;
        if (expandedChoice is { } current)
        {
            Visible(current.Details, true);
            current.View.SetResourceReference(Border.BackgroundProperty, "Editor.Surface");
        }
        RefreshChoiceRows();
    }

    private void MoveOrRemoveChoiceRow(int from, int? to)
    {
        var row = choiceRows[from];
        ChoiceRows.Children.RemoveAt(from);
        choiceRows.RemoveAt(from);
        if (to is { } destination)
        {
            choiceRows.Insert(destination, row);
            ChoiceRows.Children.Insert(destination, row.View);
        }
        else if (expandedChoice == row) expandedChoice = null;
    }

    private void FocusChoiceName(ChoiceRow row)
    {
        row.NameInput.Focus();
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (!choiceRows.Contains(row) || !ChoiceOptionsPanel.IsVisible) return;
            row.NameInput.BringIntoView();
            row.NameInput.Focus();
        });
    }

    private static void AnimateNewChoiceRow(ChoiceRow row)
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var scale = new ScaleTransform(1, 1);
        row.View.LayoutTransform = scale;
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(.75, 1, TimeSpan.FromMilliseconds(140)) { FillBehavior = FillBehavior.Stop });
    }

    private void ValidateChoiceRows()
    {
        foreach (var row in choiceRows) row.Validate();
    }

    private void RefreshChoiceRows()
    {
        if (Selected is not { } node || !IsChoice(node) || choiceRows.Count != node.Options.Count) return;
        AddChoiceOptionButton.IsEnabled = choiceRows.Count < MaximumChoiceOptions;
        for (int index = 0; index < choiceRows.Count; index++)
        {
            var row = choiceRows[index];
            var background = ChoicePortColor(node, index);
            row.BadgeColor.Background = background;
            row.BadgeColor.Width = numberChoiceBadges ? 20 : 10;
            row.BadgeColor.Height = row.BadgeColor.Width;
            row.Number.Text = numberChoiceBadges ? (index + 1).ToString() : "";
            row.Number.Foreground = ColorOnChoiceBadge(background);
            string title = $"Вариант {index + 1}";
            row.NameInput.Name = "ChoiceOption" + index;
            AutomationProperties.SetName(row.NameInput, title);
            row.Badge.ToolTip = $"{title}. Перетащите для перемещения или используйте Ctrl+↑ / Ctrl+↓.";
            row.Expand.Content = choiceChevron ? (expandedChoice == row ? "⌃" : "⌄") : "⚙";
            AutomationProperties.SetName(row.Expand, $"{(expandedChoice == row ? "Свернуть" : "Раскрыть")} настройки. {title}");
            row.Delete.IsEnabled = choiceRows.Count > MinimumChoiceOptions;
            row.Delete.ToolTip = row.Delete.IsEnabled ? "Удалить вариант" : MinimumChoiceOptionsHint;
            row.PaintEffects(background);
        }
    }

    private Brush ChoicePortColor(ScriptNode node, int index)
    {
        string? target = node.Options.ElementAtOrDefault(index)?.Target;
        return target != null && cardShadows.TryGetValue(target, out var shadow) ? shadow.Fill : Brushes.SlateGray;
    }

    private static Brush ColorOnChoiceBadge(Brush background)
    {
        if (background is not SolidColorBrush brush) return Brushes.White;
        Color color = brush.Color;
        double luminance = .2126 * Channel(color.R) + .7152 * Channel(color.G) + .0722 * Channel(color.B);
        return luminance > .179 ? Brushes.Black : Brushes.White;
        static double Channel(byte channel) => channel <= 10 ? channel / 3294.6 : Math.Pow((channel / 255.0 + .055) / 1.055, 2.4);
    }

    private static Button ChoiceButton(object content, string label, double width)
    {
        var button = new Button { Content = content, Width = width, Padding = new Thickness(0), Margin = new Thickness(2, 0, 0, 0), ToolTip = label, VerticalAlignment = VerticalAlignment.Top };
        AutomationProperties.SetName(button, label);
        return button;
    }

    private (Action<Brush> Paint, Action Validate) PopulateChoiceDetails(StackPanel panel, OptionLockSettings? saved,
        Func<ScriptOption?> readOption, TextBlock indicator)
    {
        var original = saved ?? new OptionLockSettings();
        var enabled = Check(panel, "Блокировать при выполнении условия", saved != null);
        var condition = new StackPanel();
        panel.Children.Add(condition);
        var variable = Field(condition, "Переменная для проверки", original.Variable);
        var operand = Select(condition, "Второй операнд", ["Значение", "Переменная"], original.CompareVariable.Length > 0 ? 1 : 0);
        var comparison = Select(condition, "Оператор сравнения", ["==", "!=", ">", "<", ">=", "<="], (int)original.Operator);
        var literalFields = new StackPanel();
        condition.Children.Add(literalFields);
        string[] types = ["boolean", "number", "string"];
        var type = Select(literalFields, "Тип значения", ["Логическое", "Число", "Строка"], Array.IndexOf(types, original.ValueType));
        var literal = Field(literalFields, "Значение", original.Value);
        var variableFields = new StackPanel();
        condition.Children.Add(variableFields);
        var right = Field(variableFields, "Вторая переменная", original.CompareVariable);

        panel.Children.Add(new Separator());
        panel.Children.Add(new TextBlock { Text = "Вид блокировки" });
        var effectsPanel = new WrapPanel { Margin = new Thickness(0, 3, 0, 6) };
        panel.Children.Add(effectsPanel);
        (string Key, string Icon, string Label)[] effects =
        [
            ("dim", "◐", "Затемнение"), ("strike", "A̶", "Зачёркивание"), ("glitch", "ϟ", "Глитч"),
            ("hide", "•••", "Скрытие букв"), ("scramble", "⟳", "Циклическое превращение")
        ];
        string effect = original.Effect;
        Brush accent = Brushes.SlateGray;
        var effectButtons = new List<Button>();
        foreach (var item in effects)
        {
            var button = ChoiceButton(item.Icon, item.Label, 31);
            button.Height = 25;
            effectButtons.Add(button);
            effectsPanel.Children.Add(button);
        }

        panel.Children.Add(new Separator());
        var showHint = Check(panel, "Показать пояснение при наведении", original.ShowHint);
        var hintFields = new StackPanel();
        panel.Children.Add(hintFields);
        var hint = Field(hintFields, "Пояснение", original.Hint);
        var placements = new WrapPanel();
        hintFields.Children.Add(placements);
        var side = new RadioButton { Content = "Рядом с вариантом", IsChecked = original.HintPlacement == "side", Margin = new Thickness(0, 0, 8, 3) };
        var overlay = new RadioButton { Content = "Поверх варианта", IsChecked = original.HintPlacement == "overlay", Margin = new Thickness(0, 0, 0, 3) };
        placements.Children.Add(side);
        placements.Children.Add(overlay);
        var validation = new TextBlock { TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        panel.Children.Add(validation);

        foreach (var box in new[] { variable, literal, right, hint })
            box.TextChanged += (_, args) => { args.Handled = true; Update(box); };
        foreach (var box in new[] { operand, comparison, type }) box.SelectionChanged += (_, _) => Update(null);
        foreach (var box in new[] { enabled, showHint })
        {
            box.Checked += (_, _) => Update(null);
            box.Unchecked += (_, _) => Update(null);
        }
        foreach (var placement in new[] { side, overlay }) placement.Checked += (_, _) => Update(null);
        for (int index = 0; index < effects.Length; index++)
        {
            string key = effects[index].Key;
            effectButtons[index].Click += (_, _) => { effect = key; Update(null); };
        }
        RefreshFields();
        return (Paint, () => _ = ReadSettings());

        OptionLockSettings? ReadSettings()
        {
            if (enabled.IsChecked != true) return null;
            if (operand.SelectedIndex == 1 && string.IsNullOrWhiteSpace(right.Text))
                throw new ArgumentException("Укажите вторую переменную для сравнения.");
            var settings = new OptionLockSettings
            {
                Variable = variable.Text.Trim(), Operator = (ScriptComparison)comparison.SelectedIndex,
                CompareVariable = operand.SelectedIndex == 1 ? right.Text.Trim() : "",
                ValueType = types[type.SelectedIndex], Value = literal.Text, Effect = effect, ShowHint = showHint.IsChecked == true,
                Hint = hint.Text, HintPlacement = overlay.IsChecked == true ? "overlay" : "side"
            };
            settings.Validate();
            return settings;
        }

        void Update(TextBox? source)
        {
            RefreshFields();
            if (readOption() is not { } option) return;
            try
            {
                var settings = ReadSettings();
                Visible(validation, false);
                if (option.Lock == settings) return;
                if (source == null) Remember();
                else RememberPropertyText(source);
                option.Lock = settings;
                Visible(indicator, settings != null);
                UpdateTitle();
            }
            catch (ArgumentException error)
            {
                validation.Text = error.Message;
                Visible(validation, true);
            }
        }

        void RefreshFields()
        {
            Visible(condition, enabled.IsChecked == true);
            Visible(variableFields, operand.SelectedIndex == 1);
            Visible(literalFields, operand.SelectedIndex != 1);
            Visible(hintFields, showHint.IsChecked == true);
            Paint(accent);
        }

        void Paint(Brush color)
        {
            accent = color;
            for (int index = 0; index < effects.Length; index++)
            {
                var button = effectButtons[index];
                bool selected = effects[index].Key == effect;
                if (selected)
                {
                    button.Background = color;
                    button.Foreground = ColorOnChoiceBadge(color);
                }
                else
                {
                    button.ClearValue(Control.BackgroundProperty);
                    button.ClearValue(Control.ForegroundProperty);
                }
                AutomationProperties.SetName(button, selected ? effects[index].Label + " (выбрано)" : effects[index].Label);
            }
        }

        static CheckBox Check(Panel parent, string label, bool isChecked)
        {
            var field = new CheckBox { Content = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap }, IsChecked = isChecked, Margin = new Thickness(0, 3, 0, 5) };
            AutomationProperties.SetName(field, label);
            parent.Children.Add(field);
            return field;
        }

        static TextBox Field(Panel parent, string label, string text)
        {
            var field = new TextBox { Text = text, MaxLength = 16000, IsUndoEnabled = false, Margin = new Thickness(0, 3, 0, 6) };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
            stack.Children.Add(field);
            AutomationProperties.SetName(field, label);
            parent.Children.Add(stack);
            return field;
        }

        static ComboBox Select(Panel parent, string label, string[] options, int index)
        {
            var field = new ComboBox { ItemsSource = options, SelectedIndex = Math.Max(0, index), Margin = new Thickness(0, 3, 0, 6) };
            parent.Children.Add(new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap });
            parent.Children.Add(field);
            AutomationProperties.SetName(field, label);
            return field;
        }
    }
}

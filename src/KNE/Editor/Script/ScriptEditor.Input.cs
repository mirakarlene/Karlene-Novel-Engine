// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace KNE;

public partial class ScriptEditor
{
    private void AddTextInputFields(ScriptNode node)
    {
        if (node.Kind != ScriptNodeKind.TextInput) return;
        var input = node.Input ?? new TextInputSettings();
        Text("InputPrompt", "Текст вопроса", input.Prompt, (s, text) => s with { Prompt = text });
        Text("InputPlaceholder", "Заполнитель пустого поля", input.Placeholder, (s, text) => s with { Placeholder = text });
        Text("InputMaximumLength", "Максимальная длина (1–256)", input.MaximumLength.ToString(CultureInfo.InvariantCulture), (s, text) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) && value is >= 1 and <= 256 ? s with { MaximumLength = value } : throw new InvalidDataException("Длина ответа: целое число от 1 до 256."));
        Check("InputIsPassword", "Скрывать ответ символами пароля", input.IsPassword, (s, enabled) => s with { IsPassword = enabled });

        SeparateGroups();
        Text("InputVariable", "Сохранить ответ в переменную", input.Variable, (s, text) => s with { Variable = text.Trim() });
        Text("InputStateArray", "Массив для переменной (пусто — сохранить в state)", input.StateArray ?? "",
            (s, text) => s with { StateArray = string.IsNullOrWhiteSpace(text) ? null : text.Trim() });
        Check("InputAutoFocus", "Автофокус поля ввода", input.AutoFocus, (s, enabled) => s with { AutoFocus = enabled });

        SeparateGroups();
        var modes = new ComboBox { Name = "InputValidationMode", ItemsSource = new[] { "Без проверки", "Точное совпадение", "Регулярное выражение" }, SelectedIndex = (int)input.ValidationMode, Margin = new Thickness(0, 3, 0, 8) };
        Add("Проверка ответа", modes);
        TextInputValidationMode Mode() => (TextInputValidationMode)Math.Max(0, modes.SelectedIndex);
        extendedEdits.Add(value => value.Input = (value.Input ?? input) with { ValidationMode = Mode() });
        var exact = Text("InputExpectedValue", "Ожидаемый ответ", input.ExpectedValue, (s, text) => s with { ExpectedValue = text });
        var ignoreCase = Check("InputIgnoreCase", "Игнорировать регистр", input.IgnoreCase, (s, enabled) => s with
        {
            // Legacy regex blocks could explicitly ignore case. Keep their setting
            // when reopened, and use case-sensitive matching when entering regex mode.
            IgnoreCase = Mode() == TextInputValidationMode.Regex
                ? input.ValidationMode == TextInputValidationMode.Regex && input.IgnoreCase
                : enabled
        });
        var regex = Text("InputPattern", "Ожидаемый ответ", input.Pattern, (s, text) => s with { Pattern = text });
        regex[1].ToolTip = "Регулярное выражение проверяет всю строку.";
        var failure = Text("InputFailureMessage", "Сообщение при ошибке", input.FailureMessage, (s, text) => s with { FailureMessage = text });
        modes.SelectionChanged += (_, _) => { ShowValidationFields(); TrackProperties(); };
        ShowValidationFields();

        SeparateGroups();
        Text("InputMask", "Маска ввода (опционально)", input.InputMask, (s, text) => s with { InputMask = text });
        Hint("0 — цифра\nL — латинская буква\nA — латинская буква или цифра\n& — любой символ\n\\ — экранирование следующего символа");

        SeparateGroups();
        var branch = Check("InputBranchOnResult", "Разветвлять по результату проверки", input.BranchOnResult, (s, enabled) => s with { BranchOnResult = enabled });
        var error = Check("InputHasErrorOutput", "Добавить выход «Ошибка»", input.HasErrorOutput, (s, enabled) => s with { HasErrorOutput = s.BranchOnResult && enabled });
        var back = Check("InputHasCancelOutput", "Добавить кнопку «Назад»", input.HasCancelOutput, (s, enabled) => s with { HasCancelOutput = s.BranchOnResult && enabled });
        back.ToolTip = "Добавляет выход «Отмена».";
        Check("InputIgnoreEscape", "Esc не отменяет ввод", input.IgnoreEscape, (s, enabled) => s with { IgnoreEscape = enabled });
        Hint("Без выхода «Отмена» кнопка «Назад» скрыта.");
        branch.Checked += (_, _) => UpdateBranches();
        branch.Unchecked += (_, _) => UpdateBranches();
        UpdateBranches();

        void ShowValidationFields()
        {
            SetVisible(exact, Mode() == TextInputValidationMode.Exact);
            ignoreCase.Visibility = exact[0].Visibility;
            SetVisible(regex, Mode() == TextInputValidationMode.Regex);
            SetVisible(failure, Mode() != TextInputValidationMode.None);
        }
        static void SetVisible(FrameworkElement[] controls, bool visible)
        {
            foreach (var control in controls) control.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
        void UpdateBranches() => error.IsEnabled = back.IsEnabled = branch.IsChecked == true;
        void SeparateGroups() => ExtendedProperties.Children.Add(new Separator { Margin = new Thickness(0, 4, 0, 8) });
        void Hint(string text) => ExtendedProperties.Children.Add(new TextBlock
        {
            Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8)
        });
        FrameworkElement[] Add(string label, Control control)
        {
            var caption = new TextBlock { Text = label, TextWrapping = TextWrapping.Wrap };
            AutomationProperties.SetLabeledBy(control, caption);
            ExtendedProperties.Children.Add(caption); ExtendedProperties.Children.Add(control);
            return [caption, control];
        }
        FrameworkElement[] Text(string name, string label, string current, Func<TextInputSettings, string, TextInputSettings> update)
        {
            var field = new TextBox { Name = name, Text = current, Margin = new Thickness(0, 3, 0, 8) };
            field.TextChanged += (_, _) => TrackProperties(); extendedEdits.Add(value => value.Input = update(value.Input ?? input, field.Text));
            return Add(label, field);
        }
        CheckBox Check(string name, string label, bool current, Func<TextInputSettings, bool, TextInputSettings> update)
        {
            var field = new CheckBox { Name = name, Content = label, IsChecked = current, Margin = new Thickness(0, 3, 0, 8) }; ExtendedProperties.Children.Add(field);
            field.Checked += (_, _) => TrackProperties(); field.Unchecked += (_, _) => TrackProperties(); extendedEdits.Add(value => value.Input = update(value.Input ?? input, field.IsChecked == true));
            return field;
        }
    }
}

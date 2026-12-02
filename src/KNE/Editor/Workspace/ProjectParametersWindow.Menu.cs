// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace KNE;

public sealed partial class ProjectParametersWindow
{
    private readonly MenuTransitionInput storyStartInput = new("StoryStartTransition");
    private readonly MenuTransitionInput mainMenuReturnInput = new("MainMenuReturnTransition");
    internal ComboBox RightMousePriorityInput { get; } = GraphicsSettingsEditor.Choice(
        [new GraphicsOption<string>("pause_menu", "Меню паузы"), new("scene_triggers", "Триггеры сцены")]);

    private Border MenuSettingsCard()
    {
        var panel = new StackPanel();
        var heading = Heading("Главное меню");
        heading.Margin = new(0);
        panel.Children.Add(heading);
        var start = Transition("Переход при старте истории", storyStartInput);
        var leave = Transition("Переход при выходе в главное меню", mainMenuReturnInput);
        panel.Children.Add(ParameterLayout.Columns(start, leave));

        var priority = new Grid();
        priority.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        priority.ColumnDefinitions.Add(new());
        priority.Children.Add(new TextBlock { Text = "Приоритет ПКМ", FontSize = 12, Margin = new(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
        RightMousePriorityInput.Margin = new(0);
        RightMousePriorityInput.MinHeight = 0;
        RightMousePriorityInput.Height = 24;
        System.Windows.Automation.AutomationProperties.SetName(RightMousePriorityInput, "Приоритет ПКМ");
        RightMousePriorityInput.ToolTip = "Если действует триггер ПКМ, он получит нажатие первым. В открытом меню ПКМ возвращает к сцене.";
        Grid.SetColumn(RightMousePriorityInput, 1);
        priority.Children.Add(RightMousePriorityInput);
        var loading = Switch("project_loading_notice", "Показывать уведомление «Загрузка проекта»", project.Engine.Game.ShowProjectLoadingNotice);
        loading.Margin = new(0);
        var options = ParameterLayout.Columns(loading, priority);
        panel.Children.Add(options);
        ParameterLayout.Compact(panel);
        options.Margin = new(0, 4, 0, 0);
        var card = Card(panel);
        card.Padding = new(12, 3, 12, 3);
        return card;

        static StackPanel Transition(string label, MenuTransitionInput input)
        {
            var field = new StackPanel();
            field.Children.Add(new TextBlock { Text = label, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            field.Children.Add(input);
            return field;
        }
    }

    private sealed class MenuTransitionInput : DockPanel
    {
        private static readonly GraphicsOption<string>[] kinds =
        [
            new("none", "Без перехода"), new("fade", "Fade"), new("dissolve", "Dissolve"), new("pixellate", "Pixellate"),
            new("wipe", "Wipe"), new("slide", "Slide"), new("slideaway", "Slideaway"), new("iris", "Iris")
        ];
        private static readonly GraphicsOption<string>[] directions =
        [
            new("left", "Влево"), new("right", "Вправо"), new("up", "Вверх"), new("down", "Вниз")
        ];
        private static readonly GraphicsOption<string>[] apertures = [new("in", "Из центра"), new("out", "К центру")];

        private readonly ComboBox kind = GraphicsSettingsEditor.Choice(kinds);
        private readonly ComboBox direction = GraphicsSettingsEditor.Choice(directions);
        private readonly TextBox duration = new() { Width = 48, ToolTip = "Длительность в секундах" };

        internal MenuTransitionInput(string name)
        {
            kind.Name = name + "Kind";
            direction.Name = name + "Direction";
            duration.Name = name + "Duration";
            direction.ToolTip = "Направление перехода";
            duration.Margin = new(4, 0, 0, 0);
            direction.Margin = new(4, 0, 0, 0);
            direction.Width = 104;
            kind.Margin = new(0);
            SetDock(duration, Dock.Right);
            SetDock(direction, Dock.Right);
            Children.Add(duration);
            Children.Add(direction);
            Children.Add(kind);
            kind.SelectionChanged += (_, _) => UpdateFields();
        }

        internal MenuTransitionSettings Value
        {
            get
            {
                string selected = (string?)kind.SelectedValue ?? "none";
                double seconds = 1;
                if (selected != "none" && !double.TryParse(duration.Text, NumberStyles.AllowDecimalPoint, CultureInfo.CurrentCulture, out seconds) &&
                    !double.TryParse(duration.Text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out seconds))
                    throw new InvalidDataException("Укажите длительность перехода в секундах.");
                var transition = new MenuTransitionSettings { Kind = selected, Direction = (string?)direction.SelectedValue ?? "left", Duration = seconds };
                transition.Validate();
                return transition;
            }
            set
            {
                kind.SelectedValue = value.Kind;
                direction.SelectedValue = value.Direction;
                duration.Text = value.Duration.ToString(CultureInfo.CurrentCulture);
            }
        }

        private void UpdateFields()
        {
            string? selected = kind.SelectedValue as string;
            bool hasDirection = selected is "wipe" or "slide" or "slideaway" or "iris";
            direction.Visibility = hasDirection ? Visibility.Visible : Visibility.Collapsed;
            var options = selected == "iris" ? apertures : directions;
            if (!ReferenceEquals(options, direction.ItemsSource))
            {
                direction.ItemsSource = options;
                direction.SelectedIndex = 0;
            }
            if (direction.SelectedIndex < 0) direction.SelectedIndex = 0;
            duration.Visibility = selected == "none" ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}

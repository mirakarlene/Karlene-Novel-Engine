// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;

namespace KNE;

/// <summary>Offers explicit migration with a backup or an independent new project.</summary>
internal sealed class ProjectCompatibilityWindow : Window
{
    internal ProjectCompatibilityAction Action { get; private set; }
    internal ProjectCompatibilityWindow(IReadOnlyList<ProjectCompatibilityIssue> issues)
    {
        var decision = new CompatibilityDecision(issues);
        Title = decision.Title;
        Width = 720; Height = 460; MinWidth = 580; MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var panel = new DockPanel { Margin = new Thickness(24) };
        panel.Children.Add(new TextBlock { Text = Title, FontSize = 21, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) });
        DockPanel.SetDock(panel.Children[^1], Dock.Top);
        var help = new TextBlock { Text = CompatibilityDecision.Help, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };
        DockPanel.SetDock(help, Dock.Top); panel.Children.Add(help);
        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        void Add(string text, ProjectCompatibilityAction action, bool enabled = true)
        {
            var button = new Button { Content = text, IsEnabled = enabled, Padding = new Thickness(12, 7, 12, 7), Margin = new Thickness(5) };
            button.Click += (_, _) => { Action = action; DialogResult = action != ProjectCompatibilityAction.Cancel; };
            buttons.Children.Add(button);
        }
        Add("Миграция данных", ProjectCompatibilityAction.Migrate, decision.CanMigrate);
        Add("Создать новый проект", ProjectCompatibilityAction.NewProject);
        Add("Отмена", ProjectCompatibilityAction.Cancel);
        DockPanel.SetDock(buttons, Dock.Bottom); panel.Children.Add(buttons);
        panel.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { Text = decision.Details, TextWrapping = TextWrapping.Wrap } });
        Content = panel;
    }
}

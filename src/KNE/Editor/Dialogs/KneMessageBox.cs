// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace KNE;

/// <summary>Palette-aware confirmation with the existing WPF result values.</summary>
internal sealed class KneMessageBox : Window
{
    internal MessageBoxResult Result { get; private set; }

    internal static MessageBoxResult Show(Window? owner, string message, string title, MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None, string? theme = null)
    {
        var dialog = new KneMessageBox(owner, message, title, buttons, image, defaultResult, theme);
        dialog.ShowDialog();
        return dialog.Result;
    }

    internal static MessageBoxResult Show(string message, string title, MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.None, MessageBoxResult defaultResult = MessageBoxResult.None) =>
        Show(Application.Current?.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive), message, title, buttons, image, defaultResult);

    internal KneMessageBox(Window? owner, string message, string title, MessageBoxButton buttons,
        MessageBoxImage image, MessageBoxResult defaultResult, string? theme = null)
    {
        Title = title;
        Width = 470;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        if (owner?.IsVisible == true) Owner = owner;
        WindowStartupLocation = Owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        if (owner?.TryFindResource("Editor.Background") is System.Windows.Media.Brush && owner.Resources.Contains("Editor.Surface"))
        {
            Resources.MergedDictionaries.Add(owner.Resources);
            SetResourceReference(BackgroundProperty, "Editor.Background");
            SetResourceReference(ForegroundProperty, "Editor.Text");
        }
        else EditorTheme.Apply(this, theme ?? "kne");

        var body = new StackPanel { Margin = new Thickness(18) };
        var content = new DockPanel();
        if (image != MessageBoxImage.None)
        {
            var symbol = new TextBlock
            {
                Text = image == MessageBoxImage.Question ? "?" : image == MessageBoxImage.Information ? "ⓘ" : "!",
                FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 12, 0)
            };
            symbol.SetResourceReference(TextBlock.ForegroundProperty, "Editor.Subtitle");
            AutomationProperties.SetName(symbol, image == MessageBoxImage.Error ? "Ошибка" :
                image == MessageBoxImage.Warning ? "Предупреждение" : title);
            DockPanel.SetDock(symbol, Dock.Left);
            content.Children.Add(symbol);
        }
        content.Children.Add(new ScrollViewer
        {
            MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap }
        });
        body.Children.Add(content);

        MessageBoxResult[] choices = buttons switch
        {
            MessageBoxButton.YesNo => [MessageBoxResult.Yes, MessageBoxResult.No],
            MessageBoxButton.YesNoCancel => [MessageBoxResult.Yes, MessageBoxResult.No, MessageBoxResult.Cancel],
            MessageBoxButton.OKCancel => [MessageBoxResult.OK, MessageBoxResult.Cancel],
            _ => [MessageBoxResult.OK]
        };
        Result = buttons switch
        {
            MessageBoxButton.OK => MessageBoxResult.OK,
            MessageBoxButton.YesNo => MessageBoxResult.No,
            _ => MessageBoxResult.Cancel
        };
        if (!choices.Contains(defaultResult)) defaultResult = choices[0];
        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0)
        };
        foreach (var choice in choices)
        {
            var button = new Button
            {
                Content = choice switch { MessageBoxResult.Yes => "Да", MessageBoxResult.No => "Нет", MessageBoxResult.Cancel => "Отмена", _ => "OK" },
                IsDefault = choice == defaultResult, IsCancel = choice == Result,
                MinWidth = 76, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(8, 0, 0, 0)
            };
            if (button.IsDefault) Loaded += (_, _) => button.Focus();
            button.Click += (_, _) => { Result = choice; Close(); };
            actions.Children.Add(button);
        }
        body.Children.Add(actions);
        Content = body;
    }
}

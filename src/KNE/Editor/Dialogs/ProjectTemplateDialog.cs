// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.IO;

namespace KNE;

internal sealed class ProjectTemplateDialog : Window
{
    private readonly TextBox holder = new() { Name = "CopyrightHolderInput", VerticalContentAlignment = VerticalAlignment.Center };
    internal bool BackRequested { get; private set; }
    internal ProjectLicense License { get; private set; }
    internal string CopyrightHolder => holder.Text.Trim();

    internal ProjectTemplateDialog(string theme, ProjectAuthoringMode mode,
        ProjectLicense license = ProjectLicense.None, string copyrightHolder = "")
    {
        Title = "Шаблоны";
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        License = license;
        holder.Text = copyrightHolder;
        Resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("/KNE;component/Editor/Dialogs/ProjectCreationCards.xaml", UriKind.Relative)
        });

        var body = new StackPanel { Margin = new Thickness(16) };
        var tiles = new UniformGrid { Columns = 4, Rows = 2, Margin = new Thickness(0, 0, 0, 6) };
        var emptyTile = new StackPanel();
        var icon = ProjectFileFormats.BlankFileIcon();
        icon.HorizontalAlignment = HorizontalAlignment.Center;
        emptyTile.Children.Add(icon);
        emptyTile.Children.Add(new TextBlock { Text = "Пустой шаблон", TextAlignment = TextAlignment.Center });
        var empty = new Button
        {
            Content = emptyTile, Width = 148, Height = 82, Margin = new Thickness(3)
        };
        tiles.Children.Add(empty);
        for (int slot = 1; slot < 8; slot++)
        {
            var placeholder = new Button
            {
                Content = new TextBlock { Text = "…", FontSize = 26 },
                Width = 148, Height = 82, Margin = new Thickness(3)
            };
            placeholder.Click += (_, _) => EditorPromptWindow.ShowDevelopmentNotice(this, theme);
            tiles.Children.Add(placeholder);
        }
        body.Children.Add(tiles);
        var sceneFormat = mode == ProjectAuthoringMode.Visual ? ProjectFileFormats.Graph : ProjectFileFormats.Krl;
        string scene = "main" + sceneFormat.Extension;
        var description = new TextBlock
        {
            Text = $"Пустой шаблон создаёт системные папки, project.json, README.txt, стартовую сцену {scene} и скрипт диагностики gamelogic.lua.",
            TextWrapping = TextWrapping.Wrap, MaxWidth = 608, Margin = new Thickness(3, 2, 3, 10),
            Visibility = Visibility.Hidden
        };
        description.SetResourceReference(TextBlock.ForegroundProperty, "Editor.Muted");
        body.Children.Add(description);

        var contents = new UniformGrid { Columns = 5, Rows = 2, Height = 108 };
        var preview = new Border { Child = contents, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Padding = new Thickness(5), Margin = new Thickness(3, 0, 3, 10) };
        preview.SetResourceReference(Border.BackgroundProperty, "Editor.Background");
        preview.SetResourceReference(Border.BorderBrushProperty, "Editor.Border");
        body.Children.Add(preview);

        var actions = new DockPanel { Name = "TemplateActions" };
        var cancel = new Button { Content = "Отмена", IsCancel = true, Padding = new Thickness(12, 4, 12, 4) };
        cancel.Click += (_, _) => DialogResult = false;
        DockPanel.SetDock(cancel, Dock.Left);
        actions.Children.Add(cancel);
        var back = new Button { Content = "Назад", Padding = new Thickness(12, 4, 12, 4) };
        back.Click += (_, _) => { BackRequested = true; DialogResult = false; };
        DockPanel.SetDock(back, Dock.Right);
        actions.Children.Add(back);
        var confirm = new Button
        {
            Content = "Подтвердить", IsDefault = true, IsEnabled = false, Padding = new Thickness(12, 4, 12, 4),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        confirm.Click += (_, _) => { if (confirm.IsEnabled) DialogResult = true; };
        actions.Children.Add(confirm);
        bool templateSelected = false;
        var licenseCards = new UniformGrid { Name = "LicenseCards", Columns = 3, Rows = 3 };
        var licenseBody = new StackPanel { Width = 608 };
        licenseBody.Children.Add(licenseCards);
        var holderLabel = new Label { Content = "Правообладатель (обязательно)", Target = holder };
        holderLabel.SetResourceReference(ForegroundProperty, "Editor.Text");
        AutomationProperties.SetName(holder, "Правообладатель проекта");
        var holderRow = new DockPanel { Margin = new Thickness(4) };
        DockPanel.SetDock(holderLabel, Dock.Left);
        holderRow.Children.Add(holderLabel);
        holderRow.Children.Add(holder);
        licenseBody.Children.Add(holderRow);
        var additional = new Expander
        {
            Name = "TemplateAdvanced", Header = "Дополнительно", Content = licenseBody,
            Margin = new Thickness(3, 0, 3, 10), IsExpanded = license != ProjectLicense.None
        };
        additional.SetResourceReference(ForegroundProperty, "Editor.Text");
        body.Children.Add(additional);
        var cardStyle = (Style)FindResource("SetupCard");
        foreach (var choice in ProjectLicenses.Cards)
        {
            var tile = new DockPanel();
            var licenseIcon = new Viewbox { Width = 20, Height = 20, Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Top, Child = ProjectFileFormats.BlankFileIcon() };
            DockPanel.SetDock(licenseIcon, Dock.Left);
            tile.Children.Add(licenseIcon);
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = choice.Title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var details = new TextBlock { Text = choice.Description, FontSize = 11, TextWrapping = TextWrapping.Wrap };
            details.SetResourceReference(TextBlock.ForegroundProperty, "Editor.Muted");
            text.Children.Add(details);
            tile.Children.Add(text);
            var card = new RadioButton
            {
                Content = tile, GroupName = "ProjectLicense", Style = cardStyle,
                Padding = new Thickness(6, 4, 6, 4), Margin = new Thickness(4, 2, 4, 2),
                IsChecked = choice.License == License, Tag = choice.License
            };
            AutomationProperties.SetName(card, choice.Title);
            AutomationProperties.SetHelpText(card, choice.Description);
            card.Checked += (_, _) => { License = choice.License; UpdateConfirmation(); };
            licenseCards.Children.Add(card);
        }
        holder.TextChanged += (_, _) => UpdateConfirmation();
        UpdateConfirmation();

        empty.Click += (_, _) =>
        {
            if (templateSelected) return;
            templateSelected = true;
            description.Visibility = Visibility.Visible;
            var formats = ProjectFileFormats.CreateGroups.SelectMany(group => group).ToArray();
            var folder = formats.Single(format => format.IsDirectory);
            foreach (string name in new[] { "game", "engine", "plugins", "saves", "metadata" })
                AddPreviewIcon(name, folder);
            AddPreviewIcon("project.json", formats.Single(format => format.Extension == ".json"));
            AddPreviewIcon("README.txt", formats.Single(format => format.Extension == ".txt"));
            AddPreviewIcon(sceneFormat.Folder + "/" + scene, sceneFormat);
            AddPreviewIcon(ProjectDiagnosticsTemplate.CodePath, ProjectFileFormats.Lua);
            empty.SetResourceReference(BorderBrushProperty, "KNE.AccentBrush");
            UpdateConfirmation();
            if (confirm.IsEnabled) confirm.Focus();
        };
        body.Children.Add(actions);

        Content = body;
        EditorTheme.Apply(this, theme);

        void UpdateConfirmation()
        {
            bool needsHolder = ProjectLicenses.Get(License).RequiresHolder;
            holderRow.Visibility = needsHolder ? Visibility.Visible : Visibility.Collapsed;
            confirm.IsEnabled = templateSelected && (!needsHolder || ProjectLicenses.IsValidHolder(CopyrightHolder));
        }

        void AddPreviewIcon(string path, ProjectFileFormat format)
        {
            var item = new StackPanel { ToolTip = path, HorizontalAlignment = HorizontalAlignment.Center };
            var fileIcon = ProjectFileFormats.Icon(format);
            fileIcon.HorizontalAlignment = HorizontalAlignment.Center;
            item.Children.Add(fileIcon);
            item.Children.Add(new TextBlock { Text = Path.GetFileName(path), TextAlignment = TextAlignment.Center });
            contents.Children.Add(item);
        }
    }
}

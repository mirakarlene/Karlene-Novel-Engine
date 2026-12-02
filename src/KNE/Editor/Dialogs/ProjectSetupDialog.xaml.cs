// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace KNE;

/// <summary>Window, graphics and palette choices for a new project.</summary>
public partial class ProjectSetupDialog : Window
{
    internal sealed record Draft(string Resolution, string Width, string Height, string GraphicsApi, int MaxFps, string Palette);

    internal bool BackRequested { get; private set; }
    private ProjectResolution? resolution = ProjectCreationOptions.Resolutions[0];
    private string palette = "violet";
    /// <summary>The validated choices submitted for the new project.</summary>
    public ProjectCreationOptions Options
    {
        get
        {
            int width = resolution?.Width ?? Dimension(CustomWidthInput.Text, "Ширина");
            int height = resolution?.Height ?? Dimension(CustomHeightInput.Text, "Высота");
            var options = new ProjectCreationOptions { Width = width, Height = height, GraphicsApi = (string?)GraphicsApiInput.SelectedValue ?? "auto", MaxFps = (int?)FrameRateInput.SelectedValue ?? 60, Palette = palette };
            options.Validate(); return options;
        }
    }
    public ProjectSetupDialog()
    {
        InitializeComponent();
        Width = Math.Min(Width, SystemParameters.WorkArea.Width - 24);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height - 24);
        MinWidth = Math.Min(760, Width);
        MinHeight = Math.Min(520, Height);
        GraphicsApiInput.ItemsSource = GraphicsSettings.Apis; GraphicsApiInput.SelectedValue = "auto";
        FrameRateInput.ItemsSource = GraphicsSettings.FrameRates; FrameRateInput.SelectedValue = 60;
        foreach (var preset in ProjectCreationOptions.Resolutions) AddResolution(preset);
        AddResolution(null);
        foreach (var item in ProjectCreationOptions.Palettes) AddPalette(item);
    }
    private static int Dimension(string text, string name) => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int number) ? number : throw new InvalidDataException(name + ": введите целое число пикселей.");
    private RadioButton Card(string name, string group, object content)
    {
        var card = new RadioButton { Name = name, GroupName = group, Content = content, Style = (Style)FindResource("SetupCard") };
        RegisterName(name, card); return card;
    }
    private void AddResolution(ProjectResolution? preset)
    {
        var body = new StackPanel();
        var canvas = new Canvas { Width = 160, Height = 72, HorizontalAlignment = HorizontalAlignment.Center };
        double width = (preset?.Width ?? 1920) * .035, height = (preset?.Height ?? 1080) * .035;
        var screen = new Border { Width = width, Height = height, CornerRadius = new(3), BorderThickness = new(1.5), BorderBrush = new SolidColorBrush(Color.FromRgb(167, 144, 241)), Background = new LinearGradientBrush(Color.FromRgb(59, 40, 95), Color.FromRgb(124, 92, 255), 45) };
        Canvas.SetLeft(screen, (160 - width) / 2); Canvas.SetTop(screen, (72 - height) / 2); canvas.Children.Add(screen);
        if (preset == null)
            screen.Child = new TextBlock { Text = "?", Foreground = Brushes.White, FontSize = 9, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        body.Children.Add(canvas);
        body.Children.Add(new TextBlock { Text = preset == null ? "Свой вариант" : $"{preset.Width}×{preset.Height}", FontWeight = FontWeights.SemiBold, FontSize = 15, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new(0, 2, 0, 3) });
        var card = Card("Resolution_" + (preset?.Id ?? "custom"), "Resolution", body); card.Tag = preset;
        card.Checked += (_, _) => { resolution = preset; CustomResolutionFields.IsEnabled = preset == null; SetupErrorText.Text = ""; };
        ResolutionCards.Children.Add(card); if (preset?.Id == "fhd") card.IsChecked = true;
    }
    private void AddPalette(GraphicsOption<string> item)
    {
        var theme = new GameTheme(); if (item.Value != "violet") ThemePalettes.Apply(theme, item.Value);
        SolidColorBrush Brush(string color) => new((Color)ColorConverter.ConvertFromString(color));
        var body = new StackPanel(); var preview = new Border { Height = 28, CornerRadius = new(5), Background = Brush(theme.BackgroundColor), Padding = new(7) };
        var swatches = new UniformGrid { Columns = 3 };
        foreach (string color in new[] { theme.PatternColor, theme.AccentColor, theme.ButtonColor }) swatches.Children.Add(new Border { Background = Brush(color), Margin = new(3, 0, 3, 0), CornerRadius = new(2) });
        preview.Child = swatches; body.Children.Add(preview); body.Children.Add(new TextBlock { Text = item.Label, FontSize = 12, TextAlignment = TextAlignment.Center, Margin = new(0, 3, 0, 0) });
        var card = Card("Palette_" + item.Value, "Palette", body); card.Tag = item.Value;
        card.Checked += (_, _) => palette = item.Value; PaletteCards.Children.Add(card); card.IsChecked = item.Value == "violet";
    }
    internal bool? ShowSettings()
    {
        BackRequested = false;
        return ShowDialog();
    }

    internal Draft ReadDraft() => new(resolution?.Id ?? "custom", CustomWidthInput.Text, CustomHeightInput.Text,
        (string?)GraphicsApiInput.SelectedValue ?? "auto", (int?)FrameRateInput.SelectedValue ?? 60, palette);

    internal void RestoreDraft(Draft draft)
    {
        CustomWidthInput.Text = draft.Width;
        CustomHeightInput.Text = draft.Height;
        ((RadioButton)FindName("Resolution_" + draft.Resolution)).IsChecked = true;
        GraphicsApiInput.SelectedValue = draft.GraphicsApi;
        FrameRateInput.SelectedValue = draft.MaxFps;
        ((RadioButton)FindName("Palette_" + draft.Palette)).IsChecked = true;
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        BackRequested = true;
        DialogResult = false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (!TryReadOptions(out _)) return;
        DialogResult = true;
    }
    internal bool TryReadOptions(out ProjectCreationOptions? options)
    {
        try { options = Options; SetupErrorText.Text = ""; return true; }
        catch (InvalidDataException error) { options = null; SetupErrorText.Text = error.Message; return false; }
    }
}

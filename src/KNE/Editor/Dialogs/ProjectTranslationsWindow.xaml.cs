// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace KNE;

internal partial class ProjectTranslationsWindow : Window
{
    private readonly TranslationSession session;

    private static readonly ProjectFileFormat[] Formats =
    [
        new(".txt", "TXT", "≡", "#53647B"), new(".md", "Markdown", "M↓", "#7166B5"),
        new(".json", "JSON", "{}", "#916219"), new(".pdf", "PDF", "P", "#AE483F"),
        new(".docx", "Word", "W", "#2856AD")
    ];
    private readonly ProjectInfo project;
    private readonly string originalLanguage;
    private readonly CancellationToken token;

    private bool operationInProgress;

    internal ProjectTranslationsWindow(Window owner, string theme, ProjectInfo project,
        IReadOnlyDictionary<string, string> openSources, CancellationToken token)
    {
        InitializeComponent();
        this.project = project;
        this.token = token;
        session = new(project, token);
        originalLanguage = session.Original;
        Owner = owner;
        EditorTheme.Apply(this, theme);
        OriginalLanguageLabel.Text = ProjectTranslations.LanguageLabel(originalLanguage);
        foreach (var format in Formats)
        {
            AddExportButton(OriginalFormats, format, translate: false);
            AddExportButton(TranslationFormats, format, translate: true);
        }
        Loaded += async (_, _) => await RunAsync(async () =>
        {
            await session.LoadAsync(openSources);
            LanguageInput.ItemsSource = session.Languages;
            RefreshLanguage();
        });
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (PresentationSource.FromVisual(this) is HwndSource { CompositionTarget: { } target } &&
            Background is SolidColorBrush fill)
            target.BackgroundColor = Color.FromRgb(fill.Color.R, fill.Color.G, fill.Color.B);
    }

    private void AddExportButton(Panel panel, ProjectFileFormat format, bool translate)
    {
        string label = "Экспорт " + (translate ? "перевода " : "оригинала ") + format.Extension;
        var button = new Button { Content = ProjectFileFormats.Icon(format), ToolTip = label, Padding = new(3), Margin = new(0, 0, 5, 4) };
        AutomationProperties.SetName(button, label);
        button.Click += async (_, _) => await RunAsync(() => ExportAsync(format, translate), opensPicker: true);
        panel.Children.Add(button);
    }

    private void SelectLanguage_Click(object sender, RoutedEventArgs args) =>
        _ = RunAsync(() => { session.SelectLanguage(LanguageInput.Text); RefreshLanguage(); return Task.CompletedTask; });

    private void RefreshLanguage()
    {
        LanguageInput.Text = session.Language;
        TargetLanguageLabel.Text = ProjectTranslations.LanguageLabel(session.Language);
        Entries.ItemsSource = session.Rows;
        if (session.Rows.Length > 0) Entries.ScrollIntoView(session.Rows[0]);
        Status.Text = session.Status;
        if (session.Skipped.Length > 0) Status.ToolTip = string.Join("\n", session.Skipped);
    }

    private async void Save_Click(object sender, RoutedEventArgs args) => await RunAsync(async () =>
    {
        await session.SaveAsync();
        Status.Text = session.Status;
    });

    private async Task ExportAsync(ProjectFileFormat format, bool translate)
    {
        if (session.Language.Length == 0) return;
        var picker = new SaveFileDialog { Filter = format.Filter, DefaultExt = format.Extension,
            FileName = "texts-" + (translate ? session.Language : originalLanguage) + format.Extension, InitialDirectory = project.Path };
        if (picker.ShowDialog(this) != true) return;
        Body.IsEnabled = false;
        await session.ExportAsync(picker.FileName, format.Extension, translate);
        Status.Text = session.Status;
    }

    private async void Import_Click(object sender, RoutedEventArgs args) => await RunAsync(async () =>
    {
        if (session.Language.Length == 0) return;
        var picker = new OpenFileDialog { Filter = "Переводы (*.json;*.docx)|*.json;*.docx", InitialDirectory = project.Path };
        if (picker.ShowDialog(this) != true) return;
        Body.IsEnabled = false;
        await session.ImportAsync(picker.FileName);
        Status.Text = session.Status;
    }, opensPicker: true);

    private async Task RunAsync(Func<Task> action, bool opensPicker = false)
    {
        if (operationInProgress) return;
        operationInProgress = true;
        if (!opensPicker) Body.IsEnabled = false;
        try { await action(); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { Close(); }
        catch (Exception error) { Status.Text = error.Message; }
        finally { Body.IsEnabled = true; operationInProgress = false; }
    }
}

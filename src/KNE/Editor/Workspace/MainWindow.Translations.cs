// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Data;

namespace KNE;

public partial class MainWindow
{
    private void AddTranslationsButton()
    {
        var button = AddPluginButton("Диалоги / переводы", ShowProjectTranslations, 10);
        button.Margin = new Thickness(8, 0, 8, 0);
        button.SetBinding(HeightProperty, new Binding(nameof(ActualHeight)) { Source = AppearanceButton });
    }

    private IReadOnlyDictionary<string,string> TranslationSources() =>
        OpenEditors.Where(editor => editor.Document != null).ToDictionary(editor => editor.Document!.FilePath,
            editor => editor.CaptureNavigationSource(), StringComparer.OrdinalIgnoreCase);

    private void ShowProjectTranslations()
    {
        if (currentProject is not { } project) return;
        var drafts = TranslationSources();
        new ProjectTranslationsWindow(this, settings.Theme, project, drafts, lifetime.Token).ShowDialog();
    }
}

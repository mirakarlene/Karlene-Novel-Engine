// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace KNE.Tests.Phase9;

// Drive the real WPF dialogs in their nested dispatcher. Only the OS file
// pickers are substituted, so no user profile or document can be selected.
internal sealed class OperationDialogs : IDisposable
{
    private readonly MainWindow owner;
    private readonly DispatcherTimer timer = new() { Interval=TimeSpan.FromMilliseconds(30) };
    private int waits;
    internal bool AcceptImport, Translated;
    internal int Reviews;
    internal string? Failure;

    internal OperationDialogs(MainWindow owner)
    {
        this.owner = owner;
        timer.Tick += Check;
        timer.Start();
    }

    private void Check(object? sender,EventArgs args)
    {
        var popup = owner.OwnedWindows.Cast<Window>().FirstOrDefault(w=>w.IsVisible);
        if (popup == null) return;
        try
        {
            switch (popup)
            {
                case ProjectTranslationsWindow translations:
                    if (!translations.Status.Text.StartsWith("Строк:") && waits++ < 250) return;
                    Translated = translations.Status.Text.StartsWith("Строк:");
                    if (!Translated) Failure = translations.Status.Text;
                    translations.Close();
                    break;
                case ImportReviewWindow review:
                    Reviews++;
                    if (AcceptImport) review.AdaptedEditor.Text += "\n-- reviewed";
                    review.DialogResult = AcceptImport;
                    break;
                case ReleaseAnalysisWindow analysis:
                    if (!analysis.ContinueButton.IsEnabled) Failure = analysis.Summary.Text;
                    analysis.DialogResult = analysis.ContinueButton.IsEnabled;
                    break;
                case { Title:"Импорт файла", Content:StackPanel groups }:
                    groups.Children.OfType<Panel>().SelectMany(g => g.Children.OfType<Button>())
                        .Single(b => b.Tag is ProjectFileFormat { Extension:".rpy" })
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    break;
                default: Failure = popup.Title; popup.Close(); break;
            }
        }
        catch (Exception error) { Failure = error.Message; popup.Close(); }
    }

    public void Dispose()
    {
        timer.Stop();
        timer.Tick -= Check;
    }
}
#endif

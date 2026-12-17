// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Reflection;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;

namespace KNE;

internal partial class HelpChoicesWindow : Window
{
    internal bool ShowTutorials { get; private set; }

    internal HelpChoicesWindow(Window owner, string theme)
    {
        InitializeComponent();
        if (new System.Windows.Interop.WindowInteropHelper(owner).Handle != 0) Owner = owner;
        EditorTheme.Apply(this, theme);
    }

    private void Guide_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Tutorials_Click(object sender, RoutedEventArgs e)
    {
        ShowTutorials = true;
        DialogResult = true;
    }

    private void About_Click(object sender, RoutedEventArgs e)
    {
        var assembly = typeof(HelpChoicesWindow).Assembly;
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString();
        AboutVersion.Text = "Версия " + version;
        if (AboutLogo.Source == null)
        {
            var resource = new Uri($"pack://application:,,,/{assembly.GetName().Name};component/Resources/KneLogo.png");
            using var png = Application.GetResourceStream(resource).Stream;
            AboutLogo.Source = BitmapFrame.Create(png, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        }
        HelpTiles.Visibility = Visibility.Collapsed;
        AboutPage.Visibility = Visibility.Visible;
        AboutBack.Focus();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        AboutPage.Visibility = Visibility.Collapsed;
        HelpTiles.Visibility = Visibility.Visible;
        AboutTile.Focus();
    }

    private void Repository_RequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        e.Handled = true;
        try { using var browser = Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception error)
        { KneMessageBox.Show(this, error.Message, "Открытие GitHub", image: MessageBoxImage.Error); }
    }
}

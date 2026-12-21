// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace KNE;

internal static class WpfScenePresentation
{
    internal static GameViewport Viewport(FrameworkElement stage, Size client)
    {
        var dpi = VisualTreeHelper.GetDpi(stage);
        return new(client.Width, client.Height, dpi.DpiScaleX, dpi.DpiScaleY, stage.Width, stage.Height);
    }

    internal static void SetDialogue(TextBlock speaker, TextBlock line, string name, string text)
    {
        speaker.Text = name;
        speaker.Visibility = name.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        line.Text = text;
    }
}

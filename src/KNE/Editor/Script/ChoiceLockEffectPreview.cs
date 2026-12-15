// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace KNE;

internal sealed class ChoiceLockEffectPreview : TextBlock
{
    private const string Sample = "Пример ответа";
    private readonly DispatcherTimer timer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(80) };
    private double seconds;

    public static readonly DependencyProperty EffectKeyProperty = DependencyProperty.Register(
        nameof(EffectKey), typeof(string), typeof(ChoiceLockEffectPreview), new FrameworkPropertyMetadata("dim", Refresh));

    public static readonly DependencyProperty AnimateProperty = DependencyProperty.Register(
        nameof(Animate), typeof(bool), typeof(ChoiceLockEffectPreview), new FrameworkPropertyMetadata(false, Refresh));

    public string EffectKey { get => (string)GetValue(EffectKeyProperty); set => SetValue(EffectKeyProperty, value); }
    public bool Animate { get => (bool)GetValue(AnimateProperty); set => SetValue(AnimateProperty, value); }

    public ChoiceLockEffectPreview()
    {
        timer.Tick += (_, _) =>
        {
            seconds += timer.Interval.TotalSeconds;
            ChoiceOptionButton.ApplyLabelEffect(this, Sample, EffectKey, seconds, animate: true);
        };
        IsVisibleChanged += (_, _) => Refresh();
        Loaded += (_, _) => Refresh();
        Unloaded += (_, _) => timer.Stop();
        Refresh();
    }

    private static void Refresh(DependencyObject target, DependencyPropertyChangedEventArgs _) =>
        ((ChoiceLockEffectPreview)target).Refresh();

    private void Refresh()
    {
        // The selected item stays still. Animate the samples only while the drop-down is visible.
        bool animate = Animate && IsLoaded && IsVisible && SystemParameters.ClientAreaAnimation && ChoiceOptionButton.EffectUsesAnimation(EffectKey);
        if (animate && timer.IsEnabled) return;
        seconds = 0;
        ChoiceOptionButton.ApplyLabelEffect(this, Sample, EffectKey, seconds, animate);
        if (animate) timer.Start();
        else timer.Stop();
    }
}

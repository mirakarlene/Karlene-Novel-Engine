// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using Xunit;

namespace KNE.Tests;

public sealed class WindowsEditorNotificationsTests
{
    [Theory]
    [InlineData("quiet", .25f)]
    [InlineData("normal", .60f)]
    [InlineData("loud", .95f)]
    public void PresetVolumeRaisesQuietSamplesToTheSelectedPeak(string level, float expected)
    {
        const float inputPeak = .10f;
        Assert.Equal(expected, WindowsEditorNotifications.PresetGain(level, inputPeak) * inputPeak, 3);
        Assert.InRange(WindowsEditorNotifications.PresetGain(level, 1f), 0, 1f);
    }

    private sealed class WindowsToastFactAttribute : FactAttribute
    {
        public WindowsToastFactAttribute() { if (Environment.GetEnvironmentVariable("KNE_TOAST_TEST") != "1") Skip = "Opt-in real Windows Action Center test (KNE_TOAST_TEST=1)."; }
    }
    [WindowsToastFact]
    public Task RealWindowsActionCenterAcceptsUnicodeToastWithoutKeepingEditorInBackground() => WorkspaceTabsTests.Sta(async () =>
    {
        using var delivery = new WindowsEditorNotifications(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        string result = await delivery.ShowAsync(new("test", "Проверка KNE: резервные копии и автосохранение работают через настройки редактора."), new() { Toasts = true }, timeout.Token);
        Assert.Equal("Тост передан в Windows Action Center.", result);
        delivery.Dispose(); Assert.Equal("Закрыто", await delivery.ShowAsync(new("test", "Не отправлять после закрытия"), new(), timeout.Token));
    });
}

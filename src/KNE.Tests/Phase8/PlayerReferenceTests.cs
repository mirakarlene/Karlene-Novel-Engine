// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Windows;
using System.Windows.Controls;
using KNE.Tests.Compatibility;
using KNE.Tests.Phase4;
using Xunit;
using static KNE.Tests.Compatibility.PlayerTests;

namespace KNE.Tests.Phase8;

public sealed class PlayerReferenceTests
{
    internal static readonly string ChoiceScript = """
            function main()
                set_text_speed(0)
                d(nil, state.order)
                state.route = kne_choice([[{"prompt":"Выход","options":[{"text":""},{"text":"Дальше"}]}]])
                text_input([[{"variable":"answer","prompt":"Имя"}]])
                d(nil, state.route .. ':' .. state.answer)
                kne_end('menu', '')
            end
            """.Replace("\r\n", "\n");

    [Fact]
    public Task MenuChoiceInputHistoryAndRestart() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("A");
        // Preserve A's two init scripts and menu. Only the disposable copy
        // gets a choice so the original performance control stays comparable.
        await File.WriteAllTextAsync(Path.Combine(copy.Root, "game/scenes/main.krl"), ChoiceScript);
        var window = CreateWindow(await copy.LoadAsync());
        try
        {
            window.Show();
            IGameSession? previous = null;
            // Deliberately change both inputs on restart. A stale answer or
            // a click routed to the previous session must fail the next line.
            foreach (var (option, name) in new[] { (1, "Мира"), (2, "Ира") })
            {
                await Start(window);
                var session = PresentationTests.Session(window);
                Assert.NotSame(previous, session);
                Assert.Equal("first|second", window.DialogueText.Text);
                await window.ContinueDialogueAsync();
                await PresentationTests.WaitForManualChoice(window);
                var buttons = window.ChoicePanel.Children.Cast<Button>().ToArray();
                Assert.Equal(new[] { "", "Дальше" }, buttons.Select(b => ((TextBlock)b.Content).Text));
                Assert.Equal(option, buttons[option - 1].Tag);
                Click(buttons[option - 1]);
                var input = window.PlayerInput;
                await Until(() => input.Answer.IsVisible && input.SubmitButton.IsEnabled);
                Assert.Empty(input.Answer.Text);
                input.Answer.Text = name;
                Click(input.SubmitButton);
                await Until(() => window.CanContinueDialogue);
                string expected = $"{option}:{name}";
                Assert.Equal(expected, session.Story.Text);
                Assert.Equal(expected, window.DialogueText.Text);

                Click(window.HistoryButton);
                await Until(() => window.HistoryScreen.IsVisible);
                Assert.NotEmpty(window.HistoryEntries.Items);
                Click(window.HistoryBackButton);
                await Until(() => !window.HistoryScreen.IsVisible && window.CanContinueDialogue);
                Assert.Same(session, PresentationTests.Session(window));
                Assert.Equal(expected, window.DialogueText.Text);
                await window.ContinueDialogueAsync();
                await Until(() => window.MenuOverlay.IsVisible && window.StartButton.IsEnabled);
                Assert.False(window.DialoguePanel.IsVisible);
                Assert.Null(window.PresentationMismatch);
                previous = session;
            }
        }
        finally { await window.CloseForProjectDeletionAsync(); }
    });

    private static void Click(Button button)
    {
        Assert.True(button.IsVisible && button.IsEnabled, button.Name);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
}

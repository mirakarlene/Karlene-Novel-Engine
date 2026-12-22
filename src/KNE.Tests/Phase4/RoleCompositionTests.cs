// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Collections.Immutable;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using KNE.Tests.Compatibility;
using Xunit;
using static KNE.Tests.Compatibility.PlayerTests;

namespace KNE.Tests.Phase4;

public sealed class RoleCompositionTests
{
    [Fact]
    public void IncompleteInventoryAndWorkerViewsRequireWpfBeforeActivation()
    {
        using var copy = new CompatibilityProject("E");
        var policy = new PluginPreflight(PluginRole.Player, true, false, false, []);
        var manifest = Path.Combine(copy.Root, "plugins/ui.kneplugin.json");
        var dynamic = PluginMetadata.InspectProject(copy.Root, manifest, policy, PluginShell.LegacyWpf).Descriptor!;
        var screen = PluginPreflight.Describe("view", PluginRole.Worker, new(null, null, null, null, null,
            new Dictionary<string, int> { ["screens"] = 1 }));
        int starts = 0;
        string Unexpected() { starts++; return "portable"; }
        var unknown = RoleShell<string>.Select(PluginRole.Player, [dynamic], () => "legacy", Unexpected);
        Assert.Equal("unknown-v1: compat", unknown.Reason);
        Assert.Equal(PluginShell.LegacyWpf, unknown.Shell);
        Assert.Equal("unknown-inventory", RoleShell<string>.Select(PluginRole.Editor, null, () => "editor", Unexpected).Reason);
        Assert.Equal("requires-wpf: view", RoleShell<string>.Select(PluginRole.Player, [screen], () => "legacy", Unexpected).Reason);
        Assert.Equal("requires-wpf: view", Assert.Throws<NotSupportedException>(() =>
            RoleShell<string>.Select(PluginRole.Player, [screen], null, Unexpected)).Message);
        Assert.Throws<NotSupportedException>(() => RoleShell<string>.Select(PluginRole.Editor, [screen], Unexpected, Unexpected));
        Assert.Throws<NotSupportedException>(() => RoleShell<string>.Select(PluginRole.Player,
            [dynamic with { SchemaVersion = 99 }], Unexpected, Unexpected));
        Assert.Equal(0, starts);
    }

    [Fact]
    public void OnlyAnUnavailableFactoryMayFallBackBeforeStart()
    {
        var portable = new PluginDescriptor("math", 1, PluginRole.Worker, ImmutableDictionary<string, int>.Empty,
            PluginRequirements.Portable, true);
        int fallbacks = 0, starts = 0;
        Action Legacy() { fallbacks++; return () => starts++; }
        var selected = RoleShell<Action>.Select(PluginRole.Player, [portable], Legacy, () => () => starts++);
        Assert.Equal(PluginShell.Portable, selected.Shell);
        Assert.Null(selected.Reason);
        Assert.Throws<OperationCanceledException>(() => RoleShell<Action>.Select(PluginRole.Player, [], Legacy,
            () => throw new OperationCanceledException()));
        Assert.Equal(0, fallbacks);
        var fallback = RoleShell<Action>.Select(PluginRole.Player, [], Legacy,
            () => throw new NotSupportedException("surface"));
        Assert.Equal("unavailable: surface", fallback.Reason);
        Assert.Equal(0, starts);
        fallback.Factory();
        Assert.Equal(1, starts);
        Assert.Equal(1, fallbacks);
    }

    [Fact]
    public Task EditorAndPlayerKeepSeparateRegistriesForTheSameExtension() => WorkspaceTabsTests.Sta(async () =>
    {
        using var copy = new CompatibilityProject("E");
        var project = await copy.LoadAsync();
        var previous = PluginCatalog.Current;
        PluginHost? editorHost = null, playerHost = null;
        var editor = new EditorWindowFactory
        {
            Plugins = (path, window, settings) => editorHost = new(path, true, window, PluginSandbox.Trusted)
        }.Create();
        GameWindow? player = null;
        try
        {
            PluginSdkPresentationTests.Invoke(editor, "LoadEditorPlugins", copy.Root);
            Assert.NotNull(editorHost);
            Assert.Same(editor, editorHost.Api.Engine);
            Assert.Equal("tab", Assert.Single(editorHost.Api.tabs).Id);
            Assert.Empty(editorHost.Api.screens);

            var factory = new PlayerWindowFactory
            {
                Plugins = (input, window) => playerHost = new(input.Path, false, window, PluginSandbox.Trusted)
            };
            player = await factory.CreateAsync(project, deferBackground: false);
            PluginSdkPresentationTests.Invoke(player, "PreparePresentation");
            Assert.NotNull(playerHost);
            Assert.Same(player, playerHost.Api.Engine);
            Assert.Equal("screen", Assert.Single(playerHost.Api.screens).Id);
            Assert.Empty(playerHost.Api.tabs);
            await player.CloseForProjectDeletionAsync();
            Assert.Null(playerHost.Api.Engine);
            Assert.Same(editorHost.Api, PluginCatalog.Current);
            PluginSdkPresentationTests.Invoke(editor, "UnloadEditorPlugins");
            Assert.Null(editorHost.Api.Engine);
        }
        finally
        {
            if (player != null) await player.CloseForProjectDeletionAsync();
            editor.Close();
            PluginCatalog.Current = previous;
        }
    });

    [Fact]
    public async Task ScreenFailureResumesConfirmedStateWithoutAnotherTurn()
    {
        using var copy = new CompatibilityProject("E");
        var project = await copy.LoadAsync();
        var session = new PluginSdkPresentationTests.ScreenSession(project.Engine.RuntimeDefaults(project.Title));
        var presenter = new RuntimePresenter();
        var frames = new List<PresentationUpdate>();
        int old = 0, rejected = 0, current = 0;
        await using (var player = new PresentationReceiver(session.AsRuntimeSession(), presenter))
        {
            await player.Replace(() => new(id => id == "screen", frames.Add, () => old++));
            session.SetState(1, ["screen"]);
            var first = (await player.Execute(new SessionCommand.Start()))!.Value;
            await Assert.ThrowsAsync<IOException>(() => player.Replace(() => throw new IOException("create")));
            session.SetState(2, ["screen"]);
            await player.Execute(new SessionCommand.Advance());
            Assert.Equal(2, frames.Count);
            session.SetState(3, ["screen", "dynamic"]);
            var error = await Assert.ThrowsAsync<NotSupportedException>(() => player.Execute(new SessionCommand.Advance()));
            Assert.Equal("missing-screen: dynamic", error.Message);
            var confirmed = presenter.Current!;
            Assert.Equal(3, confirmed.Version);
            Assert.Equal(2, frames.Count);
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                player.Replace(() => new(_ => false, frames.Add, () => rejected++)));
            Assert.Equal(1, rejected);
            Assert.Equal(0, old);
            session.SetState(4, []); // An unconfirmed change must not leak into recovery.
            await player.Replace(() => new(_ => true, frames.Add, () => current++));
            Assert.Equal(1, old);
            Assert.Equal(3, frames.Count);
            Assert.Same(confirmed, frames[^1].State);
            Assert.Equal(first.State.Generation, frames[^1].State.Generation);
            Assert.Equal(PresentationEffects.None, frames[^1].Effects);
            Assert.Equal(new[] { "screen", "dynamic" }, confirmed.Snapshot.PluginScreens);
            Assert.Equal(3, confirmed.Snapshot.Variables.GetProperty("Globals").GetProperty("state").GetProperty("hp").GetInt32());
        }
        Assert.Equal(1, current);
    }

    [Fact]
    public Task EquivalentWpfRoutesHaveIndependentWorkersAndDrafts() => WorkspaceTabsTests.Sta(async () =>
    {
        // Never execute the reference path against the same saves, worker or controls.
        using var previous = new CompatibilityProject("B");
        using var next = new CompatibilityProject("B");
        Assert.NotEqual(previous.Root, next.Root);
        var before = await Play(previous, "legacy");
        var after = await Play(next, "compare");
        Assert.Equal(before, after);
        Assert.Equal("Lua:1:Мира", after.Reply);

        static async Task<(string Question, string Choices, string Reply)> Play(CompatibilityProject copy, string mode)
        {
            int roots = 0, presenters = 0;
            var factory = new PlayerWindowFactory
            {
                Sessions = () => { roots++; return PlayerComposition.CreateSessions(); },
                Presenter = () => { presenters++; return new(); },
                PresentationMode = mode
            };
            var window = await factory.CreateAsync(await copy.LoadAsync(),
                new GameSaveStore(copy.Root).WithInstantDialogue(), deferBackground: false);
            window.ShowInTaskbar = window.ShowActivated = false;
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = window.Top = -10000;
            try
            {
                window.Show();
                await PresentationTests.WaitForManualChoice(window);
                var session = PresentationTests.Session(window);
                var options = window.ChoicePanel.Children.Cast<Button>().ToArray();
                var question = window.DialogueText.Text;
                var choices = string.Join("|", options.Select(b =>
                    $"{b.Tag}/{((TextBlock)b.Content).Text}/{((TextBlock)b.Content).TextAlignment}/{b.IsEnabled}"));
                options[0].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => window.PlayerInput.Answer.IsVisible);
                window.PlayerInput.Answer.Text = "Мира";
                window.PlayerInput.SubmitButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Until(() => window.CanContinueDialogue);
                Assert.Null(window.PresentationMismatch);
                Assert.Same(session, PresentationTests.Session(window));
                Assert.Equal(1, roots);
                Assert.Equal(1, presenters);
                return (question, choices, window.DialogueText.Text);
            }
            finally { await window.CloseForProjectDeletionAsync(); }
        }
    });

    [Fact]
    public async Task HelpersReceiveOnlyTheirOwnArgumentsAndExitCode()
    {
        int calls = 0;
        EarlyRoles.RunWatchdog(new("21", "42", "report"), (id, ticks, path) =>
        {
            if (id == 21 && ticks == 42 && path == "report") calls++;
            return Task.CompletedTask;
        });
        Assert.Equal(7, EarlyRoles.RunWorker(new("project", "scene", true), [],
            (project, scene, preview) => Task.FromResult(project == "project" && scene == "scene" && preview ? 7 : 1)));
        Assert.Equal(8, ServiceRoles.RunSyntax(() => Task.FromResult(8)));
        Assert.Equal(9, await ServiceRoles.RunConsoleAsync(new("console", "F3"),
            (pipe, key) => Task.FromResult(pipe == "console" && key == GameConsoleShortcut.Normalize("F3") ? 9 : 1)));
        Assert.Equal(1, calls);
    }
}

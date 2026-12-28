// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#if KNE_LIDARA_PLAYTEST
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace KNE.Tests.Phase9;

public sealed partial class PreviewEmbeddingTests
{
    private static async Task CheckTestPlayerAsync(MainWindow owner,ProcessStartInfo start,string main)
    {
        var debug = Assert.Single(owner.EditorWorkspace.Children.OfType<RemoteDebugView>());
        Assert.Equal(debug.Connection.PipeName,start.Environment[RemoteDebugConnection.EnvironmentName]);
        debug.Files.SelectedItem = "game/scenes/main.krl";
        debug.Line.Text = "3";
        await WorkspaceTabsTests.Invoke(debug,"AddBreakpointAsync");
        Assert.Single(debug.Breakpoints.Items);
        // Keep the child handle here for cleanup even when an assertion fails.
        // The executable, working directory and named pipe are the editor's.
        using var player = Process.Start(start)!;
        try
        {
            // The first stop may be the function definition (its closing line).
            // Continue to the explicit breakpoint in the body.
            await Wait(() => debug.Status.Text.StartsWith("Пауза") && debug.Status.Text.Contains("main.krl:"));
            await debug.Connection.SendAsync("continue");
            await Wait(() => debug.Status.Text.Contains("main.krl:3"));
            Assert.Contains("\"value\": 4",debug.Variables.Text);
            var top = (StackPanel)((DockPanel)debug.Content).Children[0];
            var source = ((WrapPanel)top.Children[0]).Children.OfType<Button>()
                .Single(b => Equals(b.Content,"Открыть место остановки"));
            source.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Wait(() => owner.Session.ActiveDocument?.FilePath == main && !owner.ShellBusy);
            Assert.Equal(owner.BrowserEditor.CodeEditor.Document.GetLineByNumber(3).Offset,
                owner.BrowserEditor.CodeEditor.CaretIndex);
            await WorkspaceTabsTests.Invoke(owner,"CloseRemoteDebugAsync",debug);
            Assert.Empty(owner.EditorWorkspace.Children.OfType<RemoteDebugView>());
            await Wait(() => player.MainWindowHandle != IntPtr.Zero);
            Assert.True(player.CloseMainWindow());
            await player.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
            Assert.Equal(0,player.ExitCode);
        }
        finally
        {
            if (!player.HasExited)
            {
                player.Kill(true);
                await player.WaitForExitAsync();
            }
        }

        async Task Wait(Func<bool> ready)
        {
            var clock = Stopwatch.StartNew();
            while (!ready())
            {
                player.Refresh();
                Assert.True(!player.HasExited && clock.Elapsed.TotalSeconds < 20,debug.Status.Text);
                await Task.Delay(20);
            }
        }
    }
}
#endif

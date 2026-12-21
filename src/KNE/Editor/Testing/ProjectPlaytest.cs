// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;

namespace KNE;

/// <summary>One editor-owned player process. Its input pipe closes with the editor.</summary>
internal sealed class ProjectPlaytest : IDisposable
{
    internal const string Switch = LaunchSelection.PlayProjectSwitch;
    private readonly Process player;
    internal string ProjectPath { get; }
    internal bool HasExited => player.HasExited;

    private ProjectPlaytest(Process player, string path) { this.player = player; ProjectPath = path; }

    internal static ProjectPlaytest Start(string path, Rect area) =>
        new(Process.Start(CreateStartInfo(path, area)) ?? throw new IOException("Не удалось запустить плеер проекта."), path);

    internal static ProcessStartInfo CreateStartInfo(string path, Rect area)
    {
        var start = EngineLaunch.CreateStartInfo(Switch, path, area.ToString(CultureInfo.InvariantCulture));
        start.RedirectStandardInput = true;
        // The helper is an interactive game window, on the same monitor as the editor.
        start.WindowStyle = ProcessWindowStyle.Normal;
        start.Environment.Remove(RemoteDebugConnection.EnvironmentName);
        return start;
    }

    internal void Send(string command)
    {
        if (player.HasExited) return;
        try { player.StandardInput.WriteLine(command); player.StandardInput.Flush(); }
        catch (IOException) { /* The player closed its control pipe while this message was in flight. */ }
    }

    internal async Task CloseAsync(CancellationToken token)
    {
        Send("close");
        await player.WaitForExitAsync(token);
    }

    internal static async Task ReceiveAsync(Func<GameWindow?> activePlayer, CancellationToken token)
    {
        using var input = new StreamReader(Console.OpenStandardInput());
        while (!token.IsCancellationRequested)
        {
            string? command;
            // Windows stdin can leave a read pending after cancellation. Stop
            // dispatching immediately, even when the editor still holds its pipe.
            try { command = await input.ReadLineAsync(token).AsTask().WaitAsync(token); }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
            catch (IOException) { command = null; }
            if (token.IsCancellationRequested) return;
            var window = activePlayer();
            // EOF means the editor closed, including an unexpected exit.
            if (command is null or "close")
            {
                if (window != null) await window.CloseForProjectDeletionAsync();
                return;
            }
            if (command == "performance") window?.ReloadPerformanceSettings();
            if (command == "clear-cache") window?.ClearResourceCache();
        }
    }

    public void Dispose()
    {
        try { player.StandardInput.Dispose(); }
        catch (IOException) { }
        finally { player.Dispose(); }
    }
}

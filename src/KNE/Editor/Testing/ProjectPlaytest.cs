// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Text;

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

    internal Task WaitAsync() => player.WaitForExitAsync();

    internal static async Task<ProjectPlaytest> OpenNativeAsync(string path, PlayerApi api, string? draft, CancellationToken token)
    {
        var info = new ProcessStartInfo(GameBuildExporter.NativePlayerPath)
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8,
            ArgumentList = { draft == null ? "--editor" : "--preview", path, api.ToString() }
        };
        info.Environment.Remove(RemoteDebugConnection.EnvironmentName);
        var child = Process.Start(info) ?? throw new IOException("Не удалось запустить Lidara.UI.");
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            // Drain both streams throughout the process lifetime. A full output
            // pipe must not block the render loop on later worker messages.
            var errors = child.StandardError.ReadToEndAsync();
            if (draft != null) await child.StandardInput.WriteLineAsync(draft.AsMemory(), timeout.Token);
            while (await child.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
            {
                if (!line.StartsWith("ready ", StringComparison.Ordinal)) continue;
                _ = child.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
                return new(child, path);
            }
            await child.WaitForExitAsync(timeout.Token);
            var reason = (await errors.WaitAsync(timeout.Token)).Split('\n')[0].Trim();
            if (child.ExitCode == UnsupportedProjectException.ExitCode)
            {
                string hint = ShellOptions.EnvironmentOptions().Shell != null
                    ? "Для запуска с WPF задайте KNE_PLAYER_SHELL=wpf и перезапустите KNE."
                    : "В настройках KNE откройте «Поведение при запуске» и выберите WPF в поле «Игровая оболочка».";
                throw new InvalidDataException($"Проект несовместим с Lidara.UI. {reason} {hint}");
            }
            throw new InvalidDataException("Плеер Lidara.UI не открыл проект. " + reason);
        }
        catch
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
            child.Dispose();
            throw;
        }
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

    public void Dispose()
    {
        try { player.StandardInput.Dispose(); }
        catch (IOException) { }
        finally { player.Dispose(); }
    }
}

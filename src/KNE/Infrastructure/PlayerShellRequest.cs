// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;

namespace KNE;

internal enum PlayerShell { Wpf, Lidara }
internal enum PlayerApi { Auto, Vulkan, OpenGL }
internal enum ChoiceOrigin { Default, Settings, Environment, CommandLine }

// Shared by argument dispatch and child process creation before a player exists.
internal readonly record struct ShellOptions(string? Shell, string? Api)
{
    internal const string ShellVariable = "KNE_PLAYER_SHELL";
    internal const string ApiVariable = "KNE_PLAYER_API";

    internal static ShellOptions EnvironmentOptions() =>
        new(Environment.GetEnvironmentVariable(ShellVariable), Environment.GetEnvironmentVariable(ApiVariable));

    internal static void ExcludeFromHelper(ProcessStartInfo info)
    {
        info.Environment.Remove(ShellVariable);
        info.Environment.Remove(ApiVariable);
    }

    internal static bool IsOption(string argument) => argument.StartsWith("--player-", StringComparison.Ordinal);

    internal static ShellOptions Parse(IEnumerable<string> arguments)
    {
        string? shell = null, api = null;
        foreach (var argument in arguments.Where(IsOption))
        {
            switch (argument.Split('=', 2))
            {
                case ["--player-shell", var value] when shell == null: shell = value; break;
                case ["--player-api", var value] when api == null: api = value; break;
                default: throw new ArgumentException("Неизвестный или повторный параметр игровой оболочки.");
            }
        }
        return new(shell, api);
    }
}

internal readonly record struct PlayerShellRequest(PlayerShell Shell, ChoiceOrigin ShellSource, PlayerApi Api, ChoiceOrigin ApiSource)
{
    internal static PlayerShellRequest Resolve(ShellOptions commandLine, ShellOptions environment, ShellOptions settings)
    {
        // A switch for one dimension must not shadow another source's API or opt into Lidara.
        var (shell, source) = Pick(commandLine.Shell, environment.Shell, settings.Shell, "wpf");
        var (api, apiSource) = Pick(commandLine.Api, environment.Api, settings.Api, "auto");
        return new(shell.ToLowerInvariant() switch
        {
            "wpf" => PlayerShell.Wpf, "lidara" => PlayerShell.Lidara,
            _ => throw new ArgumentException("Неизвестная игровая оболочка. Допустимы wpf и lidara.")
        }, source, api.ToLowerInvariant() switch
        {
            "auto" => PlayerApi.Auto, "vulkan" => PlayerApi.Vulkan, "opengl" => PlayerApi.OpenGL,
            _ => throw new ArgumentException("Неизвестный графический API Lidara.UI. Допустимы auto, vulkan и opengl.")
        }, apiSource);

        static (string, ChoiceOrigin) Pick(string? argument, string? variable, string? preference, string fallback) =>
            argument != null ? (argument, ChoiceOrigin.CommandLine) :
            variable != null ? (variable, ChoiceOrigin.Environment) :
            preference != null ? (preference, ChoiceOrigin.Settings) : (fallback, ChoiceOrigin.Default);
    }
}

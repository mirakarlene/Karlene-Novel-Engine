// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Text;
using KNE.Graphics.Abstractions;

namespace KNE.Player.Native;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            if (Console.IsOutputRedirected) Console.OutputEncoding = new UTF8Encoding(false);
            if (args is ["--terminal-probe", var pipe])
                return TerminalProbe(pipe).GetAwaiter().GetResult();
            if (args is ["--game-console", var name, var shortcut])
                return GameTerminal.RunHelperAsync(name, shortcut).GetAwaiter().GetResult();
            if (args is ["--worker", var root])
            {
                WorkerSession.RunWorker(Installation.Manifest == null ? root : Installation.Content).GetAwaiter().GetResult();
                return 0;
            }
            if (Installation.Manifest != null)
                args = [Installation.Content, Environment.GetEnvironmentVariable("KNE_PLAYER_API") ?? "Auto"];
            else if (args is ["--inspect", var folder])
            {
                var candidate = new GameProject(folder);
                _ = candidate.Modules(Plugins.Sdk.ExtensionRole.Player);
                _ = candidate.Modules(Plugins.Sdk.ExtensionRole.Worker);
                return 0;
            }
            bool controlled = Installation.Manifest == null && args is ["--editor" or "--preview", _, _];
            PreviewDraft? draft = null;
            if (controlled)
            {
                Console.InputEncoding = new UTF8Encoding(false);
                if (args[0] == "--preview")
                    draft = System.Text.Json.JsonSerializer.Deserialize<PreviewDraft>(Console.ReadLine() ?? "")
                        ?? throw new InvalidDataException("Нет документа для предпросмотра.");
                args = args[1..];
            }
            if (args.Length is < 1 or > 3 ||
                (args.Length == 3 && args[2] is not ("--verify" or "--verify-close" or "--verify-disconnect" or "--verify-full" or "--verify-prompt-close" or "--verify-uia" or "--verify-restart" or "--verify-scene" or "--verify-media" or "--verify-pages" or "--verify-error" or "--verify-console" or "--verify-services" or "--verify-endurance" or "--verify-churn" or "--verify-media-close")))
                throw new ArgumentException("KNE.Player.Native <project> [Auto|Vulkan|OpenGL] [--verify|--verify-close|--verify-disconnect|--verify-full|--verify-prompt-close|--verify-uia|--verify-restart|--verify-scene|--verify-media|--verify-pages|--verify-error|--verify-console|--verify-services|--verify-endurance|--verify-churn|--verify-media-close]");
            var api = args.ElementAtOrDefault(1)?.ToLowerInvariant() switch
            {
                null or "auto" => OutputMode.Auto,
                "vulkan" => OutputMode.Vulkan,
                "opengl" => OutputMode.OpenGL,
                _ => throw new ArgumentException("Unknown graphics API")
            };
            var project = new GameProject(args[0], draft);
            if (args.Length == 3 && project.Full != (args[2] is "--verify-full" or "--verify-prompt-close" or "--verify-uia" or "--verify-restart" or "--verify-scene" or "--verify-media" or "--verify-pages" or "--verify-error" or "--verify-console" or "--verify-services" or "--verify-endurance" or "--verify-churn" or "--verify-media-close"))
                throw new ArgumentException("Verification route does not match the project");
            VideoLoop.Run(stop => new GameHost(project, api, args.ElementAtOrDefault(2), controlled).RunAsync(stop));
            Console.WriteLine(CheckHost("player"));
            return 0;
        }
        catch (UnsupportedProjectException ex)
        {
            // Keep the rejection on a single line even for project-provided names.
            Console.Error.WriteLine(ex.Message.ReplaceLineEndings(" "));
            return UnsupportedProjectException.ExitCode;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }

    internal static string CheckHost(string role)
    {
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            string? name = assembly.GetName().Name;
            if (name is "PresentationFramework" or "PresentationCore" or "WindowsBase" or
                "System.Windows.Forms" or "ICSharpCode.AvalonEdit" or "KNE" ||
                role == "worker" && name is "KNE.Player.UI" or "KNE.Graphics.Output" or "Lidara.UI.Core" or "Lidara.UI.Platform.Windows")
                throw new InvalidOperationException($"Unexpected assembly {name} in {role}");
        }
        return $"{role} {Environment.ProcessId} no-desktop";
    }

    // Exercise the real terminal's server and process lifetime without
    // allocating a console on the user's desktop or reading their keyboard.
    private static async Task<int> TerminalProbe(string name)
    {
        const string prefix = "kne-game-console-";
        if (!name.StartsWith(prefix,StringComparison.Ordinal) || !Guid.TryParseExact(name[prefix.Length..],"N",out _)) return 1;
        using var pipe = new System.IO.Pipes.NamedPipeClientStream(".",name,System.IO.Pipes.PipeDirection.InOut,
            System.IO.Pipes.PipeOptions.Asynchronous | System.IO.Pipes.PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(8000);
        using var writer = new StreamWriter(pipe,new UTF8Encoding(false),leaveOpen:true) { AutoFlush = true };
        using var reader = new StreamReader(pipe,Encoding.UTF8,leaveOpen:true);
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await writer.WriteLineAsync(GameTerminal.ReadyMessage);
        await writer.WriteLineAsync("\"vars\"");
        var lines = new BoundedLineReader(reader);
        bool sent = false;
        while (await lines.ReadLineAsync(limit.Token) is { } line)
            if (!sent && System.Text.Json.JsonSerializer.Deserialize<string>(line)?.Contains('{') == true)
            {
                await writer.WriteLineAsync("\"pause\"");
                sent = true;
            }
        return sent ? 0 : 1;
    }
}

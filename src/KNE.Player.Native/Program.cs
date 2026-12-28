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
            if (args is ["--worker", var root])
            {
                WorkerSession.RunWorker(root).GetAwaiter().GetResult();
                return 0;
            }
            if (args.Length is < 1 or > 3 ||
                (args.Length == 3 && args[2] is not ("--verify" or "--verify-close" or "--verify-disconnect" or "--verify-full" or "--verify-prompt-close" or "--verify-uia" or "--verify-restart" or "--verify-scene" or "--verify-media" or "--verify-pages" or "--verify-error" or "--verify-services" or "--verify-endurance" or "--verify-churn" or "--verify-media-close")))
                throw new ArgumentException("KNE.Player.Native <project> [Auto|Vulkan|OpenGL] [--verify|--verify-close|--verify-disconnect|--verify-full|--verify-prompt-close|--verify-uia|--verify-restart|--verify-scene|--verify-media|--verify-pages|--verify-error|--verify-services|--verify-endurance|--verify-churn|--verify-media-close]");
            var api = args.ElementAtOrDefault(1) switch
            {
                null or "Auto" => OutputMode.Auto,
                "Vulkan" => OutputMode.Vulkan,
                "OpenGL" => OutputMode.OpenGL,
                _ => throw new ArgumentException("Unknown graphics API")
            };
            var project = new GameProject(args[0]);
            if (args.Length == 3 && project.Full != (args[2] is "--verify-full" or "--verify-prompt-close" or "--verify-uia" or "--verify-restart" or "--verify-scene" or "--verify-media" or "--verify-pages" or "--verify-error" or "--verify-services" or "--verify-endurance" or "--verify-churn" or "--verify-media-close"))
                throw new ArgumentException("Verification route does not match the project");
            VideoLoop.Run(stop => new GameHost(project, api, args.ElementAtOrDefault(2)).RunAsync(stop));
            Console.WriteLine(CheckHost("player"));
            return 0;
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
}

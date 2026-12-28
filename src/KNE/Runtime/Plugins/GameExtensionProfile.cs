// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

#if KNE_LIDARA_HOST || KNE_LIDARA_EXPORT
using System.Collections.Immutable;
using System.IO;
using KNE.Plugins.Sdk;

namespace KNE;

// No game file can grant permissions. Both processes check the reviewed
// inventory independently, including the code inside the installed payload.
internal static class GameExtensionProfile
{
    internal const string Version = "E-v2";
    internal const string TrustVariable = "KNE_GAME_EXTENSION_PROFILE";
    internal const string TrustedProfile = "E-v2:trusted";

    internal static bool Matches(ProjectInfo project, CancellationToken token) =>
        File.Exists(Path.Combine(project.Path,"plugins","card.kneplugin.json")) &&
        ReviewedGame.Identify(project,token)?.Version == Version;

    internal static void Demand(ProjectInfo project, bool enabled, CancellationToken token)
    {
        if (!enabled || !project.Engine.Security.AllowPlugins || !Matches(project, token))
            throw new InvalidDataException("Профиль расширений E-v2 недоступен.");
#if KNE_PLAYER
        // Standalone games have no editor settings. Only an explicit operator
        // opt-in can fill this gap. Never override an actual restricted mode.
        if (project.PluginSandboxMode == null && Environment.GetEnvironmentVariable(TrustVariable) == TrustedProfile)
            project.PluginSandboxMode = PluginSandbox.Trusted;
#endif
        if (project.PluginSandboxMode != PluginSandbox.Trusted)
            throw new InvalidOperationException("Для E-v2 нужен доверенный профиль расширений.");
        project.Engine.Security.DemandCSharp();
    }

    private static ImmutableHashSet<ExtensionPermission> Grants(string file,string source,string id) => id switch
    {
        "logic" => [ExtensionPermission.Blocks],
        "form" => [ExtensionPermission.UserInterface],
        "card" => [ExtensionPermission.ExecuteCode, ExtensionPermission.UserInterface],
        _ => []
    };

    internal static Task<ExtensionSession> OpenAsync(PluginHost host,ProjectInfo project,CancellationToken token)
    {
        Demand(project,EngineLaunch.PluginsEnabled,token);
        var selected = new[] {"form","card","logic"}.ToDictionary(
            id => Path.Combine(project.Path,"plugins",id+".kneplugin.json"), id => id, StringComparer.OrdinalIgnoreCase);
        Dictionary<string,string> sources = host.Preflight.Role == PluginRole.Worker
            ? new() { ["logic"] = "D7FCD1E6E84F1D9D15BAE91889229A5BE784947C2E977E871C6AF85717718B88" }
            : new()
            {
                ["form"] = "C2CAE36EE4D0F0D012652AB65294663CEEF16C322A1C33B8F8A790952C92A08D",
                ["card"] = "A59DDD229C51765B7202888A5D7368FA272F94219F1153C14DCEFE076DE9D61B"
            };
        return host.OpenV2Async(grants:Grants,selected:selected,token:token,reviewedSources:sources);
    }

    internal static HashSet<string> Sources(ProjectInfo project) =>
        new(new[]{"form.lua","Card.cs","logic.lua"}.Select(file => Path.Combine(project.Path,"plugins",file)),
            StringComparer.OrdinalIgnoreCase);
}
#endif

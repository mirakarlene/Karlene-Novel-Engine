// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Collections.Immutable;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace KNE;

[Flags]
internal enum GameFeature
{
    Dialogue = 1, Menu = 2, Choice = 4, Timer = 8, Input = 16, Graph = 32, Persistent = 64,
    Images = 128, Shader = 256, Transition = 512, Video = 1024, PluginUi = 2048,
    Diagnostics = 4096, SystemPrompt = 8192, CustomLua = 16384, Audio = 32768, Restart = 65536
}

internal sealed record ReviewedGame(string Version, GameFeature Features)
{
    // The committed adapter checks each gameplay operation before dispatch.
    // It may already have run init. Never try a second session on rejection.
    internal async ValueTask RequireAsync(GameFeature command, IPlayerHost owner)
    {
        if (command != 0 && (command & ~Features) == 0) return;
        try { await owner.CloseAsync(); }
        finally { await owner.WhenReleased; }
        throw new PlayerShellException($"Команда {command} не поддерживается для проекта {Version} в Lidara.UI.");
    }

    // An audit applies to this exact inventory, including all init scripts.
    // Unknown Lua cannot be certified by looking for a few command names.
    internal static string? Inventory(ProjectInfo project, CancellationToken token)
    {
        var (files, _, warnings) = ProjectLoader.EnumerateFiles(project.Path, token, project.Engine.Performance);
        if (warnings.Count != 0 || files.Count > 32) return null;
        var entries = new List<string>();
        foreach (var path in files)
        {
            token.ThrowIfCancellationRequested();
            string name = Path.GetRelativePath(project.Path, path).Replace('\\', '/');
            if (name == RuntimeStartupLog.FileName) continue;
#if KNE_PLAYER && KNE_LIDARA_EXPORT
            // StandalonePlayer marks a fully extracted cache. Only these two
            // transports produce a marker. Its payload is not project data.
            if (name == ".complete" && StandalonePlayer.Current?.ReleaseMode is "single_file" or "msix") continue;
#endif
            // Keep the experiment bounded even for an unrelated project with large assets.
            using var input = File.OpenRead(PathSafety.EnsureInside(project.Path, path));
            if (input.Length > 2 * 1024 * 1024) return null;
            entries.Add($"{name} {Convert.ToHexString(SHA256.HashData(input))}\n");
        }
        entries.Sort(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Concat(entries))));
    }

    internal static ReviewedGame? Identify(ProjectInfo project, CancellationToken token)
    {
        string? digest = Inventory(project, token);
        const GameFeature menu = GameFeature.Menu | GameFeature.Dialogue;
        const GameFeature graphics = menu | GameFeature.Images | GameFeature.Shader | GameFeature.Transition;
        return digest switch
        {
#if KNE_LIDARA_HOST || KNE_LIDARA_EXPORT
#if KNE_LIDARA_EXPORT
            "51B0CC5445D059F32378441CBC2949F53852432D62A7F963B173908D8C82E122" or
#endif
            "EB04127FB63C546D39B4D85CA20CDCCAED1BFB4663EC9D2CBF264D093B3D356F" =>
                new("E-v2", menu | GameFeature.PluginUi | GameFeature.Restart | GameFeature.Choice | GameFeature.Timer),
#endif
#if KNE_PLAYER && KNE_LIDARA_EXPORT
            // The exporter adds a sanitized engine/performance.json. Pin the
            // entire resulting inventory for each route, including that file.
            "DAA714A3CDA080FC1D45DF266569589ADA74B6C7049D99526A10F566955EC1CE" or
#endif
            "68982C225B817897DCAE87BB8F4F99034B22BA343EDB8DECDC9F3DB882E92341" =>
                new("A-restart", menu | GameFeature.Restart),
#if KNE_PLAYER && KNE_LIDARA_EXPORT
            "FF3BDDECBA1740F631EAB058E835F9DEB84B9A6348E5C055821EF4452D9E4CC5" or
#endif
            "5927832C282B1A67FF07B6727550AEB99709C12BFF14AF15E9C8E0EDE65ECEC6" =>
                new("A-full", menu | GameFeature.Choice | GameFeature.Input | GameFeature.Timer |
                    GameFeature.Graph | GameFeature.Persistent | GameFeature.SystemPrompt | GameFeature.Audio),
#if KNE_PLAYER && KNE_LIDARA_EXPORT
            "3A6D7D7F4A4B5E10503FF885409162386270932D8FDE673A5D23153D8AA86662" or
#endif
            "F1C614C811E33651680B098AE1DE54A15A97703E4A6281473121B4FBF7AFF631" =>
                new("A-min", menu | GameFeature.Choice),
            "8E72843CED065971591E1DEE3D3CEEFF0DC9787AE55F13FD2E227718827E6EED" => new("A", menu),
            "B5A3094C44215C3F87C53C2B2231BA1AF36F8D0D92873292F80FB6A72B3064C1" =>
                new("AChoice", menu | GameFeature.Choice | GameFeature.Input),
            "1E84B31691361F6FC4CC1363A36005A01B5BC50DA43BFF1597CAF5F9F73B4D07" =>
                new("B", GameFeature.Dialogue | GameFeature.Graph | GameFeature.Choice |
                    GameFeature.Timer | GameFeature.Input | GameFeature.Persistent),
            "6FC06418B9CE90F3D82F72910339452720281681EC1C7AFFF184CEB8BEA51596" => new("C", graphics),
            "1B874EABA5D11F83BB0F7D1913BB3C02ECCDEFED8F0E212CE86695C2A8EE8ED7" => new("Cmotion", graphics),
            "2945776EBA14016B0DB7BC2CC702FB6698A72C03E04B470A3DC073E4B9C4E8A9" =>
                new("D", GameFeature.Dialogue | GameFeature.Graph | GameFeature.Choice),
            "A8D5C6C183C93E16AC7E623A6FFE81937E5C509D95C138CFEF021AEE69A8BB13" =>
                new("E", GameFeature.Dialogue | GameFeature.PluginUi | GameFeature.CustomLua),
            _ => null
        };
    }
}

internal sealed record PlayerCompatibility(ReviewedGame? Game, ImmutableArray<PluginDescriptor>? Plugins)
{
    internal static PlayerCompatibility Read(ProjectInfo project, bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var game = ReviewedGame.Identify(project, token);
        var settings = project.Engine.Performance;
        // The console shortcut is available even when no overlay starts on screen.
        if (game != null && (project.Engine.Game.DebugEnabled || project.Engine.Security.ReleaseDebugConsole ||
            settings.DebugMode || settings.FpsCounter ||
            settings.StatisticsOverlay || settings.RenderDiagnostics || settings.SceneDiagnostics || settings.ShaderDiagnostics))
            game = game with { Features = game.Features | GameFeature.Diagnostics };

        var security = project.Engine.Security;
        var policy = new PluginPreflight(PluginRole.Player, enabled && security.AllowPlugins, security.Restricted,
            PluginSandbox.IsRestricted(project.PluginSandboxMode),
            ApplicationPluginFiles.Normalize(project.DisabledApplicationPlugins).ToImmutableHashSet(StringComparer.OrdinalIgnoreCase));
#if KNE_LIDARA_HOST
        if (game?.Version == GameExtensionProfile.Version)
        {
            GameExtensionProfile.Demand(project, enabled, token);
            return new(game, []);
        }
#endif
        if (!policy.Enabled) return new(game, []);
        var descriptors = ImmutableArray.CreateBuilder<PluginDescriptor>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in ApplicationPluginFiles.Normalize(project.ApplicationPlugins))
            Inspect(source, null);

        var directory = PathSafety.ResolveRelative(project.Path, "plugins");
        if (Directory.Exists(directory))
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in Directory.EnumerateFiles(directory, "*.kneplugin.json").Order(StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                if (ids.Count >= 64) throw new InvalidDataException("Не более 64 расширений проекта.");
                var (manifest, source) = PluginMetadata.ReadProject(project.Path, path, ids);
                Inspect(source, manifest);
            }
        }

        // Even without manifests an unreviewed init script can include code in the worker.
        bool dynamic = game == null || game.Features.HasFlag(GameFeature.CustomLua);
        return new(game, dynamic && descriptors.Count == 0 ? null : descriptors.ToImmutable());

        void Inspect(string source, PluginManifest? manifest)
        {
            token.ThrowIfCancellationRequested();
            if (!seen.Add(source) || policy.Access(source) is PluginAccess.Disabled or PluginAccess.Sandbox) return;
            // The player and worker share sources and policy. Read declarations only
            // once, including deferred plugins, without creating either execution host.
            var descriptor = PluginMetadata.Inspect(project.Path, source, manifest, policy, PluginShell.LegacyWpf).Descriptor;
            if (descriptor == null) throw new InvalidDataException("Расширение недоступно по политике проекта.");
            descriptors.Add(descriptor);
            descriptors.Add(descriptor with { Role = PluginRole.Worker });
        }
    }
}

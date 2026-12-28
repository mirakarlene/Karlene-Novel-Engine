// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;

namespace KNE;

internal readonly record struct ShellPlan(bool TryLidara, bool AllowWpf, string Reason)
{
    internal static ShellPlan Decide(PlayerShellRequest request, PlayerCompatibility compatibility)
    {
        if (!Enum.IsDefined(request.Shell) || !Enum.IsDefined(request.Api))
            throw new ArgumentOutOfRangeException(nameof(request));
        if (request.Shell == PlayerShell.Wpf)
            return new(false, true, request.ShellSource == ChoiceOrigin.Default ? "default" : "forced-wpf");

        bool automatic = request.Api == PlayerApi.Auto;
        string? blocked = null;
        if (compatibility.Plugins is { } plugins)
        {
            foreach (var plugin in plugins)
            {
                // Check the whole inventory before allowing fallback. A broken descriptor
                // must not be hidden behind another plugin's valid WPF requirement.
                if (plugin.Role is not (PluginRole.Player or PluginRole.Worker) ||
                    !plugin.Supports(plugin.Role, PluginShell.LegacyWpf))
                    throw new InvalidDataException("invalid-descriptor");
                blocked ??= !plugin.Supports(plugin.Role, PluginShell.Portable)
                    ? plugin.Requirements == PluginRequirements.Unknown ? "unknown-v1" : "requires-wpf"
                    : "plugins-not-admitted";
            }
        }
        else blocked = "unknown-inventory";

        var supported = GameFeature.Menu | GameFeature.Dialogue | GameFeature.Choice;
        // Only the audited route exercises this combination. A partial match on
        // commands alone never admits a different Lua program or a debug console.
        if (compatibility.Game?.Version == "E-v2")
        {
            supported |= GameFeature.Timer | GameFeature.Restart | GameFeature.PluginUi;
            automatic = false; // Never run a v2 manifest through the v1 WPF host.
        }
        if (compatibility.Game?.Version == "A-restart") supported |= GameFeature.Restart;
        if (compatibility.Game?.Version == "A-full")
            supported |= GameFeature.Input | GameFeature.Timer | GameFeature.Graph |
                GameFeature.Persistent | GameFeature.SystemPrompt | GameFeature.Audio;
        if (compatibility.Game == null) blocked ??= "unreviewed-project";
        else if ((compatibility.Game.Features & ~supported) != 0) blocked ??= "unsupported-feature";
        return new(blocked == null, automatic, blocked ?? "reviewed");
    }
}

// Construction only creates a scope. All partial native resources belong to
// this scope until CommitAsync transfers ownership to a single live host.
internal interface IPlayerSurfaceProbe : IAsyncDisposable
{
    ValueTask<PlayerApi> PrepareAsync(CancellationToken token);
    ValueTask<IPlayerHost> CommitAsync(PlayerLaunch launch, ReviewedGame admission, CancellationToken token);
}

internal sealed class SurfaceUnavailableException(string message) : Exception(message);
internal sealed class PlayerShellException(string message) : Exception(message);

internal sealed class PlayerShellSelection(Func<IPlayerHostFactory>? wpf,
    Func<PlayerApi, IPlayerSurfaceProbe>? probe, Action<string> record, bool playtest = false)
{
    internal static ValueTask<IPlayerHost> LaunchAsync(PlayerLaunch launch, string[] arguments, CancellationToken token)
    {
        var project = launch.Project;
        bool log = StandalonePlayer.Current is not { TestBuild: false } || !project.Engine.Performance.DisableReleaseStartupLog;
        void Record(string detail)
        {
            if (log) EngineDiagnostics.Trace("Игровая оболочка",
                (launch.WorkArea == null ? "export " : "editor ") + detail);
        }

        PlayerShellRequest request;
        try { request = PlayerShellRequest.Resolve(ShellOptions.Parse(arguments), ShellOptions.EnvironmentOptions(), launch.Preferences); }
        catch (ArgumentException error)
        {
            Record("result=invalid-request");
            throw new PlayerShellException(error.Message);
        }
        Func<PlayerApi, IPlayerSurfaceProbe>? factory = null;
#if KNE_LIDARA_HOST
        // WPF normally bypasses the portable inventory. Do not send an
        // audited E-v2 project to a host that only understands v1.
        if (request.Shell == PlayerShell.Wpf && GameExtensionProfile.Matches(project, token))
            throw new PlayerShellException("Для E-v2 нужна оболочка Lidara.UI.");
        // The player has its own manifest. An editor playtest receives the
        // work area from KNE. Neither route touches SDL until preflight passes.
#if KNE_PLAYER
        if (StandalonePlayer.Current != null)
#else
        if (launch.WorkArea != null)
#endif
            factory = api => new LidaraSurface(launch, api, request.Api == PlayerApi.Auto);
#endif
        var selection = new PlayerShellSelection(static () => new WpfPlayerHostFactory(), factory, Record, playtest: true);
        return selection.OpenAsync(launch, request,
            ct => Task.Run(() => PlayerCompatibility.Read(project, EngineLaunch.PluginsEnabled, ct), ct), token);
    }

    internal async ValueTask<IPlayerHost> OpenAsync(PlayerLaunch launch, PlayerShellRequest request,
        Func<CancellationToken, Task<PlayerCompatibility>> inspect, CancellationToken token)
    {
        long start = Stopwatch.GetTimestamp();
        string route = "compatibility", reason = "checking";
        void Report(string result) => record(FormattableString.Invariant(
            $"shell={request.Shell}/{request.ShellSource} api={request.Api}/{request.ApiSource} route={route} reason={reason} result={result} ms={Stopwatch.GetElapsedTime(start).TotalMilliseconds:F2}"));

        try
        {
            token.ThrowIfCancellationRequested();
            var compatibility = request.Shell == PlayerShell.Lidara ? await inspect(token) : new(null, null);
            var plan = ShellPlan.Decide(request, compatibility);
            reason = plan.Reason;
            if (request.Shell == PlayerShell.Lidara)
                Report($"{compatibility.Game?.Version ?? "unknown-project"} features={compatibility.Game?.Features} plugins={compatibility.Plugins?.Length.ToString() ?? "unknown"}");
            if (plan.TryLidara)
            {
                PlayerApi[] order = request.Api == PlayerApi.Auto ? [PlayerApi.Vulkan, PlayerApi.OpenGL] : [request.Api];
                foreach (var api in order)
                {
                    token.ThrowIfCancellationRequested();
                    start = Stopwatch.GetTimestamp();
                    route = "Lidara/" + api;
                    if (probe == null || playtest && compatibility.Game?.Version is not ("A-min" or "A-full" or "A-restart" or "E-v2"))
                    {
                        reason = "missing-implementation";
                        Report("unavailable");
                        continue;
                    }
                    reason = "probing";
                    await using var surface = probe(api);
                    PlayerApi actual;
                    try { actual = await surface.PrepareAsync(token); }
                    catch (SurfaceUnavailableException)
                    {
                        reason = "surface-unavailable";
                        Report("unavailable");
                        continue;
                    }
                    if (actual != api)
                    {
                        reason = "api-mismatch";
                        throw new InvalidOperationException($"Запрошен {api}, получен {actual}.");
                    }
                    token.ThrowIfCancellationRequested();
                    // Recheck the inventory just before committing. A slow device probe
                    // must not approve changed scripts or newly enabled extensions.
                    var current = await inspect(token);
                    if (!ShellPlan.Decide(request, current).TryLidara || current.Game != compatibility.Game)
                    {
                        reason = "inputs-changed";
                        Report("rejected");
                        break;
                    }
                    token.ThrowIfCancellationRequested();
                    reason = "reviewed";
                    var host = await surface.CommitAsync(launch, current.Game!, token);
                    Report("selected");
                    return host;
                }
            }

            token.ThrowIfCancellationRequested();
            if (!plan.AllowWpf || wpf == null)
            {
                if (plan.AllowWpf) reason = "missing-wpf";
                string message = reason switch
                {
                    "missing-implementation" => "В этой сборке вывод Lidara.UI ещё не подключён.",
                    "surface-unavailable" => "Не удалось подготовить графическую поверхность.",
                    "missing-wpf" => "В сборке отсутствует резервная оболочка WPF.",
                    "inputs-changed" => "Состав проекта изменился во время проверки.",
                    _ => "Совместимость проекта и его расширений с Lidara.UI не подтверждена."
                };
                throw new PlayerShellException($"{message} Запрошено {request.Shell} ({request.Api}).");
            }
            start = Stopwatch.GetTimestamp();
            route = "Wpf";
            var fallback = await wpf().CreateHostAsync(launch);
            Report("selected");
            return fallback;
        }
        catch (Exception error)
        {
            Report("failed/" + error.GetType().Name);
            throw;
        }
    }
}

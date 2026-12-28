// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows.Automation;
using KNE.Tests.Compatibility;
using Xunit;

namespace KNE.Tests.Phase8;

public sealed class ExportTests
{
    // The watchdog observes Game's exit and may still have the unpacked
    // assemblies mapped for a short time. Retry only this test's own directory.
    private sealed class ExportDirectory : IAsyncDisposable
    {
        private readonly TempProject temp = new();
        public string Root => temp.Root;
        public async ValueTask DisposeAsync()
        {
            for (int attempt = 0; ; attempt++)
            {
                try { temp.Dispose(); return; }
                catch (Exception ex) when (attempt < 40 && ex is IOException or UnauthorizedAccessException)
                {
                    await Task.Delay(125);
                }
            }
        }
    }

    [ExportGraphicsTheory]
    [InlineData("E-v2")]
    public async Task GameExtensionExport(string version)
    {
        using var copy = new CompatibilityProject("A");
        Phase9.GameExtensionFixture.Prepare(copy);
        await using var output = new ExportDirectory();
        var settings = new ProjectBuildSettings
        {
            GameId = Guid.NewGuid().ToString("N"), ReleaseMode = "framework_dependent",
            ReleasePath = Path.Combine(output.Root, "export"), SaveLocation = "local"
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var project = await copy.LoadAsync();
        project.PluginSandboxMode = PluginSandbox.Trusted;
        var game = await new GameBuildExporter().BuildAsync(project, settings, settings.ReleasePath, token: timeout.Token);
        using var sources = ZipFile.OpenRead(Path.Combine(game.Directory, "runtime-source", "KNE-Runtime-Source.zip"));
        Assert.NotNull(sources.GetEntry("src/KNE.Plugins.Sdk.Lidara/LidaraViews.cs"));
        Assert.NotNull(sources.GetEntry("src/KNE.Player.Sdl/WindowPump.cs"));
        Assert.Null(sources.GetEntry("src/KNE.Tests/Phase9/GameExtensionFixture.cs"));
        string payload = Directory.CreateDirectory(Path.Combine(output.Root, "installed")).FullName;
        ZipFile.ExtractToDirectory(game.Package!, payload);
        Assert.Empty(Directory.GetFiles(payload, "*AvalonEdit*.dll", SearchOption.AllDirectories));
        Assert.DoesNotContain("AvalonEdit", File.ReadAllText(Path.Combine(payload, "Game.deps.json")), StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(payload,"KNE.Plugins.Sdk.Lidara.dll")));
        Assert.True(File.Exists(Path.Combine(payload,"KNE.Player.Sdl.dll")));
        var launch = new GameProcess(Path.Combine(payload,Path.GetFileName(game.Executable)),
            Path.Combine(output.Root,"bundle"),Path.Combine(payload,"saves"),IsolateDesktopRuntime(output.Root));
        await launch.VerifyRestricted();
        await launch.Play("Vulkan", version: version);
        await launch.Play("OpenGL", version: version);
    }

    [ExportGraphicsTheory]
    [InlineData("A-min")]
    [InlineData("A-restart")]
    public async Task MinimalMenu(string version)
    {
        using var copy = new CompatibilityProject("A");
        if (version == "A-min") ShellSelectionTests.PrepareMinimal(copy);
        else FullRoute.PrepareRestart(copy);
        await using var output = new ExportDirectory();
        var settings = new ProjectBuildSettings
        {
            GameId = Guid.NewGuid().ToString("N"), ReleaseMode = "framework_dependent",
            ReleasePath = Path.Combine(output.Root, "export"), SaveLocation = "local"
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var game = await new GameBuildExporter().BuildAsync(await copy.LoadAsync(), settings, settings.ReleasePath, token: timeout.Token);
        var launch = new GameProcess(game.Executable, Path.Combine(output.Root, "bundle"),
            Path.Combine(Path.GetDirectoryName(game.Executable)!, "saves"), IsolateDesktopRuntime(output.Root));
        await launch.Play("Vulkan", version: version);
        await launch.Play("OpenGL", version: version);
    }

    [ExportGraphicsTheory]
    [InlineData("portable")]
    [InlineData("framework_dependent")]
    [InlineData("self_contained")]
    [InlineData("single_file")]
    [InlineData("single_file", "appdata")]
    [InlineData("msix")]
    public async Task PackagedGame(string mode, string location = "local")
    {
        using var copy = new CompatibilityProject("A");
        FullRoute.Prepare(copy);
        var project = await copy.LoadAsync();
        await using var output = new ExportDirectory();
        string root = output.Root;
        var settings = new ProjectBuildSettings
        {
            GameId = Guid.NewGuid().ToString("N"), ReleaseMode = mode,
            SaveLocation = location,
            ReleasePath = Path.Combine(root, "export")
        };
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        var game = await new GameBuildExporter().BuildAsync(project, settings, settings.ReleasePath, token: timeout.Token);
        // Exercise the bytes that leave the build machine. MSIX is unsigned here.
        // Decode its URI-escaped file names without installing or registering it.
        string payload = Directory.CreateDirectory(Path.Combine(root, "installed")).FullName;
        string exe = Path.Combine(payload, Path.GetFileName(game.Executable));
        if (game.Package == null)
        {
            Assert.Equal("single_file", mode);
            File.Copy(Assert.Single(Directory.GetFiles(Path.GetDirectoryName(game.Executable)!)), exe);
        }
        else if (mode == "msix")
        {
            using var package = ZipFile.OpenRead(game.Package);
            foreach (var item in package.Entries.Where(e => e.Name.Length > 0))
            {
                string path = PathSafety.ResolveRelative(payload, Uri.UnescapeDataString(item.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                item.ExtractToFile(path);
            }
        }
        else ZipFile.ExtractToDirectory(game.Package, payload);
        Assert.Equal(project.Title, FileVersionInfo.GetVersionInfo(exe).ProductName);
        var manifest = new PlayerManifest(settings.GameId, project.Title, settings.EffectiveSaveLocation, mode, "", "", "");
        string saves = manifest.SavesDirectory(payload);
        string bundle = Path.Combine(root, "bundle");
        string? runtime = mode == "framework_dependent" ? IsolateDesktopRuntime(root) : null;
        var launch = new GameProcess(exe, bundle, saves, runtime);
        await launch.Verify(settings.GameId);
        string binaries = mode == "single_file" ? bundle : payload;
        foreach (string file in new[] { "KNE.Graphics.Output.dll", "KNE.Player.UI.dll", "Lidara.UI.Core.dll",
                     "Lidara.UI.Platform.Windows.dll", "SDL3.dll", "libSkiaSharp.dll", "libHarfBuzzSharp.dll",
                     "Silk.NET.Vulkan.dll", "Silk.NET.OpenGL.dll" })
            Assert.Single(Directory.GetFiles(binaries, file, SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(binaries, "*AvalonEdit*.dll", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(binaries, "*.pdb", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(binaries, "Kne.GraphicsPrototype*", SearchOption.AllDirectories));
        var notice = Assert.Single(Directory.GetFiles(binaries, "Lidara.UI.LICENSE.txt", SearchOption.AllDirectories));
        using (var sources = ZipFile.OpenRead(Path.Combine(game.Directory, "runtime-source", "KNE-Runtime-Source.zip")))
        {
            using var license = new StreamReader(sources.GetEntry("src/Lidara.UI/LICENSE")!.Open());
            Assert.Equal(license.ReadToEnd(), File.ReadAllText(notice));
            foreach (var shader in new[] { "Scene.frag", "Scene.vert", "Scene.frag.spv", "Scene.vert.spv" })
                Assert.NotNull(sources.GetEntry("src/KNE.Graphics.Output/Shaders/" + shader));
        }

        await launch.Play("Vulkan");
        var slots = new GameSaveStore(project.Path, saves);
        var point = await slots.LoadAsync("quick");
        Assert.Equal("kne-game:" + settings.GameId, point.ProjectPath);
        var bytes = File.ReadAllBytes(slots.SlotPath("quick"));
        // A-full selects local persistent data independently of slot location.
        var persistent = new PersistentGameStore(mode == "msix" ? saves : Path.Combine(payload, "saves"));
        Assert.Equal(1, persistent.LaunchCount);
        if (mode == "single_file")
        {
            string assembly = Assert.Single(Directory.GetFiles(bundle, "Game.dll", SearchOption.AllDirectories));
            string old = Path.Combine(Path.GetDirectoryName(assembly)!, "saves");
            Assert.False(File.Exists(Path.Combine(old, "quick.json")));
            Assert.False(File.Exists(Path.Combine(old, "persistent")));
            Directory.CreateDirectory(old);
            File.WriteAllBytes(Path.Combine(old, "Глава 1.json"), bytes);
            File.Copy(slots.SlotPath("quick") + ".kne-preview.png", Path.Combine(old, "Глава 1.json.kne-preview.png"));
            await new GameSaveStore(project.Path, old).SaveAsync("quick", point with { Seed = point.Seed ^ 1 });
            // Simulate the previous build. WPF imports the missing data,
            // then Lidara reopens the existing Vulkan slot without a new launch.
            File.Move(Path.Combine(payload, "saves", "persistent"), Path.Combine(old, "persistent"));
            await launch.Play("Wpf");
            Assert.Equal(2, persistent.LaunchCount);
            Assert.Equal(location == "local", slots.Exists("Глава 1"));
            if (location == "local")
            {
                Assert.Equal(bytes, File.ReadAllBytes(slots.SlotPath("Глава 1")));
                Assert.True(File.Exists(slots.SlotPath("Глава 1") + ".kne-preview.png"));
                slots.Delete("Глава 1");
            }
            Assert.Equal(bytes, File.ReadAllBytes(Path.Combine(old, "Глава 1.json")));
        }
        await launch.Play("OpenGL", restart: true);
        Assert.Equal(mode == "single_file" ? 2 : 1, persistent.LaunchCount);
        Assert.False(slots.Exists("Глава 1"));
        if (mode == "single_file")
        {
            // A rebuild gets a fresh extraction directory. Reopen the same
            // EXE with an empty cache to prove neither store depends on it.
            var fresh = new GameProcess(exe, Path.Combine(root, "fresh"), saves, runtime);
            await fresh.Play("OpenGL", restart: true);
            Assert.Equal(2, persistent.LaunchCount);
        }
        if (mode == "portable")
        {
            await launch.Play("Wpf");
            await launch.Play("Wpf", fallback: true);
            Assert.Equal(3, persistent.LaunchCount);
        }
        Assert.Equal(bytes, File.ReadAllBytes(slots.SlotPath("quick")));
        // Only retain a distribution after both real GPU routes and the return
        // to WPF succeeded. Never replace an earlier accepted sample.
        if (mode == "portable" && Environment.GetEnvironmentVariable("KNE_LIDARA_EXPORT_OUT") is { Length: > 0 } destination)
        {
            Directory.CreateDirectory(destination);
            File.Copy(game.Package!, Path.Combine(destination, "A-full.zip"));
            File.Copy(Path.Combine(game.Directory, "runtime-source", "KNE-Runtime-Source.zip"),
                Path.Combine(destination, "KNE-Runtime-Source.zip"));
        }
    }

    // Resolve only the host and the two installed runtime packs. Verify the
    // loaded coreclr.dll below, so global SDK discovery cannot mask a bad copy.
    private static string IsolateDesktopRuntime(string root)
    {
        string target = Directory.CreateDirectory(Path.Combine(root, "runtime")).FullName;
        var core = new DirectoryInfo(Path.GetDirectoryName(typeof(object).Assembly.Location)!);
        string dotnet = core.Parent!.Parent!.Parent!.FullName;
        foreach (var source in new[] { core.FullName, Path.GetDirectoryName(typeof(System.Windows.Application).Assembly.Location)!,
                     Path.Combine(dotnet, "host", "fxr", core.Name) })
        {
            foreach (var path in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            {
                string to = PathSafety.ResolveRelative(target, Path.GetRelativePath(dotnet, path));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                File.Copy(path, to);
            }
        }
        Assert.False(Directory.Exists(Path.Combine(target, "sdk")));
        return target;
    }

    private sealed class GameProcess(string exe, string bundle, string saves, string? runtime)
    {
        private ProcessStartInfo Start(params string[] args)
        {
            var info = new ProcessStartInfo(exe) { WorkingDirectory = Path.GetDirectoryName(exe)!, UseShellExecute = false };
            foreach (string arg in args) info.ArgumentList.Add(arg);
            // No startup hooks, editor settings, developer tools or inherited GPU overrides.
            string[] prefixes = ["DOTNET", "KNE_", "MSBUILD", "NUGET", "VULKAN_", "VK_", "SDL_"];
            foreach (string name in info.Environment.Keys.ToArray())
                if (prefixes.Any(prefix => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                    info.Environment.Remove(name);
            info.Environment["PATH"] = Environment.SystemDirectory + ";" + Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (runtime != null) info.Environment["DOTNET_ROOT_X64"] = info.Environment["DOTNET_ROOT"] = runtime;
            info.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = bundle;
            info.Environment["SDL_WINDOW_ACTIVATE_WHEN_SHOWN"] = "0";
            return info;
        }

        internal async Task VerifyRestricted()
        {
            var info = Start("--verify-player");
            info.RedirectStandardError = true;
            info.StandardErrorEncoding = System.Text.Encoding.UTF8;
            using var child = Process.Start(info)!;
            var stderr = child.StandardError.ReadToEndAsync();
            try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
            finally { if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); } }
            Assert.Equal(1, child.ExitCode);
            Assert.Contains("доверенный профиль", await stderr);
        }

        internal async Task Verify(string id)
        {
            var info = Start("--verify-player", "--system-restart");
            info.RedirectStandardOutput = info.RedirectStandardError = true;
            using var child = Process.Start(info)!;
            var stdout = child.StandardOutput.ReadToEndAsync();
            var stderr = child.StandardError.ReadToEndAsync();
            try { await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(45)); }
            finally { if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); } }
            Assert.True(child.ExitCode == 0, await stderr);
            using var result = JsonDocument.Parse(await stdout);
            Assert.Equal("kne-game:" + id, result.RootElement.GetProperty("SaveIdentity").GetString());
            Assert.Equal(saves, result.RootElement.GetProperty("Saves").GetString());
            Assert.Contains("first|second", result.RootElement.GetProperty("Story").GetProperty("Text").GetString());
        }

        internal async Task Play(string api, bool restart = false, bool fallback = false, string version = "A-full")
        {
            bool wpf = api == "Wpf";
            var info = wpf ? Start(fallback ? "--player-shell=lidara" : "--player-shell=wpf")
                : Start("--player-shell=lidara", "--player-api=" + api.ToLowerInvariant());
            if (version=="E-v2") info.Environment["KNE_GAME_EXTENSION_PROFILE"]="E-v2:trusted";
            if (restart) info.ArgumentList.Add("--system-restart");
            if (fallback) info.Environment["SDL_VIDEO_DRIVER"] = "kne-unavailable";
            using var child = Process.Start(info)!;
            string directory = Path.Combine(Path.GetDirectoryName(saves)!, "diagnostics");
            EngineJournal? last = null;
            try
            {
                if (wpf)
                {
                    await Wait("route=Wpf reason=" + (fallback ? "surface-unavailable" : "forced-wpf") + " result=selected");
                    await Wait("Интерфейс готов");
                }
                else
                {
                    await Wait($"api={api} stage=ready ");
                    Assert.Contains(last!.Trace, e => e.Detail.Contains($"result={version} features="));
                    Invoke(restart ? "continue" : "start");
                    await Wait($"api={api} stage=" + (restart ? "loaded " : "dialogue "));
                    if (version=="E-v2")
                    {
                        await Wait("stage=page-extension ");
                        var field=Element("field/name");
                        Assert.Equal(ControlType.Edit,field.Current.ControlType);
                        ((ValuePattern)field.GetCurrentPattern(ValuePattern.Pattern)).SetValue("Мира");
                        await Task.Delay(150);
                        Invoke("field/save");
                        await Wait("stage=extension-invoke ");
                        Assert.Equal("Имя сохранено",Element("field/status").Current.Name);
                        Invoke("back");
                        await Wait("stage=resume ");
                    }
                    Assert.Contains("first|second", Element("body").Current.Name);
                    if (version == "E-v2")
                    {
                        Invoke("footer-3");
                        await Wait("stage=saved ");
                        var point = await new GameSaveStore(info.WorkingDirectory, saves).LoadAsync("quick");
                        var states = ExtensionSnapshot.Read(point.State);
                        Assert.Equal("Мира", states["form"].GetProperty("values").GetProperty("name").GetString());
                        Assert.Equal(1, states["logic"].GetProperty("port").GetInt32());
                        Advance();
                        await Wait("stage=choice ");
                        Assert.Equal("Карточка игрока", Element("custom-card").Current.Name);
                        // Let the entire choice timeout elapse under the component.
                        await Task.Delay(4300);
                        Assert.NotNull(Element("custom-card"));
                        var clock = Stopwatch.StartNew();
                        Key(27, 1);
                        await Wait("stage=timeout ");
                        Assert.True(clock.Elapsed.TotalSeconds > 3);
                        Assert.Contains("route=2", Element("body").Current.Name);
                        Advance();
                        await Wait("stage=restarted ");
                        Invoke("continue");
                        await Wait("stage=loaded ");
                        Assert.Contains("first|second", Element("body").Current.Name);
                    }
                    if (!restart && version == "A-full")
                    {
                        Invoke("footer-3");
                        await Wait("stage=saved ");
                    }
                }
                // The single-file apphost links the runtime and extracts the
                // native desktop libraries. It has no separate coreclr.dll.
                bool bundled = Directory.Exists(bundle);
                var modules = child.Modules.Cast<ProcessModule>().ToArray();
                var core = modules.SingleOrDefault(m => string.Equals(m.ModuleName, "coreclr.dll", StringComparison.OrdinalIgnoreCase));
                if (bundled)
                {
                    Assert.Null(core);
                    // A plain WPF menu does not need to load Skia.
                    string library = wpf ? "wpfgfx_cor3.dll" : "libSkiaSharp.dll";
                    var graphics = Assert.Single(modules, m => m.ModuleName.Equals(library, StringComparison.OrdinalIgnoreCase));
                    Assert.StartsWith(bundle + Path.DirectorySeparatorChar, graphics.FileName.Replace(@"\\?\", ""),
                        StringComparison.OrdinalIgnoreCase);
                }
                else Assert.StartsWith((runtime ?? info.WorkingDirectory) + Path.DirectorySeparatorChar,
                    Assert.IsType<ProcessModule>(core).FileName, StringComparison.OrdinalIgnoreCase);
                Assert.True(child.CloseMainWindow());
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(15));
                Assert.Equal(0, child.ExitCode);
            }
            catch (Exception error)
            {
                throw new InvalidOperationException(api + " " + string.Join(" / ",
                    last?.Trace.TakeLast(10).Select(e => e.Operation + " " + e.Detail) ?? []), error);
            }
            finally { if (!child.HasExited) { child.Kill(true); await child.WaitForExitAsync(); } }

            AutomationElement Element(string id) =>
                AutomationElement.FromHandle(child.MainWindowHandle).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.AutomationIdProperty, id)) ??
                throw new InvalidOperationException("Missing UIA element " + id);

            void Advance()
            {
                // Space would activate a focused quick-save button again.
                const int point = (120 << 16) | 200;
                Assert.True(WindowMessages.Post(child.MainWindowHandle, 0x200, 0, point));
                Assert.True(WindowMessages.Post(child.MainWindowHandle, 0x201, 1, point));
                Assert.True(WindowMessages.Post(child.MainWindowHandle, 0x202, 0, point));
            }

            void Key(nuint key, int scan)
            {
                // The test opens SDL without desktop activation. Deliver the
                // focus event to this HWND before posting synthetic key input.
                Assert.True(WindowMessages.Post(child.MainWindowHandle, 0x0007, 0, 0));
                Assert.True(WindowMessages.Post(child.MainWindowHandle, 0x100, key, (scan << 16) | 1));
                Assert.True(WindowMessages.Post(child.MainWindowHandle, 0x101, key, unchecked((int)0xc0000001) | (scan << 16)));
            }

            void Invoke(string id)
            {
                var control = Element(id);
                Assert.True(control.Current.IsEnabled, id);
                ((InvokePattern)control.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            }

            async Task Wait(string expected)
            {
                var clock = Stopwatch.StartNew();
                string? journal = null;
                while (clock.Elapsed.TotalSeconds < 25 && !child.HasExited)
                {
                    await Task.Delay(60);
                    child.Refresh();
                    if (child.MainWindowHandle == 0 || !Directory.Exists(directory)) continue;
                    var path = Directory.GetFiles(directory, $"engine-{child.Id}-*.json").SingleOrDefault();
                    if (path == null) continue;
                    journal = path;
                    try
                    {
                        // Allow the watchdog to replace the journal atomically between frames.
                        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                        last = JsonSerializer.Deserialize<EngineJournal>(stream)!;
                    }
                    catch (IOException) { continue; }
                    if (last.Failure != null) break;
                    if (last.Trace.Any(e => e.Operation == expected || e.Detail.Contains(expected))) return;
                }
                var detail = last?.Failure == null
                    ? await PlayerJournalProbe.OnTimeout(child, journal, expected)
                    : last.Failure.ToString();
                throw new TimeoutException(expected + " " + detail);
            }
        }
    }
}

internal sealed class ExportGraphicsTheoryAttribute : TheoryAttribute
{
    public ExportGraphicsTheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("KNE_EXPORT_SMOKE") != "1" || Environment.GetEnvironmentVariable("KNE_GPU_TEST") != "1")
            Skip = "Requires KNE_EXPORT_SMOKE=1 and KNE_GPU_TEST=1 on a Windows desktop with Vulkan and OpenGL.";
    }
}

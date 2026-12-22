// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using KNE;

// The graphics comparison clones this pristine export for each round.
// Never run the template or carry a save or a log across different pairs.
bool templateOnly = args is [_, "Cmotion", "export", "1", "10", "--prepare"];
if (templateOnly) args = args[..5];
if (args.Length != 5 || args[1].Split(',').Any(id => id is not ("A" or "B" or "C" or "D" or "E" or "Cmotion" or "Clive" or "Cflat" or "Cblind")) ||
    args[2].Split(',').Any(role => role is not ("export" or "scene" or "frame" or "vm")) ||
    !int.TryParse(args[3], out int count) || count < 1 || !int.TryParse(args[4], out int seconds) || seconds < 0)
    throw new ArgumentException("Expected: output fixtures roles pairs seconds");

// Build a real player once per input, then reuse it for both process starts.
// Projects are always copied. Never clean the system shader cache or the user's saves.
string fixtures = Path.GetFullPath("KNE.Tests/Compatibility");
string root = Path.GetFullPath(args[0]);
if (Directory.Exists(root)) throw new IOException("Choose a new series directory: " + root);
string tools = AppContext.BaseDirectory;
string editor = Path.GetFullPath("KNE/bin/Release/net11.0-windows/KNE.exe");
string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
var manifest = File.ReadAllLines(Path.Combine(fixtures, "SHA256SUMS")).Select(s => s.Split("  "))
    .ToDictionary(p => p[0], p => p[1]);
string Prepare(string id, string folder)
{
    string prefix = "Fixtures/" + id[0] + "/";
    var inputs = manifest.Keys.Where(p => p.StartsWith(prefix, StringComparison.Ordinal)).Order(StringComparer.Ordinal).ToList();
    if (inputs.Count == 0) throw new InvalidDataException(id);
    var digest = new StringBuilder();
    foreach (string file in inputs)
    {
        string relative = file[prefix.Length..];
        string target = Path.Combine(folder, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(Path.Combine(fixtures, file), target);
        if (Hash(target) != manifest[file]) throw new InvalidDataException(file);
        // Keep the original static invert for first-use measurements. Cmotion exercises
        // repeated shader updates on the same input without adding any game logic.
        if (id is "Cmotion" or "Cflat" or "Clive" or "Cblind" && file.EndsWith(".kneshader", StringComparison.Ordinal))
            File.WriteAllText(target, File.ReadAllText(target).Replace("ShaderInvert", "ShaderScanlines"));
        if (id == "Cflat" && relative == "engine/theme.json")
            File.WriteAllText(target, File.ReadAllText(target).Insert(1, "\"pattern\":false,"));
        digest.Append(relative).Append(' ').Append(Hash(target)).Append('\n');
    }
    return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(digest.ToString())));
}

var ids = args[1].Split(',');
if (ids.Contains("E") && args[2] != "export")
    throw new ArgumentException("Use export for E. The editor sandbox restricts include_cs.");
bool controls = ids.All(id => id is "Cflat" or "Clive" or "Cblind");
if (controls && args[2] != "vm") throw new ArgumentException("Controls require vm");
// Short, independent controls reverse the variant order each round. The main
// series instead reverses host order and pairs fresh and repeated launches.
for (int round = 1; round <= (controls ? count : 1); round++)
    foreach (string id in round % 2 == 1 ? ids.AsEnumerable() : ids.Reverse())
    {
        string game = Path.Combine(root, "players", id);
        string template = Path.Combine(root, "input", id);
        string hash = round == 1 ? Prepare(id, template) : File.ReadAllText(Path.Combine(root, id + ".sha256"));
        File.WriteAllText(Path.Combine(root, id + ".sha256"), hash);
        var roles = args[2].Split(',');
        string executable = "";
        if (roles.Contains("export"))
        {
            var settings = new ProjectBuildSettings
            {
                GameId = hash[..32].ToLowerInvariant(),
                ReleaseMode = "framework_dependent",
                ReleasePath = game,
                SaveLocation = "local"
            };
            var result = await new GameBuildExporter().BuildAsync(await ProjectLoader.LoadProjectAsync(template), settings, game);
            executable = result.Executable;
            if (templateOnly)
            {
                File.WriteAllText(Path.Combine(root, "player.txt"), Path.GetRelativePath(root, executable));
                return;
            }
        }
        for (int pair = round; pair <= (controls ? round : count); pair++)
        {
            foreach (var role in pair % 2 == 1 ? roles.AsEnumerable() : roles.Reverse())
            {
                string project = Path.Combine(root, "projects", id, role, pair.ToString());
                if (role == "export")
                {
                    string saves = Path.Combine(Path.GetDirectoryName(executable)!, "saves");
                    if (Directory.Exists(saves)) Directory.Move(saves, saves + "-before-" + pair);
                    project = Path.Combine(Path.GetDirectoryName(executable)!, "project");
                    string log = Path.Combine(project, "log.txt");
                    if (File.Exists(log)) File.Move(log, Path.Combine(game, "before-" + pair + ".log"));
                }
                else if (Prepare(id, project) != hash) throw new InvalidDataException(id);
                foreach (string cache in controls ? new[] { "probe" } : new[] { "first", "repeat" })
                {
                    string dir = Path.Combine(root, "data", $"{id}-{role}-{pair}-{cache}");
                    if (Directory.Exists(dir)) throw new IOException(dir);
                    Directory.CreateDirectory(dir);
                    Console.WriteLine($"{DateTime.UtcNow:O} {dir}");
                    var info = new ProcessStartInfo(role == "export" ? executable : editor) { UseShellExecute = false };
                    info.WorkingDirectory = Path.GetDirectoryName(info.FileName)!;
                    info.Environment["DOTNET_STARTUP_HOOKS"] = Path.Combine(tools, "Kne.Baseline.dll");
                    info.Environment["KNE_PROBE"] = dir;
                    info.Environment["KNE_PROBE_PROJECT"] = project;
                    info.Environment["KNE_PROBE_ROLE"] = role;
                    info.Environment["KNE_PROBE_ID"] = id;
                    info.Environment["KNE_PROBE_SECONDS"] = cache == "first" ? "0" : args[4];
                    using var process = Process.Start(info)!;
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(110 + 2 * seconds));
                    try { await process.WaitForExitAsync(timeout.Token); }
                    catch { if (!process.HasExited) process.Kill(true); throw; }
                    if (process.ExitCode != 0 || !File.Exists(Path.Combine(dir, "done")))
                        throw new Exception($"Launch failed in {dir} ({process.ExitCode})");
                    if (File.Exists(Path.Combine(project, "log.txt")))
                        File.Copy(Path.Combine(project, "log.txt"), Path.Combine(dir, "log.txt"));
                    await Task.Delay(350);
                }
            }
        }
    }

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#:property PublishAot=false
#:project ../../KNE.Runtime.Presentation/KNE.Runtime.Presentation.csproj
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using KNE;

// No WPF, test assembly, worker, scripts or graphics device. Run from src.
// Match inputs to the checked-in C fixture rather than trusting recorded paths.
if (args.Length != 1) throw new ArgumentException("Expected a directory with four WPF references.");
var root = Path.GetFullPath(args[0]);
var fixture = Path.GetFullPath("KNE.Tests/Compatibility/Fixtures/C");
var files = Directory.EnumerateFiles(fixture, "*", SearchOption.AllDirectories)
    .Select(f => Path.GetRelativePath(fixture, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
void Check(bool valid, string message)
{
    if (!valid) throw new InvalidDataException(message);
}

// The repository keeps one copy and the independent capture digests.
// Also allow verification in the capture tree before it is published.
string table = Path.Combine(root, "..", "comparison.tsv");
var records = File.ReadLines(table).Skip(1).Select(line => line.Split('\t'))
    .Where(cols => cols[1] == cols[2]).ToDictionary(cols => (cols[0], cols[1]));
Check(records.Count == 22, "Expected 14 frames and eight manifests");
foreach (string id in new[] { "C", "Cmotion" })
foreach (int width in new[] { 1280, 960 })
{
    string dir = Path.Combine(root, $"{id}-{width}");
    void VerifyFile(string name)
    {
        var row = records[($"{id}-{width}", name)];
        Check(row[3] == row[4] && row[3] == Hash(File.ReadAllBytes(Path.Combine(dir, name))), "Digest " + name);
    }
    VerifyFile("scene.json");
    VerifyFile("session.json");
    var scene = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(dir, "scene.json")));
    Check(scene.GetProperty("schema").GetInt32() == 1 && scene.GetProperty("scene").GetString() == id &&
          scene.GetProperty("backend").GetString() == "opengl" && scene.GetProperty("output").GetString() == "bitmap" &&
          scene.GetProperty("shaderTarget").GetString() == "SceneArea" &&
          scene.GetProperty("stageDip").Deserialize<int[]>()!.SequenceEqual(new[] { 1280, 720 }) &&
          scene.GetProperty("windowDip").Deserialize<int[]>()!.SequenceEqual(new[] { width, width * 9 / 16 }), "Wrong scene or dimensions");
    var client = scene.GetProperty("clientDip");
    var dpi = scene.GetProperty("dpi");
    var viewport = new GameViewport(client[0].GetDouble(), client[1].GetDouble(),
        dpi[0].GetDouble() / 96, dpi[1].GetDouble() / 96);
    var hashes = scene.GetProperty("files").EnumerateArray().ToDictionary(
        p => p.GetProperty("Key").GetString()!, p => p.GetProperty("Value").GetString());
    Check(files.Length == hashes.Count, "Input count");
    var digest = new StringBuilder();
    foreach (string file in files)
    {
        string path = Path.Combine(fixture, file);
        var bytes = id == "Cmotion" && file.EndsWith(".kneshader", StringComparison.Ordinal)
            ? Encoding.UTF8.GetBytes(File.ReadAllText(path).Replace("ShaderInvert", "ShaderScanlines"))
            : File.ReadAllBytes(path);
        string hash = Hash(bytes);
        Check(hashes[file] == hash, "Changed fixture " + file);
        digest.Append(file).Append(' ').Append(hash).Append('\n');
    }
    string input = Hash(Encoding.UTF8.GetBytes(digest.ToString()));
    Check(input == scene.GetProperty("input").GetString(), "Fixture digest mismatch");
    var commands = JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(Path.Combine(dir, "session.json")))!;
    Check(commands.Length == 3, "Command count");
    var presenter = new RuntimePresenter();
    long generation = presenter.BeginSession();
    var area = new PresentationArea("ru", 1280, 720);
    var frames = scene.GetProperty("frames").EnumerateArray().ToArray();
    string[] names = id == "C" ? ["dialogue", "effect", "menu"] : ["dialogue", "effect", "motion", "menu"];
    Check(frames.Length == names.Length, "Frame count");
    int version = 0;
    RuntimeSnapshot? snapshot = null;
    foreach (var (index, name) in names.Index())
    {
        int wanted = name switch { "dialogue" => 1, "menu" => 3, _ => 2 };
        int? time = name switch { "effect" => 0, "motion" => 125, _ => null };
        var frame = frames[index];
        VerifyFile(name + ".png");
        Check(frame.GetProperty("name").GetString() == name && frame.GetProperty("version").GetInt32() == wanted &&
              frame.GetProperty("shaderMs").Deserialize<int?>() == time, "Frame order or time");
        Check(frame.GetProperty("file").GetString() == name + ".png" &&
              frame.GetProperty("sha256").GetString() == Hash(File.ReadAllBytes(Path.Combine(dir, name + ".png"))), name + " image");

        // WPF reports bounds in stage units but the Viewbox adds margins
        // in client DIPs. Check the actual corners before testing input mapping.
        var rect = frame.GetProperty("stageInClient");
        Check(frame.GetProperty("PixelWidth").GetInt32() == (int)viewport.Width &&
              frame.GetProperty("PixelHeight").GetInt32() == (int)viewport.Height &&
              scene.GetProperty("captureDpi").GetInt32() == 96, "Capture dimensions");
        foreach (var (i, x, y) in new[] { (0, 0, 0), (2, 1280, 720) })
        {
            double u = rect[i].GetDouble(), v = rect[i+1].GetDouble();
            var pixel = viewport.ToPixels(x, y);
            var point = viewport.ToLogical(u, v);
            Check(Math.Abs(u * viewport.DpiX - pixel.X) <= 1 && Math.Abs(v * viewport.DpiY - pixel.Y) <= 1 &&
                  Math.Abs(x - point.X) * viewport.Scale * viewport.DpiX <= 1 &&
                  Math.Abs(y - point.Y) * viewport.Scale * viewport.DpiY <= 1, "Stage projection");
        }

        // One decoded object per confirmed command. The animated frame must
        // advance only the presentation clock, never replay the second turn.
        bool repaint = version == wanted;
        if (!repaint)
        {
            var command = commands[version++];
            Check(command.GetProperty("version").GetInt32() == version &&
                  command.GetProperty("command").GetString() == (version == 1 ? "start" : "advance"), "Command order");
            snapshot = command.GetProperty("snapshot").Deserialize<RuntimeSnapshot>()!;
        }
        var update = presenter.Apply(generation, version, snapshot!, area)!.Value;
        var state = update.State;
        if (repaint) Check(update.Effects == PresentationEffects.None, "Repeated effects");
        var story = state.Snapshot.Story;
        var visuals = state.Snapshot.Visuals;
        Check(state.ReturnToMenu == (version == 3), "Menu transition");
        Check(visuals.Shaders.Length == (version == 2 ? 1 : 0), "Shader count");
        if (version < 3)
        {
            string body = version == 1 ? "{b}Первый{/b}\nВторой" : "Инверсия";
            Check(state.ShowDialogue && story.Speaker == "Мира" && story.Text == body, "Dialogue");
            Check(visuals.Position == "right" && Resource(visuals.Character) == "game/actor.png" &&
                  Resource(visuals.Background) == "game/bg.png", "Scene resources");
            if (version == 2) Check(Resource(visuals.Shaders[0]) == "game/negative.kneshader", "Shader reference");
            var boxes = frame.GetProperty("bounds").EnumerateArray().ToDictionary(b => b.GetProperty("Name").GetString()!);
            var expected = version == 1 ? "Первый\nВторой" : body;
            Check(boxes["DialogueText"].GetProperty("text").GetString()!.ReplaceLineEndings("\n") == expected &&
                  boxes["SpeakerText"].GetProperty("text").GetString() == story.Speaker, "WPF text");
            CheckBox("CharacterImage", 960, 400, 320, 320);
            CheckBox("DialoguePanel", 160, 480, 960, 220);
            if (version == 1)
            {
                var runs = boxes["DialogueText"].GetProperty("glyphs");
                Check(runs.GetArrayLength() == 2 && runs[0].GetProperty("weight").GetInt32() == 700 &&
                      runs[1].GetProperty("weight").GetInt32() == 400 &&
                      runs[0].GetProperty("baseline")[1].GetDouble() < runs[1].GetProperty("baseline")[1].GetDouble(),
                      "Line order and weight");
            }
            void CheckBox(string key, int x, int y, int w, int h)
            {
                var box = boxes[key];
                bool Near(string field, double expected, double scale) =>
                    Math.Abs(box.GetProperty(field).GetDouble() - expected) * viewport.Scale * scale <= 1;
                Check(box.GetProperty("IsVisible").GetBoolean() && Near("x", x, viewport.DpiX) &&
                      Near("y", y, viewport.DpiY) && Near("width", w, viewport.DpiX) &&
                      Near("height", h, viewport.DpiY), key);
            }
        }
        else Check((update.Effects & PresentationEffects.Clear) != 0 &&
                   frame.GetProperty("bounds").EnumerateArray().Any(b =>
                       b.GetProperty("Name").GetString() == "StartButton" && b.GetProperty("IsVisible").GetBoolean()),
                   "Missing clear or menu");
        _ = state.Frame(TimeSpan.FromMilliseconds(time ?? 0));
    }
    Console.WriteLine($"{id}-{width} {input} {version} commands, {frames.Length} frames");
}

static string? Resource(string? path) => path?.Replace('\\', '/').Replace("$PROJECT/", "");

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

#:property PublishAot=false
#:project ../../../KNE.Runtime.Presentation/KNE.Runtime.Presentation.csproj
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using KNE;

// Run from src, without the desktop, worker, project scripts or a driver.
if (args.Length is <1 or >2) throw new ArgumentException("Expected a verified phase-6 references directory");
string root = Path.GetFullPath(args[0]);
string fixture = Path.GetFullPath("KNE.Tests/Compatibility/Fixtures/C");
string[] names = ["dialogue","motion","choice","main","overlay","lines","phase125","strong","restore","after","menu"];
string[] commands = ["start","advance","advance","choose:2","advance","advance","advance","restore","advance","advance"];
int[] versions = [1,2,3,4,5,6,6,7,8,9,10];
string Hash(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
static void Check(bool ok, string field)
{
    if (!ok) throw new InvalidDataException(field);
}
string? Resource(string? path) => path?.Replace('\\','/').Replace("$PROJECT/", "");
// A field added to the contracts must have an explicit owner and test,
// even when no draw command should be emitted for it.
var types = new[] {typeof(RuntimeSnapshot), typeof(RuntimeWindowSettings), typeof(StorySnapshot), typeof(SceneSnapshot)};
var fields = types.SelectMany(type => type.GetProperties().Where(p => p.GetMethod?.IsStatic == false)
    .Select(p => type.Name + "." + p.Name)).Order().ToArray();
var mapped = File.ReadLines("tools/Kne.SceneReference/Full/Coverage.md")
    .Where(line => line.StartsWith("| ") && !line.StartsWith("| Контракт") && !line.StartsWith("| ---"))
    .Select(line => line.Split('|',StringSplitOptions.TrimEntries))
    .SelectMany(row => row[2].Split(' ').Select(key => row[1] + "." + key)).Order().ToArray();
Check(mapped.SequenceEqual(fields), "Coverage.md");
Console.WriteLine($"{mapped.Length} mapped properties");
var manifest = File.ReadAllLines(Path.Combine(root,"comparison.tsv")).Skip(1).Select(line => line.Split('\t'))
    .ToDictionary(row => row[0], row => (first:row[1], repeat:row[2]));
var verified = new HashSet<string>();
string Verify(string file)
{
    var pair = manifest[file];
    var full = Path.Combine(root,file);
    Check(pair.first == pair.repeat && Hash(full) == pair.first, file + " digest");
    verified.Add(file);
    return full;
}

// Strict same-machine comparison, read only. Report a structural path
// before falling back to the file hash (e.g. formatting or PNG differences).
static void Compare(JsonNode? expected, JsonNode? candidate, string path)
{
    if (JsonNode.DeepEquals(expected,candidate)) return;
    if (expected is JsonObject a && candidate is JsonObject b)
    {
        foreach (var key in a.Select(p=>p.Key).Union(b.Select(p=>p.Key)))
        {
            Check(a.ContainsKey(key) && b.ContainsKey(key), path + "." + key);
            Compare(a[key],b[key],path + "." + key);
        }
    }
    if (expected is JsonArray left && candidate is JsonArray right)
    {
        for (int i=0; i<Math.Min(left.Count,right.Count); i++)
        {
            var name = (left[i] as JsonObject)?["name"]?.ToString();
            Compare(left[i],right[i],path + $"[{i}]" + (name == null ? "" : "."+name));
        }
        Check(left.Count == right.Count,path + ".count");
    }
    throw new InvalidDataException(path);
}

foreach (int width in new[] {1280,960})
{
    string dir = width + "/";
    JsonNode Read(string name) => JsonNode.Parse(File.ReadAllText(Verify(dir + name + ".json")))!;
    var scene = Read("scene");
    var records = Read("session").AsArray();
    var frames = scene["frames"]!.AsArray();
    var original = Directory.GetFiles(fixture,"*",SearchOption.AllDirectories)
        .ToDictionary(path => Path.GetRelativePath(fixture,path).Replace('\\','/'), Hash);
    foreach (string file in new[] {"game/scenes/main.krl","game/lines.kneshader","game/strong.kneshader","game/night.png","engine/scene-performance.json"})
        original[file] = Hash(Verify(dir + Path.GetFileName(file)));
    var recorded = scene["files"]!.AsArray().ToDictionary(x => (string)x!["Key"]!, x => (string)x!["Value"]!);
    Check(original.Count == recorded.Count && original.All(x => recorded.GetValueOrDefault(x.Key) == x.Value), "revision");
    foreach (string name in new[] { "main.krl", "lines.kneshader" })
        Check(Hash("tools/Kne.SceneReference/Full/" + name) == Hash(Verify(dir + name)), "current " + name);
    Check((int)scene["schema"]! == 1 && (int)scene["seed"]! == 1729 && (string?)scene["backend"] == "opengl"
        && (int)scene["windowDip"]![0]! == width && (int)scene["windowDip"]![1]! == width*9/16, "manifest");
    double W(string field,int i) => scene[field]![i]!.GetValue<double>();
    var view = new GameViewport(W("clientDip",0),W("clientDip",1),W("dpi",0)/96,W("dpi",1)/96);
    foreach (var name in names) Verify(dir+name+".png");

    void Replay(JsonArray actions, JsonArray samples, Dictionary<string,string> assets)
    {
        Check(actions.Count == commands.Length, "action count");
        Check(samples.Count == names.Length, "frame count");
        var presenter = new RuntimePresenter();
        long generation = presenter.BeginSession();
        var area = new PresentationArea("ru",1280,720);
        RuntimeSnapshot? snapshot = null;
        int previous = 0;
        for (int i=0;i<samples.Count;i++)
        {
            var frame = samples[i]!;
            string name = names[i];
            int version = versions[i];
            void Expect(bool ok,string field) => Check(ok, $"{version} {name}.{field}");
            Expect((string?)frame["name"] == name && (int)frame["version"]! == version, "order");
            Expect((int)frame["timeMs"]! == (name == "phase125" ? 125 : 0), "time");
            Expect((string?)frame["file"] == name+".png" && (string?)frame["sha256"] == manifest[dir+name+".png"].first, "image");
            Expect((int)frame["PixelWidth"]! == (int)view.Width && (int)frame["PixelHeight"]! == (int)view.Height, "client");
            foreach (var (n,x,y) in new[] {(0,0,0),(2,1280,720)})
            {
                var stage = frame["stageInClient"]!;
                double u = stage[n]!.GetValue<double>(), v = stage[n+1]!.GetValue<double>();
                var pixel = view.ToPixels(x,y);
                var point = view.ToLogical(u,v);
                Expect(Math.Abs(pixel.X-u*view.DpiX)<=1 && Math.Abs(pixel.Y-v*view.DpiY)<=1 &&
                    Math.Abs(point.X-x)*view.Scale*view.DpiX<=1 && Math.Abs(point.Y-y)*view.Scale*view.DpiY<=1, "projection");
            }
            if (previous != version)
            {
                var row = actions[version-1]!;
                Expect((int)row["version"]! == version && (string?)row["name"] == name &&
                    (string?)row["command"] == commands[version-1], "action");
                snapshot = row["snapshot"]!.Deserialize<RuntimeSnapshot>()!;
                if (name == "restore") generation = presenter.BeginSession();
            }
            var update = presenter.Apply(generation,version,snapshot!,area)!.Value;
            if (version == previous) Expect(update.Effects == PresentationEffects.None, "redelivery");
            previous = version;
            var state = update.State;
            var s = state.Snapshot.Visuals;
            var story = state.Snapshot.Story;
            Expect(state.ReturnToMenu == (name == "menu"),"menu");
            string? shader = version switch {6=>"game/lines.kneshader",7 or 8=>"game/strong.kneshader",_=>null};
            Expect(s.Shaders.Length == (shader == null ? 0 : 1) && Resource(s.Shaders.FirstOrDefault()) == shader,"shader");
            string bg = version is >=2 and <=8 ? "game/night.png" : "game/bg.png";
            Expect(Resource(s.Background) == bg && assets.GetValueOrDefault(bg) == original[bg],"background");
            Expect(Resource(s.Character) == (version < 9 ? "game/actor.png" : null),"sprite");
            var layers = frame["layers"]!.AsArray().Select(x=>(string)x!["id"]!).ToList();
            if (version <= 8)
                Expect(layers.IndexOf("BackgroundImage") >= 0 && layers.IndexOf("BackgroundImage") < layers.IndexOf("CharacterImage")
                    && layers.IndexOf("CharacterImage") < layers.IndexOf("DialoguePanel"),"layers");
            if (version == 2) Expect(s.CharacterMotion.X == -96 && s.CharacterMotion.Y == -32 && s.Camera.Zoom == 1.05, "camera");
            if (version == 3) Expect(story.Options.SequenceEqual(new[]{"Домой","К маяку"}) &&
                state.Answers.Select(a=>a.Index).SequenceEqual(new[]{1,2}) && layers.Contains("choice2"), "options");
            if (version is 4 or 5) Expect(s.OverlayScreen == "settings" && s.ScreenLayer == (version==4 ? "main":"overlay")
                && s.ScreenOpacity == .4 && layers.Contains(version==4 ? "MainScriptScreenViewbox":"ScriptScreenViewbox"),"screen");
            if (version is >=4 and <=8)
                Expect(state.Snapshot.Variables.GetProperty("Globals").GetProperty("state").GetProperty("route").GetInt32() == 2, "route");
            if (version == 3)
            {
                double[] Bounds(string id) => frame["layers"]!.AsArray()[layers.IndexOf(id)]!["rect"]!.Deserialize<double[]>()!;
                double[] first = Bounds("choice1"), second = Bounds("choice2");
                var center = view.ToPixels(second[0]+second[2]/2,second[1]+second[3]/2);
                var hit = view.ToLogical(center.X/view.DpiX,center.Y/view.DpiY);
                Expect(first[1]+first[3] <= second[1] && hit.X > second[0] && hit.X < second[0]+second[2] &&
                    hit.Y > second[1] && hit.Y < second[1]+second[3], "hit");
            }
            if (version is 7 or 8) Expect(story.Text == "Контраст", "save");
            if (version == 9) Expect(s.Scene?.Function == "lighthouse" && s.Scene.Settings.EntryTransition.Kind == "wipeleft", "transition");
            if (version == 10) Expect(layers.Contains("StartButton") && !layers.Contains("DialoguePanel") && frame["layers"]!.AsArray().Where(x => (string?)x!["id"] is "CharacterImage" or "BackgroundImage").All(x => x!["rect"]![2]!.GetValue<double>() == 0), "cleanup");
        }
    }

    Replay(records,frames,recorded);
    if (args.Length == 2)
    {
        foreach (string file in new[] {"session.json","scene.json"})
        {
            string key = dir + file;
            Compare(JsonNode.Parse(File.ReadAllText(Verify(key))),
                JsonNode.Parse(File.ReadAllText(Path.Combine(args[1],key))),key);
        }
    }
    // Mutate fresh in-memory copies after hash verification. Each defect
    // must reach its own semantic guard, not an earlier checksum failure.
    void Reject(string reason, Action<JsonArray,JsonArray,Dictionary<string,string>> damage)
    {
        var a = records.DeepClone().AsArray();
        var f = frames.DeepClone().AsArray();
        var r = new Dictionary<string,string>(recorded);
        damage(a,f,r);
        try { Replay(a,f,r); }
        catch (InvalidDataException ex) when (ex.Message == reason) { return; }
        throw new InvalidOperationException("Accepted " + reason);
    }
    Reject("frame count", (_,f,_)=>f.RemoveAt(6));
    Reject("4 main.action", (a,_,_)=>a[3]!["command"]="choose:1");
    Reject("6 phase125.time", (_,f,_)=>f[6]!["timeMs"]=0);
    Reject("1 dialogue.layers", (_,f,_)=>f[0]!["layers"]!.AsArray().Clear());
    Reject("2 motion.background", (_,_,r)=>r["game/night.png"]=r["game/bg.png"]);
    Reject("7 strong.shader", (a,_,_)=>a[6]!["snapshot"]!["Visuals"]!["Shaders"]![0]="game/lines.kneshader");
    Reject("2 motion.order", (_,f,_)=>{ var tmp=f[2]!.DeepClone(); f[2]=f[1]!.DeepClone(); f[1]=tmp; });
    Reject("6 lines.order", (_,f,_)=>f[5]!["version"]=5);
    Reject("3 choice.hit", (_,f,_)=>f[2]!["layers"]!.AsArray().First(x=>(string?)x!["id"]=="choice2")!["rect"]![1]=0);
    Console.WriteLine($"{width}: {records.Count} actions, {frames.Count} frames, nine negative checks");
}
JsonNode Side(string name) => JsonNode.Parse(File.ReadAllText(Verify("1280/" + name + ".json")))!;
var controls = Side("controls");
var variants = controls["graphs"]!.AsArray().ToDictionary(x => (string)x!["name"]!);
Check(variants.Count == 9 && (string?)variants["lines"]!["glsl"] != (string?)variants["strong"]!["glsl"],"shader variants");
Check((string?)variants["screen"]!["Screen"] == "settings" && (bool)controls["cancelled"]! && (long)controls["CachedBytes"]! == 0,"controls");
Check((string?)variants["included"]!["glsl"] != (string?)variants["parameter"]!["glsl"] &&
    ((string?)controls["invalid"])?.Contains("Fragment Output") == true, "include or invalid shader");
foreach (var input in controls["includes"]!.AsObject())
    Check((string?)input.Value == Hash("KNE.Tests/Phase2/Inputs/" + input.Key),input.Key);
var strip = controls["movement"]!.AsArray();
Check(strip.Count == 60 && strip.Select(s => (string?)s!["digest"]).Distinct().Count() == 60, "movement");
for (int tick=0; tick<strip.Count; tick++)
{
    int time = (int)strip[tick]!["timeUs"]!;
    Check(time == (int)Math.Round(tick*1e6/60) && Math.Round(time*60/1e6) == (int)strip[tick]!["x"]!, $"movement.{tick}");
}
var tx = Side("transitions");
var transitions = tx["samples"]!.AsArray();
Check(transitions.Count == 46 && transitions.All(r => r!["hashes"]!.AsArray().Count == 5 &&
    (double)r["interruptedAt"]! == .5), "transition samples");
foreach (var row in transitions)
{
    string effect = (string)row!["Effect"]!;
    var offsets = row["offsets"]!.AsArray();
    if (effect is "hpunch" or "vpunch")
    {
        Check(offsets.Count == 4, effect);
        for (int i=0; i<4; i++)
        {
            double phase = (2*i+1)/8d;
            double shift = (i%2 == 0 ? 1 : -1)*(1-phase)*90/40;
            Check((double)offsets[i]!["progress"]! == phase &&
                Math.Abs((double)offsets[i]!["X"]! - (effect=="hpunch" ? shift : 0)) < 1e-6 &&
                Math.Abs((double)offsets[i]!["Y"]! - (effect=="vpunch" ? shift : 0)) < 1e-6, effect);
        }
    }
    else Check(row["hashes"]!.AsArray().Select(x => (string?)x).Distinct().Count() == 5, effect);
}
Verify("1280/transitions.png");
Verify("1280/controls.png");
Check(verified.SetEquals(manifest.Keys),"unverified file");
if (args.Length == 2)
    foreach (var file in verified.Order())
        Check(Hash(Path.Combine(args[1],file)) == manifest[file].first,file + " candidate digest");
Console.WriteLine($"{transitions.Count} transitions, {variants.Count} graphs, {verified.Count} verified files");

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

// These file-based tools run under the SDK and need no Native AOT toolchain.
#:property PublishAot=false
// dotnet run --file tools/Kne.Baseline/Report.cs -- <source commit> <destination> <series> ...
using System.Globalization;
using System.IO.Compression;
using System.Text.RegularExpressions;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string commit = args[0], destination = args[1];
Directory.CreateDirectory(destination);
var samples = new List<Sample>();
var runs = new HashSet<string>();
var hashes = new Dictionary<string, string>();
using var raw = ZipFile.Open(Path.Combine(destination, "raw.zip"), ZipArchiveMode.Create);
var index = new List<string> { "run\tfixtureSHA256\thostPid\teditorPid\tworkerPid\tapi\toutput\twindowWidthDip\twindowHeightDip\tdpiX\tdpiY\truntime\tqpcHz" };
var ipc = new List<string> { "run\tworkerPid\trequest\tcommand\texchangeMs\tworkerMs\tresidualMs" };
// Use the same row order for separate series and for replay of a merged archive.
var directories = args.Skip(2).SelectMany(series => Directory.GetDirectories(Path.Combine(series, "data")));
foreach (string dir in directories.OrderBy(Path.GetFileName, StringComparer.Ordinal))
{
    string series = Directory.GetParent(dir)!.Parent!.FullName;
    var run = Path.GetFileName(dir);
    var parts = run.Split('-');
    var (fixture, role, number, cache) = (parts[0], parts[1], parts[2], parts[3]);
    if (!File.Exists(Path.Combine(dir, "done")) || File.Exists(Path.Combine(dir, "error")) || !runs.Add(run))
        throw new InvalidDataException(run);
    string digest = Path.Combine(series, fixture + ".sha256");
    string hash = File.ReadAllText(digest).Trim();
    if (hashes.TryGetValue(fixture, out var previousHash) && previousHash != hash)
        throw new InvalidDataException("Mixed input hashes for " + fixture);
    if (hashes.TryAdd(fixture, hash)) Archive(digest, fixture + ".sha256");
    string host = role is "frame" or "scene" ? "editor" : role;
    var paths = Directory.GetFiles(dir, "*.csv").Order(StringComparer.Ordinal).ToArray();
    string Name(string path) => Path.GetFileNameWithoutExtension(path);
    string Pid(string path) => Name(path).Split('-')[1];
    string hostPid = Pid(paths.Single(x => Name(x).StartsWith(host + "-") && Name(x).EndsWith("-marks")));
    string editorPid = role == "export" ? "" : Pid(paths.Single(x => Name(x).StartsWith("editor-") && Name(x).EndsWith("-marks")));
    string[][] Rows(string file) => File.ReadLines(file).Select(x => x.Split(',')).ToArray();
    string[][] Kind(string suffix) => paths.Where(x => Name(x).EndsWith("-" + suffix)).SelectMany(Rows).ToArray();
    var marks = Rows(Path.Combine(dir, host + "-" + hostPid + "-marks.csv")).ToDictionary(x => x[0], x => long.Parse(x[1]));
    string worker = Rows(Path.Combine(dir, host + "-" + hostPid + "-marks.csv")).Single(x => x[0] == "line")[2];
    var events = Kind("events");
    var api = events.FirstOrDefault(e => e[1] == "gpu.texture.upload")?[2] ?? "";
    var output = events.FirstOrDefault(e => e[1] == "shader.frame.published")?[2] ?? "";
    index.Add(string.Join('\t', new[] { run, hash, hostPid, editorPid, worker, api, output }.Concat(Kind("window").Single())));
    // Only the synthetic fixture logs and numeric records belong in the repository.
    foreach (string path in paths.Concat(Directory.GetFiles(dir, "log.txt")).Append(Path.Combine(dir, "done")))
        Archive(path, "data/" + run + "/" + Path.GetFileName(path));
    void Archive(string path, string name)
    {
        if (Regex.IsMatch(File.ReadAllText(path), @"(?i)[a-z]:[\\/]|\\\\|/users/"))
            throw new InvalidDataException("Local path in " + path);
        var entry = raw.CreateEntry(name, CompressionLevel.Optimal);
        entry.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var stream = entry.Open();
        using var input = File.OpenRead(path);
        input.CopyTo(stream);
    }

    void Add(string phase, string metric, string unit, double value, string? pid = null) =>
        samples.Add(new(run, fixture, role, cache, phase, metric, unit, value, pid ?? hostPid));
    void Duration(string metric, string from, string to)
    {
        if (marks.ContainsKey(from) && marks.ContainsKey(to))
            Add("latency", metric, "ms", (marks[to] - marks[from]) / 1e4);
    }
    Duration("process_visible", "process", "visible");
    // The E fixture loads the UI plugin twice, once in each process. Keep the
    // nested Roslyn timings separate from the enclosing prepare_opening exchange.
    string log = Path.Combine(dir, "log.txt");
    if (fixture == "E" && File.Exists(log))
    {
        string? process = null;
        foreach (var line in File.ReadLines(log))
        {
            if (line == "Плеер") process = "player";
            if (line == "Lua-worker") process = "worker";
            var compile = Regex.Match(line, @"Roslyn · компиляция DLL и PDB · ([0-9.]+) с");
            if (process != null && compile.Success)
                Add("startupLog", process + "_roslyn", "ms", double.Parse(compile.Groups[1].Value) * 1000,
                    process == "player" ? hostPid : worker);
        }
    }
    Duration("process_menu", "process", "menu");
    Duration("start_line", "start", "line");
    Duration("preview_line", "preview", "line");
    Duration("preview_visible", "preview", "visible");
    if (marks.ContainsKey("preview")) Duration("visible_line", "visible", "line");
    if (!marks.ContainsKey("menu")) Duration("process_line", "process", "line");
    if (editorPid != "")
    {
        var times = Rows(Path.Combine(dir, "editor-" + editorPid + "-marks.csv")).ToDictionary(x => x[0], x => long.Parse(x[1]));
        Add("latency", "editor_ready", "ms", (times["editorReady"] - times["process"]) / 1e4, editorPid);
        Add("latency", "open_project", "ms", (times["opened"] - times["open"]) / 1e4, editorPid);
        if (times.ContainsKey("script")) Add("latency", "open_script", "ms", (times["scriptReady"] - times["script"]) / 1e4, editorPid);
        if (times.ContainsKey("launch") && marks.ContainsKey("menu"))
            Add("latency", "editor_launch_menu", "ms", (marks["menu"] - times["launch"]) / 1e4);
    }
    // A restart creates a different worker that reuses the same request numbers.
    // Key by PID and ID, and compare the command before calculating any residual.
    var requests = paths.Where(x => Name(x).StartsWith("worker-") && Name(x).EndsWith("-ipc"))
        .SelectMany(x => Rows(x).Select(row => (pid: Pid(x), row))).ToDictionary(t => (t.pid, t.row[4]), t => t.row);
    var exchanges = Kind("ipc").Where(x => x[1] == "player.worker.exchange").ToArray();
    foreach (var row in exchanges)
    {
        if (!requests.TryGetValue((row[5], row[4]), out var inner) || row[2] != inner[2])
            throw new InvalidDataException($"{run}: IPC {row[5]}/{row[4]}");
        double total = double.Parse(row[3]), work = double.Parse(inner[3]);
        ipc.Add($"{run}\t{row[5]}\t{row[4]}\t{row[2]}\t{total}\t{work}\t{total - work:F4}");
        if (row[5] != worker) continue;
        Add("ipc", row[2] + "_exchange", "ms", total);
        Add("ipc", row[2] + "_worker", "ms", work, worker);
    }
    var memory = Kind("memory");
    // The WPF graph editor can allocate heavily before it even creates the
    // preview window. Measure from the already open script to the first stop.
    if (marks.ContainsKey("preview"))
    {
        var start = memory.Single(x => x[0] == "script" && x[2] == editorPid);
        var stop = memory.Single(x => x[0] == "line" && x[2] == editorPid);
        double Delta(int column) => double.Parse(stop[column]) - double.Parse(start[column]);
        Add("preview", "editor_cpu_time", "ms", Delta(5) / 1e4);
        Add("preview", "editor_allocated", "MiB", Delta(6) / 1048576);
        for (int i = 0; i < 3; i++) Add("preview", "editor_gen" + i, "collections", Delta(7 + i));
    }
    // Managed counters for an external worker are available only when the worker
    // emits an event. Keep this interval separate from the host's motion sample.
    var hook = memory.SingleOrDefault(x => x[0] == "hook" && x[2] == worker);
    var last = requests.Where(x => x.Key.pid == worker).Select(x => x.Value).MaxBy(x => long.Parse(x[0]));
    if (hook != null && last != null)
    {
        Add("workerThroughLastRequest", "worker_allocated", "MiB", (double.Parse(last[6]) - double.Parse(hook[6])) / 1048576, worker);
        for (int i = 0; i < 3; i++)
            Add("workerThroughLastRequest", "worker_gen" + i, "collections", int.Parse(last[7 + i]) - int.Parse(hook[7 + i]), worker);
    }
    string ProcessName(string pid) => pid == editorPid ? "editor" : pid == hostPid ? "player" : "worker";
    foreach (var row in memory)
    {
        string phase = row[0], pid = row[2], tag = ProcessName(pid);
        if (phase == "hook" && tag == "worker" && pid != worker) continue;
        Add(phase, tag + "_ws", "MiB", double.Parse(row[3]) / 1048576, pid);
        Add(phase, tag + "_private", "MiB", double.Parse(row[4]) / 1048576, pid);
        if (!phase.EndsWith("End")) continue;
        string period = phase[..^3];
        var start = memory.Single(x => x[0] == period + "Start" && x[2] == pid);
        double Delta(int column) => double.Parse(row[column]) - double.Parse(start[column]);
        Add(period, tag + "_cpu", "cores", Delta(5) / Delta(1), pid);
        if (row[6] != "")
        {
            Add(period, tag + "_allocated", "MiB", Delta(6) / 1048576, pid);
            for (int i = 0; i < 3; i++) Add(period, tag + "_gen" + i, "collections", Delta(7 + i), pid);
        }
    }
    foreach (var row in Kind("gpu"))
    {
        if (row[2] != "") Add(row[0], ProcessName(row[1]) + "_dedicated", "MiB", double.Parse(row[2]) / 1048576, row[1]);
        if (row[3] != "") Add(row[0], ProcessName(row[1]) + "_shared", "MiB", double.Parse(row[3]) / 1048576, row[1]);
    }
    if (marks.ContainsKey("menu"))
        foreach (var phase in new[] { "menu", "ten", "motionEnd" })
        {
            var rows = memory.Where(x => x[0] == phase && x[2] != editorPid).ToArray();
            if (rows.Length == 2) Add(phase, "player_worker_ws_sum", "MiB", rows.Sum(x => double.Parse(x[3])) / 1048576, "");
        }
    if (!marks.TryGetValue("shader", out long shader)) continue;
    long[] publish = File.ReadLines(Path.Combine(dir, "publish.csv")).Select(long.Parse).ToArray();
    if (publish.Length == 0 || publish[0] < shader || api == "" || output == "") throw new InvalidDataException(run);
    Add("latency", "shader_publish", "ms", (publish[0] - shader) / 1e4);
    var compiles = events.Where(x => x[1] == "gpu.shader.compile").ToArray();
    if (compiles.Length > 0) Add("latency", "gpu_compile", "ms", compiles.Sum(x => double.Parse(x[5])));
    var display = fixture == "Cblind" ? [] : File.ReadLines(Path.Combine(dir, "display.csv")).Skip(1).Select(x => x.Split(','))
        .Select(x => (time: long.Parse(x[0]), hash: x[1])).ToArray();
    // WGC supplies compositor timestamps in 100 ns units. Reject duplicates and
    // use only the first changed sample after the corresponding KNE publication.
    if (display.Length != 0)
    {
        var previous = display.LastOrDefault(x => x.time < shader).hash;
        var changed = display.FirstOrDefault(x => x.time >= publish[0] && x.hash != previous).time;
        if (previous is null || changed == 0)
            throw new InvalidDataException($"Missing WGC transition in {run} ({display.Length} samples). Check the interactive desktop and repeat the motion pairs.");
        Add("latency", "shader_visible", "ms", (changed - shader) / 1e4);
        Add("latency", "publish_visible", "ms", (changed - publish[0]) / 1e4);
    }
    var advance = exchanges.First(x => x[2] == "advance");
    Add("latency", "advance_reply_publish", "ms", (publish[0] - long.Parse(advance[0])) / 1e4);
    if (!marks.ContainsKey("motionStart")) continue;
    var engines = Kind("engines");
    if (engines.Length == 2)
    {
        double active = (long.Parse(engines[1][3]) - long.Parse(engines[0][3])) / 1e4;
        if (active >= 0)
        {
            Add("motion", "engine_time", "ms", active);
            Add("motion", "engine_window", "ms", (long.Parse(engines[1][1]) - long.Parse(engines[0][1])) / 1e4);
        }
    }
    foreach (var phase in new[] { "idle", "motion" })
    {
        if (!marks.ContainsKey(phase + "Start")) continue;
        long a = marks[phase + "Start"], b = marks[phase + "End"];
        double seconds = (b - a) / 1e7;
        bool In(long t) => t >= a && t < b;
        var observed = display.Where(x => In(x.time)).ToArray();
        var distinct = display.Zip(display.Skip(1)).Where(x => x.First.hash != x.Second.hash && In(x.Second.time))
            .Select(x => x.Second.time).ToArray();
        var published = publish.Where(In).ToArray();
        Add(phase, "interval", "s", seconds);
        if (display.Length != 0)
        {
            Add(phase, "composed", "frames", observed.Length);
            Add(phase, "changed", "frames", distinct.Length);
        }
        Add(phase, "published", "frames", published.Length);
        if (phase == "idle") continue;
        foreach (var (kind, frames) in new[] { ("visible", distinct), ("publish", published) })
        {
            if (kind == "visible" && fixture == "Cblind") continue;
            if (frames.Length < 2) throw new InvalidDataException("No animation: " + run);
            var gaps = frames.Zip(frames.Skip(1), (x, y) => (y - x) / 1e4).Order().ToArray();
            Add(phase, kind + "_fps", "fps", frames.Length / seconds);
            foreach (int q in new[] { 50, 95, 99 }) Add(phase, kind + "_p" + q, "ms", gaps[(int)Math.Ceiling(gaps.Length * q / 100d) - 1]);
            Add(phase, kind + "_max", "ms", gaps[^1]);
            foreach (double threshold in new[] { 16.67, 33.33 })
                Add(phase, kind + "_over_" + threshold, "%", 100d * gaps.Count(t => t > threshold) / gaps.Length);
        }
        // The EventListener totals extend to Dump(), a few callbacks beyond the
        // QPC mark. Use the same event window for both sides of each ratio.
        int publications = events.Where(x => x[0] == phase && x[1] == "shader.frame.published").Sum(x => int.Parse(x[3]));
        if (publications == 0) throw new InvalidDataException(run);
        Add(phase, "event_publications", "frames", publications);
        foreach (string detail in new[] { "worker_busy", "frame_cap" })
            Add(phase, detail, "deferrals", events.Where(x => x[0] == phase && x[1] == "shader.frame.deferred" && x[2] == detail).Sum(x => double.Parse(x[3])));
        foreach (string key in new[] { "shader.wpf.capture", "shader.wpf.rasterize", "shader.wpf.copy", "gpu.texture.upload", "gpu.readback", "shader.wpf.present" })
        {
            var rows = events.Where(x => x[0] == phase && x[1] == key).ToArray();
            Add(phase, key + "_calls", "per_publication", rows.Sum(x => double.Parse(x[3])) / publications);
            Add(phase, key + "_ms", "ms_per_publication", rows.Sum(x => double.Parse(x[5])) / publications);
            Add(phase, key + "_size", "MiB_per_publication", rows.Sum(x => double.Parse(x[4])) / 1048576 / publications);
        }
    }
}

File.WriteAllLines(Path.Combine(destination, "runs.tsv"), index);
File.WriteAllLines(Path.Combine(destination, "ipc.tsv"), ipc);
File.WriteAllLines(Path.Combine(destination, "samples.tsv"),
    new[] { "run\tpid\tphase\tmetric\tunit\tvalue" }.Concat(samples.Select(x => $"{x.Run}\t{x.Pid}\t{x.Phase}\t{x.Metric}\t{x.Unit}\t{x.Value:F6}")));
using var report = File.CreateText(Path.Combine(destination, "summary.tsv"));
report.WriteLine("fixture\trole\tcache\tphase\tmetric\tunit\tn\tmin\tmedian\tmax\tspanPct\tminRun\tmaxRun");
foreach (var group in samples.GroupBy(x => $"{x.Fixture}\t{x.Role}\t{x.Cache}\t{x.Phase}\t{x.Metric}\t{x.Unit}").OrderBy(g => g.Key, StringComparer.Ordinal))
{
    var sorted = group.OrderBy(x => x.Value).ToArray();
    int n = sorted.Length;
    double median = (sorted[(n - 1) / 2].Value + sorted[n / 2].Value) * .5;
    var low = sorted[0]; var high = sorted[^1];
    string span = median > 0 ? (100 * (high.Value - low.Value) / median).ToString("F2") : "";
    report.WriteLine($"{group.Key}\t{n}\t{low.Value:F4}\t{median:F4}\t{high.Value:F4}\t{span}\t{low.Run}\t{high.Run}");
}
Console.WriteLine($"{runs.Count} launches, {samples.Count} metrics, {ipc.Count - 1} IPC pairs on {commit}");
File.WriteAllText(Path.Combine(destination, "revision.txt"), commit + "\n");

record Sample(string Run, string Fixture, string Role, string Cache, string Phase, string Metric, string Unit, double Value, string Pid);

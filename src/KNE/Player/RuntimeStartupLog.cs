// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace KNE;

internal sealed class RuntimeStartupLog
{
    internal const string FileName = "log.txt";
    private static readonly object FileLock = new();
    private readonly long origin = Stopwatch.GetTimestamp();
    private readonly string root;
    private readonly string session = Guid.NewGuid().ToString("N")[..8];
    private readonly string header;
    private readonly List<(bool Worker, StartupTiming Timing)> stages = [];
    private readonly StartupTrace trace;
    private string? usedStack;
    private volatile string? status;
    private volatile bool unavailable;
    internal StartupTrace? Trace => status == null && !unavailable ? trace : null;

    internal static RuntimeStartupLog? Start(ProjectInfo project, PlayerManifest? player, bool preview)
    {
        if (preview || player is { TestBuild: false } && project.Engine.Performance.DisableReleaseStartupLog) return null;
        return new RuntimeStartupLog(project, player);
    }

    private RuntimeStartupLog(ProjectInfo project, PlayerManifest? player)
    {
        root = project.Path;
        trace = new(timing => Record(false, timing));
        var settings = project.Engine.Performance;
        string proxy = ProjectPerformanceSettings.RenderProxies.Single(option => option.Value == settings.RenderProxy).Label;
        if (settings.RenderProxy == "skia") proxy += " · " + settings.SkiaBackend;
        string api = GraphicsSettings.Apis.Single(option => option.Value == settings.Graphics.Api).Label;
        string audio = ProjectPerformanceSettings.AudioBackends.Single(option => option.Value == settings.AudioBackend).Label;
        if (settings.AudioBackend is "naudio" or "openal") audio += " + Media Foundation";
        string mode = player == null ? "запуск из KNE" : player.TestBuild ? "тестовая сборка" : "релиз";
        header = new StringBuilder().AppendLine($"[{session}] {DateTimeOffset.UtcNow:O}")
            .AppendLine("00:00.000 Старт рантайма")
            .AppendLine($"  {mode} · {RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture}")
            .AppendLine(FormattableString.Invariant($"  Плеер PID {Environment.ProcessId} · рабочий набор {ToMib(Environment.WorkingSet):F1} МиБ"))
            .AppendLine($"  Слои · {proxy}").AppendLine($"  Графический API · {api}")
            .AppendLine($"  Звук · {audio} ({settings.AudioBuffer})")
            .AppendLine("  RAM — рабочий набор процесса. Длительности параллельных этапов пересекаются.").ToString();
        Save(replace: true);
    }

    internal StartupScope? Stage(string name) => Trace?.Stage(name);

    internal async Task MeasureAsync(string name, Func<Task> operation)
    {
        using var stage = Stage(name);
        await operation();
    }

    internal void Finish(string status)
    {
        lock (FileLock)
        {
            if (this.status != null) return;
            this.status = $"{Format(Stopwatch.GetElapsedTime(origin))} {status}";
            Save();
            stages.Clear();
        }
    }

    internal void RecordUsedStack(string renderer, bool hasAudio, bool hasShaders, long? workerBytes)
    {
        long playerBytes = Environment.WorkingSet;
        lock (FileLock)
            usedStack = $"Первый экран{Environment.NewLine}  Рендер · {(renderer.Length == 0 ? "WPF" : renderer)}{Environment.NewLine}" +
                $"  Шейдеры · {(hasShaders ? "активны" : "ожидают первого эффекта")}{Environment.NewLine}" +
                $"  Аудио · {(hasAudio ? "открыто" : "ожидает первого звука")}{Environment.NewLine}" +
                FormattableString.Invariant($"  Плеер · {ToMib(playerBytes):F1} МиБ") +
                (workerBytes is long bytes ? Environment.NewLine +
                    FormattableString.Invariant($"  Lua-worker · {ToMib(bytes):F1} МиБ · суммарный рабочий набор {ToMib(playerBytes + bytes):F1} МиБ") : "");
    }

    internal void RecordWorker(StartupTiming timing) => Record(true, timing);

    private void Record(bool worker, StartupTiming timing)
    {
        lock (FileLock)
        {
            if (status == null && stages.Count < 2048) stages.Add((worker, timing));
        }
    }

    internal void Checkpoint()
    {
        lock (FileLock) if (status == null) Save();
    }

    private string FormatReport()
    {
        var report = new StringBuilder(header);
        WriteProcess(false, "Плеер");
        WriteProcess(true, "Lua-worker");
        if (usedStack != null) report.AppendLine().AppendLine(usedStack);
        if (status != null) report.AppendLine().AppendLine(status);
        return report.ToString();

        void WriteProcess(bool worker, string title)
        {
            var timings = stages.Where(entry => entry.Worker == worker).Select(entry => entry.Timing)
                .OrderBy(timing => timing.Start).ThenBy(timing => timing.Id).ToArray();
            if (timings.Length == 0) return;
            var ids = timings.Select(timing => timing.Id).ToHashSet();
            // While a parent is still running, a checkpoint can show its
            // completed children at the root until the parent record arrives.
            var children = timings.ToLookup(timing => ids.Contains(timing.ParentId) && timing.ParentId != 0 ? timing.ParentId : 0);
            report.AppendLine().AppendLine(title);
            foreach (var root in children[0]) WriteStage(root, "", "");

            void WriteStage(StartupTiming timing, string prefix, string continuation)
            {
                string interval = $"{Format(Stopwatch.GetElapsedTime(origin, timing.Start))}–{Format(Stopwatch.GetElapsedTime(origin, timing.End))}";
                string metrics = FormattableString.Invariant($"{Stopwatch.GetElapsedTime(timing.Start, timing.End).TotalSeconds:F3} с · RAM {ToMib(timing.EndWorkingSet - timing.StartWorkingSet):+0.0;-0.0;0.0} МиБ");
                string name = Clean(timing.Name);
                string line = $"{prefix}{interval} {name} · {metrics}";
                if (line.Length <= 110) report.AppendLine(line);
                else
                {
                    WriteWrapped($"{prefix}{interval} ", continuation + "  ", name);
                    report.AppendLine(continuation + "  " + metrics);
                }
                if (timing.Detail != null) WriteWrapped(continuation + "  ", continuation + "  ", Clean(timing.Detail));
                if (timing.Id == 0) return;
                var nested = children[timing.Id].ToArray();
                for (int i = 0; i < nested.Length; i++)
                {
                    bool last = i == nested.Length - 1;
                    WriteStage(nested[i], continuation + (last ? "└─ " : "├─ "), continuation + (last ? "   " : "│  "));
                }
            }
        }

        void WriteWrapped(string prefix, string continuation, string content)
        {
            while (prefix.Length + content.Length > 110)
            {
                int maximum = 110 - prefix.Length;
                int split = content.LastIndexOf(' ', maximum);
                if (split <= 0) split = maximum;
                report.Append(prefix).AppendLine(content[..split]);
                content = content[split..].TrimStart();
                prefix = continuation;
            }
            report.Append(prefix).AppendLine(content);
        }
    }

    private static string Clean(string value) => value.Replace('\r', ' ').Replace('\n', ' ').Replace('\t', ' ');

    private static double ToMib(long bytes) => bytes / 1048576d;

    private static string Format(TimeSpan value) =>
        FormattableString.Invariant($"{(long)value.TotalMinutes:00}:{value.Seconds:00}.{value.Milliseconds:000}");

    private void Save(bool replace = false)
    {
        lock (FileLock)
        {
            if (unavailable) return;
            try
            {
                string path = PathSafety.ResolveRelative(root, FileName);
                using var output = File.Open(path, replace ? FileMode.Create : FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                if (!replace)
                {
                    // Another window of the same project may have started since
                    // this phase began. Only the newest launch owns log.txt.
                    byte[] identity = Encoding.UTF8.GetBytes($"[{session}] ");
                    Span<byte> current = stackalloc byte[identity.Length];
                    output.ReadExactly(current);
                    if (!current.SequenceEqual(identity)) { unavailable = true; return; }
                    output.Position = 0;
                }
                output.Write(Encoding.UTF8.GetBytes(FormatReport()));
                output.SetLength(output.Position);
            }
            // A read-only installation or a path rejected by PathSafety must not prevent startup.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                unavailable = true;
            }
        }
    }

}

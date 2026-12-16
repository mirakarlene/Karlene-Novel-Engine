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
    private int finished;
    private bool unavailable;

    internal static RuntimeStartupLog? Start(ProjectInfo project, PlayerManifest? player, bool preview)
    {
        if (preview || player is { TestBuild: false } && project.Engine.Performance.DisableReleaseStartupLog) return null;
        return new RuntimeStartupLog(project, player);
    }

    private RuntimeStartupLog(ProjectInfo project, PlayerManifest? player)
    {
        root = project.Path;
        var settings = project.Engine.Performance;
        string proxy = ProjectPerformanceSettings.RenderProxies.Single(option => option.Value == settings.RenderProxy).Label;
        if (settings.RenderProxy == "skia") proxy += " · " + settings.SkiaBackend;
        string api = GraphicsSettings.Apis.Single(option => option.Value == settings.Graphics.Api).Label;
        string audio = ProjectPerformanceSettings.AudioBackends.Single(option => option.Value == settings.AudioBackend).Label;
        if (settings.AudioBackend is "naudio" or "openal") audio += " + Media Foundation";
        string mode = player == null ? "запуск из KNE" : player.TestBuild ? "тестовая сборка" : "релиз";
        Write(FormattableString.Invariant($"00:00.000 Старт рантайма ({DateTimeOffset.UtcNow:O}) · RAM плеера {ToMib(Environment.WorkingSet):F1} МиБ") + Environment.NewLine +
            $"Стек запуска · {mode} · {RuntimeInformation.FrameworkDescription} {RuntimeInformation.ProcessArchitecture} · WPF/WIC · Lua-worker через каналы IPC, NLua/KeraLua и Lua 5.4" + Environment.NewLine +
            $"Настроено · слои {proxy}, API {api} · шейдеры Veldrid/SPIR-V, для DirectX D3DImage с резервом WriteableBitmap · звук {audio} ({settings.AudioBuffer}) по мере воспроизведения", replace: true);
    }

    internal IDisposable Stage(string name) => new Measurement(this, name, StartupSample.Capture());

    internal async Task MeasureAsync(string name, Func<Task> operation)
    {
        using var stage = Stage(name);
        await operation();
    }

    internal void Finish(string status)
    {
        if (Interlocked.Exchange(ref finished, 1) == 0)
            Write($"{Format(Stopwatch.GetElapsedTime(origin))} {status}");
    }

    internal void RecordUsedStack(string renderer, bool hasAudio, bool hasShaders) =>
        Write($"{Format(Stopwatch.GetElapsedTime(origin))} Использовано к показу первого экрана · WPF" +
            (renderer.Length == 0 || renderer == "WPF" ? "" : " + " + renderer) +
            $" · шейдеры {(hasShaders ? "активны" : "ожидают первого эффекта")} · аудио {(hasAudio ? "открыто" : "ожидает первого звука")}");

    internal void RecordWorker(StartupTiming timing) => Record(timing, "Lua-worker");

    private void Record(StartupTiming timing, string process) =>
        Write(FormattableString.Invariant($"{Format(Stopwatch.GetElapsedTime(origin, timing.Start))}–{Format(Stopwatch.GetElapsedTime(origin, timing.End))} {timing.Name} ({Stopwatch.GetElapsedTime(timing.Start, timing.End).TotalSeconds:F3} с) · RAM {process} {ToMib(timing.StartWorkingSet):F1} → {ToMib(timing.EndWorkingSet):F1} МиБ ({ToMib(timing.EndWorkingSet - timing.StartWorkingSet):+0.0;-0.0;0.0} МиБ)"));

    private static double ToMib(long bytes) => bytes / 1048576d;

    private static string Format(TimeSpan value) =>
        FormattableString.Invariant($"{(long)value.TotalMinutes:00}:{value.Seconds:00}.{value.Milliseconds:000}");

    private void Write(string entry, bool replace = false)
    {
        lock (FileLock)
        {
            if (unavailable) return;
            try
            {
                string path = PathSafety.ResolveRelative(root, FileName);
                string prefix = $"[{session}] ";
                using var output = File.Open(path, replace ? FileMode.Create : FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                if (!replace)
                {
                    // Another window of the same project may have started since
                    // this phase began. Only the newest launch owns log.txt.
                    byte[] identity = Encoding.UTF8.GetBytes(prefix);
                    Span<byte> current = stackalloc byte[identity.Length];
                    output.ReadExactly(current);
                    if (!current.SequenceEqual(identity)) { unavailable = true; return; }
                    output.Seek(0, SeekOrigin.End);
                }
                output.Write(Encoding.UTF8.GetBytes(prefix + entry.Replace(Environment.NewLine, Environment.NewLine + prefix) + Environment.NewLine));
            }
            // A read-only installation or a path rejected by PathSafety must not prevent startup.
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                unavailable = true;
            }
        }
    }

    private sealed class Measurement(RuntimeStartupLog owner, string name, StartupSample start) : IDisposable
    {
        public void Dispose() => owner.Record(new(name, start, StartupSample.Capture()), "плеера");
    }
}

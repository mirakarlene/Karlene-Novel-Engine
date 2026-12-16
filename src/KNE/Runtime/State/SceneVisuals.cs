// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

public sealed partial record SceneVisuals(string? Background, string? Character, string Position,
    string? Music, bool LoopMusic, long MusicVersion, string? Sound, long SoundVersion)
{
    public static SceneVisuals Empty { get; } = new(null, null, "center", null, false, 0, null, 0);
    public string Title { get; init; } = "";
    public VisualMotion BackgroundMotion { get; init; } = new();
    public VisualMotion CharacterMotion { get; init; } = new();
    public VisualAnimation BackgroundAnimation { get; init; } = new();
    public VisualAnimation CharacterAnimation { get; init; } = new();
    public SceneCamera Camera { get; init; } = new();
    public SceneShake Shake { get; init; } = new();
    public SceneFlash Flash { get; init; } = new();
    public string? OverlayScreen { get; init; }
    public long ScreenVersion { get; init; }
    public double MasterVolume { get; init; } = 1;
    /// <summary>Scene override of the project FPS display preference.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? FpsVisible { get; init; }
    public IReadOnlyDictionary<string, string> Fonts { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);
    public SceneWatermark? Watermark { get; init; }
    public bool InputVisible { get; init; }
    public SceneTimer? GlobalTimer { get; init; }
    public AudioChannelState[] AudioChannels { get; init; } = [];
    /// <summary>Explicitly invoked shader paths in application order; checkpoint replay reconstructs this state.</summary>
    public string[] Shaders { get; init; } = [];
    /// <summary>Execution flows that hide effects until their next shader container.</summary>
    public string[] ShaderSuppressions { get; init; } = [];
    /// <summary>The foreground scene policy; the visit identifies a new call/goto, not a return to its caller.</summary>
    public SceneRuntimeState? Scene { get; init; }
}

public sealed record SceneRuntimeState(string File, string Function, long Visit, ScenePerformanceSettings Settings)
{
    public bool Exited { get; init; }
    public long LastVisit { get; init; }
}

public sealed record VisualMotion(double X = 0, double Y = 0, double Duration = 0, long Version = 0);
public sealed record SceneWatermark(string Text, string Position, double Opacity);
public sealed record SceneTimer(bool Visible, string Format, double StartSeconds);
public sealed record VisualAnimation(string Kind = "none", double Duration = 0, double Amount = 1, long Version = 0);
public sealed record SceneCamera(double Zoom = 1, double X = 0, double Y = 0, double Duration = 0, long Version = 0);
public sealed record SceneShake(double Amount = 0, double Duration = 0, long Version = 0);
public sealed record SceneFlash(string Color = "#FFFFFF", double Duration = 0, long Version = 0);
public sealed record AudioChannelState(string Channel, string? Path = null, bool Loop = false, double Volume = 1, long Version = 0);

public static class ResourcePaths
{
    public static string Resolve(string root, string relative, bool audio = false)
    {
        string path = PathSafety.ResolveRelative(root, relative);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        bool supported = audio ? IsAudioExtension(extension) : extension is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif";
        if (!supported) throw new ArgumentException(audio ? "Нужен WAV, MP3, WMA или M4A." : "Нужно изображение PNG, JPG, BMP или GIF.");
        if (!File.Exists(path)) throw new FileNotFoundException("Ресурс не найден: " + relative, path);
        return path;
    }

    internal static bool IsAudioExtension(string extension) => extension is ".wav" or ".mp3" or ".wma" or ".m4a";
}

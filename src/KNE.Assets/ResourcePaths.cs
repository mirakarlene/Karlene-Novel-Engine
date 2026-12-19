// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

namespace KNE;

/// <summary>Project-relative images and audio used by scenes. No decoding or device access.</summary>
public static class ResourcePaths
{
    // Keep the picker order stable. Plugins can inspect the lists but must not be able
    // to change which files the runtime accepts.
    public static IReadOnlyList<string> ImageExtensions { get; } =
        Array.AsReadOnly<string>([".png", ".jpg", ".jpeg", ".bmp", ".gif"]);
    public static IReadOnlyList<string> AudioExtensions { get; } =
        Array.AsReadOnly<string>([".wav", ".mp3", ".wma", ".m4a"]);

    /// <summary>Checks an extension including the leading dot, without opening the file.</summary>
    public static bool IsImageExtension(string extension) => ImageExtensions.Contains(extension.ToLowerInvariant());

    /// <summary>Checks an extension including the leading dot, without opening the file.</summary>
    public static bool IsAudioExtension(string extension) => AudioExtensions.Contains(extension.ToLowerInvariant());

    public static string Resolve(string root, string relative, bool audio = false)
    {
        // Validate containment and links before checking the format. A missing file
        // with an unsupported extension must still report a format error first.
        string path = PathSafety.ResolveRelative(root, relative);
        string extension = Path.GetExtension(path);
        bool supported = audio ? IsAudioExtension(extension) : IsImageExtension(extension);
        if (!supported) throw new ArgumentException(audio ? "Нужен WAV, MP3, WMA или M4A." : "Нужно изображение PNG, JPG, BMP или GIF.");
        if (!File.Exists(path)) throw new FileNotFoundException("Ресурс не найден: " + relative, path);
        return path;
    }
}

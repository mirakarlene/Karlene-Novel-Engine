// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal sealed record ProjectFileFormat(string Extension, string Title, string Symbol, string Color, string? Folder = null)
{
    internal bool IsDirectory { get; init; }
    internal bool IsPlaceholder { get; init; }
    internal IReadOnlyList<string>? Extensions { get; init; }
    internal string Filter
    {
        get
        {
            if (Extensions is { } extensions) return $"{Title}|{string.Join(';', extensions.Select(extension => "*" + extension))}";
            return Extension.Length == 0 ? "Все файлы (*.*)|*.*" : $"{Title} (*{Extension})|*{Extension}";
        }
    }

    internal bool Accepts(string extension) => Extensions is { } extensions
        ? extensions.Contains(extension, StringComparer.OrdinalIgnoreCase)
        : Extension.Length == 0 || Extension.Equals(extension, StringComparison.OrdinalIgnoreCase);
}

internal static class ProjectFormatCatalog
{
    internal static string CompleteFileName(string name, string extension)
    {
        PathSafety.ValidateFileName(name);
        if (extension.Length > 0 && !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) name += extension;
        PathSafety.ValidateFileName(name);
        return name;
    }

    internal static readonly ProjectFileFormat Krl = new(".krl", "Сценарий KRL", "‹›", "#7A4ACA", "game/scenes");
    internal static readonly ProjectFileFormat Graph = new(".knegraph", "Блок-схема KNE", "◇", "#9D4FC0", "game/scenes");
    internal static readonly ProjectFileFormat Lua = new(".lua", "Скрипт Lua", "", "#2856AD", "game/scripts");
    internal static readonly ProjectFileFormat VisualLua = new(".vlua", "VLua-модуль", "", "#228350", "game/scripts");
    internal static readonly ProjectFileFormat Text = new(".txt", "Текст", "≡", "#53647B");
    internal static readonly ProjectFileFormat Json = new(".json", "JSON", "{}", "#916219");
    internal static readonly ProjectFileFormat Csv = new(".csv", "Таблица CSV", "", "#A2544E");
    internal static readonly ProjectFileFormat Shader = new(".kneshader", "Шейдерная схема", "◈", "#AD3361", "game/shaders");
    internal static readonly ProjectFileFormat RenPy = new(".rpy", "Сценарий Ren’Py", "RP", "#A83868");
    internal static readonly ProjectFileFormat Word = new(".docx", "Документ Word", "W", "#2856AD");
    internal static readonly ProjectFileFormat Other = new("", "Другое", "?", "#53647B");
    internal static readonly ProjectFileFormat Directory = new("", "Папка", "", "#AE7924") { IsDirectory = true };
    internal static readonly ProjectFileFormat CSharp = new(".cs", "Скрипт C#", "C#", Krl.Color, "game/scripts");
    internal static readonly ProjectFileFormat Image = new("", "Изображения", "▧", "#C15B18")
    { Extensions = [".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif", ".ico", ".tif", ".tiff", ".svg", ".avif"] };
    internal static readonly ProjectFileFormat Audio = new("", "Аудио", "♪", "#168775")
    { Extensions = [".wav", ".mp3", ".ogg", ".flac", ".aac", ".m4a", ".wma", ".opus", ".aiff"] };
    internal static readonly ProjectFileFormat Video = new("", "Видео", "▶", "#337C9E")
    { Extensions = [".mp4", ".m4v", ".webm", ".mov", ".mkv", ".avi", ".wmv", ".mpeg", ".mpg"] };
    internal static readonly ProjectFileFormat Markdown = new(".md", "Markdown", "M↓", "#7166B5");
    internal static readonly ProjectFileFormat Placeholder = new("", "…", "", "#53647B") { IsPlaceholder = true };

    internal static IReadOnlyList<ProjectFileFormat[]> CreateGroups { get; } =
        [[Directory, Text, Json], [Krl, Lua, CSharp], [Graph, Shader, VisualLua], [Csv, Other, Placeholder]];
    internal static IReadOnlyList<ProjectFileFormat[]> ImportGroups { get; } =
        [[Directory, Text, Json, Markdown], [Word, Krl, Lua, RenPy], [Video, Graph, Shader, VisualLua], [Image, Audio, Other, Placeholder]];
}

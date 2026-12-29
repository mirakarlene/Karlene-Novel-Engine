// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace KNE;

/// <summary>Diagnostic information captured when a game script fails, suitable for display and worker transport.</summary>
public sealed record GameErrorReport(string ProjectName, string ProjectTitle, string ProjectPath,
    DateTimeOffset OccurredAt, string OperatingSystem, string DeviceName, string Architecture,
    string ErrorType, string Message, string? File, int? Line, string Details, string Operation)
{
    public bool TransitionFailure { get; init; }
    /// <summary>Whether a plugin failure requires engine recovery, including after worker transport.</summary>
    public bool PluginFailure { get; init; }
    public FrameIdentity? Frame { get; init; }
#if !KNE_NATIVE_EDITOR
    private const string DataKey = "KNE.GameErrorReport";

    /// <summary>Reads a previously captured report without changing its occurrence time or source information.</summary>
    public static GameErrorReport? TryGet(Exception error)
    {
        for (Exception? current = error; current != null; current = current.InnerException)
            if (current.Data[DataKey] is GameErrorReport report) return report;
        return null;
    }

    /// <summary>Attaches a structured report while preserving the exception's original type and message.</summary>
    public static void Attach(Exception error, GameErrorReport report) => error.Data[DataKey] = report;

    /// <summary>Captures project and local device information; an existing script report retains its original timestamp.</summary>
    public static GameErrorReport Create(ProjectInfo project, Exception error, string operation = "Выполнение сценария")
    {
        if (TryGet(error) is { } existing) return existing;
        var location = FindLocation(project, error.Message);
        string? file = location.File ?? (error as FileNotFoundException)?.FileName;
        return new(project.Name, project.Title, project.Path, DateTimeOffset.Now,
            RuntimeInformation.OSDescription, Environment.MachineName, RuntimeInformation.OSArchitecture.ToString(),
            error.GetType().Name, error.Message, file, location.Line, error.ToString(), operation)
        { PluginFailure = IsPluginFailure(error) };
    }

    private static bool IsPluginFailure(Exception error)
    {
        for (Exception? cause = error; cause != null; cause = cause.InnerException)
            if (cause is PluginFailureException) return true;
        return false;
    }

    private static (string? File, int? Line) FindLocation(ProjectInfo project, string message)
    {
        string normalized = message.Replace('\\', '/');
        foreach (var file in project.Files.Where(f => ScriptDocument.IsExecutablePath(f.FilePath)))
        {
            string relative = Path.GetRelativePath(project.Path, file.FilePath).Replace('\\', '/');
            var match = Regex.Match(normalized, Regex.Escape(relative) + @":(\d+)\b");
            if (match.Success && int.TryParse(match.Groups[1].Value, out int line) && line > 0) return (relative, line);
        }
        return (null, null);
    }

    /// <summary>Formats a copyable report with explicit unknown source locations and timezone-qualified time.</summary>
    public string ToDisplayText()
    {
        var text = new StringBuilder()
            .AppendLine("Проект: " + ProjectTitle).AppendLine("Название проекта: " + ProjectName)
            .AppendLine("Папка проекта: " + ProjectPath)
            .AppendLine("Файл: " + (File ?? "Не определён"))
            .AppendLine("Строка: " + (Line?.ToString(CultureInfo.InvariantCulture) ?? "Не определена"));
        if (File != null && ScriptDocument.IsVisualPath(File) && Line != null)
            text.AppendLine("Строка относится к Lua, сгенерированному из блок-схемы.");
        if (Frame is { } frame)
            text.AppendLine("Сцена: " + frame.Scene)
                .AppendLine("ID фрейма в сцене: " + frame.SceneFrameId.ToString(CultureInfo.InvariantCulture))
                .AppendLine("ID фрейма в игре: " + frame.GlobalFrameId.ToString(CultureInfo.InvariantCulture))
                .AppendLine("ID блока: " + frame.BlockId);
        return text.AppendLine("Ошибка: " + Message).AppendLine("Тип ошибки: " + ErrorType)
            .AppendLine("Когда: " + OccurredAt.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .AppendLine("Действие: " + Operation).AppendLine("ОС: " + OperatingSystem)
            .AppendLine("Устройство: " + DeviceName).AppendLine("Архитектура ОС: " + Architecture)
            .AppendLine().AppendLine("Подробности:").Append(Details).ToString();
    }
#endif
}

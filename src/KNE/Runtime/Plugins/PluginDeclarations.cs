// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;
using System.Text.Json.Serialization;

namespace KNE;

/// <summary>Capabilities a plugin can request through the KNE host.</summary>
[Flags]
[JsonConverter(typeof(JsonStringEnumConverter<PluginPermission>))]
public enum PluginPermission
{
    None = 0,
    Blocks = 1,
    UserInterface = 2,
    FileSystem = 4,
    Network = 8,
    ExecuteCode = 16
}

internal sealed record PluginDeclarations(string? Version, string? CreatedWithKne, string? MinimumKneVersion,
    string? MaximumKneVersion, PluginPermission? Permissions, IReadOnlyDictionary<string, int>? Contributions)
{
    private static readonly Version current = typeof(PluginDeclarations).Assembly.GetName().Version ?? new(1, 0, 0);
    internal static string CurrentKneVersion => current.ToString(3);
    internal static readonly (PluginPermission Permission, string Label)[] PermissionLabels =
    [
        (PluginPermission.Blocks, "Добавлять функции и блоки"),
        (PluginPermission.UserInterface, "Изменять UI"),
        (PluginPermission.FileSystem, "Файловая система"),
        (PluginPermission.Network, "Сеть"),
        (PluginPermission.ExecuteCode, "Выполнение кода")
    ];

    private static readonly (string Key, string One, string Few, string Many)[] contributionLabels =
    [
        ("blocks", "блок", "блока", "блоков"), ("groups", "группа блоков", "группы блоков", "групп блоков"),
        ("themes", "тема", "темы", "тем"), ("functions", "функция", "функции", "функций"),
        ("tabs", "вкладка", "вкладки", "вкладок"), ("commands", "команда", "команды", "команд"),
        ("screens", "экран", "экрана", "экранов"), ("validators", "проверка", "проверки", "проверок"),
        ("formats", "формат диалогов", "формата диалогов", "форматов диалогов"),
        ("hooks", "обработчик", "обработчика", "обработчиков"), ("structures", "структура", "структуры", "структур"),
        ("textures", "текстура", "текстуры", "текстур")
    ];

    internal static PluginDeclarations FromManifest(PluginManifest? manifest) => new PluginDeclarations(manifest?.Version,
        manifest?.CreatedWithKne, manifest?.MinimumKneVersion, manifest?.MaximumKneVersion,
        manifest?.Permissions, manifest?.Contributions).Validate();

    internal PluginDeclarations Validate()
    {
        if (Version is { Length: > 80 } || CreatedWithKne is { Length: > 80 })
            throw new InvalidDataException("Версии в описании плагина ограничены 80 символами.");
        var minimum = ParseVersion(MinimumKneVersion);
        var maximum = ParseVersion(MaximumKneVersion);
        if (minimum != null && maximum != null && minimum > maximum)
            throw new InvalidDataException("Минимальная версия KNE превышает максимальную.");
        if (Permissions is { } value && (value & ~(PluginPermission.Blocks | PluginPermission.UserInterface |
            PluginPermission.FileSystem | PluginPermission.Network | PluginPermission.ExecuteCode)) != 0)
            throw new InvalidDataException("Манифест содержит неизвестное право плагина.");
        if (Contributions?.Any(pair => pair.Value is < 0 or > 10000 ||
            !contributionLabels.Any(label => label.Key == pair.Key)) == true)
            throw new InvalidDataException("Манифест содержит неизвестный тип или недопустимое количество дополнений.");
        return this;
    }

    internal bool HasCompatibilityRange => MinimumKneVersion != null || MaximumKneVersion != null;
    internal bool IsCompatible
    {
        get
        {
            var version = NormalizeVersion(current);
            return (ParseVersion(MinimumKneVersion) is not { } minimum || minimum <= version) &&
                (ParseVersion(MaximumKneVersion) is not { } maximum || maximum >= version);
        }
    }

    internal string Summary
    {
        get
        {
            if (Contributions == null) return "Добавляет: не указано";
            var items = new List<string>();
            foreach (var (key, one, few, many) in contributionLabels)
            {
                if (!Contributions.TryGetValue(key, out int count) || count == 0) continue;
                string word = count % 100 is >= 11 and <= 14 ? many : (count % 10) switch
                { 1 => one, 2 or 3 or 4 => few, _ => many };
                items.Add($"{count} {word}");
            }
            return "Добавляет: " + (items.Count == 0 ? "нет заявленных дополнений" : string.Join(", ", items));
        }
    }

    private static Version? ParseVersion(string? value)
    {
        if (value == null) return null;
        if (!System.Version.TryParse(value, out var version))
            throw new InvalidDataException("Версия совместимости KNE должна иметь вид 1.0.0.");
        return NormalizeVersion(version);
    }

    private static Version NormalizeVersion(Version version) =>
        new(version.Major, version.Minor, Math.Max(0, version.Build), Math.Max(0, version.Revision));
}

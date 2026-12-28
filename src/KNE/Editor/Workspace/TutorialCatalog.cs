// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Reflection;

namespace KNE;

internal static class AboutKne
{
    internal const string Repository="https://github.com/mirakarlene/Karlene-Novel-Engine";
    internal static string Version
    {
        get
        {
            var assembly=typeof(AboutKne).Assembly;
            return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString() ?? "";
        }
    }
}

internal enum TopicStatus { Unavailable, Available, Completed }
internal record TutorialTopic(string Title, string Level, string Formats, int Minutes,
    TopicStatus Status = TopicStatus.Unavailable, IReadOnlyList<BlockGroup>? Sections = null, string Description = "")
{
    public string EstimatedDuration => $"Около {Minutes} мин";
    public bool CanStart => Status != TopicStatus.Unavailable;
    public bool Completed => Status == TopicStatus.Completed;
    public string StatusText => Status switch { TopicStatus.Available => "Доступно", TopicStatus.Completed => "Завершено", _ => "Недоступно" };
    public string LevelColor => Level switch
    {
        "Начинающий" => "#367ADB",
        "Базовый" => "#348865",
        "Продвинутый" => "#AA5F21",
        "Опытный" => "#AB4863",
        _ => "#8B5DC5"
    };
    public string AccessibleName => $"{Title}. {Level}. {Formats}. {EstimatedDuration}. {StatusText}";
    internal IEnumerable<(string Name,ProjectFileFormat Format)> Labels => Formats.Split(" · ").Select(name =>
        (name,ProjectFormatCatalog.ImportGroups.SelectMany(group=>group)
            .First(format=>format.Extension.Equals("."+name,StringComparison.OrdinalIgnoreCase))));
}

internal static class TutorialCatalog
{
    internal const string UnavailableMessage="Туториал будет добавлен позже.";
    private static readonly BlockGroup[] narrativeSections = BlockLibrary.BuiltInGroups.Where(group => group.Id == "narrative").ToArray();
    internal static readonly TutorialTopic[] Code =
    [
        new("Искусство нарратива", "Начинающий", "KRL", 30, TopicStatus.Available, narrativeSections,
            "Самая вводная без перенасыщения водой часть знакомства с KNE, его системой файлов, правилами инициализации и базовыми методами заполнения текстовым контентом, но не слишком сухо"),
        new("Первая сцена на KRL", "Базовый", "KRL", 10),
        new("Выборы и переходы в коде", "Продвинутый", "KRL", 15),
        new("Функции и модули Lua", "Опытный", "Lua", 20),
        new("Связь Lua и KRL", "Дополнительное", "KRL · Lua", 15)
    ];
    internal static readonly TutorialTopic[] Graph =
    [
        Code[0] with { Formats = "knegraph" },
        new("Первая сцена в блок-схеме", "Базовый", "knegraph", 10),
        new("Выборы и переходы между блоками", "Продвинутый", "knegraph", 15),
        new("Эффекты сцены с шейдерами", "Опытный", "knegraph · kneshader", 20),
        new("Связь сцены с модулем VLua", "Дополнительное", "knegraph · VLua", 15)
    ];
}

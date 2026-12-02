// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using System.IO;

namespace KNE;

public enum ProjectLicense
{
    None, Mit, Apache2, Bsd3, Gpl3, Lgpl3, Mpl2, Agpl3, AllRightsReserved
}

internal sealed record ProjectLicenseCard(ProjectLicense License, string Title, string Description,
    string? SpdxId, bool RequiresHolder = true);

internal static class ProjectLicenses
{
    internal static IReadOnlyList<ProjectLicenseCard> Cards { get; } =
    [
        new(ProjectLicense.Mit, "MIT", "Сохраняется уведомление об авторстве.", "MIT"),
        new(ProjectLicense.Apache2, "Apache 2.0", "Разрешительная с патентными правами.", "Apache-2.0"),
        new(ProjectLicense.Bsd3, "BSD (3-Clause)", "Имена авторов в рекламе по разрешению.", "BSD-3-Clause"),
        new(ProjectLicense.Gpl3, "GNU GPL v3", "Исходники под GPL при распространении.", "GPL-3.0-only"),
        new(ProjectLicense.Lgpl3, "GNU LGPL v3", "Связывание с закрытым кодом.", "LGPL-3.0-only"),
        new(ProjectLicense.Mpl2, "MPL 2.0", "Исходники файлов MPL при распространении.", "MPL-2.0", RequiresHolder: false),
        new(ProjectLicense.Agpl3, "AGPL v3", "Исходники изменённой сетевой версии.", "AGPL-3.0-only"),
        new(ProjectLicense.AllRightsReserved, "All Rights Reserved", "Использование с разрешения правообладателя.", null),
        new(ProjectLicense.None, "Без лицензии", "Условия можно добавить позже.", null, RequiresHolder: false)
    ];

    internal static ProjectLicenseCard Get(ProjectLicense license) => Cards.FirstOrDefault(card => card.License == license)
        ?? throw new InvalidDataException("Неизвестная лицензия проекта.");

    internal static bool IsValidHolder(string? holder) => !string.IsNullOrWhiteSpace(holder) && !holder.Any(char.IsControl);

    internal static string ReadmeText(ProjectLicense license, string? holder, int year)
    {
        var choice = Get(license);
        string title = $"Лицензия — {choice.Title}";
        string copyright = $"Copyright (c) {year.ToString(CultureInfo.InvariantCulture)} {holder?.Trim()}";
        if (license == ProjectLicense.AllRightsReserved)
            return $"{title}\n\n{copyright}\nВсе права защищены.\n\nИспользование, копирование, изменение и распространение проекта допускаются с разрешения правообладателя или в случаях, предусмотренных законом.";

        using var stream = typeof(ProjectLicenses).Assembly.GetManifestResourceStream($"KNE.ProjectLicenses.{choice.SpdxId}.txt")
            ?? throw new InvalidOperationException("Не удалось загрузить текст лицензии проекта.");
        using var reader = new StreamReader(stream);
        string text = reader.ReadToEnd().TrimEnd();
        // MIT and BSD have a replaceable copyright line. The other standard
        // license texts stay intact, including their sample notices.
        return license switch
        {
            ProjectLicense.Mit => $"{title}\n\n" + text.Replace("Copyright (c) <year> <copyright holders>", copyright, StringComparison.Ordinal),
            ProjectLicense.Bsd3 => $"{title}\n\n" + text.Replace("Copyright (c) <year> <owner>.", copyright + ".", StringComparison.Ordinal),
            ProjectLicense.Mpl2 => $"{title}\n\n{text}",
            _ => $"{title} ({choice.SpdxId})\n\n{copyright}\n\n{text}"
        };
    }
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal enum ProjectCompatibilityAction { Cancel, Migrate, NewProject }

internal sealed class CompatibilityDecision(IReadOnlyList<ProjectCompatibilityIssue> issues)
{
    internal string Title => issues.Any(issue => issue.NewerEngine) ? "Установлена устаревшая версия KNE" :
            issues.All(issue => issue.CanMigrate) ? "Проекту требуется миграция" : "Несовместимый формат проекта";
    internal const string Help = "Обнаружено изменение формата проекта. Миграция поддерживаемых данных сохранит резервную копию в .kne-backups. Неизвестные поля могут принадлежать более новой версии KNE — для них нужна совместимая версия движка. Создание нового проекта оставляет исходный проект на месте.";
    internal bool CanMigrate => issues.Count>0 && issues.All(issue=>issue.CanMigrate);
    internal string Details => string.Join("\n\n",issues.Select(issue=>issue.File+"\n"+issue.Reason));
}

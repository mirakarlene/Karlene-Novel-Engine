// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE;

internal sealed record TriggerBlock(string Event, string Title, string Description);

internal static class TriggerBlocks
{
    internal static readonly IReadOnlyDictionary<ScriptNodeKind, TriggerBlock> All = new Dictionary<ScriptNodeKind, TriggerBlock>
    {
        [ScriptNodeKind.TriggerKey] = new(TriggerData.Events[ScriptNodeKind.TriggerKey], "При клике на клавишу", "Выполнить ветку при нажатии выбранной клавиши."),
        [ScriptNodeKind.TriggerButton] = new(TriggerData.Events[ScriptNodeKind.TriggerButton], "При клике на кнопку", "Выполнить ветку при нажатии игровой кнопки с заданным идентификатором."),
        [ScriptNodeKind.TriggerHotspot] = new(TriggerData.Events[ScriptNodeKind.TriggerHotspot], "При клике на зону на экране", "Выполнить ветку при щелчке внутри прямоугольной зоны."),
        [ScriptNodeKind.TriggerTextClosed] = new(TriggerData.Events[ScriptNodeKind.TriggerTextClosed], "При закрытии текстового окна", "Отреагировать на скрытие текстового окна или очистку текста."),
        [ScriptNodeKind.TriggerCombination] = new(TriggerData.Events[ScriptNodeKind.TriggerCombination], "При комбинации нажатий", "Выполнить ветку при одновременном нажатии клавиш, например Ctrl+Shift+E."),
        [ScriptNodeKind.TriggerSequence] = new(TriggerData.Events[ScriptNodeKind.TriggerSequence], "Последовательность", "Распознать отдельные нажатия клавиш в заданном порядке."),
        [ScriptNodeKind.TriggerPointerMove] = new(TriggerData.Events[ScriptNodeKind.TriggerPointerMove], "Движение курсора", "Выполнить ветку, когда курсор перемещается внутри окна игры."),
        [ScriptNodeKind.TriggerPointerEnterZone] = new(TriggerData.Events[ScriptNodeKind.TriggerPointerEnterZone], "Курсор в зоне", "Выполнить ветку, когда курсор входит в указанную область."),
        [ScriptNodeKind.TriggerPointerLeave] = new(TriggerData.Events[ScriptNodeKind.TriggerPointerLeave], "Курсор за пределами окна", "Выполнить ветку в момент выхода курсора из окна игры."),
        [ScriptNodeKind.TriggerDoubleClick] = new(TriggerData.Events[ScriptNodeKind.TriggerDoubleClick], "Двойной клик", "Распознать двойной щелчок выбранной кнопкой мыши."),
        [ScriptNodeKind.TriggerLongPress] = new(TriggerData.Events[ScriptNodeKind.TriggerLongPress], "Долгое нажатие", "Выполнить ветку, когда клавишу или кнопку мыши удерживают заданное время."),
        [ScriptNodeKind.TriggerWheel] = new(TriggerData.Events[ScriptNodeKind.TriggerWheel], "Прокрутка колеса", "Отреагировать на прокрутку колеса мыши в выбранном направлении."),
        [ScriptNodeKind.TriggerFocus] = new(TriggerData.Events[ScriptNodeKind.TriggerFocus], "Фокус окна", "Отреагировать на получение или потерю фокуса окном игры."),
        [ScriptNodeKind.TriggerResize] = new(TriggerData.Events[ScriptNodeKind.TriggerResize], "Изменение размера окна", "Отреагировать на изменение размеров окна игры."),
        [ScriptNodeKind.TriggerClipboard] = new(TriggerData.Events[ScriptNodeKind.TriggerClipboard], "При копировании/вставке", "Отреагировать на команду копирования, вставки или вырезания внутри игры."),
        [ScriptNodeKind.TriggerGesture] = new(TriggerData.Events[ScriptNodeKind.TriggerGesture], "Жест мыши", "Распознать движение мыши по заданной траектории.")
    };
}

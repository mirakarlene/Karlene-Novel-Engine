// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later
// Additional permission under GNU GPLv3 section 7: see LICENSE-EXCEPTION (KNE Runtime Library Exception).

using System.IO;

namespace KNE;

// These layout rules and coordinates are compiled into both shells.
// Project editing, theme resolution and persistence belong to the editor.
public sealed partial class ScreenLayouts
{
    public int Version { get; set; } = 1;
    public List<GameScreen> Screens { get; set; } = [];
    public GameScreen? Find(string kind) => Screens.FirstOrDefault(s => s.Kind == kind);

    public void Validate()
    {
        if (Version != 1 || Screens == null || Screens.Count > 32) throw new InvalidDataException("Оформление поддерживает до 32 экранов (версия 1).");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roles = new HashSet<string>(StringComparer.Ordinal);
        foreach (var screen in Screens)
        {
            if (screen == null || string.IsNullOrWhiteSpace(screen.Id) || screen.Id.Length > 80 || !ids.Add(screen.Id))
                throw new InvalidDataException("Экраны должны иметь уникальные ID.");
            if (string.IsNullOrWhiteSpace(screen.Name) || screen.Name.Length > 100 || screen.Elements == null || screen.Elements.Count > 100)
                throw new InvalidDataException("У экрана должно быть имя и не более 100 элементов.");
            if (!names.Add(screen.Name.Trim())) throw new InvalidDataException("Названия экранов должны быть уникальными: " + screen.Name.Trim());
            if (screen.Kind is not ("main_menu" or "gameplay" or "pause" or "settings" or "saves" or "history" or "custom"))
                throw new InvalidDataException("Неизвестный тип экрана.");
            if (screen.Kind == "custom" && screen.Id is "gameplay" or "saves") throw new InvalidDataException("Этот ID зарезервирован служебным экраном.");
            if (screen.Kind != "custom" && !roles.Add(screen.Kind)) throw new InvalidDataException("Служебная роль экрана должна быть уникальной.");
            var elementIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var element in screen.Elements)
            {
                if (element == null || string.IsNullOrWhiteSpace(element.Id) || !elementIds.Add(element.Id) || element.Id.Length > 80 || element.Text == null || element.Text.Length > 2000)
                    throw new InvalidDataException("Некорректный элемент экрана.");
                if (element.Type is not ("text" or "button" or "panel" or "image" or "toggle" or "slider" or "save_list" or "save_name" or "history_list")) throw new InvalidDataException("Неизвестный тип элемента.");
                if (element.Type is "save_list" or "save_name" && screen.Kind != "saves") throw new InvalidDataException("Поля сохранений доступны на экране сохранений.");
                if (element.Type == "history_list" && screen.Kind != "history") throw new InvalidDataException("Журнал реплик доступен на экране истории.");
                if (!Actions.Contains(element.Action)) throw new InvalidDataException("Неизвестное действие элемента.");
                Bound(element.X, 0, 1280, "X"); Bound(element.Y, 0, 720, "Y");
                Bound(element.Width, 20, 1280, "width"); Bound(element.Height, 20, 720, "height");
                if (element.X + element.Width > 1280 || element.Y + element.Height > 720) throw new InvalidDataException("Элемент должен помещаться в холст 1280×720.");
                Bound(element.FontSize, 10, 100, "font_size");
                Bound(element.Opacity, 0, 1, "opacity");
                Bound(element.MotionX, -1280, 1280, "motion_x"); Bound(element.MotionY, -720, 720, "motion_y");
                Bound(element.Delay, 0, 60, "delay"); Bound(element.Duration, 0.1, 60, "duration");
                if (element.MotionOrder is < 0 or > 100) throw new InvalidDataException("motion_order должен быть от 0 до 100.");
                if (element.Type == "toggle" && element.Action is not ("none" or "fullscreen" or "animation")) throw new InvalidDataException("Переключатель поддерживает none/fullscreen/animation.");
                if (element.Type == "slider" && element.Action is not ("none" or "music_volume" or "sound_volume" or "text_speed")) throw new InvalidDataException("Неизвестное действие ползунка.");
            }
            if (screen.Elements.Count(e => e.Type == "save_list") > 1 || screen.Elements.Count(e => e.Type == "save_name") > 1)
                throw new InvalidDataException("На экране может быть по одному списку сохранений и полю имени.");
            if (screen.Elements.Count(e => e.Type == "history_list") > 1)
                throw new InvalidDataException("На экране истории может быть один журнал реплик.");
        }
        foreach (var element in Screens.SelectMany(s => s.Elements))
            if (element.Action == "navigate" && (element.Target == null || !Screens.Any(s => s.Id == element.Target && s.Kind is not ("gameplay" or "history"))))
                throw new InvalidDataException("Кнопка перехода должна ссылаться на существующий экран вне геймплея.");
    }

    public static readonly string[] Actions = ["none", "start", "continue", "resume", "save", "saves", "settings", "back", "exit", "navigate", "fullscreen", "animation", "music_volume", "sound_volume", "text_speed", "save_slot", "load_slot", "delete_slot"];
    private static void Bound(double value, double min, double max, string name)
    {
        if (!double.IsFinite(value) || value < min || value > max) throw new InvalidDataException("Некорректное значение элемента: " + name);
    }

    internal static ScreenLayouts Defaults(double titleSize = 44, double subtitleSize = 16)
    {
        var result = new ScreenLayouts();
        GameScreen Screen(string kind, string name) { var s = new GameScreen { Id = kind, Kind = kind, Name = name }; result.Screens.Add(s); return s; }
        void Panel(GameScreen s, double x, double y, double width, double height) =>
            s.Elements.Add(new() { Id = "surface", Type = "panel", Text = "Фон панели", X = x, Y = y, Width = width, Height = height, Opacity = .85 });
        void Text(GameScreen s, string id, string text, double x, double y, double width, double height, double size) =>
            s.Elements.Add(new() { Id = id, Type = "text", Text = text, X = x, Y = y, Width = width, Height = height, FontSize = size });
        void Button(GameScreen s, string action, string text, double y, int order) =>
            s.Elements.Add(new() { Id = action, Text = text, Action = action, X = 450, Y = y, Width = 380, Height = 46, MotionX = 12, MotionOrder = order, Duration = 0.35 });
        var main = Screen("main_menu", "Главное меню");
        foreach (var item in DefaultMenu.Items(titleSize, subtitleSize))
        {
            if (item.Type == "button") Button(main, item.Action, item.Text, item.Y, item.Order);
            else main.Elements.Add(new() { Id = item.Id, Type = item.Type, Text = item.Text, X = item.X, Y = item.Y,
                Width = item.Width, Height = item.Height, FontSize = item.FontSize, Opacity = item.Opacity });
        }
        Screen("gameplay", "Сцена · новелла");
        var pause = Screen("pause", "Экран паузы"); Panel(pause, 404, 76, 472, 568);
        Text(pause, "title", "Пауза", 450, 114, 380, 66, 40);
        Button(pause, "resume", "Вернуться к игре", 208, 0); Button(pause, "save", "Сохранить", 266, 1);
        Button(pause, "saves", "Сохранения", 324, 2); Button(pause, "settings", "Настройки", 382, 3);
        Button(pause, "start", "Новая игра", 440, 4); Button(pause, "exit", "Выйти", 498, 5);
        var settings = Screen("settings", "Экран настроек"); Panel(settings, 294, 76, 692, 568);
        Text(settings, "title", "Настройки", 340, 114, 600, 66, 40);
        settings.Elements.Add(new() { Type = "toggle", Text = "Полный экран", Action = "fullscreen", X = 340, Y = 214, Width = 272, Height = 40 });
        settings.Elements.Add(new() { Type = "toggle", Text = "Анимация оформления", Action = "animation", X = 660, Y = 214, Width = 280, Height = 40 });
        settings.Elements.Add(new() { Type = "slider", Text = "Музыка", Action = "music_volume", X = 340, Y = 290, Width = 272, Height = 60 });
        settings.Elements.Add(new() { Type = "slider", Text = "Звуки", Action = "sound_volume", X = 660, Y = 290, Width = 280, Height = 60 });
        var textSpeed = DialogueSpeedElement(); textSpeed.X = 340; textSpeed.Y = 390; textSpeed.Width = 600;
        settings.Elements.Add(textSpeed);
        Button(settings, "back", "Назад", 552, 0);
        var saves = Screen("saves", "Экран сохранений"); Panel(saves, 294, 76, 692, 568);
        Text(saves, "title", "Сохранения", 340, 114, 600, 66, 36);
        saves.Elements.Add(new() { Type = "save_list", Text = "Список слотов", X = 340, Y = 208, Width = 600, Height = 210 });
        saves.Elements.Add(new() { Type = "save_name", Text = "Имя слота", X = 340, Y = 430, Width = 600, Height = 44 });
        saves.Elements.Add(new() { Text = "Записать слот", Action = "save_slot", X = 340, Y = 490, Width = 192, Height = 44 });
        saves.Elements.Add(new() { Text = "Загрузить", Action = "load_slot", X = 544, Y = 490, Width = 192, Height = 44 });
        saves.Elements.Add(new() { Text = "Удалить", Action = "delete_slot", X = 748, Y = 490, Width = 192, Height = 44 });
        Button(saves, "back", "Назад", 562, 0);
        result.Screens.Add(CreateHistoryScreen());
        return result;
    }

    internal static GameScreen CreateHistoryScreen() => new()
    {
        Id = "history", Kind = "history", Name = "История",
        Elements =
        [
            new() { Id = "surface", Type = "panel", Text = "Фон панели", X = 116, Y = 62, Width = 1048, Height = 596, Opacity = .9 },
            new() { Id = "title", Type = "text", Text = "История", X = 156, Y = 94, Width = 968, Height = 52, FontSize = 35 },
            new() { Id = "entries", Type = "history_list", Text = "История пока пуста.", X = 156, Y = 166, Width = 968, Height = 390, FontSize = 17 },
            new() { Id = "back", Action = "back", Text = "Назад", X = 920, Y = 576, Width = 204, Height = 46 }
        ]
    };

    internal static ScreenElement DialogueSpeedElement() => new()
    {
        Id = "text_speed", Type = "slider", Text = "Скорость текста", Action = "text_speed",
        X = 440, Y = 600, Width = 400, Height = 60
    };
}

public sealed class GameScreen
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Экран";
    public string Kind { get; set; } = "custom";
    public List<ScreenElement> Elements { get; set; } = [];
    public override string ToString() => Name;
}

public sealed class ScreenElement
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "button";
    public string Text { get; set; } = "Кнопка";
    public string Action { get; set; } = "none";
    public string? Target { get; set; }
    public string? Image { get; set; }
    public double X { get; set; } = 490;
    public double Y { get; set; } = 300;
    public double Width { get; set; } = 300;
    public double Height { get; set; } = 44;
    public double FontSize { get; set; } = 18;
    public double Opacity { get; set; } = 1;
    internal bool SupportsOpacity => Type is "panel" or "image" or "button";
    public double MotionX { get; set; }
    public double MotionY { get; set; }
    public double Delay { get; set; }
    public double Duration { get; set; } = 0.4;
    public int MotionOrder { get; set; }
    public bool Loop { get; set; }
    public override string ToString() => Text;
}

// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.Globalization;
using KNE.Editing;

namespace KNE;

// Both views bind to the same draft. Raw input must survive a failed parse,
// a change of view and a cancelled close without leaking into screens.json.
internal sealed class AppearanceSession
{
    internal static readonly AppearanceChoice[] ElementAction = new[] { new AppearanceChoice("none", "Без действия"), new("start", "Новая игра"), new("continue", "Продолжить"),
            new("resume", "Вернуться к игре"), new("save", "Быстрое сохранение"), new("saves", "Выбор сохранений"), new("settings", "Настройки"),
            new("back", "Назад"), new("exit", "Выйти"), new("navigate", "Перейти на экран"), new("fullscreen", "Полный экран"),
            new("animation", "Анимация"), new("music_volume", "Громкость музыки"), new("sound_volume", "Громкость звука"), new("text_speed", "Скорость текста"),
            new("save_slot", "Записать ручной слот"), new("load_slot", "Загрузить выбранный слот"), new("delete_slot", "Удалить выбранный слот") };
    internal static readonly AppearanceChoice[] ScreenRole = new[] { new AppearanceChoice("custom", "Свой экран"), new("main_menu", "Главное меню"), new("pause", "Пауза"), new("settings", "Настройки"), new("saves", "Сохранения"), new("history", "История"), new("gameplay", "Игровая сцена") };
    internal static readonly AppearanceChoice[] PaletteChoice = new[] { new AppearanceChoice("violet", "Фиолетовая"), new("ocean", "Океан"), new("rose", "Розовая"), new("forest", "Лес"), new("amber", "Янтарь"), new("custom", "Своя") };
    internal static readonly AppearanceChoice[] PatternChoice = new[] { new AppearanceChoice("waves", "Синусоиды"), new("ornament", "Орнамент"), new("grid", "Сетка"), new("dots", "Точки"), new("none", "Без узора") };

    internal static readonly AppearanceChoice[] Types =
    [
        new("button", "Кнопка"), new("text", "Текст"), new("panel", "Панель"), new("image", "Изображение"),
        new("toggle", "Переключатель"), new("slider", "Ползунок"), new("save_list", "Список сохранений"),
        new("save_name", "Имя слота"), new("history_list", "Журнал реплик")
    ];

    private readonly Dictionary<string, string> fields = [];
    internal string this[string key] => fields[key];
    internal ProjectInfo Project { get; }
    internal LayoutDraft<AppearanceDocument> Draft { get; }
    internal AppearanceDocument Document => Draft.Document;
    internal GameScreen? Screen { get; private set; }
    internal ScreenElement? Selected { get; private set; }
    internal LayoutGesture? Gesture { get; private set; }
    internal string Status { get; set; } = "Оформление · изменения применяются при следующем запуске игры";
    internal bool FieldsDirty { get; private set; }
    internal bool Dirty => FieldsDirty || Document.IsDirty;
    internal bool Saving { get; private set; }
    internal string NewType { get; set; } = "button";
    internal GameScreen[] Targets => Document.Layout.Screens.Where(s => s.Kind is not ("gameplay" or "history")).ToArray();

    internal AppearanceSession(ProjectInfo project, AppearanceDocument document)
    {
        Project = project;
        Draft = new(document);
        Select(null, null);
    }

    private void Select(string? screenId, string? elementId, bool keepInput = false)
    {
        Gesture = null;
        Screen = Document.Layout.Screens.FirstOrDefault(s => s.Id == screenId) ?? Document.Layout.Screens.FirstOrDefault();
        Selected = Screen?.Elements.FirstOrDefault(e => e.Id == elementId);
        if (Screen?.Kind != "history" && NewType == "history_list") NewType = "button";
        if (keepInput) return;
        fields["ScreenName"] = Screen?.Name ?? "";
        fields["ScreenRole"] = Screen?.Kind ?? "";
        FillFields();
        FillTheme();
        FieldsDirty = false;
    }

    internal void Edit(string key, string value)
    {
        if (fields[key] == value) return;
        if (key == "PaletteChoice" && value != "custom")
        {
            var palette = new GameTheme();
            ThemePalettes.Apply(palette, value);
            fields["BackgroundColor"] = palette.BackgroundColor;
            fields["PatternColor"] = palette.PatternColor;
        }
        fields[key] = value;
        FieldsDirty = true;
    }

    internal bool Choose(string? screenId, string? elementId = null)
    {
        if (!ApplyPending()) return false;
        Select(screenId, elementId);
        return true;
    }

    private bool Commit(Action edit)
    {
        Gesture = null;
        string before = Document.Layout.Serialize();
        string? id = Screen?.Id, item = Selected?.Id;
        try
        {
            edit();
            Document.Layout.Validate();
            EngineSettings.ValidateAppearance(Project.Path, Document.Layout.Theme!);
        }
        catch (Exception ex)
        {
            Document.Restore(before);
            // Restore replaces the model objects. Rebind by ID, keeping even
            // malformed values available for correction in either editor.
            Select(id, item, keepInput: true);
            Status = ex.Message;
            return false;
        }
        if (before != Document.Layout.Serialize()) Draft.Remember(before);
        Select(Screen?.Id, Selected?.Id);
        Status = Dirty ? "Изменения не сохранены" : "Нет несохранённых изменений";
        return true;
    }

    internal async Task SaveAsync()
    {
        if (Saving) throw new InvalidOperationException("Сохранение ещё не завершено.");
        Saving = true;
        try
        {
            if (!ApplyPending()) throw new InvalidOperationException(Status);
            await Document.SaveAsync();
            Status = Dirty ? "Изменения не сохранены" : "Оформление сохранено в engine/screens.json";
        }
        finally { Saving = false; }
    }

    internal bool ApplyPending() => !FieldsDirty || ApplyFields();

    internal bool Command(string command)
    {
        Gesture = null;
        if (command == "apply") return ApplyFields();
        if (!ApplyPending()) return false;
        if (command is "undo" or "redo")
        {
            bool changed = command == "undo"
                ? Draft.Undo(Document.Layout.Serialize, Document.Restore)
                : Draft.Redo(Document.Layout.Serialize, Document.Restore);
            if (changed) Select(Screen?.Id, Selected?.Id);
            Status = Dirty ? "Изменения не сохранены" : "Нет несохранённых изменений";
            return changed;
        }
        return Commit(() =>
        {
            switch (command)
            {
                case "addScreen":
                    string name = "Новый экран";
                    int suffix = 2;
                    while (Document.Layout.Screens.Any(s => s.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)))
                        name = "Новый экран " + suffix++;
                    Screen = Document.Layout.AddScreen(name);
                    Selected = null;
                    break;
                case "deleteScreen" when Screen != null:
                    Document.Layout.RemoveScreen(Screen.Id);
                    Selected = null;
                    break;
                case "addElement":
                    if (Screen == null || Screen.Kind == "gameplay") throw new InvalidOperationException("Выберите экран вне геймплея.");
                    Selected = NewType == "history_list" ? ScreenLayouts.CreateHistoryScreen().Elements.Single(e => e.Type == NewType)
                        : new() { Type = NewType, Text = NewType == "text" ? "Текст" : "Новый элемент", Action = "none" };
                    Screen.Elements.Add(Selected);
                    break;
                case "deleteElement" when Selected != null && Screen?.Kind != "gameplay":
                    Screen?.Elements.Remove(Selected);
                    Selected = null;
                    break;
                case "raise" or "lower" when Selected != null && Screen != null:
                    var items = Screen.Elements;
                    int index = items.IndexOf(Selected);
                    items.RemoveAt(index);
                    items.Insert(Math.Clamp(index + (command == "raise" ? 1 : -1), 0, items.Count), Selected);
                    break;
            }
        });
    }

    internal bool Begin(double x, double y)
    {
        if (Screen == null || Screen.Kind == "gameplay") return false;
        var hit = Screen.Elements.LastOrDefault(e => x >= e.X && x <= e.X + e.Width && y >= e.Y && y <= e.Y + e.Height);
        if (!Choose(Screen.Id, hit?.Id) || Selected is not {} element) return false;
        Gesture = new(element.X, element.Y, element.Width, element.Height, x, y);
        return true;
    }

    internal void Cancel() => Gesture = null;
    internal void Finish()
    {
        if (Gesture is { Position: var position } && Selected != null)
            Commit(() => (Selected.X, Selected.Y) = position);
    }

    internal void MoveSelected(double x, double y)
    {
        if (Selected == null) return;
        (x, y) = LayoutGesture.Clamp(x, y, Selected.Width, Selected.Height);
        Edit("ElementX", Number(x));
        Edit("ElementY", Number(y));
        ApplyFields();
    }

    internal string Resolve(string text) => text.Replace("{{title}}", Project.Title).Replace("{{subtitle}}", Project.Engine.Game.Subtitle)
        .Replace("{{start_label}}", Project.Engine.Game.StartLabel).Replace("{{continue_label}}", Project.Engine.Game.ContinueLabel).Replace("{{exit_label}}", Project.Engine.Game.ExitLabel);

    private static string Number(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    private double Value(string key) => double.Parse(fields[key].Replace(',', '.'), CultureInfo.InvariantCulture);
    private string? Optional(string key) => string.IsNullOrWhiteSpace(fields[key]) ? null : fields[key];

    private void FillFields()
    {
        var element = Selected ?? new ScreenElement();
        fields["ElementText"] = element.Text; fields["ElementImage"] = element.Image ?? ""; fields["ElementAction"] = element.Action; fields["TargetScreen"] = element.Target ?? "";
        fields["ElementX"] = Number(element.X); fields["ElementY"] = Number(element.Y); fields["ElementWidth"] = Number(element.Width); fields["ElementHeight"] = Number(element.Height); fields["ElementFont"] = Number(element.FontSize);
        fields["MotionX"] = Number(element.MotionX); fields["MotionY"] = Number(element.MotionY); fields["MotionDelay"] = Number(element.Delay); fields["MotionDuration"] = Number(element.Duration);
        fields["MotionOrder"] = element.MotionOrder.ToString(CultureInfo.InvariantCulture); fields["MotionLoop"] = element.Loop.ToString();
        fields["ElementOpacity"] = Number(element.Opacity * 100);
    }
    private void FillTheme()
    {
        var theme = Document.Layout.Theme!;
        fields["PaletteChoice"] = theme.Palette; fields["PatternChoice"] = theme.Pattern ? theme.PatternStyle : "none";
        fields["BackgroundColor"] = theme.BackgroundColor; fields["PatternColor"] = theme.PatternColor; fields["BackgroundPath"] = theme.BackgroundImage ?? "";
        fields["AnimateBackground"] = theme.AnimationEnabled.ToString(); fields["AnimationSpeed"] = Number(theme.AnimationSpeed); fields["WaveAmplitude"] = Number(theme.WaveAmplitude);
    }
    private void ReadElement()
    {
        if (Selected == null || Screen?.Kind == "gameplay") return;
        Selected.Text = fields["ElementText"]; Selected.Action = fields["ElementAction"];
        Selected.Target = Optional("TargetScreen"); Selected.Image = Optional("ElementImage");
        Selected.X = Value("ElementX"); Selected.Y = Value("ElementY"); Selected.Width = Value("ElementWidth"); Selected.Height = Value("ElementHeight"); Selected.FontSize = Value("ElementFont");
        if (Selected.SupportsOpacity) Selected.Opacity = Value("ElementOpacity") / 100;
        Selected.MotionX = Value("MotionX"); Selected.MotionY = Value("MotionY"); Selected.Delay = Value("MotionDelay"); Selected.Duration = Value("MotionDuration");
        Selected.MotionOrder = int.Parse(fields["MotionOrder"], CultureInfo.InvariantCulture); Selected.Loop = bool.Parse(fields["MotionLoop"]);
    }
    private void ReadTheme()
    {
        var theme = Document.Layout.Theme!;
        string palette = fields["PaletteChoice"];
        if (palette != theme.Palette) ThemePalettes.Apply(theme, palette);
        theme.BackgroundColor = fields["BackgroundColor"]; theme.PatternColor = fields["PatternColor"]; theme.BackgroundImage = Optional("BackgroundPath");
        theme.PatternStyle = fields["PatternChoice"]; theme.Pattern = theme.PatternStyle != "none";
        theme.AnimationEnabled = bool.Parse(fields["AnimateBackground"]); theme.AnimationSpeed = Value("AnimationSpeed"); theme.WaveAmplitude = Value("WaveAmplitude");
    }
    private bool ApplyFields() => Commit(() =>
    {
        ReadElement(); ReadTheme();
        if (Screen != null) { Screen.Name = fields["ScreenName"]; if (Screen.Kind != "gameplay") Screen.Kind = fields["ScreenRole"]; }
    });
}

public sealed record AppearanceChoice(string Value, string Label);

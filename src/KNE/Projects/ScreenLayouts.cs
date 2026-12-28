// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;
using System.Text.Json;

namespace KNE;

/// <summary>Project-owned vector layouts and animations for non-gameplay screens.</summary>
public sealed partial class ScreenLayouts
{
    public GameTheme? Theme { get; set; }
    public string Serialize() => JsonSerializer.Serialize(this, EngineSettings.JsonOptions);
    public ScreenLayouts Clone() => Parse(Serialize());

    public static ScreenLayouts Parse(string json)
    {
        try
        {
            var result = JsonSerializer.Deserialize<ScreenLayouts>(json, EngineSettings.JsonOptions)
                ?? throw new InvalidDataException("Пустое оформление.");
            result.Validate();
            return result;
        }
        catch (JsonException ex) { throw ProjectCompatibility.SettingsError<ScreenLayouts>("engine/screens.json", json, ex); }
    }

    public GameScreen AddScreen(string name)
    {
        if (Screens.Count >= 32) throw new InvalidOperationException("Достигнут предел 32 экранов.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 100) throw new ArgumentException("Укажите название экрана до 100 символов.", nameof(name));
        if (Screens.Any(screen => screen.Name.Trim().Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)))
            throw new InvalidOperationException("Экран с таким названием уже существует: " + name.Trim());
        var screen = new GameScreen { Id = Guid.NewGuid().ToString("N"), Name = name.Trim(), Kind = "custom" };
        screen.Elements.Add(new() { Text = name, Type = "text", X = 480, Y = 180, Width = 320, Height = 80, FontSize = 32 });
        screen.Elements.Add(new() { Text = "Назад", Action = "back", X = 480, Y = 440, Width = 320, Height = 48 });
        Screens.Add(screen);
        return screen;
    }

    /// <summary>Finds a user-visible name, retaining legacy IDs when no name matches.</summary>
    public GameScreen ResolveReference(string nameOrLegacyId)
    {
        string name = nameOrLegacyId.Trim();
        return Screens.FirstOrDefault(screen => screen.Name.Trim().Equals(name, StringComparison.OrdinalIgnoreCase))
            ?? Screens.FirstOrDefault(screen => screen.Id == name)
            ?? throw new ArgumentException("Экран не найден по названию: " + name);
    }

    public void RemoveScreen(string id)
    {
        var screen = Screens.Single(s => s.Id == id);
        if (screen.Kind == "gameplay") throw new InvalidOperationException("Игровую сцену нельзя удалить из оформления: она выполняется сценариями.");
        if (Screens.Where(s => s != screen).SelectMany(s => s.Elements).Any(e => e.Action == "navigate" && e.Target == id))
            throw new InvalidOperationException("На экран ссылается кнопка. Сначала измените её переход.");
        Screens.Remove(screen);
    }

    public static ScreenLayouts CreateDefaults(GameTheme? theme = null)
    {
        theme ??= new();
        return Defaults(theme.Menu.TitleFontSize, theme.Menu.SubtitleFontSize);
    }
}

/// <summary>Conflict-aware atomic save of both vector layouts and the appearance theme.</summary>
public sealed class AppearanceDocument
{
    private readonly string root;
    private const int SizeLimit = 2 * 1024 * 1024;
    private const string SizeError = "Оформление больше 2 МБ.";
    private readonly ProjectDocumentFile file;
    internal long SavedRevision => file.Saved.Number;
    public ScreenLayouts Layout { get; private set; }
    public bool IsDirty => Layout.Serialize() != file.Saved.Content;

    private AppearanceDocument(string root, byte[]? fingerprint, ScreenLayouts layout)
    {
        this.root = PathSafety.NormalizeDirectory(root);
        Layout = layout;
        file = new(this.root, PathSafety.ResolveRelative(this.root, "engine/screens.json"), layout.Serialize(),
            fingerprint, SizeLimit, SizeError, "Оформление изменено другим приложением. Закройте редактор и откройте его снова.");
    }

    public static async Task<AppearanceDocument> OpenAsync(ProjectInfo project)
    {
        string path = PathSafety.ResolveRelative(project.Path, "engine/screens.json");
        (string Text, byte[] Fingerprint)? source = File.Exists(path)
            ? await ProjectDocumentFile.ReadAsync(path, SizeLimit, SizeError, default) : null;
        var layout = source == null ? project.Engine.Screens.Clone() : ScreenLayouts.Parse(source.Value.Text);
        layout.Theme ??= JsonSerializer.Deserialize<GameTheme>(JsonSerializer.Serialize(project.Engine.Theme, EngineSettings.JsonOptions), EngineSettings.JsonOptions)!;
        if (layout.Find("history") == null && layout.Screens.Count < 32)
        {
            var history = ScreenLayouts.CreateHistoryScreen();
            if (layout.Screens.Any(screen => screen.Id == history.Id)) history.Id = Guid.NewGuid().ToString("N");
            for (int suffix = 2; layout.Screens.Any(screen => screen.Name.Trim().Equals(history.Name, StringComparison.OrdinalIgnoreCase)); suffix++)
                history.Name = "История " + suffix;
            layout.Screens.Add(history);
        }
        return new(project.Path, source?.Fingerprint, layout);
    }

    public void Restore(string json) => Layout = ScreenLayouts.Parse(json);
    public Task SaveAsync() => SaveAsync(default);
    public async Task SaveAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Layout.Validate();
        EngineSettings.ValidateAppearance(root, Layout.Theme ?? new());
        foreach (var e in Layout.Screens.SelectMany(s => s.Elements))
            if (e.Type == "image") _ = ResourcePaths.Resolve(root, e.Image ?? "");
        await file.SaveAsync(Layout.Serialize(), token);
    }
}

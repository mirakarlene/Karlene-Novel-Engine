// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.IO;

namespace KNE.Editor.UI;

internal sealed record ShortcutAction(string Id, string Category, string Title, string DefaultKeys);

// The nested dialog owns a copy. Accepting a chord changes this copy only.
// Accepting the dialog updates the settings draft, never the profile on disk.
internal sealed class HotkeyDraft
{
    private readonly ShortcutAction[] actions;
    private readonly Func<IReadOnlyDictionary<string,string>,Dictionary<string,string>> validate;
    private Dictionary<string,string> bindings;
    internal string[] Categories { get; }
    internal int Category { get; private set; }
    internal string Query { get; private set; } = "";
    internal ShortcutAction[] Visible { get; private set; } = [];
    internal ShortcutAction? Recording { get; private set; }
    internal string? Pending { get; private set; }
    internal string Status { get; private set; } = "";

    internal HotkeyDraft(ShortcutAction[] actions, IReadOnlyDictionary<string,string> original,
        Func<IReadOnlyDictionary<string,string>,Dictionary<string,string>> validate)
    {
        this.actions = actions;
        this.validate = validate;
        Categories = actions.Select(a => a.Category).Distinct().ToArray();
        bindings = validate(original);
        Filter(0,"");
    }

    internal Dictionary<string,string> Snapshot() => new(bindings,StringComparer.Ordinal);

    internal string Keys(ShortcutAction action) =>
        bindings.GetValueOrDefault(action.Id,action.DefaultKeys) is { Length: > 0 } text
            ? text.Replace(';',',') : "не назначено";

    internal void Filter(int category,string query)
    {
        Cancel();
        Category = category;
        Query = query;
        string search = query.Trim();
        Visible = actions.Where(a => search.Length == 0 ? a.Category == Categories[category] :
            a.Title.Contains(search,StringComparison.CurrentCultureIgnoreCase) ||
            a.Category.Contains(search,StringComparison.CurrentCultureIgnoreCase)).ToArray();
    }

    internal void Record(ShortcutAction action)
    {
        if (!Visible.Contains(action)) return;
        Recording = action;
        Pending = null;
        Status = $"Нажмите новое сочетание для «{action.Title}», затем подтвердите.";
    }

    internal void Capture(Func<string> format)
    {
        if (Recording == null) return;
        Pending = null;
        try
        {
            Pending = format();
            Status = Recording.Title + ": " + Pending;
        }
        catch (InvalidDataException error) { Status = error.Message; }
    }

    internal void Cancel()
    {
        Recording = null;
        Pending = null;
        Status = "Выберите действие для записи сочетания.";
    }

    internal void Confirm(bool clear = false)
    {
        if (Recording == null || (!clear && Pending == null)) return;
        try
        {
            // Validate against inherited bindings as well as explicit overrides.
            bindings = validate(new Dictionary<string,string>(bindings) { [Recording.Id] = clear ? "" : Pending! });
            Cancel();
        }
        catch (InvalidDataException error) { Status = error.Message; }
    }

    internal void Import(Dictionary<string,string> profile)
    {
        bindings = validate(profile);
        Cancel();
        Status = "Профиль импортирован. Нажмите «Сохранить», чтобы применить.";
    }
}

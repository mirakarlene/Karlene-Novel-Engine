// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

using System.ComponentModel;
using System.IO;
using System.Text;

namespace KNE;

// One draft per Language and source key. Repeated lines share their text,
// while export keeps a distinct occurrence id for each visible row.
internal sealed class TranslationSession(ProjectInfo project, CancellationToken token)
{
    internal sealed class TranslationDraft(string text) : INotifyPropertyChanged
    {
        public string Text
        {
            get => text;
            set
            {
                if (text == value) return;
                text = value;
                PropertyChanged?.Invoke(this, new(nameof(Text)));
            }
        }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    internal sealed record Row(GameTextEntry Entry, string Id, string Heading, TranslationDraft Draft)
    {
        public string QuotedSource => Quote(Entry.Text);
        public string Location => Entry.Location;
    }
    internal string Original { get; } = ProjectTranslations.OriginalLanguage(project);
    internal string Language { get; private set; } = "";
    internal string[] Languages { get; private set; } = [];
    internal Row[] Rows { get; private set; } = [];
    internal string[] Skipped { get; private set; } = [];
    internal string Status { get; private set; } = "";
    private readonly Dictionary<string, Dictionary<string, TranslationDraft>> drafts = new(StringComparer.Ordinal);
    private GameTextEntry[] catalog = [];

    internal async Task LoadAsync(IReadOnlyDictionary<string,string> openSources)
    {
        var source = await GameTextCatalog.ReadAsync(project, openSources, token);
        catalog = source.Entries;
        Skipped = source.SkippedFiles;
        Languages = ProjectTranslations.Languages(project).Skip(1).Concat(["en", "ru"])
            .Where(code => code != Original).Distinct().ToArray();
        SelectLanguage(Languages[0]);
    }

    internal void SelectLanguage(string value)
    {
        string code = ProjectTranslations.LanguageCode(value) ?? throw new InvalidDataException("Введите код языка, например en или pt-br.");
        if (code == Original) throw new InvalidDataException("Язык перевода должен отличаться от исходного.");
        if (!drafts.TryGetValue(code, out var languageDraft))
        {
            var values = ProjectTranslations.Load(project, code).Values;
            languageDraft = values.ToDictionary(pair => pair.Key, pair => new TranslationDraft(pair.Value), StringComparer.Ordinal);
            drafts.Add(code, languageDraft);
        }

        Language = code;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        Rows = catalog.GroupBy(entry => entry.Category).OrderBy(group => group.Key)
            .SelectMany(group => group.Select((entry, index) =>
            {
                string key = entry.Key;
                int occurrence = counts.GetValueOrDefault(key) + 1;
                counts[key] = occurrence;
                if (!languageDraft.TryGetValue(key, out var draft)) languageDraft.Add(key, draft = new(""));
                return new Row(entry, key + "-" + occurrence, index == 0 ? ProjectTranslations.CategoryLabel(group.Key) : "", draft);
            })).ToArray();
        Status = $"Строк: {Rows.Length}, реплик: {Rows.Count(row => row.Entry.Category == GameTextCategory.Dialogue)}";
        if (Skipped.Length > 0) Status += $" · Пропущено файлов: {Skipped.Length}";
    }

    internal async Task SaveAsync()
    {
        if (Language.Length == 0) return;
        var translated = drafts[Language].Where(pair => pair.Value.Text.Length > 0)
            .ToDictionary(pair => pair.Key, pair => pair.Value.Text, StringComparer.Ordinal);
        await ProjectTranslations.SaveAsync(project, Language, translated, token);
        Status = "Сохранён перевод · " + ProjectTranslations.LanguageLabel(Language);
    }

    internal async Task ExportAsync(string path, string extension, bool translate)
    {
        var data = Rows.Select(row =>
        {
            string text = translate ? row.Draft.Text : row.Entry.Text;
            return new PluginDialogue(row.Id, ProjectTranslations.CategoryLabel(row.Entry.Category) + " · " + row.Location,
                extension is ".docx" or ".pdf" ? Quote(text) : text);
        }).ToArray();
        byte[] bytes = await Task.Run(() => extension is ".txt" or ".md"
            ? Encoding.UTF8.GetBytes(string.Join("\n\n", Rows.GroupBy(row => row.Entry.Category).Select(group =>
                (extension == ".md" ? "## " : "") + ProjectTranslations.CategoryLabel(group.Key) + "\n\n" +
                string.Join("\n\n", group.Select(row => Quote(translate ? row.Draft.Text : row.Entry.Text))))))
            : PluginDialogues.Export(data, extension), token);
        await File.WriteAllBytesAsync(path, bytes, token);
        Status = "Экспорт завершён · " + Path.GetFileName(path);
    }

    internal async Task ImportAsync(string path)
    {
        // Validate the entire document before changing the first draft.
        if (new FileInfo(path).Length > 16 * 1024 * 1024) throw new InvalidDataException("Перевод больше 16 МБ.");
        byte[] data = await File.ReadAllBytesAsync(path, token);
        string extension = Path.GetExtension(path).ToLowerInvariant();
        var imported = await Task.Run(() => PluginDialogues.Import(data, extension), token);
        var byId = Rows.ToDictionary(row => row.Id, StringComparer.Ordinal);
        var changes = new Dictionary<TranslationDraft, string>();
        foreach (var item in imported)
        {
            if (!byId.TryGetValue(item.Id, out var row)) throw new InvalidDataException("Строка отсутствует в проекте: " + item.Id);
            string text = extension == ".docx" && item.Text.Length >= 2 && item.Text.StartsWith('«') && item.Text.EndsWith('»') ? item.Text[1..^1] : item.Text;
            if (changes.TryGetValue(row.Draft, out string? previous) && previous != text)
                throw new InvalidDataException("Найдены разные переводы одинакового текста: " + row.Location);
            changes[row.Draft] = text;
        }
        foreach (var (draft, text) in changes) draft.Text = text;
        Status = $"Импортировано строк: {imported.Count}. Сохраните перевод.";
    }

    private static string Quote(string text) => "«" + text + "»";
}

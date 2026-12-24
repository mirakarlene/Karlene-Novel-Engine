// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Diagnostics;
using Lidara.UI.Controls;
using Lidara.UI.Core;

namespace Lidara.Sample;

internal sealed partial class Window
{
    private UiEditor search = new(singleLine: true);
    private readonly UiEditor name = new(singleLine: true);
    private readonly UiEditor password = new(password: true, singleLine: true);
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 250 };
    private readonly Stopwatch clock = new();
    private static readonly TimeSpan Duration = TimeSpan.FromMinutes(1);
    private TimeSpan Remaining => Duration - clock.Elapsed;
    private const int Count = 10_000;
    private int sourceCount = Count;
    private string? replayPrefix;
    private int[]? matches;
    private UiListState list = new(0, 0);
    private bool dark, english, confirming;
    private int saved;

    private int Number(int index) => matches == null ? index + 1 : matches[index];
    private string T(string ru, string en) => english ? en : ru;
    private string Title(int number) => (replayPrefix ?? T("Запись ", "Record ")) + $"{number:D5}";

    private void Filter()
    {
        // Only a changed query needs an index. Ordinary scroll, timer and
        // palette changes never build or format all 10,000 row descriptions.
        int prior = list.Selected < 0 ? 0 : Number(list.Selected);
        matches = search.Value.Length == 0 ? null : Enumerable.Range(1, sourceCount)
            .Where(n => n.ToString("D5").Contains(search.Value, StringComparison.Ordinal)).ToArray();
        int selected = matches == null ? prior - 1 : Array.BinarySearch(matches, prior);
        list = new(0, selected < 0 ? -1 : selected);
        Build();
    }

    private void CloseDialog() { confirming = false; Build(); }

    private void Build()
    {
        if (surface == null) return;
        var ui = new UiControls(dark ? UiTheme.Dark : UiTheme.Light);
        double width = ClientSize.Width / ScaleFactor, height = ClientSize.Height / ScaleFactor;
        var column = new UiLayout(UiFlow.Column, Width: (width - 48) / 2, Gap: 9, Padding: 16);
        int page = Math.Max(1, (int)((height - 240) / 32));
        int count = matches?.Length ?? sourceCount;
        list = list with { First = Math.Clamp(list.First, 0, Math.Max(0, count - page)) };
        string query = T("Поиск по номеру", "Search by number");
        string label = T("Имя пользователя", "User name");
        string secret = T("Пароль", "Password");
        string current = list.Selected < 0 ? T("Нет выбора", "No selection") : Title(Number(list.Selected));
        string time = T("Осталось", "Remaining") + $" {Math.Max(0, Math.Ceiling(Remaining.TotalSeconds))} " + T("с", "s");

        var left = ui.Panel("catalog", column, ui.Theme.Panel,
            ui.Label("heading", T("Каталог", "Catalog"), 23),
            ui.Label("hint", query, muted: true), ui.Field("search", query, search, Filter),
            ui.VirtualList("records", T("Записи", "Records"), count, page,
                i => new($"record-{Number(i)}", Title(Number(i))), list, s => { list = s; Build(); }),
            ui.Label("count", T("Найдено", "Matches") + $" · {count}", muted: true, live: true));
        var right = ui.Panel("settings", column, ui.Theme.Panel,
            ui.Label("current", current, 23),
            ui.Label("nameLabel", label, muted: true), ui.Field("name", label, name),
            ui.Label("passwordLabel", secret, muted: true), ui.Field("password", secret, password),
            ui.Toggle("theme", T("Тёмная тема", "Dark theme"), dark, v => { dark = v; Build(); }),
            ui.Toggle("language", "English", english, v => { english = v; Build(); }),
            ui.Label("clock", time, muted: true), ui.Timer("time", time, Remaining, Duration),
            ui.Button("open", T("Подтвердить выбор", "Confirm selection"),
                () => { confirming = true; Build(); }, list.Selected >= 0, primary: true),
            ui.Label("saved", saved == 0 ? "" : T("Выбрано", "Selected") + $" · {saved:D5}", live: true));

        var layers = new List<UiElement> { ui.Panel("columns", new(UiFlow.Row, Gap: 16, Padding: 16),
            ui.Theme.Canvas, left, right) };
        if (confirming)
        {
            string question = T("Подтвердить выбор?", "Confirm selection?");
            layers.Add(ui.Panel("shade", new(Padding: Math.Min(width, height) * 0.18), 0x99101823,
                ui.Modal("dialog", question, CloseDialog,
                    ui.Label("question", question, 22), ui.Label("answer", current),
                    ui.Button("accept", T("Подтвердить", "Confirm"), () =>
                    {
                        saved = Number(list.Selected);
                        clock.Restart();
                        timer.Start();
                        CloseDialog();
                    }, primary: true),
                    ui.Button("cancel", T("Отмена", "Cancel"), CloseDialog))));
        }
        root.SetContent(ui.Panel("root", default, null, layers.ToArray()));
    }
}

// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;

namespace Lidara.UI.Controls;

/// <summary>A stable model key and its localized display name.</summary>
public readonly record struct UiOption(string Key, string Text);

/// <summary>First visible index and selected index. -1 denotes no selection.</summary>
public readonly record struct UiListState(int First, int Selected);

public sealed partial class UiControls
{
    /// <summary>A single choice among a small set of visible options.</summary>
    public UiElement Choice(string key, string name, IReadOnlyList<UiOption> options, int selected,
        Action<int> select, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(select);
        return VirtualList(key, name, options.Count, Math.Max(1, options.Count), i => options[i],
            new(0, selected), s => select(s.Selected), enabled);
    }

    /// <summary>Read only the visible page. On filtering, the host remaps selection by stable key.</summary>
    public UiElement VirtualList(string key, string name, int count, int page, Func<int, UiOption> itemAt,
        UiListState state, Action<UiListState> changed, bool enabled = true, double rowHeight = 32)
    {
        ArgumentNullException.ThrowIfNull(itemAt);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(page);
        if (!double.IsFinite(rowHeight) || rowHeight <= 0) throw new ArgumentOutOfRangeException(nameof(rowHeight));
        int first = Math.Clamp(state.First, 0, Math.Max(0, count - page));
        int selected = state.Selected >= 0 && state.Selected < count ? state.Selected : -1;
        var range = new UiScroll(first, page, count);

        // A wheel gesture only moves the viewport. The next arrow key starts
        // inside that viewport instead of jumping to an offscreen selection.
        void Select(int index)
        {
            if (count == 0) return;
            int next = Math.Clamp(index, 0, count - 1);
            int start = Math.Clamp(first, next - page + 1, next);
            if (next != selected || start != first) changed(new(start, next));
        }

        bool Navigate(UiKey key)
        {
            bool visible = selected >= first && selected - first < page;
            int last = first + Math.Min(page, count - first) - 1;
            int? next = key switch
            {
                UiKey.Home => 0,
                UiKey.End => count - 1,
                UiKey.Up => visible ? selected - 1 : last,
                UiKey.Down => visible ? selected + 1 : first,
                UiKey.PageUp => (visible ? selected : first) - page,
                UiKey.PageDown => (int)Math.Min(count - 1, (long)(visible ? selected : first) + page),
                _ => null
            };
            if (next == null) return false;
            Select(next.Value);
            return true;
        }

        var rows = new UiElement[Math.Min(count, page)];
        for (int i = 0; i < rows.Length; i++)
        {
            int index = first + i;
            var option = itemAt(index);
            bool active = index == selected;
            rows[i] = Node<Option>(option.Key, new(new(new(Height: rowHeight, Padding: 5),
                Semantics: new("row", option.Text, Selected: active, Action: "select", SkipTab: true),
                HitTest: true, Fill: active ? Theme.Accent : Theme.Field, FocusColor: Theme.Focus,
                Text: new((active ? "•  " : "   ") + option.Text, 15, active ? Theme.OnAccent : Theme.Text)),
                () => Select(index), Navigate: Navigate));
        }

        return Node<ListBox>(key, new(new(new(UiFlow.Column, Height: page * rowHeight + 4, Padding: 2),
            Semantics: new("list", name, Disabled: !enabled || count == 0, Action: "navigate", Scroll: range),
            HitTest: true, Fill: Theme.Field, Outline: Theme.Border, FocusColor: Theme.Focus),
            () => Select(selected >= first && selected - first < page ? selected : first),
            Navigate: Navigate, Scroll: start => changed(new(start, selected))), rows);
    }

    /// <summary>Scroll an ordinary vertical stack. Range units are DIP, including total content height.</summary>
    public UiElement ScrollView(string key, string name, UiScroll range, Action<int> scroll,
        params UiElement[] children)
    {
        ArgumentNullException.ThrowIfNull(scroll);
        bool Navigate(UiKey key)
        {
            long? next = key switch
            {
                UiKey.Home => 0,
                UiKey.End => range.Maximum,
                UiKey.Up => range.First - 16,
                UiKey.Down => (long)range.First + 16,
                UiKey.PageUp => range.First - range.Page,
                UiKey.PageDown => (long)range.First + range.Page,
                _ => null
            };
            if (next == null) return false;
            int first = (int)Math.Clamp(next.Value, 0, range.Maximum);
            if (first != range.First) scroll(first);
            return true;
        }
        return Node<Scroller>(key, new(new(new(UiFlow.ScrollColumn, Height: range.Page), new(Scroll: range.First),
            new("scroll", name, Action: "scroll", Scroll: range), HitTest: true, FocusColor: Theme.Focus),
            Navigate: Navigate, Scroll: scroll), children);
    }
}

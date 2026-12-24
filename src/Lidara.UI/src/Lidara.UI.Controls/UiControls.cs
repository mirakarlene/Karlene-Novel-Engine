// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;

namespace Lidara.UI.Controls;

/// <summary>Immutable straight ARGB colors, independent of host resources.</summary>
public sealed record UiTheme(uint Canvas, uint Panel, uint Field, uint Text, uint Muted,
    uint Border, uint Accent, uint OnAccent, uint Focus)
{
    /// <summary>Light neutral surfaces.</summary>
    public static UiTheme Light { get; } = new(0xffedf1f6, 0xffffffff, 0xfff3f6fa, 0xff142237,
        0xff495b71, 0xff8493a6, 0xff155a99, 0xffffffff, 0xffa43a05);

    /// <summary>Dark neutral surfaces.</summary>
    public static UiTheme Dark { get; } = new(0xff101823, 0xff1a2535, 0xff233247, 0xfff2f6ff,
        0xffbdcadc, 0xff798ea9, 0xff9fceff, 0xff102034, 0xffffc779);
}

/// <summary>Build a view from localized strings and host state. Rebind after each accepted change.</summary>
public sealed partial class UiControls(UiTheme theme)
{
    /// <summary>Colors used when describing this view.</summary>
    public UiTheme Theme { get; } = theme ?? throw new ArgumentNullException(nameof(theme));

    // Callbacks belong to retained components only. Frames and UI Automation
    // snapshots must never keep a document or its event handlers alive.
    private sealed record Binding(UiVisual Visual, Action? Invoke = null, Action? Edit = null,
        Func<UiKey, bool>? Navigate = null, Action<int>? Scroll = null);

    private abstract class Control : UiComponent<Binding>
    {
        protected override UiVisual Describe() => Parameters.Visual;
        protected override bool OnInvoke()
        {
            if (Parameters.Invoke is not { } action) return false;
            action();
            return true;
        }
        protected override void OnEdited() => Parameters.Edit?.Invoke();
        protected override bool OnKey(UiKey key) => Parameters.Navigate?.Invoke(key) == true;
        protected override void OnScroll(int first) => Parameters.Scroll?.Invoke(first);
    }

    // A key can be reused by a different kind of control. Give each kind
    // its own retained identity so a queued action cannot target its successor.
    private sealed class Container : Control;
    private sealed class Caption : Control;
    private sealed class PushButton : Control;
    private sealed class Switch : Control;
    private sealed class Entry : Control;
    private sealed class Secret : Control;
    private sealed class ListBox : Control;
    private sealed class Option : Control;
    private sealed class Scroller : Control;
    private sealed class Indicator : Control;
    private sealed class Dialog : Control;

    private static UiElement Node<T>(string key, Binding binding, params UiElement[] children)
        where T : Control, new() => UiElement.Create<T, Binding>(key, binding, children);

    /// <summary>Group children without adding a tab stop or accessible name.</summary>
    public UiElement Panel(string key, UiLayout layout, uint? fill, params UiElement[] children) =>
        Node<Container>(key, new(new(layout, Fill: fill)), children);

    /// <summary>Wrapping text. Use live only for meaningful status updates.</summary>
    public UiElement Label(string key, string text, double size = 15, bool muted = false, bool live = false) =>
        Node<Caption>(key, new(new(Semantics: new(live ? "status" : "text", text),
            Text: new(text, size, muted ? Theme.Muted : Theme.Text, Wrap: true))));

    /// <summary>Activate by pointer, Enter, Space or automation.</summary>
    public UiElement Button(string key, string text, Action clicked, bool enabled = true, bool primary = false)
    {
        ArgumentNullException.ThrowIfNull(clicked);
        bool accent = enabled && primary;
        return Node<PushButton>(key, new(new(new(Padding: 9), Semantics: new("button", text, Disabled: !enabled),
            HitTest: true, Fill: accent ? Theme.Accent : Theme.Field, Outline: Theme.Border,
            Text: new(text, 16, !enabled ? Theme.Muted : accent ? Theme.OnAccent : Theme.Text, Wrap: true),
            FocusColor: Theme.Focus), clicked));
    }

    /// <summary>Reuse the same editor when changing language or theme. A protected editor masks the field.</summary>
    public UiElement Field(string key, string name, UiEditor editor, Action? edited = null, bool enabled = true, bool wrap = false)
    {
        ArgumentNullException.ThrowIfNull(editor);
        var binding = new Binding(new(new(Padding: 8), Semantics: new("edit", name, Disabled: !enabled),
            HitTest: true, Fill: Theme.Field, Outline: Theme.Border, Editor: editor, FocusColor: Theme.Focus,
            Text: new("", 16, enabled ? Theme.Text : Theme.Muted, Wrap: wrap)), Edit: edited);
        return editor.Password ? Node<Secret>(key, binding) : Node<Entry>(key, binding);
    }

    /// <summary>Binary switch with a textual state marker independent of color.</summary>
    public UiElement Toggle(string key, string text, bool value, Action<bool> changed, bool enabled = true)
    {
        ArgumentNullException.ThrowIfNull(changed);
        return Node<Switch>(key, new(new(new(Padding: 8),
            Semantics: new("checkbox", text, Disabled: !enabled, Selected: value, Action: "toggle"),
            HitTest: true, Fill: Theme.Field, FocusColor: Theme.Focus,
            Text: new((value ? "[x]  " : "[ ]  ") + text, 16, !enabled ? Theme.Muted :
                value ? Theme.Accent : Theme.Text, Wrap: true)), () => changed(!value)));
    }

    /// <summary>Time remaining. The host supplies the clock and decides when to stop updating.</summary>
    public UiElement Timer(string key, string name, TimeSpan remaining, TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(duration));
        double fraction = Math.Clamp(remaining / duration, 0, 1);
        return Node<Indicator>(key, new(new(new(Height: 8), Semantics: new("progress", name, Progress: fraction),
            Fill: Theme.Border, ProgressColor: Theme.Accent)));
    }

    /// <summary>Place last in an overlay. The host removes the dialog when dismissal is accepted.</summary>
    public UiElement Modal(string key, string name, Action dismiss, params UiElement[] children)
    {
        ArgumentNullException.ThrowIfNull(dismiss);
        return Node<Dialog>(key, new(new(new(UiFlow.Column, Gap: 12, Padding: 24),
            Semantics: new("dialog", name, Modal: true), HitTest: true, Fill: Theme.Panel, Outline: Theme.Border),
            Navigate: k =>
            {
                if (k != UiKey.Escape) return false;
                dismiss();
                return true;
            }), children);
    }
}

// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Globalization;

namespace Lidara.UI.Core;

/// <summary>Editing commands. Text arrives separately from physical keys and composition updates.</summary>
public enum UiKey
{
    /// <summary>Change focus.</summary>
    Tab,
    /// <summary>Activate.</summary>
    Enter,
    /// <summary>Activate a button.</summary>
    Space,
    /// <summary>Cancel composition or dismiss.</summary>
    Escape,
    /// <summary>Move left.</summary>
    Left,
    /// <summary>Move right.</summary>
    Right,
    /// <summary>Previous line.</summary>
    Up,
    /// <summary>Next line.</summary>
    Down,
    /// <summary>Line start.</summary>
    Home,
    /// <summary>Line end.</summary>
    End,
    /// <summary>Delete backward.</summary>
    Backspace,
    /// <summary>Delete forward.</summary>
    Delete,
    /// <summary>Select all.</summary>
    SelectAll,
    /// <summary>Undo.</summary>
    Undo,
    /// <summary>Redo.</summary>
    Redo,
    /// <summary>Copy selection.</summary>
    Copy,
    /// <summary>Cut selection.</summary>
    Cut,
    /// <summary>Paste plain text.</summary>
    Paste,
    /// <summary>Previous viewport.</summary>
    PageUp,
    /// <summary>Next viewport.</summary>
    PageDown
}

/// <summary>Plain text transfer supplied by the host. A null result means the clipboard is unavailable.</summary>
public interface IUiClipboard
{
    /// <summary>Try to retrieve text.</summary>
    string? Read();
    /// <summary>Report success before deleting a cut selection.</summary>
    bool Write(string text);
}

/// <summary>Per-control draft. The owner reads Value directly, never through password semantics.</summary>
public sealed class UiEditor
{
    internal IUiTextViewport? Viewport { get; private init; }

    /// <summary>Bind a virtual field without copying its document or shaping hidden rows.</summary>
    public static UiEditor Virtual(IUiTextViewport viewport) =>
        new() { Viewport = viewport ?? throw new ArgumentNullException(nameof(viewport)) };

    private readonly record struct State(string Text, int Anchor, int Caret);
    private State state;
    private readonly List<State> undo = [], redo = [];
    private string? composition;
    private int[] stops;

    /// <summary>Create a draft. Passwords disable copying, cutting and edit history.</summary>
    public UiEditor(string text = "", bool password = false, bool singleLine = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        Password = password;
        SingleLine = singleLine;
        text = Normalize(text);
        state = new(text, text.Length, text.Length);
        stops = Stops(text);
    }

    /// <summary>Flatten line breaks on all input paths including paste and automation.</summary>
    public bool SingleLine { get; }
    private string Normalize(string text) => SingleLine ? text.ReplaceLineEndings(" ") : text;

    /// <summary>Whether to expose only masked glyphs.</summary>
    public bool Password { get; }
    /// <summary>Committed draft, excluding the IME preview.</summary>
    public string Value => Viewport?.Value ?? state.Text;
    /// <summary>UTF-16 insertion point.</summary>
    public int Caret => Viewport?.Caret ?? state.Caret;
    /// <summary>UTF-16 selection anchor.</summary>
    public int Anchor => Viewport?.Anchor ?? state.Anchor;
    /// <summary>True while an IME preview is active.</summary>
    public bool Composing => Viewport?.Composing ?? (composition != null);
    private int Start => Math.Min(Anchor, Caret);
    private int End => Math.Max(Anchor, Caret);
    private static int[] Stops(string text) => StringInfo.ParseCombiningCharacters(text).Append(text.Length).ToArray();
    private int Ordinal(int index) => Array.BinarySearch(stops, index);
    private int DisplayIndex(int index) => Password ? Ordinal(index) : index;

    internal UiText Display(UiText style, bool focused)
    {
        string text = composition == null ? Value : Value[..Start] + composition + Value[End..];
        int caret = composition == null ? DisplayIndex(Caret) :
            DisplayIndex(Start) + (Password ? new StringInfo(composition).LengthInTextElements : composition.Length);
        return style with
        {
            Value = Password ? UiTextLayout.Mask(text) : text,
            Caret = focused ? caret : null,
            Anchor = focused && composition == null ? DisplayIndex(Anchor) : null,
            CompositionStart = focused && composition != null ? DisplayIndex(Start) : null
        };
    }

    internal void Point(int index, bool extend)
    {
        composition = null;
        if (Password) index = stops[Math.Clamp(index, 0, stops.Length - 1)];
        int position = Ordinal(Math.Clamp(index, 0, Value.Length));
        Move(stops[position < 0 ? ~position : position], extend);
    }

    private void Move(int index, bool extend) => state = new(Value, extend ? Anchor : index, index);

    internal void Compose(string? text)
    {
        if (Viewport != null) Viewport.Compose(text);
        else composition = text == null ? null : Normalize(text);
    }

    internal void Replace(string text, bool all = false)
    {
        if (Viewport != null) { Viewport.Replace(text, all); return; }
        composition = null;
        text = Normalize(text);
        if (!Password)
        {
            if (undo.Count == 64) undo.RemoveAt(0);
            undo.Add(state);
            redo.Clear();
        }
        int start = all ? 0 : Start;
        var next = all ? text : Value[..start] + text + Value[End..];
        stops = Stops(next);
        // Joining two strings can create a single new grapheme across the splice.
        int index = Ordinal(start + text.Length);
        int caret = stops[index < 0 ? ~index : index];
        state = new(next, caret, caret);
    }

    internal bool Key(UiKey key, bool extend, IUiClipboard? clipboard, UiTextLayout? layout)
    {
        if (Composing) return false;
        if (Viewport != null) return Viewport.Key(key, extend, clipboard);
        int previous = stops[Math.Max(0, Ordinal(Caret) - 1)];
        int next = stops[Math.Min(stops.Length - 1, Ordinal(Caret) + 1)];
        switch (key)
        {
            case UiKey.SelectAll: state = new(Value, 0, Value.Length); break;
            case UiKey.Left:
            case UiKey.Right:
                bool left = key == UiKey.Left;
                if (!extend && Start != End) Move(left ? Start : End, false);
                else if (layout != null)
                    Point(layout.Adjacent(DisplayIndex(Caret), left), extend);
                else Move(left ? previous : next, extend);
                break;
            case UiKey.Home:
            case UiKey.End:
            case UiKey.Up:
            case UiKey.Down:
                if (layout == null) return false;
                var bar = layout.Caret(DisplayIndex(Caret));
                double y = bar.Y + bar.Height / 2;
                if (key == UiKey.Up) y -= bar.Height;
                if (key == UiKey.Down) y += bar.Height;
                double x = key switch { UiKey.Home => -1, UiKey.End => double.PositiveInfinity, _ => bar.X };
                Point(layout.Hit(x, y), extend);
                break;
            case UiKey.Delete:
            case UiKey.Backspace:
                if (Start == End)
                {
                    int other = key == UiKey.Backspace ? previous : next;
                    if (other == Caret) return true;
                    state = state with { Anchor = other };
                }
                Replace("");
                break;
            case UiKey.Undo:
            case UiKey.Redo:
                var source = key == UiKey.Undo ? undo : redo;
                if (source.Count == 0) return true;
                (key == UiKey.Undo ? redo : undo).Add(state);
                state = source[^1];
                source.RemoveAt(source.Count - 1);
                stops = Stops(Value);
                break;
            case UiKey.Copy:
            case UiKey.Cut:
                if (Password || Start == End || clipboard?.Write(Value[Start..End]) != true) return true;
                if (key == UiKey.Cut) Replace("");
                break;
            case UiKey.Paste:
                if (clipboard?.Read() is { } text) Replace(text);
                break;
            default: return false;
        }
        return true;
    }
}

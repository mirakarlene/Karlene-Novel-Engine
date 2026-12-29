// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

/// <summary>A virtual text field. The owner lays out visible runs as children.
/// All offsets refer to the committed UTF-16 document, coordinates are local.</summary>
public interface IUiTextViewport
{
    /// <summary>Committed value for automation. No composition preview.</summary>
    string Value { get; }
    /// <summary>Selection origin.</summary>
    int Anchor { get; }
    /// <summary>Active end of selection.</summary>
    int Caret { get; }
    /// <summary>Composition active.</summary>
    bool Composing { get; }
    /// <summary>Selection and copy remain available in read-only fields.</summary>
    bool ReadOnly { get; }
    /// <summary>Visible insertion bar, including composition.</summary>
    UiRect? Cursor { get; }
    /// <summary>Map a pointer press or drag to a selection.</summary>
    void Point(double x, double y, bool extend);
    /// <summary>Preview text or cancel with null.</summary>
    void Compose(string? text);
    /// <summary>Commit typed text or replace the entire value through automation.</summary>
    void Replace(string text, bool all);
    /// <summary>Handle navigation and editing in the virtual layout.</summary>
    bool Key(UiKey key, bool extend, IUiClipboard? clipboard);
}

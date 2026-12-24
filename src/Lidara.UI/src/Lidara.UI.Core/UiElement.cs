// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

/// <summary>Immutable description. Keys are ordinal and unique within one parent.</summary>
public abstract class UiElement
{
    internal string Key { get; }
    internal UiElement[] Children { get; }
    internal abstract Type ComponentType { get; }
    internal abstract UiComponent CreateComponent();
    internal abstract bool NeedsBinding(UiComponent component);
    internal abstract void Bind(UiComponent component);

    private UiElement(string key, UiElement[] children)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(children);
        Key = key;
        Children = children.Length == 0 ? [] : (UiElement[])children.Clone();

        // Validate at construction, before the root sees even the first
        // branch of an update. A different component type cannot hide a duplicate.
        var keys = Children.Length > 1 ? new HashSet<string>(StringComparer.Ordinal) : null;
        foreach (var child in Children)
        {
            ArgumentNullException.ThrowIfNull(child);
            if (keys != null && !keys.Add(child.Key))
                throw new ArgumentException($"Duplicate key '{child.Key}' under '{key}'.", nameof(children));
        }
    }

    /// <summary>Describe a typed component with immutable parameters and ordered children.</summary>
    public static UiElement Create<TComponent, TParameters>(
        string key, TParameters parameters, params UiElement[] children)
        where TComponent : UiComponent<TParameters>, new() =>
        new Description<TComponent, TParameters>(key, parameters, children);

    private sealed class Description<TComponent, TParameters>(
        string key, TParameters parameters, UiElement[] children) : UiElement(key, children)
        where TComponent : UiComponent<TParameters>, new()
    {
        internal override Type ComponentType => typeof(TComponent);
        internal override UiComponent CreateComponent() => new TComponent();
        internal override bool NeedsBinding(UiComponent component) =>
            !EqualityComparer<TParameters>.Default.Equals(((TComponent)component).Parameters, parameters);
        internal override void Bind(UiComponent component) => ((TComponent)component).Bind(parameters);
    }
}

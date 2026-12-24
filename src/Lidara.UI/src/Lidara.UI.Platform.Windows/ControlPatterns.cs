// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Globalization;
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using Lidara.UI.Core;

namespace Lidara.UI.Platform.Windows;

internal sealed partial class Child : IToggleProvider, ISelectionProvider, ISelectionItemProvider,
    IScrollProvider, IRangeValueProvider
{
    public ToggleState ToggleState => Item.Node.Semantics.Selected == true ? ToggleState.On : ToggleState.Off;
    public void Toggle()
    {
        if (Item.Node.Semantics.Role != "checkbox") throw new InvalidOperationException();
        tree.Request(id, "invoke");
    }

    public bool CanSelectMultiple => false;
    public bool IsSelectionRequired => false;
    // The external provider exposes only materialized rows, never traverses
    // the model and never returns a provider for a recycled slot.
    public IRawElementProviderSimple[] GetSelection() => tree.Current.Entries
        .Where(e => e.ParentId == id && e.Node.Semantics.Selected == true)
        .Select(e => (IRawElementProviderSimple)new Child(tree, e.Node.Id)).ToArray();
    public bool IsSelected => Item.Node.Semantics.Selected == true;
    public IRawElementProviderSimple SelectionContainer => new Child(tree, Item.ParentId);
    public void Select()
    {
        if (Item.Node.Semantics.Action != "select") throw new InvalidOperationException();
        tree.Request(id, "invoke");
    }
    public void AddToSelection()
    {
        if (!IsSelected && ((ISelectionProvider)SelectionContainer).GetSelection().Length != 0)
            throw new InvalidOperationException();
        Select();
    }
    public void RemoveFromSelection()
    {
        if (IsSelected) throw new InvalidOperationException();
    }

    private UiScroll Range => Item.Node.Semantics.Scroll ?? throw new InvalidOperationException();
    public bool HorizontallyScrollable => false;
    public bool VerticallyScrollable => Range.Maximum > 0;
    public double HorizontalScrollPercent => ScrollPatternIdentifiers.NoScroll;
    public double HorizontalViewSize => 100;
    public double VerticalScrollPercent => Range is { Maximum: > 0 } r
        ? 100d * r.First / r.Maximum : ScrollPatternIdentifiers.NoScroll;
    public double VerticalViewSize => Range is { Maximum: > 0 } r ? 100d * r.Page / r.Count : 100;

    public void Scroll(ScrollAmount horizontalAmount, ScrollAmount verticalAmount)
    {
        if (horizontalAmount != ScrollAmount.NoAmount) throw new InvalidOperationException();
        var range = Range;
        int delta = verticalAmount switch
        {
            ScrollAmount.NoAmount => 0,
            ScrollAmount.SmallIncrement => 1,
            ScrollAmount.SmallDecrement => -1,
            ScrollAmount.LargeIncrement => range.Page,
            ScrollAmount.LargeDecrement => -range.Page,
            _ => throw new ArgumentOutOfRangeException(nameof(verticalAmount))
        };
        RequestScroll((int)Math.Clamp((long)range.First + delta, 0, range.Maximum));
    }

    public void SetScrollPercent(double horizontalPercent, double verticalPercent)
    {
        if (horizontalPercent != ScrollPatternIdentifiers.NoScroll) throw new InvalidOperationException();
        if (verticalPercent == ScrollPatternIdentifiers.NoScroll) return;
        if (!double.IsFinite(verticalPercent) || verticalPercent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(verticalPercent));
        RequestScroll((int)Math.Round(Range.Maximum * verticalPercent / 100));
    }

    private void RequestScroll(int position) =>
        tree.Request(id, "scroll", position.ToString(CultureInfo.InvariantCulture));

    bool IRangeValueProvider.IsReadOnly => true;
    double IRangeValueProvider.Value => (Item.Node.Semantics.Progress ?? throw new InvalidOperationException()) * 100;
    public double Maximum => 100;
    public double Minimum => 0;
    public double SmallChange => double.NaN;
    public double LargeChange => double.NaN;
    public void SetValue(double value) => throw new InvalidOperationException();
}

// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using Lidara.UI.Core;

namespace Lidara.UI.Platform.Windows;

// UIA can call providers on arbitrary threads. No provider reads the mutable
// component tree or waits for the UI thread to process a request.
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed class AutomationTree(nint hwnd, Action<long, string, string?> send) : IRawElementProviderSimple, IRawElementProviderFragment, IRawElementProviderFragmentRoot
{
    internal sealed record Entry(UiNode Node, Rect Bounds, bool Enabled, bool Focused, long ParentId);
    internal sealed record Snapshot(Entry[] Entries, Rect Bounds, long Focus);
    private Snapshot? state = new([], Rect.Empty, 0);
    private (long? Revision, long Focus, double X, double Y, double ScaleX, double ScaleY)? published;
    private Action<long, string, string?>? dispatch = send;
    internal Snapshot Current => Volatile.Read(ref state) ?? throw new COMException("Element unavailable", unchecked((int)0x80040201));

    internal void Close()
    {
        Volatile.Write(ref dispatch, null);
        Volatile.Write(ref state, null);
    }

    internal void Update(UiFrame? frame, UiInput input, double x, double y, double scaleX = 1, double scaleY = 1)
    {
        if (Volatile.Read(ref state) is not { } old) return;
        var identity = (frame?.Revision, input.Focused, x, y, scaleX, scaleY);
        if (published == identity) return;
        published = identity;
        var entries = new List<Entry>();
        Rect bounds = Rect.Empty;
        if (frame is { Viewport: { } view } accepted)
        {
            bounds = new Rect(x, y, view.PixelWidth * scaleX, view.PixelHeight * scaleY);
            foreach (var node in accepted.Nodes)
            {
                if (node.Semantics.Role == null) continue;
                var r = node.Visible;
                Rect screen = r.IsEmpty ? Rect.Empty : new(x + r.X * scaleX, y + r.Y * scaleY, r.Width * scaleX, r.Height * scaleY);
                bool enabled = node.Semantics.Action != null || node.Semantics.Role is "button" or "edit"
                    ? input.Allowed(node.Id) : !node.Semantics.Disabled;
                entries.Add(new(node, screen, enabled, input.Focused == node.Id,
                    node.Parent < 0 ? 0 : accepted.Nodes[node.Parent].Id));
            }
        }
        var next = new Snapshot(entries.ToArray(), bounds, input.Focused);
        Volatile.Write(ref state, next);
        if (Uia.UiaClientsAreListening() == 0) return;
        // Notification callbacks may cross process boundaries. Never block
        // frame submission on a client that is itself querying the provider.
        ThreadPool.QueueUserWorkItem(_ => Notify(old, next));
    }

    private void Notify(Snapshot old, Snapshot next)
    {
        if (Volatile.Read(ref state) == null) return;
        try
        {
            if (!old.Entries.Select(e => e.Node.Id).SequenceEqual(next.Entries.Select(e => e.Node.Id)))
                Uia.UiaRaiseStructureChangedEvent(this, 2, [42, (int)hwnd], 2); // ChildrenInvalidated
            var previous = old.Entries.ToDictionary(e => e.Node.Id);
            foreach (var item in next.Entries)
            {
                long id = item.Node.Id;
                var provider = new Child(this, id);
                if (item.Focused && old.Focus != next.Focus)
                    Uia.UiaRaiseAutomationEvent(provider, Uia.FocusChanged);
                previous.TryGetValue(id, out var before);
                var value = item.Node.Semantics;
                if (value.Role == "status" && before?.Node.Semantics.Name != value.Name)
                    Uia.UiaRaiseAutomationEvent(provider, Uia.LiveRegionChanged);
                if (before == null || value.Password || before.Node.Semantics.Password) continue;
                var prior = before.Node.Semantics;
                if (value.Role == "checkbox" && value.Selected != prior.Selected)
                    Uia.UiaRaiseAutomationPropertyChangedEvent(provider, Uia.ToggleState,
                        prior.Selected == true ? 1 : 0, value.Selected == true ? 1 : 0);
                if (value.Role == "row" && value.Selected == true && prior.Selected != true)
                    Uia.UiaRaiseAutomationEvent(provider, Uia.ElementSelected);
                if (value.Role is "edit" or "combobox" && value.Value != before.Node.Semantics.Value)
                    Uia.UiaRaiseAutomationPropertyChangedEvent(provider, Uia.Value,
                        prior.Value ?? "", value.Value ?? "");
            }
        }
        catch (COMException)
        {
            // The client or the window may have disappeared while the event was queued.
        }
    }

    internal void Request(long id, string kind, string? value = null)
    {
        var entry = Find(id);
        if (!entry.Enabled) throw new COMException("Element disabled", unchecked((int)0x80040200));
        (Volatile.Read(ref dispatch) ?? throw new COMException("Element unavailable", unchecked((int)0x80040201)))(id, kind, value);
    }

    internal Entry Find(long id) => Current.Entries.FirstOrDefault(e => e.Node.Id == id)
        ?? throw new COMException("Element unavailable", unchecked((int)0x80040201));

    private Child? Provider(Entry? entry) => entry == null ? null : new(this, entry.Node.Id);
    public int ProviderOptions => Uia.ServerSideProvider;
    public IRawElementProviderSimple HostRawElementProvider => Uia.UiaHostProviderFromHwnd(hwnd);
    public object? GetPatternProvider(int patternId) => null;
    public object? GetPropertyValue(int propertyId) =>
        propertyId == Uia.ControlType ? Uia.Pane : null;
    public IRawElementProviderFragmentRoot FragmentRoot => this;
    public Rect BoundingRectangle => Current.Bounds;
    public int[]? GetRuntimeId() => null;
    public IRawElementProviderSimple[]? GetEmbeddedFragmentRoots() => null;
    public void SetFocus() { }
    public IRawElementProviderFragment? Navigate(NavigateDirection direction) => direction switch
    {
        NavigateDirection.FirstChild => Provider(Current.Entries.FirstOrDefault()),
        NavigateDirection.LastChild => Provider(Current.Entries.LastOrDefault()),
        _ => null
    };
    public IRawElementProviderFragment? ElementProviderFromPoint(double x, double y) =>
        Provider(Current.Entries.LastOrDefault(e => !e.Bounds.IsEmpty && x >= e.Bounds.Left &&
            x < e.Bounds.Right && y >= e.Bounds.Top && y < e.Bounds.Bottom));
    public IRawElementProviderFragment? GetFocus() => Provider(Current.Entries.FirstOrDefault(e => e.Focused));
}

[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed partial class Child(AutomationTree tree, long id) : IRawElementProviderSimple, IRawElementProviderFragment, IInvokeProvider, IValueProvider
{
    private AutomationTree.Entry Item => tree.Find(id);
    public int ProviderOptions => Uia.ServerSideProvider;
    public IRawElementProviderSimple? HostRawElementProvider => null;
    public IRawElementProviderFragmentRoot FragmentRoot => tree;
    public Rect BoundingRectangle => Item.Bounds;
    public int[] GetRuntimeId() => [Uia.AppendRuntimeId, (int)(id >> 32), (int)id];
    public IRawElementProviderSimple[]? GetEmbeddedFragmentRoots() => null;
    public object? GetPatternProvider(int patternId)
    {
        var semantics = Item.Node.Semantics;
        if (patternId == Uia.TogglePattern && semantics.Role == "checkbox") return this;
        if (patternId == Uia.ScrollPattern && semantics.Scroll != null) return this;
        if (patternId == Uia.SelectionPattern && semantics.Role == "list") return this;
        if (patternId == Uia.SelectionItemPattern && semantics.Action == "select") return this;
        if (patternId == Uia.RangeValuePattern && semantics.Progress != null) return this;
        if (patternId == Uia.InvokePattern && semantics.Role is "button" or "link" or "combobox") return this;
        if (patternId == Uia.ValuePattern && semantics.Role is "edit" or "combobox" && !semantics.Password) return this;
        return null;
    }

    public object? GetPropertyValue(int propertyId)
    {
        var item = Item;
        var s = item.Node.Semantics;
        if (propertyId == Uia.AutomationId) return item.Node.Key;
        if (propertyId == Uia.Name) return s.Name ?? "";
        if (propertyId == Uia.HasKeyboardFocus) return item.Focused;
        if (propertyId == Uia.IsEnabled) return item.Enabled;
        if (propertyId == Uia.IsOffscreen) return item.Bounds.IsEmpty;
        if (propertyId == Uia.IsPassword) return s.Password;
        if (propertyId == Uia.IsControlElement ||
            propertyId == Uia.IsContentElement) return true;
        if (propertyId == Uia.IsKeyboardFocusable)
            return item.Enabled && (s.Action != null || s.Role is "button" or "edit");
        if (propertyId == Uia.ControlType)
            return (s.Role switch { "button" => Uia.Button, "edit" => Uia.Edit,
                "status" => Uia.StatusBar, "image" => Uia.Image,
                "link" => Uia.Hyperlink, "radio" => Uia.RadioButton,
                "row" => Uia.ListItem, "checkbox" => Uia.CheckBox, "combobox" => Uia.ComboBox,
                "list" => Uia.List, "progress" => Uia.ProgressBar,
                "dialog" => Uia.Group, "scroll" => Uia.Pane, _ => Uia.Text });
        if (propertyId == Uia.LiveSetting && s.Role == "status")
            return Uia.Polite;
        return null;
    }

    public IRawElementProviderFragment? Navigate(NavigateDirection direction)
    {
        var entries = tree.Current.Entries;
        int i = Array.FindIndex(entries, e => e.Node.Id == id);
        if (i < 0) throw new COMException("Element unavailable", unchecked((int)0x80040201));
        return direction switch
        {
            NavigateDirection.Parent => tree,
            NavigateDirection.PreviousSibling when i > 0 => new Child(tree, entries[i - 1].Node.Id),
            NavigateDirection.NextSibling when i + 1 < entries.Length => new Child(tree, entries[i + 1].Node.Id),
            _ => null
        };
    }

    public void SetFocus() => tree.Request(id, "focus");
    public void Invoke()
    {
        if (Item.Node.Semantics.Role is not ("button" or "link" or "combobox")) throw new InvalidOperationException();
        tree.Request(id, "invoke");
    }
    // A selector exposes its current label, but only the popup can choose an
    // option. Arbitrary UIA text must not bypass the allowed values.
    public bool IsReadOnly => !Item.Enabled || Item.Node.Semantics.ReadOnly || Item.Node.Semantics.Password || Item.Node.Semantics.Role == "combobox";
    public string Value => Item.Node.Semantics is { Password: false, Role: "edit" or "combobox" } s
        ? s.Value ?? "" : throw new InvalidOperationException();
    public void SetValue(string value)
    {
        if (IsReadOnly || Item.Node.Semantics.Role != "edit") throw new InvalidOperationException();
        tree.Request(id, "value", value);
    }
}

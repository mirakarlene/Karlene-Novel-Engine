// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Provider;
using Lidara.UI.Core;

namespace Lidara.UI.Platform.Windows;

// UIA can call providers on arbitrary threads. No provider reads the mutable
// component tree or waits for the UI thread to process a request.
[ComVisible(true), ClassInterface(ClassInterfaceType.None)]
internal sealed class AutomationTree(nint hwnd, Action<long, string, string?> send) : IRawElementProviderFragmentRoot
{
    internal sealed record Entry(UiNode Node, Rect Bounds, bool Enabled, bool Focused, long ParentId);
    internal sealed record Snapshot(Entry[] Entries, Rect Bounds, long Focus);
    private Snapshot? state = new([], Rect.Empty, 0);
    private (long? Revision, long Focus, double X, double Y, double ScaleX, double ScaleY)? published;
    private Action<long, string, string?>? dispatch = send;
    internal Snapshot Current => Volatile.Read(ref state) ?? throw new ElementNotAvailableException();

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
        if (!AutomationInteropProvider.ClientsAreListening) return;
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
                AutomationInteropProvider.RaiseStructureChangedEvent(this,
                    new StructureChangedEventArgs(StructureChangeType.ChildrenInvalidated, [42, (int)hwnd]));
            var previous = old.Entries.ToDictionary(e => e.Node.Id);
            foreach (var item in next.Entries)
            {
                long id = item.Node.Id;
                var provider = new Child(this, id);
                if (item.Focused && old.Focus != next.Focus)
                    AutomationInteropProvider.RaiseAutomationEvent(AutomationElementIdentifiers.AutomationFocusChangedEvent,
                        provider, new AutomationEventArgs(AutomationElementIdentifiers.AutomationFocusChangedEvent));
                previous.TryGetValue(id, out var before);
                var value = item.Node.Semantics;
                if (value.Role == "status" && before?.Node.Semantics.Name != value.Name)
                    AutomationInteropProvider.RaiseAutomationEvent(AutomationElementIdentifiers.LiveRegionChangedEvent,
                        provider, new AutomationEventArgs(AutomationElementIdentifiers.LiveRegionChangedEvent));
                if (before == null || value.Password || before.Node.Semantics.Password) continue;
                var prior = before.Node.Semantics;
                if (value.Role == "checkbox" && value.Selected != prior.Selected)
                    AutomationInteropProvider.RaiseAutomationPropertyChangedEvent(provider,
                        new AutomationPropertyChangedEventArgs(TogglePatternIdentifiers.ToggleStateProperty,
                            prior.Selected == true ? ToggleState.On : ToggleState.Off,
                            value.Selected == true ? ToggleState.On : ToggleState.Off));
                if (value.Role == "row" && value.Selected == true && prior.Selected != true)
                    AutomationInteropProvider.RaiseAutomationEvent(SelectionItemPatternIdentifiers.ElementSelectedEvent,
                        provider, new AutomationEventArgs(SelectionItemPatternIdentifiers.ElementSelectedEvent));
                if (value.Role == "edit" && value.Value != before.Node.Semantics.Value)
                    AutomationInteropProvider.RaiseAutomationPropertyChangedEvent(provider,
                        new AutomationPropertyChangedEventArgs(ValuePatternIdentifiers.ValueProperty,
                            before.Node.Semantics.Value, value.Value));
            }
        }
        catch (Exception ex) when (ex is ElementNotAvailableException or COMException)
        {
            // The client or the window may have disappeared while the event was queued.
        }
    }

    internal void Request(long id, string kind, string? value = null)
    {
        var entry = Find(id);
        if (!entry.Enabled) throw new ElementNotEnabledException();
        (Volatile.Read(ref dispatch) ?? throw new ElementNotAvailableException())(id, kind, value);
    }

    internal Entry Find(long id) => Current.Entries.FirstOrDefault(e => e.Node.Id == id)
        ?? throw new ElementNotAvailableException();

    private Child? Provider(Entry? entry) => entry == null ? null : new(this, entry.Node.Id);
    public ProviderOptions ProviderOptions => ProviderOptions.ServerSideProvider;
    public IRawElementProviderSimple HostRawElementProvider => AutomationInteropProvider.HostProviderFromHandle(hwnd);
    public object? GetPatternProvider(int patternId) => null;
    public object? GetPropertyValue(int propertyId) =>
        propertyId == AutomationElementIdentifiers.ControlTypeProperty.Id ? ControlType.Pane.Id : null;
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
internal sealed partial class Child(AutomationTree tree, long id) : IRawElementProviderFragment, IInvokeProvider, IValueProvider
{
    private AutomationTree.Entry Item => tree.Find(id);
    public ProviderOptions ProviderOptions => ProviderOptions.ServerSideProvider;
    public IRawElementProviderSimple? HostRawElementProvider => null;
    public IRawElementProviderFragmentRoot FragmentRoot => tree;
    public Rect BoundingRectangle => Item.Bounds;
    public int[] GetRuntimeId() => [AutomationInteropProvider.AppendRuntimeId, (int)(id >> 32), (int)id];
    public IRawElementProviderSimple[]? GetEmbeddedFragmentRoots() => null;
    public object? GetPatternProvider(int patternId)
    {
        var semantics = Item.Node.Semantics;
        if (patternId == TogglePatternIdentifiers.Pattern.Id && semantics.Role == "checkbox") return this;
        if (patternId == ScrollPatternIdentifiers.Pattern.Id && semantics.Scroll != null) return this;
        if (patternId == SelectionPatternIdentifiers.Pattern.Id && semantics.Role == "list") return this;
        if (patternId == SelectionItemPatternIdentifiers.Pattern.Id && semantics.Action == "select") return this;
        if (patternId == RangeValuePatternIdentifiers.Pattern.Id && semantics.Progress != null) return this;
        if (patternId == InvokePatternIdentifiers.Pattern.Id && semantics.Role is "button" or "link") return this;
        if (patternId == ValuePatternIdentifiers.Pattern.Id && semantics.Role == "edit" && !semantics.Password) return this;
        return null;
    }

    public object? GetPropertyValue(int propertyId)
    {
        var item = Item;
        var s = item.Node.Semantics;
        if (propertyId == AutomationElementIdentifiers.AutomationIdProperty.Id) return item.Node.Key;
        if (propertyId == AutomationElementIdentifiers.NameProperty.Id) return s.Name ?? "";
        if (propertyId == AutomationElementIdentifiers.HasKeyboardFocusProperty.Id) return item.Focused;
        if (propertyId == AutomationElementIdentifiers.IsEnabledProperty.Id) return item.Enabled;
        if (propertyId == AutomationElementIdentifiers.IsOffscreenProperty.Id) return item.Bounds.IsEmpty;
        if (propertyId == AutomationElementIdentifiers.IsPasswordProperty.Id) return s.Password;
        if (propertyId == AutomationElementIdentifiers.IsControlElementProperty.Id ||
            propertyId == AutomationElementIdentifiers.IsContentElementProperty.Id) return true;
        if (propertyId == AutomationElementIdentifiers.IsKeyboardFocusableProperty.Id)
            return item.Enabled && (s.Action != null || s.Role is "button" or "edit");
        if (propertyId == AutomationElementIdentifiers.ControlTypeProperty.Id)
            return (s.Role switch { "button" => ControlType.Button, "edit" => ControlType.Edit,
                "status" => ControlType.StatusBar, "image" => ControlType.Image,
                "link" => ControlType.Hyperlink, "radio" => ControlType.RadioButton,
                "row" => ControlType.ListItem, "checkbox" => ControlType.CheckBox,
                "list" => ControlType.List, "progress" => ControlType.ProgressBar,
                "dialog" => ControlType.Group, "scroll" => ControlType.Pane, _ => ControlType.Text }).Id;
        if (propertyId == AutomationElementIdentifiers.LiveSettingProperty.Id && s.Role == "status")
            return AutomationLiveSetting.Polite;
        return null;
    }

    public IRawElementProviderFragment? Navigate(NavigateDirection direction)
    {
        var entries = tree.Current.Entries;
        int i = Array.FindIndex(entries, e => e.Node.Id == id);
        if (i < 0) throw new ElementNotAvailableException();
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
        if (Item.Node.Semantics.Role is not ("button" or "link")) throw new InvalidOperationException();
        tree.Request(id, "invoke");
    }
    public bool IsReadOnly => !Item.Enabled || Item.Node.Semantics.Password;
    public string Value => Item.Node.Semantics is { Password: false, Role: "edit" } s
        ? s.Value ?? "" : throw new InvalidOperationException();
    public void SetValue(string value)
    {
        if (IsReadOnly || Item.Node.Semantics.Role != "edit") throw new InvalidOperationException();
        tree.Request(id, "value", value);
    }
}

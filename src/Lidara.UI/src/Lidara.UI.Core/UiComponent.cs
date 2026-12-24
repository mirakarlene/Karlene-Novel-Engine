// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

/// <summary>A retained instance. Identity is scoped to the parent in one view.</summary>
public abstract partial class UiComponent
{
    private List<IDisposable>? subscriptions;
    internal UiComponent[] Children = [];
    internal UiComponent() { }

    /// <summary>Stable sibling key, independent of the current list index.</summary>
    public string Key { get; internal set; } = "";

    /// <summary>False after removal, document replacement or root disposal.</summary>
    public bool IsAttached { get; internal set; }

    /// <summary>Own a subscription until the next binding or detachment.</summary>
    protected void TrackSubscription(IDisposable subscription)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if (!IsAttached) throw new InvalidOperationException("The component is not attached.");
        (subscriptions ??= []).Add(subscription);
    }

    internal void ReleaseSubscriptions(UiRoot owner)
    {
        if (subscriptions == null) return;
        var pending = subscriptions;
        subscriptions = null;
        for (int i = pending.Count - 1; i >= 0; i--)
        {
            try { pending[i].Dispose(); owner.Released(); }
            catch (Exception error) { owner.RecordError(error); }
        }
    }

    /// <summary>Clear local state after descendants and subscriptions have been released.</summary>
    protected virtual void OnDetached() { }

    /// <summary>Consume an activation instead of dispatching it to the host.</summary>
    protected internal virtual bool OnInvoke() => false;

    /// <summary>Handle navigation or modal dismissal.</summary>
    protected internal virtual bool OnKey(UiKey key) => false;

    /// <summary>Request an absolute first visible unit in a scrollable control.</summary>
    protected internal virtual void OnScroll(int first) { }

    /// <summary>Notify a binding after a committed edit. Composition previews are excluded.</summary>
    protected internal virtual void OnEdited() { }

    internal abstract void ClearParameters();

    internal void Detach(UiRoot owner)
    {
        if (!IsAttached) return;
        owner.Detaching(this);
        IsAttached = false;
        foreach (var child in Children) child.Detach(owner);
        Children = [];
        ReleaseSubscriptions(owner);
        try { OnDetached(); }
        catch (Exception error) { owner.RecordError(error); }
        finally { ClearParameters(); Visual = default; Placed = default; TextLayout = null; owner.Detached(); }
    }
}

/// <summary>Derive to keep local state across changes to the bound parameters.</summary>
public abstract class UiComponent<TParameters> : UiComponent
{
    private TParameters parameters = default!;

    /// <summary>Current binding. Valid only while attached.</summary>
    public TParameters Parameters => IsAttached ? parameters :
        throw new InvalidOperationException("The component is not attached.");

    internal void Bind(TParameters value)
    {
        parameters = value;
        OnParametersChanged();
    }

    /// <summary>Called initially and when the parameter value changes.</summary>
    protected virtual void OnParametersChanged() { }

    internal sealed override void ClearParameters() => parameters = default!;
}

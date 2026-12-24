// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

public sealed partial class UiRoot
{
    private bool changed;

    private void MarkChanged()
    {
        // A whole edit has one revision, even if it rebinds many rows.
        // Advance before callbacks so they can capture the new version.
        if (changed) return;
        changed = true;
        revision++;
    }

    private void Apply(Change change)
    {
        if (change.Lost || change.Viewport != null)
        {
            if (!change.Lost && viewport == change.Viewport) return;
            if (change.Viewport != null) viewport = change.Viewport;
            // A live resize or a DPI change keeps the current IME preview.
            // Reproject its candidate rectangle after the next accepted frame.
            if (change.Lost || viewport is { IsEmpty: true }) input?.Suspend();
            else input?.CancelPress();
            LastPresented = null;
            revision++;
            return;
        }

        changed = false;
        try
        {
            if (change.Replace)
            {
                input?.Reset();
                LastPresented = null;
                generation++;
                MarkChanged();
                CancelDocument();
                content?.Detach(this);
                content = null;
            }

            if (change.Content != null)
                content = Reconcile(content, change.Content);
            else if (content != null)
            {
                MarkChanged();
                content.Detach(this);
                content = null;
            }
        }
        catch (Exception failure)
        {
            // Callbacks can have side effects that cannot be rolled back.
            // Leave an empty, reusable view instead of a half-bound tree.
            content?.Detach(this);
            content = null;
            input?.Reset();
            pending?.Clear();
            // Reject late responses started by callbacks on the abandoned tree.
            revision++;
            if (errors != null)
            {
                // Preserve both the original error and any failures from teardown.
                errors.Insert(0, failure);
                var failures = errors;
                errors = null;
                throw new AggregateException("Binding and cleanup failed.", failures);
            }
            throw;
        }
    }

    private static bool Matches(UiComponent node, UiElement element) =>
        node.Key == element.Key && node.GetType() == element.ComponentType;

    private UiComponent Reconcile(UiComponent? previous, UiElement element)
    {
        bool existing = previous != null && Matches(previous, element);
        UiComponent node;
        if (!existing)
        {
            MarkChanged();
            previous?.Detach(this);
            node = element.CreateComponent();
            node.Key = element.Key;
            node.IsAttached = true;
            node.Id = ++created;
        }
        else
        {
            node = previous!;
            reused++;
        }

        try
        {
            if (!existing || element.NeedsBinding(node))
            {
                if (existing)
                {
                    MarkChanged();
                    updated++;
                    node.ReleaseSubscriptions(this);
                }
                element.Bind(node);
                node.RefreshVisual();
            }
            ReconcileChildren(node, element.Children);
            return node;
        }
        catch
        {
            node.Detach(this);
            throw;
        }
    }

    private void ReconcileChildren(UiComponent parent, UiElement[] children)
    {
        var before = parent.Children;
        if (before.Length == children.Length)
        {
            // An unchanged sibling list needs neither a lookup table nor a new array.
            int i = 0;
            while (i < children.Length && Matches(before[i], children[i])) i++;
            if (i == children.Length)
            {
                for (i = 0; i < children.Length; i++)
                {
                    Reconcile(before[i], children[i]);
                    parent.MeasureDirty |= before[i].MeasureDirty;
                }
                return;
            }
        }

        MarkChanged();
        parent.MeasureDirty = true;
        if (children.Length == 0)
        {
            foreach (var child in before) child.Detach(this);
            parent.Children = [];
            return;
        }

        // Never search beyond this parent. A move across parents starts
        // a new lifetime even when the key and component type are identical.
        Dictionary<string, UiComponent>? remaining = null;
        if (before.Length > 0)
        {
            remaining = new(before.Length, StringComparer.Ordinal);
            foreach (var child in before) remaining.Add(child.Key, child);
        }
        var after = new UiComponent[children.Length];
        int bound = 0;
        try
        {
            for (; bound < after.Length; bound++)
            {
                var child = children[bound];
                UiComponent? previous = null;
                remaining?.Remove(child.Key, out previous);
                after[bound] = Reconcile(previous, child);
            }
        }
        catch
        {
            // The caller still owns the old array. Release nodes created
            // only in the unpublished array too. Detach is idempotent.
            for (int i = 0; i < bound; i++) after[i].Detach(this);
            throw;
        }
        if (remaining != null)
            foreach (var child in remaining.Values) child.Detach(this);
        parent.Children = after;
    }
}

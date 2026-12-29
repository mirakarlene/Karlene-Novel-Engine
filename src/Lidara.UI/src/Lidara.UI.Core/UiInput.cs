// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

namespace Lidara.UI.Core;

public sealed partial class UiRoot
{
    private UiInput? input;
    /// <summary>Input for the last accepted frame of this view, on its host thread.</summary>
    public UiInput Input
    {
        get
        {
            if (input != null) return input;
            input = new UiInput(this);
            if (LastPresented is { } frame) input.Accept(frame);
            return input;
        }
    }

    internal void Detaching(UiComponent component) => input?.Remove(component);

    internal UiComponent? Lookup(long id)
    {
        static UiComponent? Find(UiComponent node, long id)
        {
            if (node.Id == id) return node;
            foreach (var child in node.Children)
                if (Find(child, id) is { } result) return result;
            return null;
        }
        return content != null && id != 0 ? Find(content, id) : null;
    }

    internal void Refresh(UiComponent node)
    {
        if (!node.IsAttached) return;
        node.RefreshVisual();
        // Rebinding the same model reference does not invalidate measurement.
        // An edit changes only the path between the field and the root.
        static bool Mark(UiComponent ancestor, UiComponent field)
        {
            if (ancestor == field) return true;
            foreach (var child in ancestor.Children)
                if (Mark(child, field)) return ancestor.MeasureDirty = true;
            return false;
        }
        if (node.MeasureDirty && content != null) Mark(content, node);
        revision++;
    }
}

/// <summary>Routes pointer, keyboard, editing and accessibility actions to live component IDs.</summary>
public sealed class UiInput
{
    private readonly UiRoot root;
    private readonly Stack<(long Modal, long Previous)> scopes = new();
    private readonly HashSet<long> available = new();
    private long focus, capture;
    private bool active = true;
    private UiEditor? composing;

    internal UiInput(UiRoot root) => this.root = root;

    /// <summary>Activated component ID. The host owns the actual command.</summary>
    public event Action<long>? Invoked;
    /// <summary>Escape outside composition requests dismissal of the current modal.</summary>
    public event Action<long>? Dismissed;
    /// <summary>Current keyboard target, or zero.</summary>
    public long Focused => active ? focus : 0;
    /// <summary>Owner of the current press, or zero.</summary>
    public long Captured => capture;
    /// <summary>Whether the current field owns a composition.</summary>
    public bool Composing => composing != null;

    internal void Remove(UiComponent node)
    {
        available.Remove(node.Id);
        if (node.Id == capture) capture = 0;
        if (node.Id == focus)
        {
            composing?.Compose(null);
            composing = null;
            focus = 0;
        }
    }

    internal void Suspend()
    {
        capture = 0;
        if (Composing) Compose(null);
    }

    internal void Reset()
    {
        composing?.Compose(null);
        composing = null;
        focus = capture = 0;
        scopes.Clear();
        available.Clear();
    }

    internal void Accept(UiFrame frame)
    {
        long modal = 0;
        foreach (var n in frame.Nodes)
            if (n.Semantics.Modal && !n.Visible.IsEmpty) modal = n.Id;
        long restore = 0;
        while (scopes.TryPeek(out var scope) && !frame.Nodes.Any(n =>
            n.Id == scope.Modal && n.Semantics.Modal && !n.Visible.IsEmpty))
        {
            restore = scopes.Pop().Previous;
            capture = 0;
        }
        if (modal != 0 && (!scopes.TryPeek(out var current) || current.Modal != modal))
        {
            scopes.Push((modal, restore != 0 ? restore : focus));
            restore = Targets().FirstOrDefault(n => !n.Semantics.SkipTab).Id;
            capture = 0;
        }
        // A provider can query every control in a frame. Build eligibility
        // once rather than traversing the entire tree for each UIA property.
        available.Clear();
        foreach (var target in Targets()) available.Add(target.Id);
        if (capture != 0 && !Allowed(capture)) capture = 0;
        if (restore != 0 && Allowed(restore)) ChangeFocus(restore);
        else if (focus != 0 && !Allowed(focus)) ChangeFocus(0);
        if (composing != null && root.Lookup(focus)?.Visual.Editor != composing) Suspend();
    }

    private IEnumerable<UiNode> Targets()
    {
        if (root.LastPresented is not { } frame) yield break;
        foreach (var node in frame.Nodes)
        {
            if (node.Visible.IsEmpty || node.Semantics.Disabled ||
                node.Semantics.Role is not ("button" or "edit") && node.Semantics.Action == null) continue;
            if (scopes.TryPeek(out var scope))
            {
                int i = node.Order;
                while (i >= 0 && frame.Nodes[i].Id != scope.Modal) i = frame.Nodes[i].Parent;
                if (i < 0) continue;
            }
            yield return node;
        }
    }

    /// <summary>True for an enabled, visible and live target in the current modal scope.</summary>
    public bool Allowed(long id) => root.LastPresented != null && available.Contains(id);

    private void ChangeFocus(long id)
    {
        if (id == focus) return;
        Suspend();
        if (root.Lookup(focus) is { } old) { old.Focused = false; root.Refresh(old); }
        focus = id;
        if (root.Lookup(focus) is { } next) { next.Focused = active; root.Refresh(next); }
    }

    /// <summary>End the current interaction without detaching the document.</summary>
    public void ClearFocus()
    {
        CancelPress();
        ChangeFocus(0);
    }

    /// <summary>Focus a live control.</summary>
    public bool Focus(long id)
    {
        if (!active || !Allowed(id)) return false;
        ChangeFocus(id);
        return true;
    }

    /// <summary>Drop capture and composition when the native host loses activation.</summary>
    public void Activate(bool value)
    {
        if (active == value) return;
        active = value;
        if (!value) Suspend();
        if (root.Lookup(focus) is { } node) { node.Focused = value; root.Refresh(node); }
    }

    /// <summary>Perform the same action for keyboard, pointer or automation.</summary>
    public bool Invoke(long id)
    {
        if (!active || !Allowed(id) || root.Lookup(id)?.Visual.Editor != null) return false;
        if (root.Lookup(id) is not { } target) return false;
        if (!target.OnInvoke()) Invoked?.Invoke(id);
        return true;
    }

    /// <summary>Request an absolute scroll position, clamped to the available range.</summary>
    public bool Scroll(long id, int first)
    {
        if (!active || !Allowed(id) || root.Lookup(id) is not { } node ||
            node.Visual.Semantics.Scroll is not { } range) return false;
        int next = Math.Clamp(first, 0, range.Maximum);
        if (next != range.First) node.OnScroll(next);
        return true;
    }

    /// <summary>Route wheel steps to the nearest scrollable ancestor without moving focus.</summary>
    public bool Wheel(double x, double y, int steps)
    {
        if (root.LastPresented is not { } frame || frame.Hit(x, y) is not { } hit) return false;
        for (int i = hit.Order; i >= 0; i = frame.Nodes[i].Parent)
        {
            var node = frame.Nodes[i];
            if (node.Semantics.Scroll is { } range)
                return Scroll(node.Id, (int)Math.Clamp((long)range.First + steps, 0, range.Maximum));
        }
        return false;
    }

    /// <summary>Start a press, optionally extending an existing text selection.</summary>
    public bool Press(double x, double y, bool extend = false)
    {
        capture = 0;
        if (root.LastPresented is not { } frame || frame.Hit(x, y) is not { } hit || !Allowed(hit.Id)) return false;
        // A virtual row owns the press, while the stable list owns keyboard
        // focus even if scrolling detaches that row before button-up.
        var target = hit;
        while (target.Semantics.SkipTab && target.Parent >= 0) target = frame.Nodes[target.Parent];
        if (!Focus(target.Id)) return false;
        capture = hit.Id;
        Point(x, y, extend);
        return true;
    }

    /// <summary>Drag within the original field even when the pointer leaves the client area.</summary>
    public void Drag(double x, double y) => Point(x, y, true);

    private void Point(double x, double y, bool extend)
    {
        if (capture == 0 || root.Lookup(capture) is not { Visual.Editor: { } editor } field ||
            root.LastPresented is not { } frame) return;
        if (editor.Viewport is {} viewport)
        {
            var node = frame.Nodes.First(n => n.Id == capture);
            var (localX,localY) = node.Transform.ToLocal(x,y);
            composing = null;
            viewport.Point(localX,localY,extend);
            root.Refresh(field);
            return;
        }
        var draw = TextCommand(frame);
        if (draw.Layout == null) return;
        var (px, py) = frame.Nodes[draw.Node].Transform.ToLocal(x, y);
        composing = null;
        editor.Point(draw.Layout.Hit(px - draw.Rect.X + draw.TextOffset, py - draw.Rect.Y), extend);
        root.Refresh(field);
    }

    /// <summary>Release only activates the same target under the pointer.</summary>
    public bool Release(double x, double y)
    {
        long pressed = capture;
        capture = 0;
        return pressed != 0 && root.LastPresented?.Hit(x, y)?.Id == pressed && Invoke(pressed);
    }

    /// <summary>Cancel a press on native capture loss.</summary>
    public void CancelPress() => capture = 0;

    private UiDraw TextCommand(UiFrame frame)
    {
        foreach (var draw in frame.Commands)
            if (draw.Kind == UiPrimitive.Text && frame.Nodes[draw.Node].Id == focus) return draw;
        return default;
    }

    /// <summary>Current composition insertion rectangle in physical client pixels.</summary>
    public UiRect? Caret
    {
        get
        {
            if (Focused == 0 || root.LastPresented is not { } frame) return null;
            if (root.Lookup(focus)?.Visual.Editor?.Viewport is {} viewport)
            {
                if (viewport.Cursor is not {} cursor) return null;
                var target = frame.Nodes.First(n => n.Id == focus);
                var visible = target.Transform.Map(cursor).Intersect(target.Visible);
                return visible.IsEmpty ? null : visible;
            }
            if (root.Lookup(focus)?.Visual.Text?.Caret is not { } index) return null;
            var draw = TextCommand(frame);
            if (draw.Layout == null) return null;
            var node = frame.Nodes[draw.Node];
            var bar = draw.Layout.Caret(index);
            var position = bar with { X = draw.Rect.X + Math.Min(bar.X - draw.TextOffset, draw.Rect.Width - 1), Y = draw.Rect.Y + bar.Y };
            var clipped = node.Transform.Map(position).Intersect(node.Visible).Intersect(node.Transform.Map(draw.Rect));
            return clipped.IsEmpty ? null : clipped;
        }
    }

    /// <summary>Set the committed value from an external action.</summary>
    public bool SetValue(long id, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Allowed(id) || root.Lookup(id) is not { Visual.Editor: { } editor } field || editor.Viewport?.ReadOnly == true) return false;
        if (composing == editor) composing = null;
        var before = editor.Value;
        editor.Replace(value, true);
        root.Refresh(field);
        if (editor.Value != before) field.OnEdited();
        return true;
    }

    /// <summary>Commit ordinary text or an IME result.</summary>
    public bool Text(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!Allowed(Focused) || root.Lookup(focus) is not { Visual.Editor: { } editor } field || editor.Viewport?.ReadOnly == true) return false;
        if (composing != null && composing != editor) return false;
        composing = null;
        var before = editor.Value;
        editor.Replace(value);
        root.Refresh(field);
        if (editor.Value != before) field.OnEdited();
        return true;
    }

    /// <summary>Preview an IME string, or cancel with null without touching undo history.</summary>
    public bool Compose(string? preview)
    {
        if (preview == null)
        {
            composing?.Compose(null);
            composing = null;
            if (root.Lookup(focus) is { } current) root.Refresh(current);
            return true;
        }
        if (!Allowed(Focused) || root.Lookup(focus) is not { Visual.Editor: { } editor } field || editor.Viewport?.ReadOnly == true) return false;
        composing = editor;
        editor.Compose(preview);
        root.Refresh(field);
        return true;
    }

    /// <summary>Move through the active focus scope, even when Tab is used to indent a document.</summary>
    public bool MoveFocus(bool backwards=false)
    {
        if (!active || Composing || root.LastPresented==null) return false;
        var targets = Targets().Where(n => !n.Semantics.SkipTab).Select(n => n.Id).ToArray();
        if (targets.Length == 0) return false;
        int index = Array.IndexOf(targets, focus);
        if (index < 0 && backwards) index = 0;
        return Focus(targets[(index + (backwards ? -1 : 1) + targets.Length) % targets.Length]);
    }

    /// <summary>Physical key commands. Auto-repeat is allowed for navigation, never for a button action.</summary>
    public bool Key(UiKey key, bool shift = false, bool repeat = false, IUiClipboard? clipboard = null)
    {
        if (!active || root.LastPresented == null) return false;
        if (key == UiKey.Escape)
        {
            if (Composing) return Compose(null);
            long modal = scopes.TryPeek(out var scope) ? scope.Modal : 0;
            if (!repeat && root.Lookup(modal)?.OnKey(key) != true) Dismissed?.Invoke(modal);
            return true;
        }
        if (key == UiKey.Tab && root.Lookup(focus)?.Visual.Editor?.Viewport is not { ReadOnly:false })
            return MoveFocus(shift);
        if (!Allowed(focus)) return false;
        if (root.Lookup(focus) is { Visual.Editor: { } editor } field)
        {
            var before = editor.Value;
            if (!editor.Key(key, shift, clipboard, editor.Viewport==null ? TextCommand(root.LastPresented.Value).Layout : null)) return false;
            root.Refresh(field);
            if (editor.Value != before) field.OnEdited();
            return true;
        }
        if (key is not (UiKey.Enter or UiKey.Space) && root.Lookup(focus)?.OnKey(key) == true) return true;
        return key is UiKey.Enter or UiKey.Space && (repeat || Invoke(focus));
    }
}

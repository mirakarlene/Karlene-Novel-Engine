// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Xunit;

namespace Lidara.UI.Core.Tests;

public sealed class InputTests
{
    private sealed class Box : UiComponent<UiVisual>
    {
        protected override UiVisual Describe() => Parameters;
    }

    private sealed class Document : IUiTextViewport
    {
        public string Value { get; private set; } = new('a',100000);
        public int Anchor => Caret;
        public int Caret { get; private set; }
        public bool ReadOnly { get; set; }
        public bool Composing { get; private set; }
        public UiRect? Cursor => new(Caret,2,1,16);
        public void Point(double x,double y,bool extend) => Caret = (int)x;
        public void Compose(string? text) => Composing = text != null;
        public void Replace(string text,bool all) { Value = all ? text : Value.Insert(Caret,text); Composing = false; }
        public bool Key(UiKey key,bool extend,IUiClipboard? clipboard) => key == UiKey.Left && --Caret >= 0;
    }

    [Fact]
    public void VirtualDocumentRetainsAutomationAndRoutesLocalInputWithoutMeasuringHiddenText()
    {
        var document = new Document();
        using var root = View(Button("first"),Edit(UiEditor.Virtual(document)));
        var input = root.Input;
        Assert.True(input.Press(20,50));
        long field = input.Focused;
        Assert.Equal(20,document.Caret);
        Assert.Equal(new UiRect(20,42,1,16),input.Caret);
        Assert.DoesNotContain(root.LastPresented!.Value.Commands,c => c.Data?.Length > 100);
        Assert.True(input.Compose("字"));
        input.Activate(false);
        Assert.False(document.Composing);
        input.Activate(true);
        Assert.True(input.Key(UiKey.Left));
        Assert.True(input.Text("x"));
        Assert.Equal('x',document.Value[19]);
        Assert.True(input.SetValue(field,"next"));
        document.ReadOnly = true;
        Assert.False(input.SetValue(field,"changed"));
        Assert.False(input.Text("changed"));
        Assert.False(input.Compose("changed"));
        Assert.Equal("next",document.Value);
    }

    private sealed class Host : IFrameReceiver, IUiTextMetrics, IUiClipboard
    {
        public string? Clipboard;
        public string? Read() => Clipboard;
        public bool Write(string text) { Clipboard = text; return true; }
        public void Receive(UiFrame frame) { }
        public UiLine Measure(string text, double size) => new(10 * text.Length, 20, 15);
    }

    private static UiElement Panel(bool modal, params UiElement[] children) =>
        UiElement.Create<Box, UiVisual>(modal ? "dialog" : "panel", new(new(UiFlow.Column),
            Semantics: new(Modal: modal)), children);

    private static UiElement Button(string key, bool disabled = false) =>
        UiElement.Create<Box, UiVisual>(key, new(new(Height: 40), Semantics: new("button", key, Disabled: disabled),
            HitTest: true, FocusColor: 0xff00ff00));

    private static UiElement Edit(UiEditor editor) => UiElement.Create<Box, UiVisual>("field",
        new(new(Height: 60), Semantics: new(Name: "Field"), HitTest: true, Text: new("", 14, 0), Editor: editor));

    private static UiRoot View(params UiElement[] children)
    {
        var host = new Host();
        var root = new UiRoot(host, host);
        root.SetViewport(new(300, 240));
        root.SetContent(Panel(false, children));
        root.TryPresent();
        return root;
    }

    [Fact]
    public void ClearFocusEndsPressAndCompositionWithoutReplacingTheTree()
    {
        var editor = new UiEditor();
        using var root = View(Button("first"), Edit(editor));
        var input = root.Input;
        var before = root.Statistics;
        Assert.True(input.Press(1, 1));
        long button = input.Focused;
        input.ClearFocus();
        Assert.Equal(0, input.Focused);
        Assert.False(input.Release(1, 1));
        Assert.True(input.Press(1, 50));
        Assert.True(input.Compose("字"));
        input.ClearFocus();
        Assert.False(input.Composing);
        Assert.False(editor.Composing);
        Assert.Equal("", editor.Value);
        Assert.Equal(before, root.Statistics);
        Assert.True(input.Focus(button));
    }

    [Fact]
    public void FocusAndCaptureFollowLiveIdentityAndTheModalScope()
    {
        var first = Button("first");
        var second = Button("second");
        using var root = View(first, Button("disabled", true), second);
        var input = root.Input;
        var calls = new List<long>();
        input.Invoked += calls.Add;
        Assert.True(input.Key(UiKey.Tab));
        long id = input.Focused;
        root.TryPresent();
        Assert.Equal(UiPrimitive.Outline, Assert.Single(root.LastPresented!.Value.Commands).Kind);
        input.Key(UiKey.Tab);
        Assert.NotEqual(id, input.Focused);
        input.Key(UiKey.Tab, shift: true);
        Assert.Equal(id, input.Focused);
        input.Key(UiKey.Enter);
        input.Key(UiKey.Enter, repeat: true);
        input.Key(UiKey.Space);
        Assert.Equal(new[] { id, id }, calls);
        root.SetContent(Panel(false, first, Panel(true, Button("modal"))));
        root.TryPresent();
        Assert.False(input.Allowed(id));
        Assert.False(input.Invoke(id));
        long modal = input.Focused;
        Assert.NotEqual(0, modal);
        input.Key(UiKey.Tab);
        Assert.Equal(modal, input.Focused);
        input.Dismissed += _ => root.SetContent(Panel(false, first, second));
        input.Key(UiKey.Escape);
        root.TryPresent();
        Assert.Equal(id, input.Focused);
        Assert.True(input.Press(1, 1));
        root.SetContent(Panel(false, second));
        root.TryPresent();
        Assert.Equal(0, input.Focused);
        Assert.False(input.Release(1, 1));
        Assert.False(input.Invoke(id));
        input.Press(1, 1);
        input.Activate(false);
        input.Activate(true);
        Assert.False(input.Release(1, 1));
        input.Press(1, 1);
        Assert.False(input.Release(-1, -1));
        input.Press(1, 1);
        input.CancelPress();
        Assert.False(input.Release(1, 1));
        Assert.Equal(2, calls.Count);
    }

    [Fact]
    public void GraphemeEditingCompositionAndUndoDoNotSplitSequences()
    {
        const string family = "👩‍👩‍👧‍👦";
        var editor = new UiEditor("е\u0301" + family);
        using var root = View(Edit(editor));
        var input = root.Input;
        input.Key(UiKey.Tab);
        input.Key(UiKey.Backspace);
        Assert.Equal("е\u0301", editor.Value);
        input.Key(UiKey.Backspace);
        Assert.Empty(editor.Value);
        input.Key(UiKey.Undo);
        Assert.Equal("е\u0301", editor.Value);
        input.Key(UiKey.Redo);
        input.Text(family);
        input.Key(UiKey.Left, shift: true);
        var clipboard = new Host();
        input.Key(UiKey.Cut, clipboard: clipboard);
        Assert.Equal(family, clipboard.Clipboard);
        Assert.Empty(editor.Value);
        input.Key(UiKey.Paste, clipboard: clipboard);
        input.Compose("候補");
        root.TryPresent();
        Assert.Equal(family, editor.Value);
        Assert.Equal(family + "候補", root.LastPresented!.Value.Commands.First(c => c.Kind == UiPrimitive.Text).Data);
        input.Key(UiKey.Escape);
        Assert.False(editor.Composing);
        input.Compose("候");
        input.Text("候補");
        Assert.Equal(family + "候補", editor.Value);
        input.Key(UiKey.Undo);
        Assert.Equal(family, editor.Value);
        input.Compose("旧");
        root.ReplaceDocument(Panel(false, Edit(new UiEditor())));
        Assert.False(input.Composing);
        Assert.False(editor.Composing);
        Assert.False(input.Text("late"));
    }

    [Fact]
    public void PasswordNeverEntersFrameOrClipboard()
    {
        var editor = new UiEditor("👩‍💻ab", password: true);
        using var root = View(Edit(editor));
        var input = root.Input;
        input.Key(UiKey.Tab);
        var clip = new Host();
        input.Key(UiKey.SelectAll);
        input.Key(UiKey.Copy, clipboard: clip);
        input.Key(UiKey.Cut, clipboard: clip);
        Assert.Null(clip.Clipboard);
        Assert.Equal("👩‍💻ab", editor.Value);
        input.Compose("隐藏");
        root.TryPresent();
        var frame = root.LastPresented!.Value;
        Assert.True(frame.Nodes[1].Semantics.Password);
        Assert.Null(frame.Nodes[1].Semantics.Value);
        Assert.Equal("••", Assert.Single(frame.Commands).Data);
        input.Activate(false);
        root.TryPresent();
        Assert.Equal("•••", Assert.Single(root.LastPresented!.Value.Commands).Data);
        Assert.False(editor.Composing);
    }
}

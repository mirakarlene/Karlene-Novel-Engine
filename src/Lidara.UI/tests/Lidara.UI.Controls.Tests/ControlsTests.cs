// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;
using Xunit;

namespace Lidara.UI.Controls.Tests;

public sealed class ControlsTests : IDisposable, IFrameReceiver, IUiTextMetrics
{
    private readonly UiRoot root;
    private readonly UiControls ui = new(UiTheme.Light);
    private UiInput Input => root.Input;
    private UiFrame Frame => root.LastPresented!.Value;
    private UiNode Node(string key) => Frame.Nodes.Single(n => n.Key == key);

    public ControlsTests()
    {
        root = new(this, this);
        root.SetViewport(new(320, 480));
    }

    public void Receive(UiFrame frame) { }
    public UiLine Measure(string text, double size) => new(8 * text.Length, 18, 14);
    public void Dispose() => root.Dispose();

    private void Show(params UiElement[] children)
    {
        root.SetContent(ui.Panel("root", new(UiFlow.Column), null, children));
        root.TryPresent();
    }

    [Fact]
    public void PublicSurfaceIsPortable()
    {
        var controls = typeof(UiControls).Assembly;
        foreach (var reference in controls.GetReferencedAssemblies())
            Assert.Contains(reference.Name, new[] { "System.Runtime", "Lidara.UI.Core", "System.Collections" });
        foreach (var type in controls.GetExportedTypes())
        {
            Assert.Equal("Lidara.UI.Controls", type.Namespace);
            foreach (var method in type.GetMethods().Where(m => m.DeclaringType == type))
            {
                Check(method.ReturnType);
                foreach (var parameter in method.GetParameters()) Check(parameter.ParameterType);
            }
        }
        void Check(Type t)
        {
            if (t.HasElementType) Check(t.GetElementType()!);
            foreach (var argument in t.GetGenericArguments()) Check(argument);
            Assert.True(t.Assembly == typeof(object).Assembly || t.Assembly == typeof(UiRoot).Assembly ||
                t.Assembly == controls && t.Namespace == "Lidara.UI.Controls", $"Non-portable signature {t}");
        }
    }

    [Fact]
    public void TenThousandItemsOnlyReadThePageAndDoNotRetainOldProviders()
    {
        int reads = 0;
        var state = new UiListState(0, -1);
        void Draw() => Show(ui.VirtualList("list", "People", 10_000, 10, i =>
        {
            reads++;
            return new($"id-{i}", i.ToString());
        }, state, s => state = s));
        Draw();
        Assert.Equal(10, reads);
        long old = Node("id-0").Id, retained = Node("id-1").Id;
        Input.Press(20, 10);
        Assert.Equal(Node("list").Id, Input.Focused);
        Assert.True(Input.Wheel(10, 10, 1));
        Draw();
        Assert.Equal(20, reads);
        Assert.Equal(retained, Node("id-1").Id);
        Assert.False(Input.Release(20, 10));
        Assert.False(Input.Invoke(old));
        Assert.Equal(-1, state.Selected);
        Assert.True(Input.Key(UiKey.End));
        Draw();
        Assert.Equal(30, reads);
        Assert.Equal(new UiListState(9990, 9999), state);
        Assert.True(Node("id-9999").Semantics.Selected);
        Assert.Equal(12, Frame.Nodes.Count);
        Assert.False(root.TryPresent());
        Assert.Equal(30, reads);
        Assert.True(Input.Key(UiKey.PageUp));
        Assert.Equal(9989, state.Selected);
    }

    [Fact]
    public void EmptyAndShrinkingSourcesClampWithoutReadingMissingRows()
    {
        Show(ui.VirtualList("list", "Empty", 0, 3, _ => throw new Exception(), new(50, 30), _ => { }));
        Assert.False(Input.Key(UiKey.Tab));
        Show(ui.VirtualList("list", "Short", 1, 3, i => new($"id-{i}", "One"), new(99, 99), _ => { }));
        Assert.False(Node("id-0").Semantics.Selected);
        Assert.Equal(0, Node("list").Semantics.Scroll!.Value.First);
        Assert.Throws<ArgumentOutOfRangeException>(() => ui.VirtualList("list", "Zero", 2, 0,
            _ => default, default, _ => { }));
    }

    [Fact]
    public void ChoiceUsesOneTabStopAndDispatchesOneAction()
    {
        int selected = -1;
        Show(ui.Choice("pick", "Pick", [new("a", "One"), new("b", "Two")], 0, i => selected = i),
            ui.Button("next", "Next", () => { }));
        Assert.True(Input.Key(UiKey.Tab));
        Assert.True(Input.Key(UiKey.Down));
        Assert.Equal(1, selected);
        Input.Key(UiKey.Tab);
        Assert.Equal(Node("next").Id, Input.Focused);
        Input.Key(UiKey.Tab, shift: true);
        Assert.Equal(Node("pick").Id, Input.Focused);
        selected = -1;
        Input.Press(15, 42);
        Assert.True(Input.Release(15, 42));
        Assert.Equal(1, selected);
    }

    [Fact]
    public void ModalSuppressesBackgroundAndRestoresFocusOnDismiss()
    {
        int dismissed = 0;
        var button = ui.Button("open", "Open", () => throw new Exception());
        root.SetContent(ui.Panel("layer", default, null, button));
        root.TryPresent();
        Input.Key(UiKey.Tab);
        long id = Input.Focused;
        root.SetContent(ui.Panel("layer", default, null, button,
            ui.Modal("dialog", "Confirm", () => dismissed++, ui.Button("ok", "OK", () => { }))));
        root.TryPresent();
        Assert.False(Input.Invoke(id));
        Assert.Equal(Node("ok").Id, Input.Focused);
        Input.Key(UiKey.Escape);
        Input.Key(UiKey.Escape, repeat: true);
        Assert.Equal(1, dismissed);
        root.SetContent(ui.Panel("layer", default, null, button));
        root.TryPresent();
        Assert.Equal(id, Input.Focused);
    }

    [Fact]
    public void LocalizedThemeRebindRetainsSelectionAndComposition()
    {
        var editor = new UiEditor("start", singleLine: true);
        int edits = 0;
        Show(ui.Field("name", "Name", editor, () => edits++));
        Input.Key(UiKey.Tab);
        long id = Input.Focused;
        Input.Key(UiKey.SelectAll);
        Input.Compose("仮");
        var dark = new UiControls(UiTheme.Dark);
        Show(dark.Field("name", "Имя", editor, () => edits++));
        Assert.Equal(id, Input.Focused);
        Assert.Equal("Имя", Node("name").Semantics.Name);
        Assert.Contains(Frame.Commands, c => c.Color == UiTheme.Dark.Focus);
        Assert.True(Input.Composing);
        Assert.Equal(0, edits);
        Input.Text("A\r\nB");
        Assert.Equal("A B", editor.Value);
        Assert.Equal(1, edits);
        Input.Key(UiKey.Left);
        Input.Key(UiKey.Undo);
        Assert.Equal("start", editor.Value);
        Assert.Equal(2, edits);
    }

    [Fact]
    public void PasswordAndDisabledControlsDoNotLeakOrActivate()
    {
        int actions = 0;
        Show(ui.Field("password", "Password", new("secret", password: true)),
            ui.Button("button", "Disabled", () => actions++, false),
            ui.Toggle("switch", "Notifications", false, _ => actions++, false));
        Assert.Null(Node("password").Semantics.Value);
        Assert.DoesNotContain(Frame.Commands, c => c.Data?.Contains("secret") == true);
        Assert.False(Input.Invoke(Node("button").Id));
        Assert.False(Input.Invoke(Node("switch").Id));
        Assert.Equal(0, actions);
    }

    [Fact]
    public void ConsumedActionsDoNotAlsoInvokeTheHostOrRepeat()
    {
        int calls = 0;
        Input.Invoked += _ => throw new Exception();
        Show(ui.Toggle("switch", "Notify", false, value => { Assert.True(value); calls++; }),
            ui.Button("save", "Save", () => calls++));
        Input.Key(UiKey.Tab);
        Input.Key(UiKey.Space);
        Input.Key(UiKey.Space, repeat: true);
        Input.Key(UiKey.Tab);
        Input.Key(UiKey.Enter);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void ScrollViewClipsAndClampsNavigation()
    {
        int offset = 0;
        void Draw() => Show(ui.ScrollView("view", "Log", new(offset, 36, 90), x => offset = x,
            Enumerable.Range(0, 5).Select(i => ui.Label($"line{i}", i.ToString())).ToArray()));
        Draw();
        Input.Key(UiKey.Tab);
        Input.Key(UiKey.PageDown);
        Draw();
        Assert.Equal(36, offset);
        Assert.True(Node("line0").Visible.IsEmpty);
        Assert.Equal(0, Node("line2").Visible.Y);
        Input.Wheel(10, 10, 1000);
        Draw();
        Assert.Equal(54, offset);
        Assert.Equal(18, Node("line4").Visible.Y);
    }

    [Fact]
    public void SameKeyDoesNotTransferPendingActionsBetweenRoles()
    {
        Show(ui.Button("shared", "Open", () => throw new Exception()));
        long old = Node("shared").Id;
        Input.Press(20, 10);
        Show(ui.Toggle("shared", "Notify", false, _ => throw new Exception()));
        Assert.NotEqual(old, Node("shared").Id);
        Assert.False(Input.Release(20, 10));
        Assert.False(Input.Invoke(old));
        Show(ui.Field("shared", "Name", new()));
        long field = Node("shared").Id;
        Show(ui.Field("shared", "Password", new(password: true)));
        Assert.False(Input.SetValue(field, "stale"));
    }

    [Theory]
    [InlineData(96)]
    [InlineData(120)]
    [InlineData(144)]
    [InlineData(192)]
    public void RowBoundaryUsesPhysicalPixelsAndScrollKeepsFocus(int dpi)
    {
        root.SetViewport(new(640, 480, dpi));
        var state = new UiListState(0, -1);
        void Draw() => Show(ui.VirtualList("rows", "Items", 10_000, 4,
            i => new($"row{i}", $"Item {i}"), state, next => state = next));
        Draw();
        double edge = 34 * dpi / 96d;
        Assert.Equal("row0", Frame.Hit(20, edge - 0.01)?.Key);
        Assert.Equal("row1", Frame.Hit(20, edge)?.Key);
        Input.Press(20, edge);
        Input.Release(20, edge);
        Assert.Equal(1, state.Selected);
        Draw();
        Input.Wheel(20, edge, 100);
        Draw();
        Assert.Equal("row101", Frame.Hit(20, edge)?.Key);
        Assert.Equal(Node("rows").Id, Input.Focused);
    }

    [Fact]
    public void TimerClampsAndPaintsTheSameFractionReportedToAutomation()
    {
        UiElement Timer(int seconds) => ui.Timer("time", "Time", TimeSpan.FromSeconds(seconds), TimeSpan.FromSeconds(60));
        Show(Timer(15));
        Assert.Equal(0.25, Node("time").Semantics.Progress);
        Assert.Equal(80, Frame.Commands.Last().Rect.Width);
        Show(Timer(-2));
        Assert.Equal(0, Node("time").Semantics.Progress);
        Assert.Single(Frame.Commands);
        Show(Timer(70));
        Assert.Equal(1, Node("time").Semantics.Progress);
    }
}

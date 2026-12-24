// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Xunit;

namespace Lidara.UI.Core.Tests;

public sealed class TreeTests : IFrameReceiver
{
    private readonly List<long> frames = [];
    void IFrameReceiver.Receive(UiFrame frame) => frames.Add(frame.Revision);

    private sealed class Row : UiComponent<string>
    {
        public string Draft { get; set; } = "";
        public int Updates { get; private set; }
        protected override void OnParametersChanged() => Updates++;
    }

    private sealed class Panel : UiComponent<int> { }

    private static UiElement Item(string key, string label = "") => UiElement.Create<Row, string>(key, label);
    private static UiElement Group(string key, params UiElement[] children) =>
        UiElement.Create<Panel, int>(key, 0, children);

    private static Row[] Rows(UiRoot root)
    {
        var rows = new List<Row>();
        root.Visit((component, _) => { if (component is Row row) rows.Add(row); });
        return rows.ToArray();
    }

    [Fact]
    public void InsertionReorderAndParameterChangesKeepOnlyMatchingState()
    {
        using var root = new UiRoot(this);
        root.SetContent(Group("list", Item("a"), Item("b")));
        var original = Rows(root);
        original[1].Draft = "in progress";
        Assert.True(root.TryPresent());

        root.SetContent(Group("list", Item("c"), Item("b", "new"), Item("a")));
        var current = Rows(root);
        Assert.Equal(["c", "b", "a"], current.Select(r => r.Key));
        Assert.Same(original[1], current[1]);
        Assert.Same(original[0], current[2]);
        Assert.Equal("in progress", current[1].Draft);
        Assert.Equal("new", current[1].Parameters);
        Assert.Equal(2, current[1].Updates);
        Assert.Equal(1, current[2].Updates);
        Assert.Equal(4, root.Statistics.Created);
        Assert.Equal(3, root.Statistics.Reused);
        Assert.Equal(1, root.Statistics.Updated);
        Assert.True(root.TryPresent());

        root.SetContent(Group("list", Item("b", "new"), Item("c"), Item("a")));
        Assert.Same(original[1], Rows(root)[0]);
        Assert.True(root.TryPresent());
        Assert.False(root.TryPresent());
        Assert.Equal(3, frames.Distinct().Count());
    }

    [Fact]
    public void IdenticalInputsDoNotTriggerBindingsFramesOrNewComponents()
    {
        using var root = new UiRoot(this);
        root.SetContent(Group("list", Item("a", "label")));
        var version = root.Version;
        Assert.True(root.TryPresent());
        for (int i = 0; i < 120; i++)
        {
            root.SetContent(Group("list", Item("a", "label")));
            Assert.False(root.TryPresent());
        }
        Assert.Equal(version, root.Version);
        Assert.Equal(2, root.Statistics.Created);
        Assert.Equal(0, root.Statistics.Detached);
        Assert.Equal(1, Assert.Single(Rows(root)).Updates);
    }

    [Fact]
    public void StableThousandRowDescriptionReusesTheTreeWithoutAllocating()
    {
        using var root = new UiRoot(this);
        var spec = Group("items", Enumerable.Range(0, 1000).Select(i => Item(i.ToString())).ToArray());
        root.SetContent(spec);
        root.SetContent(spec);
        root.TryPresent();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++) root.SetContent(spec);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Assert.Equal(0, bytes);
        Assert.Equal(1001, root.Statistics.Created);
        Assert.Equal(121 * 1001, root.Statistics.Reused);
        Assert.False(root.TryPresent());
    }

    [Fact]
    public void KeyScopeIncludesParentTypeRootAndDocument()
    {
        using var root = new UiRoot(this);
        using var other = new UiRoot(this);
        var both = Group("panels", Group("left", Item("a")), Group("right", Item("a")));
        root.SetContent(both);
        other.SetContent(both);
        var rows = Rows(root);
        Assert.NotSame(rows[0], rows[1]);
        Assert.NotSame(rows[0], Rows(other)[0]);
        rows[0].Draft = "original";
        root.SetContent(Group("panels", Group("left", Item("x")), Group("right")));
        var crossing = Assert.Single(Rows(root));
        Assert.All(rows, row => Assert.False(row.IsAttached));
        root.SetContent(Group("panels", Group("left"), Group("right", Item("x"))));
        Assert.False(crossing.IsAttached);
        var moved = Assert.Single(Rows(root));
        Assert.Empty(moved.Draft);
        moved.Draft = "right";
        root.SetContent(Group("panels", Group("left"), Group("right", Group("x"))));
        Assert.False(moved.IsAttached);
        root.SetContent(both);
        var current = Rows(root)[0];
        current.Draft = "new";
        root.ReplaceDocument(both);
        Assert.False(current.IsAttached);
        Assert.Empty(Rows(root)[0].Draft);
        Assert.Equal(2, root.Version.Generation);
        Assert.Equal(1, other.Version.Generation);
    }

    [Fact]
    public void DuplicateInLaterBranchRejectsTheEntireDescription()
    {
        using var root = new UiRoot(this);
        var children = new[] { Item("a") };
        var spec = Group("list", children);
        children[0] = Item("changed");
        root.SetContent(spec);
        var before = root.Version;
        var stats = root.Statistics;
        var row = Assert.Single(Rows(root));
        Assert.Equal("a", row.Key);
        Assert.Throws<ArgumentException>(() =>
            root.SetContent(Group("list", Item("a", "changed"), Group("bad", Item("b"), Group("b")))));
        Assert.Same(row, Assert.Single(Rows(root)));
        Assert.Empty(row.Parameters);
        Assert.Equal(before, root.Version);
        Assert.Equal(stats, root.Statistics);
    }

    [Fact]
    public void TraversalSeesOneVersionAndAppliesChangesInOrderAtExit()
    {
        using var root = new UiRoot(this);
        root.SetContent(Group("list", Item("a"), Item("b")));
        var visited = new List<(string, int)>();
        root.Visit((node, depth) =>
        {
            visited.Add((node.Key, depth));
            if (node.Key == "list") root.SetContent(Item("first"));
            if (node.Key == "a") root.SetContent(Item("second"));
            Assert.True(node.IsAttached);
        });
        Assert.Equal([("list",0), ("a",1), ("b",1)], visited);
        Assert.Equal("second", Assert.Single(Rows(root)).Key);
        Assert.Equal(4, root.Statistics.Detached);
    }

    [Fact]
    public void DelayedResponsesMustMatchOwnerGenerationAndRevisionEvenAfterQueuing()
    {
        using var root = new UiRoot(this);
        using var other = new UiRoot(this);
        root.SetContent(Item("a"));
        other.SetContent(Item("a"));
        var first = root.Version;
        root.SetContentIfCurrent(other.Version, Item("wrong"));
        Assert.Equal(first, root.Version);
        root.Visit((_, _) =>
        {
            root.SetContent(Item("b"));
            root.SetContentIfCurrent(first, Item("late"));
        });
        Assert.Equal("b", Assert.Single(Rows(root)).Key);
        var second = root.Version;
        root.SetContentIfCurrent(first, Item("obsolete"));
        Assert.Equal(second, root.Version);
        root.ReplaceDocument(Item("a"));
        root.SetContentIfCurrent(first, Item("old"));
        Assert.Equal("a", Assert.Single(Rows(root)).Key);
        root.SetContentIfCurrent(root.Version, Item("ok"));
        Assert.Equal("ok", Assert.Single(Rows(root)).Key);
        root.Dispose();
        root.SetContentIfCurrent(second, Item("closed"));
        Assert.Equal(5, root.Statistics.Rejected);
    }
}

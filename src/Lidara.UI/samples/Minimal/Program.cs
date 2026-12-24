// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;

var output = new Output();
using (var root = new UiRoot(output))
{
    if (!root.TryPresent() || root.TryPresent() || output.Revision != 1)
        throw new InvalidOperationException("Expected one empty frame followed by idle.");

    root.SetContent(ListOf("a", "b"));
    var row = Find(root, "b");
    row.Draft = "unfinished";
    var beforeMove = root.Version;
    var reordered = ListOf("b", "c", "a");
    root.SetContent(reordered);
    root.SetContentIfCurrent(beforeMove, null);
    if (Find(root, "b") != row || row.Draft != "unfinished" || root.Statistics.Rejected != 1)
        throw new InvalidOperationException("Reordering must keep the correct draft.");
    if (!root.TryPresent() || output.Revision != root.Version.Revision)
        throw new InvalidOperationException("Expected the latest revision.");

    root.SetContent(ListOf("b", "c", "a"));
    if (root.TryPresent() || root.Statistics.Created != 4)
        throw new InvalidOperationException("Unchanged rows must stay idle.");
    root.ReplaceDocument(reordered);
    if (row.IsAttached || Find(root, "b").Draft.Length != 0)
        throw new InvalidOperationException("Drafts must not cross documents.");
}
Console.WriteLine("Lidara.UI.Core: frame 1, reorder, idle, document replaced, disposed");

static UiElement ListOf(params string[] keys) => UiElement.Create<Group, string>("items", "Items",
    keys.Select(key => UiElement.Create<Row, string>(key, key)).ToArray());

static Row Find(UiRoot root, string key)
{
    Row? result = null;
    root.Visit((node, _) => { if (node is Row row && row.Key == key) result = row; });
    return result ?? throw new InvalidOperationException($"Missing row {key}.");
}

sealed class Group : UiComponent<string> { }
sealed class Row : UiComponent<string>
{
    public string Draft { get; set; } = "";
}

sealed class Output : IFrameReceiver
{
    public long Revision { get; private set; }
    public void Receive(UiFrame frame) => Revision = frame.Revision;
}

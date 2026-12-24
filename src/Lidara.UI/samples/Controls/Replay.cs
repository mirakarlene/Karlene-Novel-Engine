// SPDX-FileCopyrightText: 2026 Творческая группа Lidara InDev
// SPDX-License-Identifier: MIT

using Lidara.UI.Core;

namespace Lidara.Sample;

internal sealed partial class Window
{
    private sealed record Scenario(string Font, string Prefix, string Query, int Count, int Selected, string Language);

    private void Replay(Scenario script)
    {
        Require(script.Font == face.FamilyName && script.Language == "en" && script.Count == Count,
            "Reference configuration");
        replayPrefix = script.Prefix;
        foreach (var size in new[] { (820, 560), (640, 480) })
        {
            SetSize(size.Item1, size.Item2);
            sourceCount = script.Count;
            dark = english = false;
            Build();
            Render();
            long filter = Node("search").Id;
            root.Input.Focus(filter);
            Select(script.Selected);
            Verify(Count, "Sample 01234");

            root.Input.SetValue(filter, script.Query);
            Render();
            Select(12);
            Verify(120, "Sample 00012");

            root.Input.Invoke(Node("theme").Id);
            root.Input.Invoke(Node("language").Id);
            sourceCount = checked(script.Count * 2);
            root.Input.SetValue(filter, "");
            Render();
            Select(script.Selected);
            Verify(2 * Count, "Sample 01234");
            Require(english && dark, "Language and palette");
        }

        // Do not carry a selected key, editor history or focus from a replay
        // into the independent keyboard and external automation scenarios.
        sourceCount = Count;
        replayPrefix = null;
        search = new(singleLine: true);
        list = new(0, 0);
        dark = english = false;
        root.ReplaceDocument(null);
        SetSize(820, 560);
        Build();
        Render();

        UiNode Node(string key) => root.LastPresented!.Value.Nodes.Single(n => n.Key == key);

        void Select(int number)
        {
            int index = matches == null ? number - 1 : Array.BinarySearch(matches, number);
            Require(index >= 0, "Reference item");
            root.Input.Scroll(Node("records").Id, index);
            Render();
            Require(root.Input.Invoke(Node($"record-{number}").Id), "Select visible item");
            Render();
        }

        void Verify(int count, string title)
        {
            var range = Node("records").Semantics.Scroll!.Value;
            var rows = root.LastPresented!.Value.Nodes.Where(n => n.Semantics.Role == "row").ToArray();
            Require(range.Count == count && rows.Length == range.Page && rows.Length < count &&
                rows.Single(n => n.Semantics.Selected == true).Semantics.Name == title &&
                root.Input.Focused == Node("search").Id, "List replay");
            Console.WriteLine($"{count} items, {rows.Length} realized, {title}, search focused");
        }
    }
}

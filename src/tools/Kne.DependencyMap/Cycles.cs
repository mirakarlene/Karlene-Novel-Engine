// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace Kne.DependencyMap;

internal sealed partial class Report
{
    // Provisional order for extracting modules. A dependency pointing backwards needs a contract,
    // a moved type or a higher-level adapter. This is not a proposed chain of project references.
    private static readonly string[] Order =
        ["Host", "Editor", "Build", "Player", "Analysis", "Rendering", "Graphics", "Runtime", "Language", "Projects", "Infrastructure", .. Build.Foundations.Values];

    private void MapCycles(string role, Dictionary<string, string> owners, Dictionary<(string From, string To), string> edges)
    {
        if (owners.Values.Except(Order).Any()) throw new InvalidDataException("Review the new source area.");
        var known = edges.Keys.Where(e => owners.ContainsKey(e.From) && owners.ContainsKey(e.To)).ToArray();
        foreach (var e in edges.Keys.Except(known))
            Add("generated", "Source Target At", role, e.From, e.To, edges[e]);
        var groups = known.GroupBy(e => (Source: owners[e.From], Target: owners[e.To])).ToList();
        var areaGraph = groups.Where(g => g.Key.Source != g.Key.Target).Select(g => g.Key).ToArray();
        var areaComponents = Components(areaGraph);
        var typeComponents = Components(known);
        foreach (var group in groups)
        {
            var (source, target) = group.Key;
            var example = group.OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).First();
            bool cyclic = source != target && areaComponents.TryGetValue(source, out string? id) && areaComponents.GetValueOrDefault(target) == id;
            bool reverse = Array.IndexOf(Order, source) > Array.IndexOf(Order, target);
            Add("areas", "Source Target Pairs Cyclic Review ExampleType Dependency At", role, source, target,
                group.Count().ToString(), cyclic ? "yes" : "", reverse ? "cut" : "", example.From, example.To, edges[example]);
        }
        foreach (var component in typeComponents.GroupBy(c => c.Value))
        {
            var names = component.Select(c => c.Key).Order(StringComparer.Ordinal).ToArray();
            var members = names.ToHashSet(StringComparer.Ordinal);
            var links = known.Where(e => members.Contains(e.From) && members.Contains(e.To)).ToArray();
            // The component ID is stable across source ordering. Pick an actual internal edge for the first review.
            var example = links.OrderByDescending(e => Array.IndexOf(Order, owners[e.From]) - Array.IndexOf(Order, owners[e.To]))
                .ThenBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).First();
            Add("cycles", "Id Size Areas SourceOwner Source Target At", role, component.Key, names.Length.ToString(),
                string.Join(',', names.Select(n => owners[n]).Distinct().Order(StringComparer.Ordinal)), owners[example.From],
                example.From, example.To, edges[example]);
            foreach (var name in names) Add("members", "Cycle Owner Type", role, component.Key, owners[name], name);
        }
    }

    // Tarjan: only nodes still on the stack can lower the root of the current component.
    // Self references of a type are excluded. Enumerating all simple paths would explode inside the main SCC.
    internal static Dictionary<string, string> Components(IEnumerable<(string From, string To)> graph)
    {
        var next = graph.ToLookup(e => e.From, e => e.To, StringComparer.Ordinal);
        var indices = new Dictionary<string, int>();
        var active = new HashSet<string>();
        var stack = new Stack<string>();
        var result = new Dictionary<string, string>();
        foreach (var group in next)
            if (!indices.ContainsKey(group.Key)) Visit(group.Key);
        return result;

        int Visit(string node)
        {
            int low = indices[node] = indices.Count;
            active.Add(node);
            stack.Push(node);
            foreach (var target in next[node])
            {
                if (!indices.TryGetValue(target, out int index)) low = Math.Min(low, Visit(target));
                else if (active.Contains(target)) low = Math.Min(low, index);
            }
            if (indices[node] == low)
            {
                var component = new List<string>();
                string item;
                do
                {
                    item = stack.Pop();
                    active.Remove(item);
                    component.Add(item);
                } while (item != node);
                if (component.Count > 1)
                {
                    string id = component.Min(StringComparer.Ordinal)!;
                    foreach (var member in component) result[member] = id;
                }
            }
            return low;
        }
    }
}

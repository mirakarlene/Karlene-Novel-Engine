// SPDX-FileCopyrightText: 2026 Mira Karlene, YotPhiligan, Anily Karlene
// SPDX-License-Identifier: GPL-3.0-or-later

namespace KNE.Editing;

public readonly record struct GraphPoint(double X, double Y);
public sealed record PasteResult<T>(T Graph, IReadOnlyList<string> Selection);

public static class GraphEdits
{
    public static GraphEdits<GraphDocument, GraphNode> Portable { get; } = new(
        graph => graph.Nodes, node => node.Options, node => node.Character?.Id,
        (node, id) => node.Character = node.Character! with { Id = id },
        GraphDocument.Parse, graph => graph.Serialize());

    public static double Coordinate(double value) => double.IsFinite(value)
        ? Math.Clamp(value, -1_000_000_000, 1_000_000_000)
        : throw new ArgumentOutOfRangeException(nameof(value));

    public static Dictionary<string, GraphPoint> Positions(GraphDocumentData graph, IReadOnlySet<string> selection) =>
        graph.GetNodes().Where(n => selection.Contains(n.Id))
            .ToDictionary(n => n.Id, n => new GraphPoint(n.X, n.Y), StringComparer.Ordinal);

    // Every pointer sample is relative to the original positions. Clamping
    // near the canvas boundary must not accumulate drift when dragging back.
    public static void Move(GraphDocumentData graph, IReadOnlyDictionary<string, GraphPoint> positions, GraphPoint delta)
    {
        if (!double.IsFinite(delta.X) || !double.IsFinite(delta.Y)) throw new ArgumentOutOfRangeException(nameof(delta));
        foreach (var node in graph.GetNodes())
        {
            if (!positions.TryGetValue(node.Id, out var start)) continue;
            node.X = Coordinate(start.X + delta.X);
            node.Y = Coordinate(start.Y + delta.Y);
        }
    }

    public static void Resize(GraphNodeData node, GraphPoint origin, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height)) throw new ArgumentOutOfRangeException(nameof(width));
        (node.X, node.Y) = (Coordinate(origin.X), Coordinate(origin.Y));
        node.Width = Math.Clamp(width, 160, 4096);
        node.Height = Math.Clamp(height, 100, 4096);
    }
}

// Both the SDK's VisualScript and the portable graph retain their concrete
// lists and existing serializer. Host-only character types stay in the host.
public sealed class GraphEdits<TGraph, TNode>(
    Func<TGraph, List<TNode>> nodes, Func<TNode, IReadOnlyList<GraphOption>> answers,
    Func<TNode, string?> characterId, Action<TNode, string> setCharacterId,
    Func<string, TGraph> parse, Func<TGraph, string> serialize)
    where TGraph : GraphDocumentData where TNode : GraphNodeData
{
    public string? UnavailableReason(TGraph graph, ScriptNodeKind kind, int limit, bool registered)
    {
        if (graph.IsShader && !ShaderCommands.CanPlace(kind, true)) return "Блок несовместим с шейдерной схемой (.kneshader).";
        if (graph.IsVisualLua ? kind is not (ScriptNodeKind.LuaBlock or ScriptNodeKind.Start or ScriptNodeKind.Comment) :
            !ShaderCommands.CanPlace(kind, graph.IsShader) || !registered)
            return "Блок несовместим с этой схемой.";
        if (kind is ScriptNodeKind.Start or ScriptNodeKind.Initialization && nodes(graph).Any(node => node.Kind == kind))
            return kind == ScriptNodeKind.Start ? "В схеме уже есть начало." : "В схеме уже есть блок инициализации.";
        return nodes(graph).Count >= limit ? $"Достигнут предел в {limit} блоков." : null;
    }

    public void Insert(TGraph graph, TNode node, GraphPoint center, int limit, Action remember)
    {
        if (UnavailableReason(graph, node.Kind, limit, true) is { } reason) throw new InvalidOperationException(reason);
        if (nodes(graph).Any(n => n.Id == node.Id)) throw new InvalidDataException("Идентификатор блока уже используется.");
        node.X = GraphEdits.Coordinate(center.X - 105);
        node.Y = GraphEdits.Coordinate(center.Y - 65);
        if (node.Kind == ScriptNodeKind.RegisterCharacter)
            setCharacterId(node, UniqueId("character", CharacterIds(graph)));
        remember();
        nodes(graph).Add(node);
    }

    public bool Delete(TGraph graph, IReadOnlySet<string> selection, Action remember)
    {
        var list = nodes(graph);
        if (!list.Any(node => selection.Contains(node.Id))) return false;
        remember();
        list.RemoveAll(node => selection.Contains(node.Id));
        KeepInternalLinks(list);
        return true;
    }

    public string? Copy(TGraph graph, IReadOnlySet<string> selection, out int count)
    {
        var copy = parse(serialize(graph));
        var list = nodes(copy);
        list.RemoveAll(node => !selection.Contains(node.Id) || node.Kind == ScriptNodeKind.Start);
        count = list.Count;
        if (count == 0) return null;
        KeepInternalLinks(list);
        return serialize(copy);
    }

    public const int ClipboardLimit = 4_000_000;

    public PasteResult<TGraph>? Paste(TGraph graph, string json, int limit, GraphPoint? center,
        Func<TNode, double> height, Action<string> remember)
    {
        if (json.Length > ClipboardLimit) throw new InvalidDataException("Слишком большой набор блоков в буфере обмена.");
        var fragment = parse(json);
        var list = nodes(fragment);
        if (fragment.IsVisualLua != graph.IsVisualLua) throw new InvalidDataException("Блоки Visual Lua можно вставлять только в .vlua.");
        if (list.Any(node => !ShaderCommands.CanPlace(node.Kind, graph.IsShader)))
            throw new InvalidDataException("Шейдерные блоки можно вставлять только в .kneshader, кроме контейнера и плагинов.");
        list.RemoveAll(node => node.Kind == ScriptNodeKind.Start);
        if (graph.InitPriority != null && fragment.InitPriority != null)
            throw new InvalidDataException("В схеме уже есть блок «Инициализация».");
        if (list.Count == 0) return null;
        if (nodes(graph).Count + list.Count > limit) throw new InvalidOperationException($"Допускается не более {limit} блоков.");

        // Resolve identities before rewriting references, including forward
        // references and shader inputs stored on the receiving node.
        var ids = list.ToDictionary(node => node.Id, _ => Guid.NewGuid().ToString("N"), StringComparer.Ordinal);
        var characters = CharacterIds(graph);
        var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var node in list)
            if (node.Kind == ScriptNodeKind.RegisterCharacter && characterId(node) is { } original)
                setCharacterId(node, renamed[original] = UniqueId(original, characters));

        double dx = center?.X - (list.Min(n => n.X) + list.Max(n => n.X + n.Width)) / 2 ?? 32;
        double dy = center?.Y - (list.Min(n => n.Y) + list.Max(n => n.Y + height(n))) / 2 ?? 32;
        foreach (var node in list)
        {
            RewriteLinks(node, ids);
            node.Id = ids[node.Id];
            node.X = GraphEdits.Coordinate(node.X + dx);
            node.Y = GraphEdits.Coordinate(node.Y + dy);
            if (renamed.TryGetValue(node.SpeakerId, out var speaker)) node.SpeakerId = speaker;
            if (node.Kind == ScriptNodeKind.UpdateCharacter && characterId(node) is { } update &&
                renamed.TryGetValue(update, out var id)) setCharacterId(node, id);
        }

        // Validate the entire candidate before publishing it. Reuse the
        // original snapshot for undo, including when a pasted ID collides.
        var before = serialize(graph);
        var candidate = parse(before);
        nodes(candidate).AddRange(list);
        _ = serialize(candidate);
        remember(before);
        return new(candidate, list.Select(node => node.Id).ToArray());
    }

    private HashSet<string> CharacterIds(TGraph graph) =>
        nodes(graph).Select(characterId).OfType<string>().ToHashSet(StringComparer.Ordinal);

    private static string UniqueId(string original, HashSet<string> used)
    {
        string id = original;
        for (int suffix = 2; !used.Add(id); ++suffix)
            id = original[..Math.Min(original.Length, 70)] + "_" + suffix;
        return id;
    }

    private void KeepInternalLinks(List<TNode> list)
    {
        var ids = list.ToDictionary(n => n.Id, n => n.Id, StringComparer.Ordinal);
        foreach (var node in list) RewriteLinks(node, ids);
    }

    private void RewriteLinks(TNode node, Dictionary<string, string> ids)
    {
        string? Map(string? id) => id == null ? null : ids.GetValueOrDefault(id);
        if (node.TargetInputs is { } inputs)
        {
            int index = 0;
            foreach (var port in node.Outputs())
            {
                if (Map(port.Target) == null) inputs.Remove(index);
                ++index;
            }
            if (inputs.Count == 0) node.TargetInputs = null;
        }
        node.Next = Map(node.Next);
        node.True = Map(node.True);
        node.False = Map(node.False);
        if (node.Kind == ScriptNodeKind.SendFlow) node.Target = Map(node.Target) ?? "";
        foreach (var answer in answers(node)) answer.Target = Map(answer.Target);
        if (node.Shader == null) return;
        foreach (var (key, link) in node.Shader.Inputs.ToArray())
        {
            if (Map(link.Node) is { } target) node.Shader.Inputs[key] = link with { Node = target };
            else node.Shader.Inputs.Remove(key);
        }
    }
}
